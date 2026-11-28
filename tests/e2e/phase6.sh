#!/bin/bash
# End-to-end checks for Phase 6 (payroll run: calculate, review, approve, lock, unlock, Excel export).
# Usage: bash tests/e2e/phase6.sh [path-to-Payroll_Setup.xlsx]       (see lib.sh for how the app is started)
source "$(dirname "$0")/lib.sh"

XLSX="${1:-/g/Payroll_Setup.xlsx claude.xlsx}"
XLSXW="$(cygpath -m "$XLSX")"

start_app
A=$D/admin; AC=$D/acc; M=$D/mgr; EM=$D/emp
expect "admin login" "$(login $A admin@hrpayroll.local 'Admin@12345')" 302

xl() { echo "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"; }
upload_employees() {
  local t=$(tok $A /Employees/Import)
  curl -s -b $A -c $A -o /dev/null -X POST "$B/Employees/Import" -F "file=@$XLSXW;type=$(xl)" -F "mode=import" -F "EffectiveFrom=2026-11-01" -F "__RequestVerificationToken=$t"; }
upload_monthly() {
  local t=$(tok $AC /MonthlyInputs/Import/$P)
  curl -s -b $AC -c $AC -o /dev/null -X POST "$B/MonthlyInputs/Import/$P" -F "file=@$XLSXW;type=$(xl)" -F "mode=import" -F "OverwriteExisting=true" -F "__RequestVerificationToken=$t"; }
status()  { sql "SELECT CAST(Status AS VARCHAR) FROM PayrollPeriods WHERE Id=$P"; }
slip()    { sql "SELECT CAST($2 AS DECIMAL(18,2)) FROM Payslips s WHERE s.PeriodId=$P AND s.EmployeeCode='$1'"; }
slips()   { sql "SELECT COUNT(*) FROM Payslips WHERE PeriodId=$P"; }

echo "== 0. Setup: real employees, users, November 2026 with its monthly values"
upload_employees
expect "12 employees loaded" "$(sql 'SELECT COUNT(*) FROM Employees')" 12
mkuser $A 'Test Accounting' acc@t.local Accounting '' > /dev/null
mkuser $A 'Test Manager' mgr@t.local Manager '' > /dev/null
E_A=$(sql "SELECT Id FROM Employees WHERE Code='13103'")
mkuser $A 'Test Employee' emp@t.local Employee $E_A > /dev/null
login $AC acc@t.local 'Test@12345' > /dev/null; login $M mgr@t.local 'Test@12345' > /dev/null; login $EM emp@t.local 'Test@12345' > /dev/null
post $AC /MonthlyInputs /MonthlyInputs/Open --data-urlencode "year=2026" --data-urlencode "month=11" > /dev/null
P=$(sql "SELECT Id FROM PayrollPeriods WHERE Year=2026 AND Month=11")
upload_monthly
expect "33 monthly values loaded" "$(sql "SELECT COUNT(*) FROM MonthlyInputs WHERE IsDeleted=0 AND PeriodId=$P")" 33
C_BASIC=$(sql "SELECT Id FROM PayComponents WHERE Code='basic_salary'")

echo "== 1. Before calculating"
R=$(body $AC /Payroll)
has  "payroll list shows November 2026 as open" "$R" "نوفمبر 2026"
R=$(body $AC /Payroll/Sheet/$P)
has  "sheet says it has not been calculated" "$R" "لم يتم احتساب هذا الشهر بعد"
has  "accounting sees the Calculate button" "$R" "/Payroll/Calculate/$P"
hasnt "no Approve button before calculating" "$R" "/Payroll/Approve/$P"
expect "employee-role user is blocked from payroll" "$(page $EM /Payroll)" 403
expect "manager can view the payroll list" "$(page $M /Payroll)" 200
R=$(body $M /Payroll/Sheet/$P)
hasnt "manager sees no Calculate button" "$R" "/Payroll/Calculate/$P"
R=$(postr $M /Payroll /Payroll/Calculate/$P)
has  "manager's calculate is bounced to access denied" "$R" "302.*AccessDenied"
expect "...and nothing was calculated" "$(slips)" 0

