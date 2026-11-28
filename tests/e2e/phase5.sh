#!/bin/bash
# End-to-end checks for Phase 5 (monthly variables: months, grid, Excel template, Excel import).
# Usage: bash tests/e2e/phase5.sh [path-to-Payroll_Setup.xlsx]       (see lib.sh for how the app is started)
source "$(dirname "$0")/lib.sh"

XLSX="${1:-/g/Payroll_Setup.xlsx claude.xlsx}"
XLSXW="$(cygpath -m "$XLSX")"   # native curl needs a Windows-style path for -F file=@...

start_app
A=$D/admin; AC=$D/acc; M=$D/mgr; EM=$D/emp
expect "admin login" "$(login $A admin@hrpayroll.local 'Admin@12345')" 302

upload_employees() {
  local t=$(tok $A /Employees/Import)
  curl -s -b $A -c $A -o /dev/null -X POST "$B/Employees/Import" -F "file=@$XLSXW;type=application/vnd.openxmlformats-officedocument.spreadsheetml.sheet" \
       -F "mode=import" -F "EffectiveFrom=2026-11-01" -F "__RequestVerificationToken=$t"; }
# upload_monthly <jar> <periodId> <mode> <file> [extra -F args]
upload_monthly() {
  local jar=$1 pid=$2 mode=$3 file=$4; shift 4; local t=$(tok $jar /MonthlyInputs/Import/$pid)
  curl -s -b $jar -c $jar -X POST "$B/MonthlyInputs/Import/$pid" -F "file=@$file;type=application/vnd.openxmlformats-officedocument.spreadsheetml.sheet" \
       -F "mode=$mode" -F "__RequestVerificationToken=$t" "$@"; }
cnt()  { sql "SELECT COUNT(*) FROM MonthlyInputs WHERE IsDeleted=0 AND PeriodId=$1"; }
val()  { sql "SELECT CAST(mi.Amount AS DECIMAL(18,2)) FROM MonthlyInputs mi JOIN Employees e ON e.Id=mi.EmployeeId JOIN PayComponents c ON c.Id=mi.ComponentId WHERE mi.IsDeleted=0 AND mi.PeriodId=$1 AND e.Code='$2' AND c.Code='$3'"; }
cell() { echo "cell_$1_$2"; }

echo "== 0. Setup: employees from the real workbook, users"
upload_employees
expect "12 employees loaded" "$(sql 'SELECT COUNT(*) FROM Employees')" 12
E_A=$(sql "SELECT Id FROM Employees WHERE Code='13103'")
E_B=$(sql "SELECT Id FROM Employees WHERE Code='40062'")
C_BUF=$(sql "SELECT Id FROM PayComponents WHERE Code='buffet_ded'")
C_LOAN=$(sql "SELECT Id FROM PayComponents WHERE Code='loan_ded'")
C_STONE=$(sql "SELECT Id FROM PayComponents WHERE Code='stones_commission'")
C_BASIC=$(sql "SELECT Id FROM PayComponents WHERE Code='basic_salary'")
mkuser $A 'Test Accounting' acc@t.local Accounting '' > /dev/null
mkuser $A 'Test Manager' mgr@t.local Manager '' > /dev/null
mkuser $A 'Test Employee' emp@t.local Employee $E_A > /dev/null
login $AC acc@t.local 'Test@12345' > /dev/null; login $M mgr@t.local 'Test@12345' > /dev/null; login $EM emp@t.local 'Test@12345' > /dev/null

echo "== 1. Opening a month"
expect "accounting opens November 2026" "$(post $AC /MonthlyInputs /MonthlyInputs/Open --data-urlencode "year=2026" --data-urlencode "month=11")" 302
P=$(sql "SELECT Id FROM PayrollPeriods WHERE Year=2026 AND Month=11")
expect "one period created, status Open" "$(sql "SELECT CAST(Status AS VARCHAR) FROM PayrollPeriods WHERE Id=$P")" 1
post $AC /MonthlyInputs /MonthlyInputs/Open --data-urlencode "year=2026" --data-urlencode "month=11" > /dev/null
expect "opening it again does not create a second one" "$(sql 'SELECT COUNT(*) FROM PayrollPeriods')" 1
R=$(postbody $AC /MonthlyInputs /MonthlyInputs/Open --data-urlencode "year=2026" --data-urlencode "month=13")
has  "invalid month is rejected with a message" "$R" "اختر شهرًا وسنة صالحين"
expect "still one period" "$(sql 'SELECT COUNT(*) FROM PayrollPeriods')" 1
R=$(body $AC /MonthlyInputs)
has  "period list shows the month with its Arabic name" "$R" "نوفمبر 2026"

