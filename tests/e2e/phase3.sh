#!/bin/bash
# End-to-end checks for Phase 3 (branches, employees, pay components, company share, Excel import).
# Usage:  bash tests/e2e/phase3.sh [path-to-Payroll_Setup.xlsx]      (see lib.sh for how the app is started)
source "$(dirname "$0")/lib.sh"

XLSX="${1:-/g/Payroll_Setup.xlsx claude.xlsx}"
XLSXW="$(cygpath -m "$XLSX")"   # native curl needs a Windows-style path for -F file=@...

start_app
A=$D/admin; M=$D/mgr; AC=$D/acc; EM=$D/emp
expect "admin login" "$(login $A admin@hrpayroll.local 'Admin@12345')" 302

echo "== 1. Excel import (validate, then import)"
upload() { # jar mode extra-field-args...
  local jar=$1 mode=$2; shift 2; local t=$(tok $jar /Employees/Import)
  curl -s -b $jar -c $jar -X POST "$B/Employees/Import" -F "file=@$XLSXW;type=application/vnd.openxmlformats-officedocument.spreadsheetml.sheet" \
       -F "mode=$mode" -F "EffectiveFrom=2026-11-01" -F "__RequestVerificationToken=$t" "$@"; }
R=$(upload $A validate -F "IncludeCompanyShare=true")
has  "validate-only report is shown" "$R" "تحقق فقط: لم يتم حفظ أي شيء"
expect "validate-only saved nothing" "$(sql 'SELECT COUNT(*) FROM Employees')" 0
R=$(upload $A import -F "IncludeCompanyShare=true")
has  "import completed message" "$R" "تم الاستيراد"
expect "12 employees imported" "$(sql 'SELECT COUNT(*) FROM Employees')" 12
if [ "$(sql 'SELECT COUNT(*) FROM Employees')" != "12" ]; then
  echo "  The import did not load the workbook, so the remaining checks would be meaningless. Stopping."
  echo; echo "RESULT: $PASS passed, $FAIL failed"; cleanup; exit 1
fi
COMPS=$(sql 'SELECT COUNT(*) FROM EmployeeComponents')
[ "$COMPS" -ge 70 ] && ok "pay component values imported ($COMPS rows)" || bad "pay component rows" "$COMPS"
expect "12 company-share rows imported" "$(sql 'SELECT COUNT(*) FROM EmployeeCompanyShares')" 12
expect "employee 13103 takaful stored positive 100" "$(sql "SELECT CAST(ec.Amount AS INT) FROM EmployeeComponents ec JOIN Employees e ON e.Id=ec.EmployeeId JOIN PayComponents c ON c.Id=ec.ComponentId WHERE e.Code='13103' AND c.Code='takaful_fund'")" 100
expect "imported values start on the chosen date" "$(sql "SELECT CONVERT(VARCHAR(10),MIN(EffectiveFrom),120) FROM EmployeeComponents")" 2026-11-01
R=$(upload $A import)
has  "re-import leaves existing employees unchanged" "$R" "تم تركه بدون تغيير"
expect "still 12 employees after re-import" "$(sql 'SELECT COUNT(*) FROM Employees')" 12
expect "still the same component rows after re-import" "$(sql 'SELECT COUNT(*) FROM EmployeeComponents')" "$COMPS"
echo "not an excel file" > "$D/bad.txt"
T=$(tok $A /Employees/Import)
R=$(curl -s -b $A -c $A -X POST "$B/Employees/Import" -F "file=@$(cygpath -m "$D/bad.txt")" -F "mode=import" -F "EffectiveFrom=2026-11-01" -F "__RequestVerificationToken=$T")
has  "non-xlsx upload is rejected" "$R" "اختر ملف .xlsx صالحًا"

echo "== 2. List, search, filter"
R=$(body $A /Employees)
has  "list shows an imported employee row" "$R" ">13103</td>"
R=$(body $A "/Employees?search=40049")
has  "search finds 40049" "$R" ">40049</td>"
hasnt "search hides other employees" "$R" ">13103</td>"
KORBA=$(sql "SELECT Id FROM Branches WHERE NameEn='Korba Branch'")
R=$(body $A "/Employees?branchId=$KORBA")
has  "branch filter keeps Korba employee 40043" "$R" ">40043</td>"
hasnt "branch filter hides Tagamoa employee 13103" "$R" ">13103</td>"