echo "== 2. Calculate: the numbers match the Excel sheet"
R=$(postbody $AC /Payroll/Sheet/$P /Payroll/Calculate/$P)
has  "result message: 12 calculated, 11 with warnings" "$R" "تم احتساب 12 قسيمة، منها 11 بها تنبيهات"
expect "status is Calculated" "$(status)" 2
expect "12 payslips" "$(slips)" 12
expect "13103 gross (2000 + 2291.66)" "$(slip 13103 s.Gross)" 4291.66
expect "13103 total deductions" "$(slip 13103 s.TotalDeductions)" 8566.98
expect "13103 net" "$(slip 13103 s.Net)" -4275.32
expect "40062 gross" "$(slip 40062 s.Gross)" 6841.66
expect "40062 total deductions" "$(slip 40062 s.TotalDeductions)" 40832.66
expect "40062 net" "$(slip 40062 s.Net)" -33991.00
expect "40057 is the only positive net (233)" "$(sql "SELECT COUNT(*) FROM Payslips WHERE PeriodId=$P AND Net > 0")" 1
expect "40048 insurance rounded like Excel" "$(sql "SELECT CAST(l.Amount AS DECIMAL(18,2)) FROM PayslipLines l JOIN Payslips s ON s.Id=l.PayslipId WHERE s.PeriodId=$P AND s.EmployeeCode='40048' AND l.ComponentCode='social_ins_emp'")" 1837.00
expect "sum of all nets matches the golden total" "$(sql "SELECT CAST(SUM(Net) AS DECIMAL(18,2)) FROM Payslips WHERE PeriodId=$P")" -98015.64
expect "11 payslips carry the negative-net warning" "$(sql "SELECT COUNT(*) FROM Payslips WHERE PeriodId=$P AND Warnings LIKE '%NegativeNet%'")" 11
expect "lines snapshot the component names" "$(sql "SELECT COUNT(*) FROM PayslipLines WHERE NameAr IS NULL OR NameAr=''")" 0

echo "== 3. The sheet"
R=$(body $AC /Payroll/Sheet/$P)
has  "negative net shown with a minus sign" "$R" "-4,275.32"
has  "gross shown" "$R" "4,291.66"
has  "insurance column present" "$R" "التامينات"
has  "warning badge shown" "$R" "صافي سالب"
has  "grand total net" "$R" "-98,015.64"
has  "warnings summary" "$R" "11 قسيمة بها تنبيهات"
hasnt "fresh calculation is not stale" "$R" "لم تعد تطابق البيانات الحالية"
R=$(body $AC "/Payroll/Sheet/$P?search=40057")
has  "search finds 40057" "$R" ">40057</span>"
hasnt "search hides others" "$R" ">13103</span>"
curl -s -b $AC -c $AC -o "$D/sheet.xlsx" -w "%{http_code} %{content_type}\n" "$B/Payroll/Export/$P" > "$D/exp.txt"
has  "export downloads as xlsx" "$(cat $D/exp.txt)" "200 $(xl)"
[ -s "$D/sheet.xlsx" ] && ok "export file is not empty" || bad "export file" "empty"