echo "== 2. The grid"
R=$(body $AC /MonthlyInputs/Grid/$P)
has  "grid has the stones commission column" "$R" "عمولة احجار"
has  "grid has the loan column" "$R" "خصم سلفة"
hasnt "fixed components are not columns" "$R" "الراتب الاساسى"
expect "12 employees x 8 monthly components = 96 inputs" "$(echo "$R" | grep -o 'name="cell_' | wc -l | tr -d ' ')" 96

echo "== 3. Import: validate only, inactive employee, then the real import"
R=$(upload_monthly $AC $P validate "$XLSXW")
has  "validate-only report" "$R" "تحقق فقط: لم يتم حفظ أي شيء"
expect "validate-only saved nothing" "$(cnt $P)" 0
post $A /Employees/Details/$E_B /Employees/SetActive --data-urlencode "id=$E_B" --data-urlencode "active=false" > /dev/null
R=$(upload_monthly $AC $P import "$XLSXW" -F "OverwriteExisting=true")
has  "inactive employee row is reported" "$R" "الموظف موقوف"
expect "the other 11 rows were imported" "$(sql "SELECT COUNT(DISTINCT EmployeeId) FROM MonthlyInputs WHERE IsDeleted=0 AND PeriodId=$P")" 11
expect "the inactive employee got nothing" "$(sql "SELECT COUNT(*) FROM MonthlyInputs WHERE IsDeleted=0 AND PeriodId=$P AND EmployeeId=$E_B")" 0
post $A /Employees/Details/$E_B /Employees/SetActive --data-urlencode "id=$E_B" --data-urlencode "active=true" > /dev/null
R=$(upload_monthly $AC $P import "$XLSXW" -F "OverwriteExisting=true")
has  "import completed" "$R" "تم الاستيراد"
expect "all 33 values from the sheet are in" "$(cnt $P)" 33
expect "13103 buffet stored positive (24)" "$(val $P 13103 buffet_ded)" 24.00
expect "13103 phone deduction (305.34)" "$(val $P 13103 phone_ded)" 305.34
expect "13103 premium card (1358.98)" "$(val $P 13103 premium_card)" 1358.98
expect "40062 loan (33170)" "$(val $P 40062 loan_ded)" 33170.00
R=$(upload_monthly $AC $P import "$XLSXW" -F "OverwriteExisting=true")
expect "re-importing the same file changes nothing" "$(cnt $P)" 33

echo "== 4. The grid shows what was imported"
R=$(body $AC /MonthlyInputs/Grid/$P)
has  "loan value shown" "$R" 'value="33170.00"'
has  "buffet column total is 5,360.00" "$R" "5,360.00"

