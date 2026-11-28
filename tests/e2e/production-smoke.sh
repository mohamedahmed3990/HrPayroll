#!/bin/bash
# Production smoke test: the PUBLISHED package, ASPNETCORE_ENVIRONMENT=Production, real HTTPS, and a database created
# from deploy/sql/HrPayroll-schema.sql (the way a server is set up), then one full payroll month.
#
# Usage: bash tests/e2e/production-smoke.sh [path-to-Payroll_Setup.xlsx]
# Needs: dotnet SDK, sqlcmd, SQL Server Express (.\SQLEXPRESS) and the ASP.NET developer certificate
# (created on demand by "dotnet dev-certs https"). It uses ports 5443 (https) and 5098 (http) and a throwaway database.
source "$(dirname "$0")/lib.sh"

DB=HrPayrollProd
HTTPS_PORT=5443; HTTP_PORT=5098
S=https://localhost:$HTTPS_PORT          # the app, over https
XLSX="${1:-/g/Payroll_Setup.xlsx claude.xlsx}"; XLSXW="$(cygpath -m "$XLSX")"
ADMIN_EMAIL="owner@company.test"; ADMIN_PASS='Pr0d!Smoke#2026'
CERT_PASS='certpass1'

# the helpers in lib.sh call "curl": make them accept the self-signed developer certificate and talk to the https site
B=$S
curl() { command curl -k "$@"; }

# Stops the server this script started. "env ... dotnet" leaves the real server as a child of the wrapper that $! points
# to, so after the normal stop anything still listening on OUR two test ports is stopped too (they are used by nothing else).
free_ports() {
  local pid
  for port in $HTTPS_PORT $HTTP_PORT; do
    for pid in $(netstat -ano | grep -E "[:.]$port .*LISTENING" | awk '{print $NF}' | sort -u); do
      taskkill //F //T //PID "$pid" > /dev/null 2>&1
    done
  done
  sleep 1
}
stop_prod() { stop_app; free_ports; }
cleanup_prod() { stop_prod; drop_db; }
drop_db() { sqlcmd -S ".\SQLEXPRESS" -d master -E -C -Q "IF DB_ID('$DB') IS NOT NULL BEGIN ALTER DATABASE [$DB] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [$DB]; END" > /dev/null 2>&1; }
sql() { sqlcmd -S ".\SQLEXPRESS" -d $DB -E -C -I -h -1 -W -Q "SET NOCOUNT ON; $1" | tr -d '\r' | head -1; }

start_prod() { # extra environment assignments are passed as arguments: NAME=value ...
  stop_prod
  mkdir -p "$D/cwd"
  ( cd "$D/cwd" && env ASPNETCORE_ENVIRONMENT=Production \
      ASPNETCORE_URLS="https://localhost:$HTTPS_PORT;http://localhost:$HTTP_PORT" ASPNETCORE_HTTPS_PORT=$HTTPS_PORT \
      ASPNETCORE_Kestrel__Certificates__Default__Path="$(cygpath -m "$D/dev.pfx")" ASPNETCORE_Kestrel__Certificates__Default__Password="$CERT_PASS" \
      ConnectionStrings__DefaultConnection="Server=.\\SQLEXPRESS;Database=$DB;Trusted_Connection=True;TrustServerCertificate=True;MultipleActiveResultSets=true" \
      "$@" dotnet "$(cygpath -m "$D/pub/HrPayroll.Web.dll")" > "$D/app.log" 2>&1 &
    echo $! > "$D/pid" )
  APP_PID=$(cat "$D/pid")
  for i in $(seq 1 40); do command curl -k -s -o /dev/null $S/health/db && break; sleep 1; done
}
hdrs() { command curl -k -s -D - -o /dev/null "$@" | tr -d '\r'; }

echo "== 0. Package, database and certificate"
if netstat -ano | grep -qE "[:.]($HTTPS_PORT|$HTTP_PORT) .*LISTENING"; then echo "Port $HTTPS_PORT or $HTTP_PORT is already in use by another program; stop it first."; exit 2; fi
drop_db
echo "Publishing (Release)..."
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "$(cygpath -w "$ROOT/deploy/publish.ps1")" -Output "$(cygpath -w "$D/pub")" > "$D/publish.log" 2>&1
expect "publish.ps1 succeeded" "$?" 0
[ -f "$D/pub/HrPayroll.Web.dll" ] && ok "package contains the application" || { bad "package" "HrPayroll.Web.dll missing"; exit 1; }
[ ! -f "$D/pub/appsettings.Development.json" ] && ok "the development settings (known admin password) are NOT in the package" || bad "package" "appsettings.Development.json shipped"
[ -f "$D/pub/wwwroot/css/site.css" ] && ok "static files are in the package" || bad "package" "wwwroot missing"
[ -f "$D/pub/ar/HrPayroll.Web.resources.dll" ] && ok "Arabic resources are in the package" || bad "package" "ar satellite assembly missing"