echo "== 4. Recalculation keeps payslips and handles hire dates"
ID_BEFORE=$(sql "SELECT Id FROM Payslips WHERE PeriodId=$P AND EmployeeCode='13103'")
BR=$(sql "SELECT TOP 1 Id FROM Branches")
newemp() { post $A /Employees/Create /Employees/Create --data-urlencode "Code=$1" --data-urlencode "NameAr=Test $1" --data-urlencode "BranchId=$BR" --data-urlencode "HireDate=$2" --data-urlencode "InsuredSalary=0" --data-urlencode "IsActive=true"; }
newemp E-LAST 2026-11-30 > /dev/null
newemp E-LATE 2026-12-15 > /dev/null
R=$(body $AC /Payroll/Sheet/$P)
has  "adding employees makes the saved calculation stale" "$R" "لم تعد تطابق البيانات الحالية"
R=$(postbody $AC /Payroll/Sheet/$P /Payroll/Calculate/$P)
has  "one employee left out: starts after the month" "$R" "تم استبعاد 1 موظف"
expect "13 payslips (12 + hired on the last day)" "$(slips)" 13
expect "the employee hired next month has none" "$(sql "SELECT COUNT(*) FROM Payslips WHERE PeriodId=$P AND EmployeeCode='E-LATE'")" 0
expect "the employee hired on the 30th has one" "$(sql "SELECT COUNT(*) FROM Payslips WHERE PeriodId=$P AND EmployeeCode='E-LAST'")" 1
expect "recalculation kept the same payslip row" "$(sql "SELECT Id FROM Payslips WHERE PeriodId=$P AND EmployeeCode='13103'")" "$ID_BEFORE"
expect "no duplicated or orphaned lines" "$(sql "SELECT COUNT(*) FROM PayslipLines l WHERE NOT EXISTS (SELECT 1 FROM Payslips s WHERE s.Id=l.PayslipId)")" 0
expect "13103 still has exactly one insurance line" "$(sql "SELECT COUNT(*) FROM PayslipLines WHERE PayslipId=$ID_BEFORE AND ComponentCode='social_ins_emp'")" 1

echo "== 5. Approval refuses stale numbers"
expect "manager raises 13103's basic salary after the calculation" "$(post $M /Employees/Details/$E_A /Employees/SaveComponents --data-urlencode "Id=$E_A" --data-urlencode "EffectiveFrom=2026-11-20" --data-urlencode "Amounts[0].ComponentId=$C_BASIC" --data-urlencode "Amounts[0].Amount=2500")" 302
R=$(body $AC /Payroll/Sheet/$P)
has  "sheet flags the stale calculation" "$R" "لم تعد تطابق البيانات الحالية"
R=$(postbody $AC /Payroll/Sheet/$P /Payroll/Approve/$P)
has  "approval refused with a clear message" "$R" "تغيرت البيانات منذ آخر احتساب"
expect "still Calculated" "$(status)" 2
postbody $AC /Payroll/Sheet/$P /Payroll/Calculate/$P > /dev/null
expect "after recalculating, 13103's gross includes the raise" "$(slip 13103 s.Gross)" 4791.66
expect "a mid-month raise applies to the whole month (no proration)" "$(sql "SELECT CAST(Amount AS DECIMAL(18,2)) FROM PayslipLines l JOIN Payslips s ON s.Id=l.PayslipId WHERE s.PeriodId=$P AND s.EmployeeCode='13103' AND l.ComponentCode='basic_salary'")" 2500.00

echo "== 6. Approve, then the month is frozen"
R=$(postr $M /Payroll /Payroll/Approve/$P)
has  "manager cannot approve" "$R" "302.*AccessDenied"
expect "still Calculated after the manager's attempt" "$(status)" 2
expect "accounting approves" "$(post $AC /Payroll/Sheet/$P /Payroll/Approve/$P)" 302
expect "status Approved" "$(status)" 3
expect "approver recorded" "$(sql "SELECT ApprovedBy FROM PayrollPeriods WHERE Id=$P")" acc@t.local
R=$(postbody $AC /Payroll/Sheet/$P /Payroll/Calculate/$P)
has  "recalculating an approved month is refused" "$R" "هذا الإجراء غير مسموح في الحالة الحالية للشهر"
R=$(postbody $AC /Payroll/Sheet/$P /Payroll/Approve/$P)
has  "approving twice is refused" "$R" "هذا الإجراء غير مسموح في الحالة الحالية للشهر"
R=$(body $AC /Payroll/Sheet/$P)
hasnt "no Calculate button on an approved month" "$R" "/Payroll/Calculate/$P"
has   "approved-by line shown" "$R" "اعتمده"
# changing pay later must not touch the approved snapshot
post $M /Employees/Details/$E_A /Employees/SaveComponents --data-urlencode "Id=$E_A" --data-urlencode "EffectiveFrom=2026-11-25" --data-urlencode "Amounts[0].ComponentId=$C_BASIC" --data-urlencode "Amounts[0].Amount=9999" > /dev/null
expect "approved payslip unchanged after a later pay edit" "$(slip 13103 s.Gross)" 4791.66
R=$(body $AC /Payroll/Sheet/$P)
hasnt "approved months never show the stale banner" "$R" "لم تعد تطابق البيانات الحالية"

