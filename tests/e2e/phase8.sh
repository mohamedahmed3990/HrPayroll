#!/bin/bash
# End-to-end checks for Phase 8 (reports, dashboard, audit log, deactivation rule, security hardening).
# Usage: bash tests/e2e/phase8.sh [path-to-Payroll_Setup.xlsx]       (see lib.sh for how the app is started)
source "$(dirname "$0")/lib.sh"

XLSX="${1:-/g/Payroll_Setup.xlsx claude.xlsx}"
XLSXW="$(cygpath -m "$XLSX")"

start_app
A=$D/admin; AC=$D/acc; M=$D/mgr; E1=$D/emp1; E2=$D/emp2; ANON=$D/anon
expect "admin login" "$(login $A admin@hrpayroll.local 'Admin@12345')" 302

xl() { echo "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"; }
hdrs() { curl -s -D - -o /dev/null "$@" | tr -d '\r'; }              # response headers only
status() { sql "SELECT CAST(Status AS VARCHAR) FROM PayrollPeriods WHERE Id=$P"; }
fmt() { sql "SELECT FORMAT($1,'N2','en-US') FROM Payslips WHERE PeriodId=$P"; }   # money as the UI prints it

echo "== 0. Setup: 12 real employees with insurance shares, users, November 2026 calculated"
T=$(tok $A /Employees/Import)
curl -s -b $A -c $A -o /dev/null -X POST "$B/Employees/Import" -F "file=@$XLSXW;type=$(xl)" -F "mode=import" -F "IncludeCompanyShare=true" -F "EffectiveFrom=2026-11-01" -F "__RequestVerificationToken=$T"
expect "12 employees loaded" "$(sql 'SELECT COUNT(*) FROM Employees')" 12
expect "12 company share rows loaded" "$(sql 'SELECT COUNT(*) FROM EmployeeCompanyShares')" 12
ID1=$(sql "SELECT Id FROM Employees WHERE Code='13103'"); ID2=$(sql "SELECT Id FROM Employees WHERE Code='40062'")
mkuser $A 'Test Accounting' acc@t.local Accounting '' > /dev/null
mkuser $A 'Test Manager' mgr@t.local Manager '' > /dev/null
mkuser $A 'Employee One' emp1@t.local Employee $ID1 > /dev/null
mkuser $A 'Employee Two' emp2@t.local Employee $ID2 > /dev/null
login $AC acc@t.local 'Test@12345' > /dev/null; login $M mgr@t.local 'Test@12345' > /dev/null
login $E1 emp1@t.local 'Test@12345' > /dev/null; login $E2 emp2@t.local 'Test@12345' > /dev/null
post $AC /MonthlyInputs /MonthlyInputs/Open --data-urlencode "year=2026" --data-urlencode "month=11" > /dev/null
P=$(sql "SELECT Id FROM PayrollPeriods WHERE Year=2026 AND Month=11")
T=$(tok $AC /MonthlyInputs/Import/$P)
curl -s -b $AC -c $AC -o /dev/null -X POST "$B/MonthlyInputs/Import/$P" -F "file=@$XLSXW;type=$(xl)" -F "mode=import" -F "OverwriteExisting=true" -F "__RequestVerificationToken=$T"

echo "== 1. Dashboard before anything is calculated"
R=$(body $AC /)
has  "accounting sees the headcount card" "$R" "الموظفون النشطون"
has  "12 active employees" "$R" ">12<"
has  "pending list shows November as open" "$R" "نوفمبر 2026"
hasnt "no payroll figures yet" "$R" "صافي الرواتب في آخر الشهور"
post $AC /Payroll/Sheet/$P /Payroll/Calculate/$P > /dev/null
expect "calculated" "$(status)" 2

echo "== 2. Dashboard after calculating"
R=$(body $AC /)
has  "net KPI is the golden total" "$R" "-98,015.64"
has  "warnings count 11" "$R" ">11<"
has  "month status badge" "$R" "تم الاحتساب"
has  "trend bars" "$R" "trend-bar"
has  "pending list offers review and approve" "$R" "مراجعة واعتماد"
R=$(body $E1 /)
hasnt "employee does not see headcount" "$R" "الموظفون النشطون"
hasnt "employee does not see payroll KPIs" "$R" "صافي الرواتب في آخر الشهور"
R=$(body $M /)
has  "manager sees payroll KPIs" "$R" "-98,015.64"
hasnt "manager has no link to the monthly grid in the pending list" "$R" "/MonthlyInputs/Grid/"

