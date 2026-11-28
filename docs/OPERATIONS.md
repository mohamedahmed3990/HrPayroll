# Operations guide

For HR, Accounting and the administrator. The monthly cycle comes first; the Arabic summary is in section 6.

## 1. The monthly payroll cycle

| # | Who | Where | What |
|---|---|---|---|
| 1 | Accounting | **Payroll > Monthly variables** | **Open the month** (month and year; the box suggests the next one). |
| 2 | HR / Manager | **Employees** | Make sure the data is current: new hires (hire date on or before the last day of the month), leavers deactivated, raises entered with the right *effective from* date. |
| 3 | Accounting | **Monthly variables > the month** | Enter the commissions, buffet, phone, premium card, hours penalty, loans and family insurance: type them in the grid **or** *Download Excel*, fill it, and *Import*. Always press **Validate only** first and read the report; then choose the file again and press **Import**. |
| 4 | Accounting | **Payroll > Payroll run > the month** | **Calculate.** Read the warnings (section 3). Check the sheet; *Export Excel* if you want to compare with your own calculation. |
| 5 | Accounting | same page | Take a manual backup (`deploy\backup-hrpayroll.ps1`), then **Approve**. Employees can now see their payslips. |
| 6 | Accounting | same page | After the salaries are paid and nothing more will change: **Lock**. |

If something was wrong:

- **Before approval**: fix the data and press *Recalculate*. The saved payslips are updated in place.
- **After approval, before lock**: *Take back approval* (a reason is required and is logged), fix, *Recalculate*, *Approve* again. Employees lose sight of the month in between.
- **After lock**: only an administrator can **Unlock** (reason required, logged). Prefer a correction in the *next* month if the salaries were already paid.

The system protects you: if pay or monthly values change **after** a calculation, the sheet shows *"The saved payslips no longer match the current data"* and **Approve is refused** until you recalculate. A month whose monthly values are edited after calculation goes back to *Open* by itself.

**First two months: run in parallel.** Calculate in the system and in Excel and compare employee by employee (the exported sheet has the same columns as the old one). The acceptance checklist (UAT-CHECKLIST.md) has a reconciliation table for this.

## 2. Everyday tasks

| Task | How |
|---|---|
| New employee | Employees > **New employee** (code cannot be changed later). Then on the employee page set the **pay components** with the effective date. If they will sign in: Users > New user, role *Employee*, link to this employee |
| Employee leaves | Employees > the employee > **Deactivate**. Their **login is disabled at once** (open sessions end within a minute). Re-activating the employee does *not* re-enable the login: do that on the Users screen. An employee with payroll history can only be deactivated, never deleted |
| Raise or allowance change | Employee page > **Pay components**: type the new amounts, choose *Effective from*, **Save**. Past months keep their old values. A change dated in the month applies to the *whole* month (no proration) |
| New kind of allowance or deduction | Administration > **Pay components** > New. *Fixed per employee* appears in every employee's pay editor; *Entered monthly* appears as a new column in the monthly grid; *Calculated* is a percentage of the insured salary |
| Change the insurance rate | Pay components > the insurance row > **Edit** > Rate. It applies to calculations from now on; recalculate open months. Approved payslips never change |
| New branch | Branches > New. A branch with employees cannot be deleted (deactivate it) |
| Add a user | Users > New user. Role *Employee* **must** be linked to an employee |
| Forgotten password / locked account | Users > **Reset password** (this also clears the lock-out). There is no e-mail reset |
| Change what a role may do | Administration > **Roles & Permissions**, tick and **Save**: effective immediately. Administrators always keep everything |
| Insurance share of the company | Company insurance share (admin): per employee with effective date; used by the *Company cost* report |
| Who changed this? | Administration > **Audit log**: filter by date, user, action or text; open *Show changes* for before/after |

## 3. The warnings on the payroll sheet

Warnings never block anything; they ask you to look.

