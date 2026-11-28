#!/bin/bash
# Shared helpers for the end-to-end scripts (source this file; do not run it).
#
# Each script runs a private copy of the app on a throwaway database (HrPayrollE2E) that is created by the
# app's Development auto-migration and dropped at the end. The dev database is never touched.
#
# The app is built into a temp folder and started from there, and only that one process is stopped afterwards,
# so a copy of the app running in Visual Studio (or anywhere else) is never locked, rebuilt over or killed.
# Port 5099 must be free.

DB=HrPayrollE2E
PORT=5099
B=http://localhost:$PORT
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
D=$(mktemp -d)
PASS=0; FAIL=0
APP_PID=""

ok()    { echo "  PASS  $1"; PASS=$((PASS+1)); }
bad()   { echo "  FAIL  $1  (got: $2)"; FAIL=$((FAIL+1)); }
expect(){ [ "$2" == "$3" ] && ok "$1" || bad "$1" "$2, wanted $3"; }
has()   { echo "$2" | grep -q -- "$3" && ok "$1" || bad "$1" "text not found: $3"; }
hasnt() { echo "$2" | grep -q -- "$3" && bad "$1" "unexpected text: $3" || ok "$1"; }
sql()   { sqlcmd -S ".\SQLEXPRESS" -d $DB -E -C -I -h -1 -W -Q "SET NOCOUNT ON; $1" | tr -d '\r' | head -1; }

# --- HTTP helpers (each user has a cookie jar file) ---
tok()   { curl -s -b $1 -c $1 "$B$2" | sed -n 's/.*__RequestVerificationToken" type="hidden" value="\([^"]*\)".*/\1/p' | head -1; }
login() { local t=$(tok $1 /Account/Login); curl -s -b $1 -c $1 -o /dev/null -w "%{http_code}" -X POST "$B/Account/Login" \
            --data-urlencode "Email=$2" --data-urlencode "Password=$3" --data-urlencode "__RequestVerificationToken=$t"; }
# page: final status after following redirects; LOGIN when the chain ended on the sign-in page
page()  { local r; r=$(curl -s -b $1 -c $1 -L -o /dev/null -w "%{http_code} %{url_effective}" "$B$2"); case "$r" in *Account/Login*) echo LOGIN;; *) echo "${r%% *}";; esac; }
body()  { curl -s -b $1 -c $1 -L "$B$2"; }
# post <jar> <tokenPage> <url> [--data-urlencode ...]  => status code (redirects are NOT followed)
post()  { local jar=$1 tp=$2 url=$3; shift 3; local t=$(tok $jar $tp)
          curl -s -b $jar -c $jar -o /dev/null -w "%{http_code}" -X POST "$B$url" "$@" --data-urlencode "__RequestVerificationToken=$t"; }
# postbody: follows redirects and returns the page (to read validation messages of a re-rendered form)
postbody() { local jar=$1 tp=$2 url=$3; shift 3; local t=$(tok $jar $tp)
          # no -X POST: curl then turns the POST into a GET when it follows the redirect (post/redirect/get)
          curl -s -b $jar -c $jar -L "$B$url" "$@" --data-urlencode "__RequestVerificationToken=$t"; }
# postr: "<status> <redirect url>" without following. A forbidden POST must be bounced to the access-denied page.
postr() { local jar=$1 tp=$2 url=$3; shift 3; local t=$(tok $jar $tp)
          curl -s -b $jar -c $jar -o /dev/null -w "%{http_code} %{redirect_url}" -X POST "$B$url" "$@" --data-urlencode "__RequestVerificationToken=$t"; }
mkuser(){ post $1 /Users/Create /Users/Create --data-urlencode "FullName=$2" --data-urlencode "Email=$3" --data-urlencode "Role=$4" \
            --data-urlencode "EmployeeId=$5" --data-urlencode "IsActive=true" --data-urlencode "Password=Test@12345" --data-urlencode "ConfirmPassword=Test@12345"; }

stop_app() {
  # Stop only the process this script started (never other copies of the app).
  if [ -n "$APP_PID" ]; then
    local win; win=$(cat /proc/$APP_PID/winpid 2>/dev/null)
    [ -n "$win" ] && taskkill //F //T //PID "$win" > /dev/null 2>&1
    kill $APP_PID > /dev/null 2>&1
    APP_PID=""
    sleep 1
  fi
}
drop_db()  { sqlcmd -S ".\SQLEXPRESS" -d master -E -C -Q "IF DB_ID('$DB') IS NOT NULL BEGIN ALTER DATABASE [$DB] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [$DB]; END" > /dev/null 2>&1; }
cleanup()  { stop_app; drop_db; }

start_app() {
  if curl -s -o /dev/null --max-time 2 $B/; then echo "Port $PORT is already in use; stop whatever is listening there first."; exit 2; fi
  drop_db
  echo "Building the app into a temp folder..."
  dotnet build "$ROOT/src/HrPayroll.Web" -o "$(cygpath -m "$D/app")" -v q --nologo > "$D/build.log" 2>&1 \
    || { echo "BUILD FAILED"; grep -E "error" "$D/build.log" | sort -u | head -10; exit 3; }
  ( cd "$ROOT/src/HrPayroll.Web" && \
    ASPNETCORE_ENVIRONMENT=Development \
    ConnectionStrings__DefaultConnection="Server=.\\SQLEXPRESS;Database=$DB;Trusted_Connection=True;TrustServerCertificate=True;MultipleActiveResultSets=true" \
    dotnet "$(cygpath -m "$D/app/HrPayroll.Web.dll")" --urls $B > "$D/app.log" 2>&1 &
    echo $! > "$D/pid" )
  APP_PID=$(cat "$D/pid")
  for i in $(seq 1 40); do curl -s -o /dev/null $B/health/db && break; sleep 1; done
  expect "app is up on the throwaway database" "$(curl -s -o /dev/null -w '%{http_code}' $B/health/db)" 200
}

finish() {
  echo; echo "RESULT: $PASS passed, $FAIL failed"
  grep -E " ERR\]|Unhandled|Exception" "$D/app.log" 2>/dev/null | head -5
  cleanup
  [ $FAIL -eq 0 ]
}