echo "== 3. Reports: access"
expect "accounting opens reports" "$(page $AC /Reports)" 200
expect "manager opens reports" "$(page $M /Reports)" 200
expect "employee-role user is blocked" "$(page $E1 /Reports)" 403
expect "anonymous is sent to login" "$(page $ANON /Reports)" LOGIN
R=$(body $AC /Reports)
has   "accounting sees the trend report" "$R" "/Reports/Trend"
has   "accounting sees the branch report" "$R" "/Reports/BranchSummary"
hasnt "accounting is not offered the company cost report" "$R" "/Reports/CompanyCost"
R=$(body $A /Reports); has "admin is offered the company cost report" "$R" "/Reports/CompanyCost"
expect "accounting cannot open company cost" "$(page $AC /Reports/CompanyCost)" 403
expect "manager cannot open company cost" "$(page $M /Reports/CompanyCost)" 403
expect "...nor export it" "$(page $AC '/Reports/CompanyCost?format=xlsx')" 403
expect "reports only answer GET" "$(curl -s -b $AC -c $AC -o /dev/null -w '%{http_code}' -X POST "$B/Reports/BranchSummary" --data-urlencode "__RequestVerificationToken=$(tok $AC /Reports)")" 405

echo "== 4. Payroll by branch"
R=$(body $AC "/Reports/BranchSummary?periodId=$P")
has  "report title" "$R" "الرواتب حسب الفرع"
has  "provisional note while the month is only calculated" "$R" "هذا الشهر لم يُعتمد بعد"
has  "total net equals the payroll total" "$R" "-98,015.64"
has  "total gross equals the payroll total" "$R" "$(fmt 'SUM(Gross)')"
has  "total deductions equal the payroll total" "$R" "$(fmt 'SUM(TotalDeductions)')"
has  "headcount 12 in the total row" "$R" ">12<"
has  "branch names come from the saved payslips" "$R" "فرع التجمع (90)"
R=$(body $AC "/Reports/BranchSummary")
has  "with no month chosen it takes the newest" "$R" "-98,015.64"

echo "== 5. Earnings and deductions summary"
R=$(body $AC "/Reports/ComponentSummary?periodId=$P")
has  "earnings section" "$R" "المستحقات"
has  "deductions section" "$R" "الخصومات"
has  "gross total equals the payroll gross" "$R" "$(fmt 'SUM(Gross)')"
has  "deductions total equals the payroll total" "$R" "$(fmt 'SUM(TotalDeductions)')"
has  "the insurance component is listed" "$R" "التامينات"
has  "percentages shown" "$R" "%"
INS=$(sql "SELECT FORMAT(SUM(l.Amount),'N2','en-US') FROM PayslipLines l JOIN Payslips s ON s.Id=l.PayslipId WHERE s.PeriodId=$P AND l.ComponentCode='social_ins_emp'")
has  "insurance total ($INS) matches the lines" "$R" "$INS"

echo "== 6. Monthly trend"
R=$(body $AC "/Reports/Trend?year=2026")
has  "November row with its status" "$R" "تم الاحتساب"
has  "trend total" "$R" "-98,015.64"
has  "provisional note" "$R" "هذا الشهر لم يُعتمد بعد"
R=$(body $AC "/Reports/Trend?year=2020")
has  "a year without payslips shows an empty state" "$R" "لا توجد بيانات لهذا الاختيار"
post $AC /Payroll/Sheet/$P /Payroll/Approve/$P > /dev/null
expect "approved" "$(status)" 3
R=$(body $AC "/Reports/Trend?year=2026")
has   "status now Approved" "$R" "معتمد"
hasnt "the provisional note is gone once approved" "$R" "هذا الشهر لم يُعتمد بعد"
R=$(body $AC /)
has  "dashboard: nothing pending after approval" "$R" "لا شيء في الانتظار"

echo "== 7. Company cost (admin only): gross + company insurance share"
R=$(body $A "/Reports/CompanyCost?periodId=$P")
has  "social insurance share total 12 x 1,762.50" "$R" "21,150.00"
has  "medical insurance share total (9 x 733 + 3 x 926)" "$R" "9,375.00"
COST=$(sql "SELECT FORMAT(SUM(Gross)+21150+9375,'N2','en-US') FROM Payslips WHERE PeriodId=$P")
has  "total company cost = gross + shares ($COST)" "$R" "$COST"
has  "per-employee section" "$R" "حسب الموظف"
has  "per-branch section" "$R" "حسب الفرع"
has  "explanation of the calculation" "$R" "تكلفة الشركة = إجمالي المستحق"
hasnt "no missing-share warning when every employee has a share" "$R" "ليست لديهم حصة تأمينات"
hasnt "approved month: no provisional note" "$R" "هذا الشهر لم يُعتمد بعد"

