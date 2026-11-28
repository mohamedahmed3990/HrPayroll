#!/bin/bash
# End-to-end checks for Phase 7 (employee self-service: own profile, own payslips, print page, isolation).
# Usage: bash tests/e2e/phase7.sh [path-to-Payroll_Setup.xlsx]       (see lib.sh for how the app is started)
source "$(dirname "$0")/lib.sh"

XLSX="${1:-/g/Payroll_Setup.xlsx claude.xlsx}"
XLSXW="$(cygpath -m "$XLSX")"

start_app
A=$D/admin; AC=$D/acc; M=$D/mgr; E1=$D/emp1; E2=$D/emp2
expect "admin login" "$(login $A admin@hrpayroll.local 'Admin@12345')" 302

xl() { echo "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"; }
status() { sql "SELECT CAST(Status AS VARCHAR) FROM PayrollPeriods WHERE Id=$P"; }

echo "== 0. Setup: 12 real employees, two with logins, November 2026 calculated"
T=$(tok $A /Employees/Import)
curl -s -b $A -c $A -o /dev/null -X POST "$B/Employees/Import" -F "file=@$XLSXW;type=$(xl)" -F "mode=import" -F "EffectiveFrom=2026-11-01" -F "__RequestVerificationToken=$T"
expect "12 employees loaded" "$(sql 'SELECT COUNT(*) FROM Employees')" 12
ID1=$(sql "SELECT Id FROM Employees WHERE Code='13103'")
ID2=$(sql "SELECT Id FROM Employees WHERE Code='40062'")
mkuser $A 'Test Accounting' acc@t.local Accounting '' > /dev/null
mkuser $A 'Test Manager' mgr@t.local Manager '' > /dev/null
mkuser $A 'Employee One' emp1@t.local Employee $ID1 > /dev/null
mkuser $A 'Employee Two' emp2@t.local Employee $ID2 > /dev/null
for u in "AC acc" "M mgr" "E1 emp1" "E2 emp2"; do set -- $u; login $D/$(case $1 in AC) echo acc;; M) echo mgr;; E1) echo emp1;; E2) echo emp2;; esac) $2@t.local 'Test@12345' > /dev/null; done
post $AC /MonthlyInputs /MonthlyInputs/Open --data-urlencode "year=2026" --data-urlencode "month=11" > /dev/null
P=$(sql "SELECT Id FROM PayrollPeriods WHERE Year=2026 AND Month=11")
T=$(tok $AC /MonthlyInputs/Import/$P)
curl -s -b $AC -c $AC -o /dev/null -X POST "$B/MonthlyInputs/Import/$P" -F "file=@$XLSXW;type=$(xl)" -F "mode=import" -F "OverwriteExisting=true" -F "__RequestVerificationToken=$T"
post $AC /Payroll/Sheet/$P /Payroll/Calculate/$P > /dev/null
expect "month calculated, 12 payslips" "$(sql "SELECT COUNT(*) FROM Payslips WHERE PeriodId=$P")" 12
SLIP1=$(sql "SELECT Id FROM Payslips WHERE PeriodId=$P AND EmployeeCode='13103'")
SLIP2=$(sql "SELECT Id FROM Payslips WHERE PeriodId=$P AND EmployeeCode='40062'")

echo "== 1. Before approval the employee sees their profile but no payslips"
R=$(body $E1 /MyPay)
has  "own code shown" "$R" ">13103<"
has  "own insured salary shown" "$R" "16,700.00"
has  "current pay: basic salary 2,000.00" "$R" "2,000.00"
has  "current pay: company-borne 2,291.66" "$R" "2,291.66"
has  "no payslips published yet" "$R" "لم يتم نشر أي قسيمة لك بعد"
hasnt "company insurance share is never shown to the employee" "$R" "1,762.50"
expect "payslip of an unapproved month is a 404" "$(page $E1 /MyPay/Payslip/$P)" 404
R=$(body $E1 /)
has  "dashboard says nothing is published yet" "$R" "لم يتم نشر أي قسيمة لك بعد"

echo "== 2. After approval"
expect "accounting approves" "$(post $AC /Payroll/Sheet/$P /Payroll/Approve/$P)" 302
expect "status Approved" "$(status)" 3
R=$(body $E1 /MyPay)
has  "history lists November 2026" "$R" "نوفمبر 2026"
has  "history shows the net" "$R" "-4,275.32"
has  "link to the payslip uses the month, not a payslip id" "$R" "/MyPay/Payslip/$P"
R=$(body $E1 /)
has  "dashboard shows the latest payslip" "$R" "آخر قسيمة"
has  "dashboard shows the net" "$R" "-4,275.32"

