#!/bin/bash
# End-to-end checks for Phase 4 (pay component configuration).
# Usage: bash tests/e2e/phase4.sh      (run "dotnet build" first)
source "$(dirname "$0")/lib.sh"

start_app
A=$D/admin; M=$D/mgr
expect "admin login" "$(login $A admin@hrpayroll.local 'Admin@12345')" 302

comp() { sql "SELECT $1 FROM PayComponents WHERE Code='$2' AND IsDeleted=0"; }
newcomp() { # code nameAr nameEn kind source [calc rate]
  post $A /PayComponents/Create /PayComponents/Create --data-urlencode "Code=$1" --data-urlencode "NameAr=$2" --data-urlencode "NameEn=$3" \
       --data-urlencode "Kind=$4" --data-urlencode "Source=$5" --data-urlencode "CalcType=${6:-1}" --data-urlencode "RatePercent=${7:-}" --data-urlencode "IsActive=true"; }
newcomp_body() {
  postbody $A /PayComponents/Create /PayComponents/Create --data-urlencode "Code=$1" --data-urlencode "NameAr=$2" --data-urlencode "NameEn=$3" \
       --data-urlencode "Kind=$4" --data-urlencode "Source=$5" --data-urlencode "CalcType=${6:-1}" --data-urlencode "RatePercent=${7:-}" --data-urlencode "IsActive=true"; }

echo "== 1. The list shows the seeded components"
R=$(body $A /PayComponents)
has  "page renders" "$R" "basic_salary"
has  "earnings and deductions are both listed" "$R" "buffet_ded"
has  "the insurance rate is visible" "$R" "11%"
has  "system badge shown" "$R" "أساسي"
expect "20 seeded components" "$(sql 'SELECT COUNT(*) FROM PayComponents')" 20

echo "== 2. Only people with Components.Manage can change anything"
mkuser $A 'Test Manager' mgr@t.local Manager '' > /dev/null
login $M mgr@t.local 'Test@12345' > /dev/null
expect "manager cannot open the page" "$(page $M /PayComponents)" 403
R=$(postr $M /Employees /PayComponents/Create --data-urlencode "Code=hacked" --data-urlencode "NameAr=x" --data-urlencode "NameEn=y" --data-urlencode "Kind=1" --data-urlencode "Source=1")
has  "manager's create is bounced to access denied" "$R" "302.*AccessDenied"
expect "...and nothing was created" "$(sql "SELECT COUNT(*) FROM PayComponents WHERE Code='hacked'")" 0
R=$(body $M /); hasnt "manager sidebar has no pay-components link" "$R" 'href="/PayComponents"'
R=$(body $A /); has "admin sidebar has the pay-components link" "$R" 'href="/PayComponents"'

echo "== 3. EXIT CRITERION: a new component appears in the employee editor with no code change"
BR=$(sql "SELECT Id FROM Branches WHERE NameEn='Korba Branch'")
post $A /Employees/Create /Employees/Create --data-urlencode "Code=E1" --data-urlencode "NameAr=Employee One" --data-urlencode "BranchId=$BR" \
     --data-urlencode "HireDate=2026-01-01" --data-urlencode "InsuredSalary=10000" --data-urlencode "IsActive=true" > /dev/null
E1=$(sql "SELECT Id FROM Employees WHERE Code='E1'")
R=$(body $A /Employees/Details/$E1)
hasnt "before: no bonus row in the editor" "$R" "Bonus AR"
expect "create the Bonus component (fixed earning)" "$(newcomp bonus 'Bonus AR' Bonus 1 1)" 302
expect "bonus is stored as a custom (non-system) earning" "$(sql "SELECT CAST(Kind AS VARCHAR)+','+CAST(Source AS VARCHAR)+','+CAST(IsSystem AS VARCHAR)+','+CAST(IncludedInGross AS VARCHAR) FROM PayComponents WHERE Code='bonus'")" "1,1,0,1"
expect "bonus sits right after the last earning (order 8)" "$(comp DisplayOrder bonus)" 8
expect "deductions moved down by one" "$(comp DisplayOrder buffet_ded)" 9
R=$(body $A /Employees/Details/$E1)
has  "after: the editor now shows the Bonus row" "$R" "Bonus AR"
BONUS=$(comp Id bonus)
expect "a value can be saved for it" "$(post $A /Employees/Details/$E1 /Employees/SaveComponents --data-urlencode "Id=$E1" --data-urlencode "EffectiveFrom=2026-11-01" --data-urlencode "Amounts[0].ComponentId=$BONUS" --data-urlencode "Amounts[0].Amount=500")" 302
expect "the saved bonus value" "$(sql "SELECT CAST(Amount AS INT) FROM EmployeeComponents WHERE EmployeeId=$E1 AND ComponentId=$BONUS")" 500