echo "== 8. Excel and print"
for r in "BranchSummary?periodId=$P&format=xlsx" "ComponentSummary?periodId=$P&format=xlsx" "Trend?year=2026&format=xlsx"; do
  H=$(hdrs -b $AC "$B/Reports/$r")
  has "export $(echo $r | cut -d'?' -f1): xlsx" "$H" "Content-Type: $(xl)"
done
curl -s -b $A -c $A -o "$D/cost.xlsx" -w "%{http_code}\n" "$B/Reports/CompanyCost?periodId=$P&format=xlsx" > "$D/c.txt"
expect "admin exports the company cost report" "$(cat $D/c.txt)" 200
[ -s "$D/cost.xlsx" ] && ok "company cost file is not empty" || bad "company cost file" "empty"
R=$(body $AC "/Reports/BranchSummary?periodId=$P")
has  "print button" "$R" "window.print()"
has  "export link" "$R" "format=xlsx"

echo "== 9. Audit log"
# Count TABLE ROWS by their action badge. (The filter dropdown also contains every action name, so matching the bare word proves nothing.)
rows() { echo "$1" | grep -c "class=\"badge bg-secondary-subtle text-secondary-emphasis\">$2<"; }
R=$(body $A /Audit)
has  "admin opens the audit log" "$R" "سجل التدقيق"
expect "the page lists the audit rows (database has $(sql 'SELECT COUNT(*) FROM AuditLogs'))" "$(echo "$R" | grep -c 'class="badge bg-secondary-subtle')" "$(sql 'SELECT COUNT(*) FROM AuditLogs')"
[ "$(rows "$R" Calculate)" -ge 1 ] && ok "a calculation row is listed" || bad "calculation row" "none"
[ "$(rows "$R" Approve)" -ge 1 ] && ok "an approval row is listed" || bad "approval row" "none"
[ "$(rows "$R" Import)" -ge 1 ] && ok "the employee import row is listed" || bad "import row" "none"
expect "accounting is blocked" "$(page $AC /Audit)" 403
expect "manager is blocked" "$(page $M /Audit)" 403
R=$(body $AC /); hasnt "accounting sidebar has no audit link" "$R" 'href="/Audit"'
R=$(body $A /);  has "admin sidebar has the audit link" "$R" 'href="/Audit"'
R=$(body $A "/Audit?action=Approve")
expect "filtering by action shows exactly the approvals" "$(rows "$R" Approve)" "$(sql "SELECT COUNT(*) FROM AuditLogs WHERE Action='Approve'")"
expect "...and no calculations" "$(rows "$R" Calculate)" 0
R=$(body $A "/Audit?user=acc@t.local&entity=PayrollPeriod")
expect "filtering by user and record type matches the database" "$(echo "$R" | grep -c 'class="badge bg-secondary-subtle')" "$(sql "SELECT COUNT(*) FROM AuditLogs WHERE UserName LIKE '%acc@t.local%' AND EntityName='PayrollPeriod'")"
# an Arabic reason must be stored readable and be searchable
post $AC /Payroll/Sheet/$P /Payroll/Unapprove/$P --data "reason=%D9%85%D8%B1%D8%A7%D8%AC%D8%B9%D8%A9%20%D8%A7%D9%84%D8%B3%D9%84%D9%81" > /dev/null
expect "approval taken back with an Arabic reason" "$(status)" 2
R=$(body $A "/Audit?text=%D8%A7%D9%84%D8%B3%D9%84%D9%81")
has  "searching Arabic text in the values finds the entry" "$R" "مراجعة السلف"
has  "pretty-printed values are shown" "$R" "audit-json"
post $AC /Payroll/Sheet/$P /Payroll/Approve/$P > /dev/null
echo "  paging (creating 55 audit entries):"
for i in $(seq 1 55); do post $A /Branches/Create /Branches/Create --data-urlencode "NameAr=Audit Branch $i" --data-urlencode "IsActive=true" > /dev/null; done
R=$(body $A /Audit)
has  "more than 50 entries: a pager appears" "$R" "page=2"
expect "page 1 holds 50 rows" "$(echo "$R" | grep -c 'class="badge bg-secondary-subtle')" 50
R=$(body $A "/Audit?page=2")
has  "page 2 loads" "$R" "سجل التدقيق"
R=$(body $A "/Audit?entity=Branch")
has  "filter by record type keeps the Branch entries" "$R" "Branch"
expect "dates: a future 'from' date gives nothing" "$(body $A '/Audit?from=2099-01-01' | grep -c 'class="badge bg-secondary-subtle')" 0