echo "== 3. Details and number formatting"
E1=$(sql "SELECT Id FROM Employees WHERE Code='13103'")
R=$(body $A /Employees/Details/$E1)
has  "details shows insured salary 16,700.00" "$R" "16,700.00"
has  "details shows company-borne tax 2,291.66" "$R" "2,291.66"
has  "details has the component editor" "$R" 'name="Amounts\[0\].ComponentId"'

echo "== 4. Create, validation, immutable code"
TAG=$(sql "SELECT Id FROM Branches WHERE NameEn='Tagamoa (90) Branch'")
newemp() { post $A /Employees/Create /Employees/Create --data-urlencode "Code=$1" --data-urlencode "NameAr=Test Employee AR" --data-urlencode "NameEn=Test Employee" \
             --data-urlencode "BranchId=$TAG" --data-urlencode "HireDate=2026-01-15" --data-urlencode "InsuredSalary=${2:-1000.50}" --data-urlencode "IsActive=true"; }
expect "create employee redirects to details" "$(newemp E-100)" 302
expect "employee stored with decimal insured salary" "$(sql "SELECT InsuredSalary FROM Employees WHERE Code='E-100'")" 1000.50
T=$(tok $A /Employees/Create)
R=$(curl -s -b $A -c $A -X POST "$B/Employees/Create" --data-urlencode "Code=E-100" --data-urlencode "NameAr=Duplicate" --data-urlencode "BranchId=$TAG" --data-urlencode "HireDate=2026-01-15" --data-urlencode "InsuredSalary=1" --data-urlencode "__RequestVerificationToken=$T")
has  "duplicate code is rejected" "$R" "هذا الكود موجود بالفعل"
T=$(tok $A /Employees/Create)
R=$(curl -s -b $A -c $A -X POST "$B/Employees/Create" --data-urlencode "Code=bad code!" --data-urlencode "NameAr=x" --data-urlencode "BranchId=$TAG" --data-urlencode "HireDate=2026-01-15" --data-urlencode "InsuredSalary=1" --data-urlencode "__RequestVerificationToken=$T")
has  "invalid code characters are rejected" "$R" "الكود يقبل حروفًا وأرقامًا"
E2=$(sql "SELECT Id FROM Employees WHERE Code='E-100'")
expect "edit with a tampered code still succeeds" "$(post $A /Employees/Edit/$E2 /Employees/Edit --data-urlencode "Id=$E2" --data-urlencode "Code=HACKED" --data-urlencode "NameAr=Edited name" --data-urlencode "BranchId=$TAG" --data-urlencode "HireDate=2026-01-15" --data-urlencode "InsuredSalary=2000" --data-urlencode "IsActive=true")" 302
expect "the employee code did not change" "$(sql "SELECT Code FROM Employees WHERE Id=$E2")" E-100
expect "other fields were updated" "$(sql "SELECT CAST(InsuredSalary AS INT) FROM Employees WHERE Id=$E2")" 2000

echo "== 5. Pay components with effective dates"
BASIC=$(sql "SELECT Id FROM PayComponents WHERE Code='basic_salary'")
FUEL=$(sql "SELECT Id FROM PayComponents WHERE Code='fuel_allowance'")
savecomp() { post $A /Employees/Details/$E2 /Employees/SaveComponents --data-urlencode "Id=$E2" --data-urlencode "EffectiveFrom=$1" \
               --data-urlencode "Amounts[0].ComponentId=$BASIC" --data-urlencode "Amounts[0].Amount=$2" \
               --data-urlencode "Amounts[1].ComponentId=$FUEL" --data-urlencode "Amounts[1].Amount=${3:-0}"; }