echo "== 3. The payslip page"
R=$(body $E1 /MyPay/Payslip/$P)
has  "month heading" "$R" "نوفمبر"
has  "employee code" "$R" ">13103<"
has  "gross 4,291.66" "$R" "4,291.66"
has  "total deductions 8,566.98" "$R" "8,566.98"
has  "net -4,275.32 in red" "$R" "-4,275.32"
has  "premium card line 1,358.98" "$R" "1,358.98"
has  "loan line 2,000.00" "$R" "2,000.00"
has  "insurance line 1,837.00" "$R" "1,837.00"
has  "earnings section" "$R" "المستحقات"
has  "deductions section" "$R" "الخصومات"
hasnt "the internal review warning is not shown to the employee" "$R" "صافي سالب"
hasnt "no review notes block for the employee" "$R" "ملاحظات المراجعة"
hasnt "another employee's loan (33,170.00) is not on the page" "$R" "33,170.00"
hasnt "another employee's code is not on the page" "$R" "40062"
has  "print button" "$R" "window.print()"
has  "print-only hiding hooks" "$R" "no-print"
has  "page is the payslip document" "$R" 'class="payslip card'
CSS=$(curl -s $B/css/site.css)
has  "print stylesheet is served" "$CSS" "@media print"
has  "A4 page size rule" "$CSS" "size: A4"
R=$(body $E1 /MyPay)
expect "the page has no forms except language switch and sign-out (read-only)" "$(echo "$R" | grep -o '<form' | wc -l | tr -d ' ')" 2

echo "== 4. The other employee sees only their own"
R=$(body $E2 /MyPay/Payslip/$P)
has  "own loan 33,170.00" "$R" "33,170.00"
has  "own net -33,991.00" "$R" "-33,991.00"
has  "own code" "$R" ">40062<"
hasnt "first employee's premium card (1,358.98)" "$R" "1,358.98"
hasnt "first employee's code" "$R" "13103"

echo "== 5. Tampering does not work"
R=$(body $E2 "/MyPay/Payslip/$P?employeeId=$ID1&id=$ID1&payslipId=$SLIP1&code=13103")
has  "extra parameters are ignored: still the caller's own payslip" "$R" ">40062<"
# (the language switch echoes the request URL into a hidden returnUrl field, which contains my own tampered "code=13103": ignore that field)
hasnt "...and never the other employee's" "$(echo "$R" | grep -v 'name="returnUrl"')" "13103"
expect "a month that does not exist is 404" "$(page $E1 /MyPay/Payslip/99999)" 404
expect "a non-numeric id is 404" "$(page $E1 /MyPay/Payslip/abc)" 404
expect "employee cannot open the payroll sheet route" "$(page $E1 /Payroll/Payslip/$SLIP1)" 403
expect "employee cannot open someone else's payslip through the payroll route" "$(page $E2 /Payroll/Payslip/$SLIP1)" 403
expect "...nor their own through it (employees use My payslips)" "$(page $E1 /Payroll/Sheet/$P)" 403
expect "employee cannot list employees" "$(page $E1 /Employees)" 403
expect "employee cannot open the other's employee page" "$(page $E1 /Employees/Details/$ID2)" 403
expect "POST to the payslip page is not accepted" "$(curl -s -b $E1 -c $E1 -o /dev/null -w '%{http_code}' -X POST "$B/MyPay/Payslip/$P" --data-urlencode "__RequestVerificationToken=$(tok $E1 /MyPay)")" 405
echo "  anonymous access:"
expect "anonymous My payslips redirects to login" "$(page $D/anon /MyPay)" LOGIN
expect "anonymous payslip redirects to login" "$(page $D/anon /MyPay/Payslip/$P)" LOGIN

echo "== 6. Payroll staff see any payslip, with the review notes"
R=$(body $M /Payroll/Payslip/$SLIP1)
has  "manager opens an employee payslip" "$R" ">13103<"
has  "review notes block is shown to payroll staff" "$R" "ملاحظات المراجعة"
has  "negative net warning is shown to payroll staff" "$R" "صافي سالب"
expect "accounting opens it too" "$(page $AC /Payroll/Payslip/$SLIP2)" 200
expect "unknown payslip id is 404" "$(page $AC /Payroll/Payslip/999999)" 404
R=$(body $AC /Payroll/Sheet/$P)
has  "payroll sheet links each row to its payslip" "$R" "/Payroll/Payslip/$SLIP1"