echo "== 10. Deactivating an employee ends their login"
expect "employee two can sign in and read their payslip" "$(page $E2 /MyPay/Payslip/$P)" 200
expect "manager deactivates employee 40062" "$(post $M /Employees/Details/$ID2 /Employees/SetActive --data-urlencode "id=$ID2" --data-urlencode "active=false")" 302
expect "the login was disabled" "$(sql "SELECT u.IsActive FROM AspNetUsers u WHERE u.Email='emp2@t.local'")" 0
expect "the audit log says so" "$(sql "SELECT COUNT(*) FROM AuditLogs WHERE Action='DisableLogin' AND NewValues LIKE '%emp2@t.local%'")" 1
R=$(body $M /Employees/Details/$ID2)
has  "the employee page explains it" "$R" "تم تعطيل حساب دخوله"
FRESH=$D/emp2new
R=$(t=$(tok $FRESH /Account/Login); curl -s -b $FRESH -c $FRESH -X POST "$B/Account/Login" --data-urlencode "Email=emp2@t.local" --data-urlencode "Password=Test@12345" --data-urlencode "__RequestVerificationToken=$t")
has  "a new sign-in is refused" "$R" "هذا الحساب معطّل"
post $M /Employees/Details/$ID2 /Employees/SetActive --data-urlencode "id=$ID2" --data-urlencode "active=true" > /dev/null
expect "re-activating the employee does NOT re-enable the login" "$(sql "SELECT u.IsActive FROM AspNetUsers u WHERE u.Email='emp2@t.local'")" 0
UID2=$(sql "SELECT Id FROM AspNetUsers WHERE Email='emp2@t.local'")
expect "an administrator re-enables it on the Users screen" "$(post $A "/Users/Edit?id=$UID2" /Users/Edit --data-urlencode "Id=$UID2" --data-urlencode "FullName=Employee Two" --data-urlencode "Email=emp2@t.local" --data-urlencode "Role=Employee" --data-urlencode "EmployeeId=$ID2" --data-urlencode "IsActive=true")" 302
expect "the login works again" "$(login $D/emp2back emp2@t.local 'Test@12345')" 302

echo "== 11. The last administrator is never locked out by this rule"
BR=$(sql "SELECT TOP 1 Id FROM Branches WHERE NameEn='Korba Branch'")
post $A /Employees/Create /Employees/Create --data-urlencode "Code=E-ADM" --data-urlencode "NameAr=Admin Employee" --data-urlencode "BranchId=$BR" --data-urlencode "HireDate=2020-01-01" --data-urlencode "InsuredSalary=1" --data-urlencode "IsActive=true" > /dev/null
EADM=$(sql "SELECT Id FROM Employees WHERE Code='E-ADM'")
AID=$(sql "SELECT Id FROM AspNetUsers WHERE Email='admin@hrpayroll.local'")
post $A "/Users/Edit?id=$AID" /Users/Edit --data-urlencode "Id=$AID" --data-urlencode "FullName=System Administrator" --data-urlencode "Email=admin@hrpayroll.local" --data-urlencode "Role=Admin" --data-urlencode "EmployeeId=$EADM" --data-urlencode "IsActive=true" > /dev/null
post $A /Employees/Details/$EADM /Employees/SetActive --data-urlencode "id=$EADM" --data-urlencode "active=false" > /dev/null
expect "the employee was deactivated" "$(sql "SELECT IsActive FROM Employees WHERE Id=$EADM")" 0
expect "the only administrator can still sign in" "$(sql "SELECT IsActive FROM AspNetUsers WHERE Id='$AID'")" 1
expect "admin still reaches the system" "$(page $A /Users)" 200