echo "== 4. Validation"
R=$(newcomp_body bonus 'Other AR' Other 1 1);                 has "duplicate code rejected" "$R" "هذا الكود موجود بالفعل"
R=$(newcomp_body other1 'Bonus AR' Whatever 1 1);             has "duplicate Arabic name rejected" "$R" "يوجد مكوّن آخر بنفس الاسم"
R=$(newcomp_body other2 'Name AR' ' bonus ' 1 1);             has "duplicate English name rejected (case and spaces ignored)" "$R" "يوجد مكوّن آخر بنفس الاسم"
R=$(newcomp_body 'Bad Code!' 'Name AR' 'Name EN' 1 1);        has "bad code rejected" "$R" "يجب أن يبدأ الكود بحرف"
R=$(newcomp_body pension 'Pension AR' Pension 2 3 1 0);       has "calculated component with rate 0 rejected" "$R" "يجب أن تكون النسبة أكبر من 0"
expect "nothing was created by the failed attempts" "$(sql 'SELECT COUNT(*) FROM PayComponents')" 21

echo "== 5. Calculated components"
expect "create a 2.5% calculated deduction" "$(newcomp pension 'Pension AR' Pension 2 3 1 2.5)" 302
expect "rate stored as a fraction" "$(sql "SELECT CAST(Rate*10000 AS INT) FROM PayComponents WHERE Code='pension'")" 250
expect "it is placed after the last deduction" "$(comp DisplayOrder pension)" 22
R=$(body $A /Employees/Details/$E1)
hasnt "calculated components are not shown in the per-employee editor" "$R" "Pension AR"
expect "create a monthly deduction" "$(newcomp canteen 'Canteen AR' Canteen 2 2)" 302
R=$(body $A /Employees/Details/$E1)
hasnt "monthly components are not in the per-employee editor either" "$R" "Canteen AR"

echo "== 6. Editing: the insurance rate is configurable, the type is not"
SOC=$(comp Id social_ins_emp)
expect "change insurance rate to 12.5%, try to tamper with kind and source" "$(post $A /PayComponents/Edit/$SOC /PayComponents/Edit --data-urlencode "Id=$SOC" --data-urlencode "NameAr=التامينات" --data-urlencode "NameEn=Social insurance (employee)" --data-urlencode "Kind=1" --data-urlencode "Source=1" --data-urlencode "CalcType=1" --data-urlencode "RatePercent=12.5" --data-urlencode "IsActive=true")" 302
expect "rate updated to 0.125" "$(sql "SELECT CAST(Rate*10000 AS INT) FROM PayComponents WHERE Id=$SOC")" 1250
expect "kind unchanged (deduction)" "$(comp Kind social_ins_emp)" 2
expect "source unchanged (calculated)" "$(comp Source social_ins_emp)" 3
expect "code unchanged" "$(sql "SELECT Code FROM PayComponents WHERE Id=$SOC")" social_ins_emp
expect "name was updated" "$(comp NameEn social_ins_emp)" "Social insurance (employee)"
R=$(body $A /PayComponents/Edit/$SOC)
has  "system component shows the lock notice" "$R" "هذا مكوّن أساسي في النظام"
expect "restore the 11% rate" "$(post $A /PayComponents/Edit/$SOC /PayComponents/Edit --data-urlencode "Id=$SOC" --data-urlencode "NameAr=التامينات" --data-urlencode "NameEn=Social insurance" --data-urlencode "CalcType=1" --data-urlencode "RatePercent=11" --data-urlencode "IsActive=true")" 302
expect "rate back to 0.11" "$(sql "SELECT CAST(Rate*10000 AS INT) FROM PayComponents WHERE Id=$SOC")" 1100

post $A /PayComponents/Edit/$BONUS /PayComponents/Edit --data-urlencode "Id=$BONUS" --data-urlencode "NameAr=Bonus AR" --data-urlencode "NameEn=Bonus" --data-urlencode "Kind=2" --data-urlencode "Source=2" --data-urlencode "IsActive=true" > /dev/null
expect "a component with data keeps its kind (locked)" "$(comp Kind bonus)" 1
expect "...and its source" "$(comp Source bonus)" 1
CAN=$(comp Id canteen)
post $A /PayComponents/Edit/$CAN /PayComponents/Edit --data-urlencode "Id=$CAN" --data-urlencode "NameAr=Canteen AR" --data-urlencode "NameEn=Canteen" --data-urlencode "Kind=1" --data-urlencode "Source=1" --data-urlencode "IsActive=true" > /dev/null
expect "an unused custom component can change kind" "$(comp Kind canteen)" 1
expect "...and moves to the end of the earnings (order 9: after bonus)" "$(comp DisplayOrder canteen)" 9