expect "set basic salary 3000.50 from 2026-11-01" "$(savecomp 2026-11-01 3000.50)" 302
expect "decimal amount parsed correctly under the Arabic UI" "$(sql "SELECT Amount FROM EmployeeComponents WHERE EmployeeId=$E2 AND ComponentId=$BASIC")" 3000.50
expect "raise to 3500 from 2027-01-01" "$(savecomp 2027-01-01 3500)" 302
expect "history keeps both rows" "$(sql "SELECT COUNT(*) FROM EmployeeComponents WHERE EmployeeId=$E2 AND ComponentId=$BASIC")" 2
expect "old row ends the day before the raise" "$(sql "SELECT CONVERT(VARCHAR(10),EffectiveTo,120) FROM EmployeeComponents WHERE EmployeeId=$E2 AND ComponentId=$BASIC AND Amount=3000.50")" 2026-12-31
savecomp 2027-01-01 3500 > /dev/null
expect "saving identical values adds nothing" "$(sql "SELECT COUNT(*) FROM EmployeeComponents WHERE EmployeeId=$E2")" 2
expect "a zero allowance with no history records nothing" "$(sql "SELECT COUNT(*) FROM EmployeeComponents WHERE EmployeeId=$E2 AND ComponentId=$FUEL")" 0
savecomp 2027-02-01 -5 > /dev/null
expect "negative amount is rejected server-side" "$(sql "SELECT COUNT(*) FROM EmployeeComponents WHERE EmployeeId=$E2 AND Amount<0")" 0
R=$(body $A /Employees/Details/$E2)
has  "details history lists the change" "$R" "3,500.00"

echo "== 6. Delete rules"
BR_EMP=$(sql "SELECT TOP 1 Id FROM Branches WHERE Id IN (SELECT BranchId FROM Employees)")
post $A /Branches /Branches/Delete/$BR_EMP > /dev/null
expect "branch that has employees cannot be deleted" "$(sql "SELECT COUNT(*) FROM Branches WHERE Id=$BR_EMP AND IsDeleted=0")" 1
expect "deactivate employee" "$(post $A /Employees/Details/$E2 /Employees/SetActive --data-urlencode "id=$E2" --data-urlencode "active=false")" 302
R=$(body $A /Employees)
hasnt "inactive employee is hidden from the default list" "$R" ">E-100<"
R=$(body $A "/Employees?status=all")
has  "status=all shows the inactive employee" "$R" "E-100"
expect "delete employee without payroll history" "$(post $A /Employees/Details/$E2 /Employees/Delete --data-urlencode "id=$E2")" 302
expect "employee is soft-deleted" "$(sql "SELECT IsDeleted FROM Employees WHERE Id=$E2")" 1
expect "the code can be reused after deletion" "$(newemp E-100)" 302

echo "== 7. Branches CRUD"
expect "create branch" "$(post $A /Branches/Create /Branches/Create --data-urlencode 'NameAr=Test Branch AR' --data-urlencode 'NameEn=Test branch' --data-urlencode 'IsActive=true')" 302
NB=$(sql "SELECT Id FROM Branches WHERE NameEn='Test branch'")
R=$(postbody $A /Branches/Create /Branches/Create --data-urlencode 'NameAr=Test Branch AR' --data-urlencode 'IsActive=true')
has  "duplicate branch name rejected" "$R" "يوجد فرع بنفس الاسم"
expect "delete the empty branch" "$(post $A /Branches /Branches/Delete/$NB)" 302
expect "branch is gone" "$(sql "SELECT COUNT(*) FROM Branches WHERE Id=$NB AND IsDeleted=0")" 0

echo "== 8. Company share (admin only)"
expect "admin opens company share" "$(page $A /CompanyShare)" 200
R=$(body $A /CompanyShare)
has  "company share total is shown" "$R" "21,150.00"
expect "admin saves a new share from 2026-12-01" "$(post $A /CompanyShare/Edit/$E1 /CompanyShare/Edit --data-urlencode "EmployeeId=$E1" --data-urlencode "EffectiveFrom=2026-12-01" --data-urlencode "SocialInsShare=1800" --data-urlencode "MedicalInsShare=750.25")" 302
expect "share history now has two rows for the employee" "$(sql "SELECT COUNT(*) FROM EmployeeCompanyShares WHERE EmployeeId=$E1")" 2

