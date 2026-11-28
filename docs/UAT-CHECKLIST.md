# User acceptance test (UAT)

The automated tests prove the software does what it was built to do. **UAT proves it does what your people need**, with your own data,
by the people who will use it. Plan about one week, with one person each from HR, Accounting and IT, and a manager who signs off.

## 1. Set up the test copy

The test uses a **copy of the real data** (it contains real salaries: keep the people and the machine restricted, and delete the copy afterwards).

1. Take a fresh backup of the live database, or use the database you built from `Payroll_Setup.xlsx` (BACKUP-AND-RESTORE.md, section 5a):
   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File deploy\restore-hrpayroll.ps1 -BackupFile "<newest .bak>" -TargetDatabase HrPayrollUAT
   ```
2. Install a **second copy of the site** (DEPLOYMENT.md, section 4) on a different URL or port, with its connection string pointing at `HrPayrollUAT`.
   Never test against the live site: approving or locking a month there is real.
3. Create one test login per role (Employee x2, Manager, Accounting, Admin) and link the Employee logins to two different real employees.
4. Have the **Excel files of at least one past month** (or the current month) ready: the old `Payroll_Setup.xlsx` with its payroll sheet.

How to record: tick **Pass** or **Fail**, write the date and your initials, and note every problem in the defect list (section 4).

## 2. Scenarios

### A. Sign-in and access (everyone)

| # | Scenario | Expected | Pass | Fail | Notes |
|---|---|---|---|---|---|
| A1 | Sign in with the right password | Home page opens in Arabic, name shown on the top bar | ☐ | ☐ | |
| A2 | Wrong password 5 times, then the right one | Account locks for 10 minutes; message says so | ☐ | ☐ | |
| A3 | Switch to English and back | Whole page changes language and direction; nothing is cut off | ☐ | ☐ | |
| A4 | Change my own password | Old password stops working, new one works | ☐ | ☐ | |
| A5 | Open an address you should not reach (for example `/Users` as Employee) | "Access denied" page, not the data | ☐ | ☐ | |
| A6 | Sign out, press the browser's Back button | The salary page is **not** shown again | ☐ | ☐ | |

### B. HR / Manager

| # | Scenario | Expected | Pass | Fail | Notes |
|---|---|---|---|---|---|
| B1 | Import employees from `Payroll_Setup.xlsx` (*Validate only*, then import) | Report shows 12 created (or your count), problems listed per row | ☐ | ☐ | |
| B2 | Search an employee by code and by part of the name; filter by branch | Correct list, paging works | ☐ | ☐ | |
| B3 | Add a new employee with a hire date in the month | Appears in the list; code cannot be edited afterwards | ☐ | ☐ | |
| B4 | Give an employee a raise effective the 1st of next month | History shows both values; this month's payslip is unchanged | ☐ | ☐ | |
| B5 | Add a new allowance type (*Pay components > New*, fixed) and give it to one employee | Appears in that employee's pay editor with no technical help | ☐ | ☐ | |
| B6 | Deactivate an employee who has a login | Their login stops working (try it); re-activating the employee does **not** re-enable it | ☐ | ☐ | |
| B7 | Try to delete an employee who has payslips | Refused with a clear message; deactivate instead | ☐ | ☐ | |

### C. Accounting: the month

| # | Scenario | Expected | Pass | Fail | Notes |
|---|---|---|---|---|---|
| C1 | Open the month; type a few monthly values; save | Values saved; totals row correct | ☐ | ☐ | |
| C2 | Download the Excel template, fill it, *Validate only*, then import | Report matches your expectations; unknown codes reported per row | ☐ | ☐ | |
| C3 | Import a workbook that also contains other months | Other months are counted and skipped, not imported | ☐ | ☐ | |
| C4 | Calculate | Sheet appears; warnings listed for negative net etc. | ☐ | ☐ | |
| C5 | Change an employee's pay after calculating, then try to Approve | Approve is refused; banner asks to recalculate | ☐ | ☐ | |
| C6 | Recalculate, take a backup, Approve | Status *Approved*; the employee can now see the payslip | ☐ | ☐ | |
| C7 | Take back approval (with a reason), then approve again | Employee loses sight and regains it; reason visible in the audit log | ☐ | ☐ | |
| C8 | Lock the month; try to edit its monthly values | Locked: no editing possible | ☐ | ☐ | |
| C9 | Export the payroll sheet to Excel | Same column layout as the old sheet; deductions negative | ☐ | ☐ | |

### D. Reconciliation with Excel (the most important test)

Pick a past month (or the current one). Calculate it in the system and compare **every employee** with your Excel payroll sheet.
Tolerance: **zero**.

| Employee code | Gross (Excel) | Gross (system) | Insurance (Excel) | Insurance (system) | Total deductions (Excel) | (system) | Net (Excel) | Net (system) | Same? |
|---|---|---|---|---|---|---|---|---|---|
| | | | | | | | | | ☐ |
| | | | | | | | | | ☐ |
| | | | | | | | | | ☐ |

For a difference, check in this order: the effective date of a fixed value, the monthly value that was imported, rounding of the insurance (halves round away from zero), and a manually edited cell in the Excel.
(For the November 2026 sample, all 12 employees matched to the cent in the automated golden test; 11 of 12 are negative because of the loan amounts in the sample.)

### E. Employee

| # | Scenario | Expected | Pass | Fail | Notes |
|---|---|---|---|---|---|
| E1 | Sign in as Employee 1 | Sees own details and current pay structure; **no** other menu | ☐ | ☐ | |
| E2 | Open the payslip of an approved month | Earnings and deductions split, totals correct, matches Accounting's sheet | ☐ | ☐ | |
| E3 | Print / Save as PDF | One clean A4 page, Arabic readable, no menus or buttons | ☐ | ☐ | |
| E4 | As Employee 1, try to reach Employee 2's data (change numbers in the address bar) | Never shown; "not found" or "access denied" | ☐ | ☐ | |
| E5 | A month that is only *Calculated* | Employee sees nothing for it | ☐ | ☐ | |

### F. Administrator

| # | Scenario | Expected | Pass | Fail | Notes |
|---|---|---|---|---|---|
| F1 | Create a user; reset a password; disable a user | Works; disabled user cannot sign in | ☐ | ☐ | |
| F2 | Remove a permission from the Manager role | Takes effect immediately for a signed-in Manager | ☐ | ☐ | |
| F3 | Unlock a locked month (reason required) | Month returns to Approved; entry in the audit log | ☐ | ☐ | |
| F4 | Open the audit log; filter by user and by action; open *Show changes* | Finds the changes made in this test, with before/after | ☐ | ☐ | |
| F5 | Enter the company insurance share; open *Reports > Company cost* | Totals = gross + shares; only the administrator sees the report | ☐ | ☐ | |
| F6 | Change the insurance rate on an *open* month and recalculate | New rate used; approved months unchanged | ☐ | ☐ | |

### G. Reports and printing

| # | Scenario | Expected | Pass | Fail | Notes |
|---|---|---|---|---|---|
| G1 | Reports: monthly trend, payroll by branch, earnings and deductions summary | Totals equal the payroll sheet's totals | ☐ | ☐ | |
| G2 | Export each report to Excel; print one | Numbers are real numbers in Excel; print is tidy | ☐ | ☐ | |
| G3 | Dashboard as Accounting and as Manager | Latest month figures, warnings count, months waiting for action | ☐ | ☐ | |

### H. Safety net

| # | Scenario | Expected | Pass | Fail | Notes |
|---|---|---|---|---|---|
| H1 | Run the backup script by hand; check the file and the log line | `.bak` file present, "Verified" in the log | ☐ | ☐ | |
| H2 | Recovery drill: restore it into a new database name and compare the employee count and last month's totals | Identical to the live copy | ☐ | ☐ | |
| H3 | Scheduled backup ran last night | *Last Run Result 0x0*, new file present | ☐ | ☐ | |

## 3. Acceptance criteria

The system is accepted when **all** of these hold:

- [ ] Every scenario above has been run by the role it is written for, and passed (or the failure is fixed and re-tested).
- [ ] The reconciliation table (D) is complete and every employee matches to the cent.
- [ ] No open defect of severity **Critical** (wrong money, data visible to the wrong person, data loss) or **High** (a task cannot be completed).
- [ ] The recovery drill (H2) was done by someone other than the developer.
- [ ] HR and Accounting each confirm they can run a complete month **without help**, using OPERATIONS.md.
- [ ] The test copy of the data has been deleted (`DROP DATABASE HrPayrollUAT;` and the second site removed).

## 4. Defect list

| # | Scenario | What happened | Severity (Critical / High / Medium / Low) | Reported by | Fixed in version | Re-tested |
|---|---|---|---|---|---|---|
| 1 | | | | | | ☐ |
| 2 | | | | | | ☐ |
| 3 | | | | | | ☐ |

## 5. Sign-off

| Role | Name | Date | Signature | Accepted? |
|---|---|---|---|---|
| HR | | | | ☐ Yes  ☐ With conditions |
| Accounting | | | | ☐ Yes  ☐ With conditions |
| IT / administrator | | | | ☐ Yes  ☐ With conditions |
| Management | | | | ☐ Yes  ☐ With conditions |

Conditions (if any):