echo "== 7. Taking an approval back hides the payslips again"
post $AC /Payroll/Sheet/$P /Payroll/Unapprove/$P --data-urlencode "reason=Recheck loans" > /dev/null
expect "status back to Calculated" "$(status)" 2
expect "employee payslip is a 404 again" "$(page $E1 /MyPay/Payslip/$P)" 404
R=$(body $E1 /MyPay); has "history is empty again" "$R" "لم يتم نشر أي قسيمة لك بعد"
post $AC /Payroll/Sheet/$P /Payroll/Approve/$P > /dev/null
expect "visible again after re-approval" "$(page $E1 /MyPay/Payslip/$P)" 200
post $AC /Payroll/Sheet/$P /Payroll/Lock/$P > /dev/null
expect "status Locked" "$(status)" 4
expect "a locked month stays visible to the employee" "$(page $E1 /MyPay/Payslip/$P)" 200

echo "== 8. Accounts without an employee record"
R=$(body $A /MyPay)
has  "admin has no employee record: friendly message" "$R" "حسابك غير مرتبط ببيانات موظف"
R=$(body $A /); hasnt "no payslip card on the admin dashboard" "$R" "آخر قسيمة"
R=$(body $AC /MyPay); has "accounting user without an employee link gets the same message" "$R" "حسابك غير مرتبط ببيانات موظف"

echo "== 9. Menus"
R=$(body $E1 /)
has   "employee sees My payslips" "$R" 'href="/MyPay"'
hasnt "employee sees no Employees link" "$R" 'href="/Employees"'
hasnt "employee sees no Payroll link" "$R" 'href="/Payroll"'
hasnt "employee sees no Users link" "$R" 'href="/Users"'
hasnt "employee sees no Monthly variables link" "$R" 'href="/MonthlyInputs"'

echo "== 10. The permission can be taken away"
saveperms() { # $1 = true to keep MyPayslips.View for the Employee role
  local args=(--data-urlencode "perm:Manager=MyPayslips.View" --data-urlencode "perm:Manager=Employees.View" --data-urlencode "perm:Manager=Employees.Edit" --data-urlencode "perm:Manager=Branches.Manage" --data-urlencode "perm:Manager=EmployeeComponents.Edit" --data-urlencode "perm:Manager=Payroll.View" --data-urlencode "perm:Manager=Reports.View"
    --data-urlencode "perm:Accounting=MyPayslips.View" --data-urlencode "perm:Accounting=Employees.View" --data-urlencode "perm:Accounting=MonthlyInputs.View" --data-urlencode "perm:Accounting=MonthlyInputs.Edit" --data-urlencode "perm:Accounting=Payroll.View" --data-urlencode "perm:Accounting=Payroll.Calculate" --data-urlencode "perm:Accounting=Payroll.Approve" --data-urlencode "perm:Accounting=Payroll.Lock" --data-urlencode "perm:Accounting=Reports.View")
  [ "$1" == "true" ] && args+=(--data-urlencode "perm:Employee=MyPayslips.View")
  post $A /Roles /Roles/Save "${args[@]}"; }
saveperms false > /dev/null
expect "without the permission My payslips is forbidden" "$(page $E1 /MyPay)" 403
expect "...and so is the payslip" "$(page $E1 /MyPay/Payslip/$P)" 403
R=$(body $E1 /); hasnt "...and the dashboard card is gone" "$R" "آخر قسيمة"
saveperms true > /dev/null
expect "permission restored" "$(page $E1 /MyPay/Payslip/$P)" 200

echo "== 11. Language"
R=$(curl -s -b $E1 -b ".AspNetCore.Culture=c=en-US|uic=en" "$B/MyPay/Payslip/$P")
has  "English month" "$R" "November"
has  "English section: Earnings" "$R" ">Earnings<"
has  "English section: Deductions" "$R" ">Deductions<"
has  "English page is LTR" "$R" 'dir="ltr"'
R=$(body $E1 /MyPay/Payslip/$P); has "Arabic page is RTL" "$R" 'dir="rtl"'

finish