echo "== 9. Permissions"
expect "create Manager" "$(mkuser $A 'Test Manager' mgr@t.local Manager '')" 302
expect "create Accounting" "$(mkuser $A 'Test Accounting' acc@t.local Accounting '')" 302
expect "create Employee user linked to imported employee 13103" "$(mkuser $A 'Test Employee' emp@t.local Employee $E1)" 302
login $M mgr@t.local 'Test@12345' > /dev/null; login $AC acc@t.local 'Test@12345' > /dev/null; login $EM emp@t.local 'Test@12345' > /dev/null
expect "manager sees employees"          "$(page $M /Employees)" 200
expect "manager can open create form"    "$(page $M /Employees/Create)" 200
expect "manager can open import"         "$(page $M /Employees/Import)" 200
expect "manager manages branches"        "$(page $M /Branches)" 200
expect "manager is blocked from company share" "$(page $M /CompanyShare)" 403
R=$(postr $M /Employees /CompanyShare/Edit --data-urlencode "EmployeeId=$E1" --data-urlencode "EffectiveFrom=2026-12-02" --data-urlencode "SocialInsShare=1" --data-urlencode "MedicalInsShare=1")
has  "manager's company-share POST is bounced to access denied" "$R" "302.*AccessDenied"
expect "...and nothing was saved" "$(sql "SELECT COUNT(*) FROM EmployeeCompanyShares WHERE EmployeeId=$E1 AND EffectiveFrom='2026-12-02'")" 0
expect "manager can edit pay components" "$(post $M /Employees/Details/$E1 /Employees/SaveComponents --data-urlencode "Id=$E1" --data-urlencode "EffectiveFrom=2026-12-01" --data-urlencode "Amounts[0].ComponentId=$BASIC" --data-urlencode "Amounts[0].Amount=2100")" 302
expect "manager's change was saved" "$(sql "SELECT COUNT(*) FROM EmployeeComponents WHERE EmployeeId=$E1 AND ComponentId=$BASIC AND Amount=2100")" 1
expect "accounting can view employees"   "$(page $AC /Employees)" 200
expect "accounting can view details"     "$(page $AC /Employees/Details/$E1)" 200
expect "accounting cannot create"        "$(page $AC /Employees/Create)" 403
expect "accounting cannot import"        "$(page $AC /Employees/Import)" 403
R=$(postr $AC /Employees /Employees/SaveComponents --data-urlencode "Id=$E1" --data-urlencode "EffectiveFrom=2026-12-05" --data-urlencode "Amounts[0].ComponentId=$BASIC" --data-urlencode "Amounts[0].Amount=1")
has  "accounting's component POST is bounced to access denied" "$R" "302.*AccessDenied"
expect "...and nothing was saved" "$(sql "SELECT COUNT(*) FROM EmployeeComponents WHERE EmployeeId=$E1 AND EffectiveFrom='2026-12-05'")" 0
expect "accounting cannot see branches admin" "$(page $AC /Branches)" 403
R=$(body $AC /Employees/Details/$E1)
hasnt "accounting sees the read-only components table (no edit form)" "$R" 'name="Amounts\[0\]'
expect "employee-role user cannot list employees" "$(page $EM /Employees)" 403
expect "employee-role user cannot see another employee" "$(page $EM /Employees/Details/$E1)" 403
echo "  menu check:"
R=$(body $M /); has "manager sidebar shows Employees" "$R" 'href="/Employees"'; hasnt "manager sidebar hides Company share" "$R" 'href="/CompanyShare"'
R=$(body $A /); has "admin sidebar shows Company share" "$R" 'href="/CompanyShare"'

echo "== 10. Import respects the company-share permission"
BEFORE=$(sql 'SELECT COUNT(*) FROM EmployeeCompanyShares')
upload $M import -F "IncludeCompanyShare=true" -F "UpdateExisting=true" > /dev/null
expect "manager asking for the share import does not change company shares" "$(sql 'SELECT COUNT(*) FROM EmployeeCompanyShares')" "$BEFORE"

echo "== 11. Language"
R=$(curl -s -b $A -c $A -b ".AspNetCore.Culture=c=en-US|uic=en" "$B/Employees")
has  "English UI renders LTR" "$R" 'dir="ltr"'
has  "English heading" "$R" ">Employees<"
R=$(body $A /Employees)
has  "Arabic UI renders RTL" "$R" 'dir="rtl"'

finish