echo "== 5. Editing in the grid"
expect "change one value and clear another" "$(post $AC /MonthlyInputs/Grid/$P /MonthlyInputs/SaveGrid/$P --data-urlencode "$(cell $E_A $C_BUF)=30" --data-urlencode "$(cell $E_A $C_LOAN)=" --data-urlencode "$(cell $E_A $C_STONE)=1500.50")" 302
expect "buffet changed" "$(val $P 13103 buffet_ded)" 30.00
expect "loan cleared" "$(val $P 13103 loan_ded)" ""
expect "stones commission added with decimals" "$(val $P 13103 stones_commission)" 1500.50
expect "a cleared value can be entered again" "$(post $AC /MonthlyInputs/Grid/$P /MonthlyInputs/SaveGrid/$P --data-urlencode "$(cell $E_A $C_LOAN)=750")" 302
expect "re-entered loan" "$(val $P 13103 loan_ded)" 750.00
BEFORE=$(cnt $P)
post $AC /MonthlyInputs/Grid/$P /MonthlyInputs/SaveGrid/$P --data-urlencode "$(cell $E_A $C_BUF)=31" > /dev/null
expect "posting one cell leaves every other row alone (filtered grids are safe)" "$(cnt $P)" "$BEFORE"
R=$(postbody $AC /MonthlyInputs/Grid/$P /MonthlyInputs/SaveGrid/$P --data-urlencode "$(cell $E_A $C_BUF)=abc")
has  "non-numeric value rejected" "$R" "أدخل أرقامًا صحيحة فقط"
R=$(postbody $AC /MonthlyInputs/Grid/$P /MonthlyInputs/SaveGrid/$P --data-urlencode "$(cell $E_A $C_BUF)=-5" --data-urlencode "$(cell $E_A $C_LOAN)=1")
has  "negative value rejected" "$R" "المبلغ لا يمكن أن يكون سالبًا"
expect "the valid cell next to a bad one was not saved either" "$(val $P 13103 loan_ded)" 750.00
R=$(postbody $AC /MonthlyInputs/Grid/$P /MonthlyInputs/SaveGrid/$P --data-urlencode "$(cell $E_A $C_BASIC)=999")
has  "a fixed component cannot be posted to the monthly grid" "$R" "مكوّن راتب غير معروف"
expect "nothing created for it" "$(sql "SELECT COUNT(*) FROM MonthlyInputs WHERE ComponentId=$C_BASIC")" 0
expect "buffet still the earlier valid value" "$(val $P 13103 buffet_ded)" 31.00

echo "== 6. Excel template round trip"
curl -s -b $AC -c $AC -o "$D/template.xlsx" -w "%{http_code} %{content_type}\n" "$B/MonthlyInputs/Template/$P" | tee "$D/tpl.txt" > /dev/null
has  "template downloads as xlsx" "$(cat $D/tpl.txt)" "200 application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"
[ -s "$D/template.xlsx" ] && ok "template file is not empty" || bad "template file" "empty"
SUM_BEFORE=$(sql "SELECT CAST(SUM(Amount) AS DECIMAL(18,2)) FROM MonthlyInputs WHERE IsDeleted=0 AND PeriodId=$P")
CNT_BEFORE=$(cnt $P)
R=$(upload_monthly $AC $P import "$(cygpath -m "$D/template.xlsx")" -F "OverwriteExisting=true")
has  "the template imports without errors" "$R" "تم الاستيراد"
hasnt "no error rows" "$R" "bg-danger\">خطأ"
expect "entry count unchanged after the round trip" "$(cnt $P)" "$CNT_BEFORE"
expect "total amount unchanged after the round trip" "$(sql "SELECT CAST(SUM(Amount) AS DECIMAL(18,2)) FROM MonthlyInputs WHERE IsDeleted=0 AND PeriodId=$P")" "$SUM_BEFORE"

echo "== 7. Other months are skipped, never imported"
post $AC /MonthlyInputs /MonthlyInputs/Open --data-urlencode "year=2026" --data-urlencode "month=10" > /dev/null
P10=$(sql "SELECT Id FROM PayrollPeriods WHERE Year=2026 AND Month=10")
R=$(upload_monthly $AC $P10 import "$XLSXW" -F "OverwriteExisting=true")
has  "the rows of other months are counted" "$R" "شهور أخرى"
expect "October stayed empty although the file was imported into it" "$(cnt $P10)" 0

echo "== 8. Approved and locked months are read-only"
sql "UPDATE PayrollPeriods SET Status=3 WHERE Id=$P" > /dev/null
R=$(body $AC /MonthlyInputs/Grid/$P)
has  "read-only notice" "$R" "القيم للعرض فقط"
hasnt "no inputs on an approved month" "$R" 'name="cell_'
R=$(postbody $AC /MonthlyInputs/Grid/$P /MonthlyInputs/SaveGrid/$P --data-urlencode "$(cell $E_A $C_BUF)=9999")
has  "saving is refused" "$R" "هذا الشهر معتمد أو مقفل"
expect "value untouched" "$(val $P 13103 buffet_ded)" 31.00
R=$(upload_monthly $AC $P import "$XLSXW" -F "OverwriteExisting=true")
has  "import is refused" "$R" "هذا الشهر معتمد أو مقفل"
expect "value untouched after the refused import" "$(val $P 13103 buffet_ded)" 31.00
sql "UPDATE PayrollPeriods SET Status=4 WHERE Id=$P" > /dev/null
expect "locked month also refuses edits" "$(val $P 13103 buffet_ded)" 31.00
R=$(postbody $AC /MonthlyInputs/Grid/$P /MonthlyInputs/SaveGrid/$P --data-urlencode "$(cell $E_A $C_BUF)=1")
has  "locked month: saving refused" "$R" "هذا الشهر معتمد أو مقفل"