sqlcmd -S ".\SQLEXPRESS" -d master -E -C -Q "CREATE DATABASE [$DB]" > /dev/null
sqlcmd -S ".\SQLEXPRESS" -d $DB -E -C -I -b -i "$(cygpath -w "$ROOT/deploy/sql/HrPayroll-schema.sql")" > "$D/schema.log" 2>&1
expect "the database schema script applied" "$?" 0
expect "19 tables from the script" "$(sql 'SELECT COUNT(*) FROM sys.tables')" 19

dotnet dev-certs https -ep "$(cygpath -m "$D/dev.pfx")" -p "$CERT_PASS" > /dev/null 2>&1
[ -s "$D/dev.pfx" ] && ok "https certificate available (ASP.NET developer certificate)" || { bad "certificate" "could not export"; exit 1; }

echo "== 1. First start: Production, https, admin created from the environment"
start_prod "Seed__AdminEmail=$ADMIN_EMAIL" "Seed__AdminPassword=$ADMIN_PASS"
expect "the app is up over https" "$(command curl -k -s -o /dev/null -w '%{http_code}' $S/health/db)" 200
expect "branches seeded" "$(sql 'SELECT COUNT(*) FROM Branches')" 4
expect "pay components seeded" "$(sql 'SELECT COUNT(*) FROM PayComponents')" 20
expect "exactly one user: the configured administrator" "$(sql 'SELECT COUNT(*) FROM AspNetUsers')" 1
expect "...with the Admin role" "$(sql "SELECT COUNT(*) FROM AspNetUserRoles ur JOIN AspNetRoles r ON r.Id=ur.RoleId WHERE r.Name='Admin'")" 1
expect "migrations were NOT run by the app (the script did that: 2 rows)" "$(sql 'SELECT COUNT(*) FROM __EFMigrationsHistory')" 2

echo "== 2. HTTP is sent to HTTPS; headers; no development behaviour"
H=$(hdrs "http://localhost:$HTTP_PORT/")
has  "plain http answers with a redirect" "$H" "HTTP/1.1 30[78]"
has  "...to the https address" "$H" "Location: https://localhost:$HTTPS_PORT/"
H=$(hdrs --resolve hr.test:$HTTPS_PORT:127.0.0.1 "https://hr.test:$HTTPS_PORT/Account/Login")
has  "HSTS: browsers will insist on https for a year" "$H" "Strict-Transport-Security: max-age=31536000"
has  "nosniff" "$H" "X-Content-Type-Options: nosniff"
has  "content security policy" "$H" "Content-Security-Policy: default-src 'self'"
has  "login page is never cached" "$H" "no-store"
hasnt "no Server header" "$H" "Server:"
R=$(command curl -k -s "$S/Account/Login")
has  "the default language is Arabic (RTL)" "$R" 'dir="rtl"'
R=$(command curl -k -s "$S/no-such-page")
has  "unknown page: friendly 404 page" "$R" "الصفحة غير موجودة"
hasnt "no developer exception details anywhere" "$R" "Development"
expect "the static css is served from the package" "$(command curl -k -s -o /dev/null -w '%{http_code}' $S/css/site.css)" 200
expect "bootstrap is served from the package" "$(command curl -k -s -o /dev/null -w '%{http_code}' $S/lib/bootstrap/dist/css/bootstrap.rtl.min.css)" 200

echo "== 3. Cookies are HTTPS-only"
A=$D/admin
H=$(hdrs -c $A -b $A "$S/Account/Login")
has  "the anti-forgery cookie is Secure" "$H" "Set-Cookie: .AspNetCore.Antiforgery.*secure"
T=$(tok $A /Account/Login)
H=$(hdrs -c $A -b $A -X POST "$S/Account/Login" --data-urlencode "Email=$ADMIN_EMAIL" --data-urlencode "Password=$ADMIN_PASS" --data-urlencode "__RequestVerificationToken=$T")
has  "login succeeds (redirect)" "$H" "HTTP/1.1 302"
has  "the sign-in cookie is Secure" "$H" "Set-Cookie: .AspNetCore.Identity.Application.*secure"
has  "the sign-in cookie is HttpOnly" "$H" "Set-Cookie: .AspNetCore.Identity.Application.*httponly"
has  "the sign-in cookie is SameSite=Lax" "$H" "Set-Cookie: .AspNetCore.Identity.Application.*samesite=lax"
expect "the administrator reaches the Users screen over https" "$(page $A /Users)" 200
H=$(hdrs -c $A -b $A -X POST "$S/Culture/Set" --data-urlencode "culture=en" --data-urlencode "returnUrl=/" --data-urlencode "__RequestVerificationToken=$(tok $A /Users)")
has  "the language cookie is Secure over https" "$H" "Set-Cookie: .AspNetCore.Culture.*secure"
# the session cookie must not be usable over plain http
expect "the same session over plain http does not get the page (it is redirected to https instead)" "$(command curl -s -b $A -o /dev/null -w '%{http_code}' "http://localhost:$HTTP_PORT/Users")" 307