echo "== 7. Take back an approval (reason required)"
R=$(postbody $AC /Payroll/Sheet/$P /Payroll/Unapprove/$P --data-urlencode "reason=")
has  "empty reason refused" "$R" "أدخل السبب"
expect "still Approved" "$(status)" 3
post $AC /Payroll/Sheet/$P /Payroll/Unapprove/$P --data-urlencode "reason=Loan amount to recheck" > /dev/null
expect "back to Calculated" "$(status)" 2
expect "approval details cleared" "$(sql "SELECT CASE WHEN ApprovedBy IS NULL AND ApprovedAt IS NULL THEN 1 ELSE 0 END FROM PayrollPeriods WHERE Id=$P")" 1
expect "reason is in the audit log" "$(sql "SELECT COUNT(*) FROM AuditLogs WHERE Action='Unapprove' AND NewValues LIKE '%Loan amount to recheck%'")" 1
postbody $AC /Payroll/Sheet/$P /Payroll/Calculate/$P > /dev/null
expect "after taking approval back and recalculating, the later 9999 edit is picked up (9999 + 2291.66)" "$(slip 13103 s.Gross)" 12290.66
post $AC /Payroll/Sheet/$P /Payroll/Approve/$P > /dev/null
expect "approved again" "$(status)" 3

echo "== 8. Lock and unlock"
R=$(postr $M /Payroll /Payroll/Lock/$P)
has  "manager cannot lock" "$R" "302.*AccessDenied"
expect "accounting locks" "$(post $AC /Payroll/Sheet/$P /Payroll/Lock/$P)" 302
expect "status Locked" "$(status)" 4
expect "locker recorded" "$(sql "SELECT LockedBy FROM PayrollPeriods WHERE Id=$P")" acc@t.local
R=$(body $AC /Payroll/Sheet/$P)
hasnt "accounting gets no unlock form" "$R" "/Payroll/Unlock/$P"
R=$(postr $AC /Payroll /Payroll/Unlock/$P --data-urlencode "reason=please")
has  "accounting cannot unlock" "$R" "302.*AccessDenied"
expect "still Locked" "$(status)" 4
R=$(body $AC /Payroll/Sheet/$P)
hasnt "a locked month cannot be recalculated from the page" "$R" "/Payroll/Calculate/$P"
R=$(postbody $A /Payroll/Sheet/$P /Payroll/Unlock/$P --data-urlencode "reason=")
has  "admin must give a reason" "$R" "أدخل السبب"
expect "still Locked" "$(status)" 4
post $A /Payroll/Sheet/$P /Payroll/Unlock/$P --data-urlencode "reason=Wrong loan for 40062" > /dev/null
expect "admin unlocked it (back to Approved)" "$(status)" 3
expect "lock details cleared" "$(sql "SELECT CASE WHEN LockedBy IS NULL AND LockedAt IS NULL THEN 1 ELSE 0 END FROM PayrollPeriods WHERE Id=$P")" 1
expect "unlock reason and user are in the audit log" "$(sql "SELECT COUNT(*) FROM AuditLogs WHERE Action='Unlock' AND UserName='admin@hrpayroll.local' AND NewValues LIKE '%Wrong loan for 40062%'")" 1
expect "every step was audited (calculate, approve, unapprove, lock, unlock)" "$(sql "SELECT COUNT(DISTINCT Action) FROM AuditLogs WHERE Action IN ('Calculate','Approve','Unapprove','Lock','Unlock')")" 5

echo "== 9. Language"
R=$(curl -s -b $AC -b ".AspNetCore.Culture=c=en-US|uic=en" "$B/Payroll/Sheet/$P")
has  "English heading" "$R" "November 2026"
has  "English column" "$R" "Net pay"
has  "English page is LTR" "$R" 'dir="ltr"'

finish