| Warning | Meaning | Usually |
|---|---|---|
| **Negative net pay** | Deductions are larger than earnings | A large loan or penalty entered in the wrong month or with the wrong amount. Check before approving |
| **No monthly values entered** | The employee has nothing in the monthly grid this month | Forgotten row. Fine for someone who really has no variables |
| **Tax differs from company-borne tax** | The tax deduction is not equal to the *company-borne tax* earning | The original sheet keeps these equal; a difference may be a typing error |

## 4. Troubleshooting

| Symptom | Cause and fix |
|---|---|
| *Approve* is refused: "data changed since the last calculation" | Pay or monthly values changed after *Calculate*. Press **Recalculate**, review, approve |
| Employee says "I see no payslip" | The month is not **approved** yet; or their login is not linked to their employee record (Users > edit); or the employee/login was deactivated; or the role lost the *view my payslips* permission |
| Import: "unknown branch" | The branch name in the sheet must match a branch in the system (spelling variants of ي/ى and أ/ا are tolerated). Add the branch first or correct the sheet |
| Import: rows "of other months" were skipped | By design: only rows of the **selected** month are imported, so a multi-month workbook can never overwrite the wrong month |
| Import: "employee is inactive" / "no employee has this code" | Activate or add the employee first, or fix the code |
| Cannot change a component's type | It is a system component, or it already has data. Deactivate it and create a new one instead |
| Cannot delete an employee / branch / component | It has history or members. Deactivate instead |
| A month cannot be edited | It is Approved or Locked. Take back the approval (or ask an administrator to unlock) |
| Amounts differ from Excel by cents | Compare per employee. Common causes: an effective date that is after the month's last day; the insurance rounding (the system rounds halves away from zero, like Excel's ROUND); a value typed with a different decimal |
| The site does not start after an update | Check the newest file in the log folder first (a wrong connection string or a missing database permission is the usual cause), then repeat the *first-start checks* in DEPLOYMENT.md. To go back: DEPLOYMENT.md section 6, *Rollback* |
| Browser shows an old page after logging out | Salary pages are never cached; press Ctrl+F5 once if a corporate proxy interferes |

## 5. What the system does not do

No proration of mid-month changes, attendance or leave, tax brackets (tax is a fixed amount per employee), bank transfer files,
or e-mail notifications. Arabic and English texts are complete for every screen; names of branches and components can be entered in both languages.

## 6. ملخص الدورة الشهرية (بالعربية)

1. **الحسابات**: من *الرواتب > متغيرات الشهر* افتح الشهر الجديد.
2. **الموارد البشرية**: راجع بيانات الموظفين (التعيينات الجديدة، من تركوا العمل، الزيادات مع تاريخ السريان الصحيح).
3. **الحسابات**: أدخل المتغيرات في الجدول أو نزّل ملف Excel واملأه ثم **استورده**. اضغط **تحقق فقط** أولًا واقرأ التقرير، ثم اختر الملف مرة أخرى واضغط **استيراد**.
4. **الحسابات**: من *الرواتب > مسير الرواتب* اضغط **احتساب**، وراجع التنبيهات (صافي سالب، متغيرات ناقصة، اختلاف الضريبة عن تحمل الشركة) وقارن بالإكسل في أول شهرين.
5. خذ **نسخة احتياطية** ثم اضغط **اعتماد**: يظهر الشهر للموظفين في «قسائم راتبي».
6. بعد صرف المرتبات اضغط **قفل**. لا يفتح القفل إلا مسؤول النظام مع كتابة السبب.
7. **لو ظهرت ملاحظة بعد الاعتماد**: «سحب الاعتماد» (مع السبب) ← صحّح ← «إعادة الاحتساب» ← اعتماد.
8. لو تغيرت بيانات الراتب بعد الاحتساب يظهر تنبيه «القسائم المحفوظة لم تعد تطابق البيانات الحالية» ولا يُسمح بالاعتماد حتى تعيد الاحتساب.
9. عند إيقاف موظف يتم **تعطيل حساب دخوله تلقائيًا**؛ إعادة تفعيل الموظف لا تعيد تفعيل الحساب، يفعله المسؤول من شاشة المستخدمين.
10. نسيان كلمة المرور: المسؤول يعيد تعيينها من *المستخدمون > إعادة تعيين كلمة المرور* (لا توجد رسائل بريد).