echo "== 4. One full payroll month in the Production build"
upload() { local t=$(tok $A $2); command curl -k -s -b $A -c $A -X POST "$S$1" -F "file=@$XLSXW;type=application/vnd.openxmlformats-officedocument.spreadsheetml.sheet" "${@:3}" -F "__RequestVerificationToken=$t"; }
upload /Employees/Import /Employees/Import -F "mode=import" -F "IncludeCompanyShare=true" -F "EffectiveFrom=2026-11-01" > /dev/null
expect "12 employees imported" "$(sql 'SELECT COUNT(*) FROM Employees')" 12
post $A /MonthlyInputs /MonthlyInputs/Open --data-urlencode "year=2026" --data-urlencode "month=11" > /dev/null
P=$(sql "SELECT Id FROM PayrollPeriods WHERE Year=2026 AND Month=11")
upload "/MonthlyInputs/Import/$P" "/MonthlyInputs/Import/$P" -F "mode=import" -F "OverwriteExisting=true" > /dev/null
expect "33 monthly values imported" "$(sql "SELECT COUNT(*) FROM MonthlyInputs WHERE PeriodId=$P")" 33
post $A /Payroll/Sheet/$P /Payroll/Calculate/$P > /dev/null
expect "the payroll total net equals the Excel total" "$(sql "SELECT CAST(SUM(Net) AS DECIMAL(18,2)) FROM Payslips WHERE PeriodId=$P")" -98015.64
post $A /Payroll/Sheet/$P /Payroll/Approve/$P > /dev/null
expect "approved" "$(sql "SELECT CAST(Status AS VARCHAR) FROM PayrollPeriods WHERE Id=$P")" 3
R=$(body $A "/Reports/BranchSummary?periodId=$P"); has "a report renders" "$R" "-98,015.64"
R=$(body $A /Audit); has "the audit log shows the work (the session switched to English in section 3)" "$R" ">Approve<"
H=$(hdrs -b $A "$S/Payroll/Export/$P"); has "an export is no-store" "$H" "no-store"

echo "== 5. Restart with DIFFERENT seed credentials: nothing new is created"
sql "UPDATE AspNetUsers SET Email=Email" > /dev/null
start_prod "Seed__AdminEmail=intruder@company.test" "Seed__AdminPassword=An0ther!Passw0rd"
expect "the app is back" "$(command curl -k -s -o /dev/null -w '%{http_code}' $S/health/db)" 200
expect "still exactly one user (an administrator already exists, so the seed settings are ignored)" "$(sql 'SELECT COUNT(*) FROM AspNetUsers')" 1
expect "the stale-credential account was not created" "$(sql "SELECT COUNT(*) FROM AspNetUsers WHERE Email='intruder@company.test'")" 0
expect "data survived the restart" "$(sql 'SELECT COUNT(*) FROM Employees')" 12

echo "== 6. Logs"
LOGS=$(ls "$D/pub/logs"/hr-*.log 2>/dev/null | head -1)
[ -n "$LOGS" ] && ok "log file is written next to the application ($D/pub/logs)" || bad "log location" "no log file in the application folder"
[ -z "$(ls "$D/cwd"/logs 2>/dev/null)" ] && ok "nothing is written to the working directory (a service starts in system32)" || bad "log location" "logs went to the working directory"
LOGTXT=$(cat "$D/pub/logs"/hr-*.log 2>/dev/null)
hasnt "no password in the log" "$LOGTXT" "Pr0d!Smoke"
hasnt "no second password in the log" "$LOGTXT" "An0ther!Passw0rd"
hasnt "no connection string in the log" "$LOGTXT" "Trusted_Connection"
has  "the log says the stale seed settings were ignored" "$LOGTXT" "Seed:Admin\* settings were ignored"
has  "the log says the first admin was created" "$LOGTXT" "owner@company.test created"

stop_prod
echo; echo "RESULT: $PASS passed, $FAIL failed"
grep -E " ERR\]|Unhandled" "$D/app.log" 2>/dev/null | head -5
drop_db
[ $FAIL -eq 0 ]