echo "== 9. A calculated month goes back to Open only when something really changed"
sql "UPDATE PayrollPeriods SET Status=2, CalculatedAt=SYSUTCDATETIME() WHERE Id=$P" > /dev/null
R=$(body $AC /MonthlyInputs/Grid/$P)
has  "calculated notice" "$R" "تم احتساب هذا الشهر بالفعل"
post $AC /MonthlyInputs/Grid/$P /MonthlyInputs/SaveGrid/$P --data-urlencode "$(cell $E_A $C_BUF)=31" > /dev/null
expect "saving identical values keeps it calculated" "$(sql "SELECT CAST(Status AS VARCHAR) FROM PayrollPeriods WHERE Id=$P")" 2
post $AC /MonthlyInputs/Grid/$P /MonthlyInputs/SaveGrid/$P --data-urlencode "$(cell $E_A $C_BUF)=32" > /dev/null
expect "a real change reopens it" "$(sql "SELECT CAST(Status AS VARCHAR) FROM PayrollPeriods WHERE Id=$P")" 1
expect "and clears the calculated timestamp" "$(sql "SELECT CASE WHEN CalculatedAt IS NULL THEN 1 ELSE 0 END FROM PayrollPeriods WHERE Id=$P")" 1

echo "== 10. Permissions"
expect "accounting opens the list" "$(page $AC /MonthlyInputs)" 200
expect "manager is blocked from the list" "$(page $M /MonthlyInputs)" 403
expect "manager is blocked from the grid" "$(page $M /MonthlyInputs/Grid/$P)" 403
expect "manager is blocked from the template" "$(page $M /MonthlyInputs/Template/$P)" 403
expect "employee-role user is blocked" "$(page $EM /MonthlyInputs/Grid/$P)" 403
R=$(postr $M /Employees /MonthlyInputs/SaveGrid/$P --data-urlencode "$(cell $E_A $C_BUF)=1")
has  "manager's save is bounced to access denied" "$R" "302.*AccessDenied"
expect "...and nothing changed" "$(val $P 13103 buffet_ded)" 32.00
R=$(body $AC /); has "accounting sidebar has Monthly variables" "$R" 'href="/MonthlyInputs"'
R=$(body $M /);  hasnt "manager sidebar does not" "$R" 'href="/MonthlyInputs"'

echo "== 11. View-only access (permissions are editable)"
post $A /Roles /Roles/Save \
  --data-urlencode "perm:Manager=MonthlyInputs.View" --data-urlencode "perm:Manager=Employees.View" \
  --data-urlencode "perm:Employee=MyPayslips.View" \
  --data-urlencode "perm:Accounting=MyPayslips.View" --data-urlencode "perm:Accounting=Employees.View" --data-urlencode "perm:Accounting=MonthlyInputs.View" \
  --data-urlencode "perm:Accounting=MonthlyInputs.Edit" --data-urlencode "perm:Accounting=Payroll.View" > /dev/null
expect "manager can now open the grid" "$(page $M /MonthlyInputs/Grid/$P)" 200
R=$(body $M /MonthlyInputs/Grid/$P)
hasnt "view-only: no inputs" "$R" 'name="cell_'
hasnt "view-only: no Save button" "$R" 'class="btn btn-primary">حفظ'
hasnt "view-only: no import link" "$R" "/MonthlyInputs/Import/"
has   "view-only: can still download the Excel" "$R" "/MonthlyInputs/Template/"
expect "view-only: import page forbidden" "$(page $M /MonthlyInputs/Import/$P)" 403
R=$(body $M /MonthlyInputs)
hasnt "view-only: no 'open month' box" "$R" 'name="year"'

echo "== 12. Language"
R=$(curl -s -b $AC -b ".AspNetCore.Culture=c=en-US|uic=en" "$B/MonthlyInputs/Grid/$P")
has  "English grid title" "$R" "November 2026"
has  "English page is LTR" "$R" 'dir="ltr"'

finish