echo "== 12. Security headers and caching"
H=$(hdrs "$B/Account/Login")
has  "nosniff"                         "$H" "X-Content-Type-Options: nosniff"
has  "no framing"                      "$H" "X-Frame-Options: DENY"
has  "referrer policy"                 "$H" "Referrer-Policy: strict-origin-when-cross-origin"
has  "permissions policy"              "$H" "Permissions-Policy:"
has  "content security policy"         "$H" "Content-Security-Policy: default-src 'self'"
has  "frame-ancestors none"            "$H" "frame-ancestors 'none'"
has  "pages are never cached"          "$H" "no-store"
hasnt "the web server is not advertised" "$H" "Server:"
H=$(hdrs "$B/css/site.css")
has  "static files get the headers too" "$H" "X-Content-Type-Options: nosniff"
hasnt "...but stay cacheable (no no-store)" "$H" "no-store"
H=$(hdrs -b $E1 "$B/MyPay/Payslip/$P")
has  "a payslip page is no-store" "$H" "no-store"
H=$(hdrs -b $AC "$B/Payroll/Export/$P")
has  "a download with salaries is no-store" "$H" "no-store"
H=$(hdrs -X POST "$B/Account/Login" --data-urlencode "Email=a@b.c" --data-urlencode "Password=x" --data-urlencode "__RequestVerificationToken=$(tok $D/c1 /Account/Login)" -b $D/c1 -c $D/c1)
has  "the sign-in cookie is HttpOnly" "$(hdrs -b $D/c1 -c $D/c2 -X POST "$B/Account/Login" --data-urlencode "Email=emp1@t.local" --data-urlencode "Password=Test@12345" --data-urlencode "__RequestVerificationToken=$(tok $D/c1 /Account/Login)")" "httponly"

echo "== 13. Anti-forgery on every kind of POST"
for u in "/Branches/Create" "/Users/Create" "/Roles/Save" "/Employees/SetActive" "/PayComponents/Delete" "/CompanyShare/Edit" "/Employees/Import" \
         "/Payroll/Calculate/$P" "/Payroll/Approve/$P" "/MonthlyInputs/SaveGrid/$P" "/MonthlyInputs/Open" "/Account/ChangePassword" "/Culture/Set"; do
  expect "no token -> 400: $u" "$(curl -s -b $A -c $A -o /dev/null -w '%{http_code}' -X POST "$B$u")" 400
done

echo "== 14. Password messages are localized"
R=$(postbody $A /Users/Create /Users/Create --data-urlencode "FullName=Weak" --data-urlencode "Email=weak@t.local" --data-urlencode "Role=Manager" --data-urlencode "Password=abc" --data-urlencode "ConfirmPassword=abc" --data-urlencode "IsActive=true")
has  "Arabic: too short" "$R" "يجب ألا تقل كلمة المرور عن 8 أحرف"
has  "Arabic: needs a digit" "$R" "رقم واحد على الأقل"
R=$(curl -s -b $A -c $A -b ".AspNetCore.Culture=c=en-US|uic=en" -X POST "$B/Users/Create" --data-urlencode "FullName=Weak" --data-urlencode "Email=weak2@t.local" --data-urlencode "Role=Manager" --data-urlencode "Password=abc" --data-urlencode "ConfirmPassword=abc" --data-urlencode "IsActive=true" --data-urlencode "__RequestVerificationToken=$(tok $A /Users/Create)")
has  "English: too short" "$R" "at least 8 characters long"
R=$(postbody $A /Users/Create /Users/Create --data-urlencode "FullName=Dup" --data-urlencode "Email=mgr@t.local" --data-urlencode "Role=Manager" --data-urlencode "Password=Test@12345" --data-urlencode "ConfirmPassword=Test@12345" --data-urlencode "IsActive=true")
has  "Arabic: duplicate email" "$R" "مستخدم لدى شخص آخر"

echo "== 15. Error page"
R=$(body $A /no-such-page)
has  "a friendly not-found page" "$R" "الصفحة غير موجودة"
hasnt "no development text" "$R" "Development"
has  "request id shown" "$R" "رقم الطلب"
expect "the status stays 404" "$(curl -s -b $A -o /dev/null -w '%{http_code}' $B/no-such-page)" 404

echo "== 16. English reports"
R=$(curl -s -b $AC -b ".AspNetCore.Culture=c=en-US|uic=en" "$B/Reports/BranchSummary?periodId=$P")
has  "English title" "$R" "Payroll by branch"
has  "English column" "$R" "Average net"
has  "English page is LTR" "$R" 'dir="ltr"'

echo "== 17. A signed-in session ends when its employee is deactivated (waits for the 1-minute check)"
login $D/emp1b emp1@t.local 'Test@12345' > /dev/null
expect "employee one is in" "$(page $D/emp1b /MyPay)" 200
post $M /Employees/Details/$ID1 /Employees/SetActive --data-urlencode "id=$ID1" --data-urlencode "active=false" > /dev/null
sleep 65
expect "after the next security check the open session is signed out" "$(page $D/emp1b /MyPay)" LOGIN

finish