echo "== 7. Reordering"
expect "move canteen up" "$(post $A /PayComponents /PayComponents/Move --data-urlencode "id=$CAN" --data-urlencode "up=true")" 302
expect "canteen now before bonus" "$(sql "SELECT CASE WHEN (SELECT DisplayOrder FROM PayComponents WHERE Code='canteen') < (SELECT DisplayOrder FROM PayComponents WHERE Code='bonus') THEN 1 ELSE 0 END")" 1
LASTE=$(sql "SELECT TOP 1 Code FROM PayComponents WHERE Kind=1 ORDER BY DisplayOrder DESC")
LASTEID=$(comp Id $LASTE)
post $A /PayComponents /PayComponents/Move --data-urlencode "id=$LASTEID" --data-urlencode "up=false" > /dev/null
expect "the last earning cannot hop over the deductions" "$(sql "SELECT TOP 1 Code FROM PayComponents WHERE Kind=1 ORDER BY DisplayOrder DESC")" "$LASTE"
expect "orders stay a clean 1..n sequence" "$(sql "SELECT CASE WHEN COUNT(*)=MAX(DisplayOrder) AND COUNT(*)=COUNT(DISTINCT DisplayOrder) THEN 1 ELSE 0 END FROM PayComponents WHERE IsDeleted=0")" 1

echo "== 8. Deactivate / reactivate / delete"
expect "deactivate bonus" "$(post $A /PayComponents /PayComponents/SetActive --data-urlencode "id=$BONUS" --data-urlencode "active=false")" 302
R=$(body $A /Employees/Details/$E1)
hasnt "deactivated component disappears from the employee editor (no input for it)" "$R" "ComponentId\" value=\"$BONUS\""
has   "...but its saved value stays visible in the change history" "$R" "500.00"
expect "the saved value is kept" "$(sql "SELECT COUNT(*) FROM EmployeeComponents WHERE ComponentId=$BONUS")" 1
post $A /PayComponents /PayComponents/SetActive --data-urlencode "id=$BONUS" --data-urlencode "active=true" > /dev/null
R=$(body $A /Employees/Details/$E1)
has  "reactivated component is back in the editor" "$R" "ComponentId\" value=\"$BONUS\""
post $A /PayComponents /PayComponents/Delete --data-urlencode "id=$BONUS" > /dev/null
expect "a component with data cannot be deleted" "$(comp Id bonus)" "$BONUS"
post $A /PayComponents /PayComponents/Delete --data-urlencode "id=$SOC" > /dev/null
expect "a system component cannot be deleted" "$(comp Id social_ins_emp)" "$SOC"
PEN=$(comp Id pension)
expect "delete the unused pension component" "$(post $A /PayComponents /PayComponents/Delete --data-urlencode "id=$PEN")" 302
expect "pension is gone" "$(sql "SELECT COUNT(*) FROM PayComponents WHERE Code='pension' AND IsDeleted=0")" 0
expect "its code can be reused" "$(newcomp pension 'Pension2 AR' Pension2 2 3 1 3)" 302
R=$(body $A /PayComponents); has "list shows the reused component" "$R" "Pension2 AR"

echo "== 9. Deleted records cannot be opened (regression: Find() ignored the soft-delete filter)"
PEN2=$(comp Id pension)
post $A /PayComponents /PayComponents/Delete --data-urlencode "id=$PEN2" > /dev/null
expect "edit page of a deleted component is 404" "$(page $A /PayComponents/Edit/$PEN2)" 404
post $A /Branches/Create /Branches/Create --data-urlencode 'NameAr=Temp Branch AR' --data-urlencode 'NameEn=Temp branch' --data-urlencode 'IsActive=true' > /dev/null
TB=$(sql "SELECT Id FROM Branches WHERE NameEn='Temp branch'")
post $A /Branches /Branches/Delete/$TB --data-urlencode "id=$TB" > /dev/null
expect "edit page of a deleted branch is 404" "$(page $A /Branches/Edit/$TB)" 404
post $A /Employees/Create /Employees/Create --data-urlencode "Code=E2" --data-urlencode "NameAr=Employee Two" --data-urlencode "BranchId=$BR" --data-urlencode "HireDate=2026-01-01" --data-urlencode "InsuredSalary=1" --data-urlencode "IsActive=true" > /dev/null
E2=$(sql "SELECT Id FROM Employees WHERE Code='E2'")
post $A /Employees/Details/$E2 /Employees/Delete --data-urlencode "id=$E2" > /dev/null
expect "edit page of a deleted employee is 404" "$(page $A /Employees/Edit/$E2)" 404
expect "details page of a deleted employee is 404" "$(page $A /Employees/Details/$E2)" 404

echo "== 10. Language"
R=$(curl -s -b $A -b ".AspNetCore.Culture=c=en-US|uic=en" "$B/PayComponents")
has  "English page" "$R" ">Pay components<"
has  "English page is LTR" "$R" 'dir="ltr"'

finish
