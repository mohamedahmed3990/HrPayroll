# Architecture

## Layers

```
 Browser ──> HrPayroll.Web  ──>  HrPayroll.BLL  ──>  HrPayroll.DAL  ──>  SQL Server
             controllers          services            repositories
             views, security      payroll rules       unit of work
             localization         DTOs, Excel         EF Core, Identity
```

Rules that keep the layers honest (and are enforced by review and tests):

- Controllers call **services only**. They never touch the database.
- Services use `IUnitOfWork` only. `DbContext` is never used outside the DAL.
- Repositories do not save. `IUnitOfWork.CommitAsync()` saves, in one transaction.
- Services return `OperationResult` with **resource keys** (`Err_...`, `Imp_...`) instead of text; the web layer translates them.
- The payroll maths lives in one **pure class** (`PayrollCalculator`: no database, no clock) so it can be tested exhaustively.

## Data model (summary)

| Table | Purpose |
|---|---|
| `Branches`, `Employees` | Master data. `Employees.Code` is unique and immutable. `Employees.UserId` links an employee to a login. |
| `PayComponents` | Every earning or deduction. `Kind` (earning/deduction), `Source` (**Fixed** per employee, **Monthly** entered, **Calculated** from a rule), `Rate`. System components (the original 20) cannot be deleted. |
| `EmployeeComponents` | Fixed values **with effective dates** (history). |
| `PayrollPeriods`, `MonthlyInputs` | A month and its monthly variables. |
| `Payslips`, `PayslipLines` | The **saved snapshot** of a calculation: names, amounts and totals as they were. Approved payslips never change. |
| `EmployeeCompanyShares` | Company insurance share per employee, effective-dated, admin only. |
| `RolePermissions` | Which role holds which permission (editable in the UI). |
| `AuditLogs` | Who did what and when, with before/after values. |
| `AspNet*` | ASP.NET Core Identity (users, roles). |

All money is `decimal(18,2)`. Application tables are **soft-deleted** (`IsDeleted`) and carry created/updated stamps and a concurrency token;
unique keys ignore deleted rows, so a deleted code can be reused. Amounts are stored **positive**; `Kind` decides the sign (the Excel's negative deductions are converted on import and export).

## Key design decisions

- **Effective-dated values.** A raise closes the old row the day before and starts a new one, so any past payslip can be explained and re-derived.
- **Snapshots.** Calculating writes payslip rows that copy names and amounts. Later renames, raises or rate changes cannot alter approved numbers.
- **Stale guard.** Approval recomputes in memory and compares with the saved payslips; if pay or inputs changed since the calculation, approval is refused.
- **Month workflow.** `Open -> Calculated -> Approved -> Locked`. Changing monthly inputs of a calculated month returns it to Open. Taking back an approval or unlocking needs a reason and is audited.
- **Reference date.** A month uses the fixed values in effect on its last day. One method: `PayrollRules.ReferenceDate`.
- **Excel rounding.** `Math.Round(x, 2, MidpointRounding.AwayFromZero)`, matching Excel's `ROUND`.
- **Permissions.** `[HasPermission("...")]` builds a policy on demand; a cached role-to-permission map is cleared whenever it is edited, so changes apply at once. Admin always passes (no one can lock themselves out).
- **Employee isolation.** The employee is found from the logged-in account's link (`Employees.UserId`); no employee id appears in any employee URL. The payslip URL carries a *month*, not a payslip.
- **Culture.** UI language (Arabic/English) follows a cookie. Number and date *parsing* is always `en-US`, so `4291.66` is never misread under an Arabic locale.

## Security controls

| Area | Control |
|---|---|
| Authentication | ASP.NET Identity, password rules (8+, upper, lower, digit, symbol), lockout after 5 failures for 10 minutes, 8-hour sliding session, session re-validated every minute (disabling a user or changing a role takes effect within a minute) |
| Authorization | Permission policies on every controller/action, re-checked in services where scope matters (own payslips) |
| Requests | Anti-forgery token required on every POST (global filter; a test fails if any action opts out), file uploads limited to 10 MB `.xlsx` |
| Transport | HTTPS redirect, HSTS (1 year), `Secure` + `HttpOnly` cookies outside development |
| Headers | CSP (no foreign content, no framing, forms post to self only), `nosniff`, `X-Frame-Options: DENY`, referrer and permissions policy, no `Server` header |
| Data exposure | `Cache-Control: no-store` on every page and download; internal review warnings never shown to the employee; company insurance share admin-only |
| Accounts | Deactivating an employee disables their login (never the last active administrator); the first administrator can only be seeded while no administrator exists |
| Audit | Logins (including failures and lockouts), every create/update/delete, every payroll status change with its reason |

## Request flow (example: approving a month)

`POST /Payroll/Approve/5` -> anti-forgery check -> `[HasPermission(Payroll.Approve)]` policy -> `PayrollController.Approve`
-> `PayrollService.ApproveAsync` (status must be Calculated, recompute and compare, set Approved) -> `UnitOfWork.CommitAsync`
-> `AuditService.LogAsync("Approve")` -> redirect back to the sheet with a localized message.

## Testing strategy

| Level | What | Where |
|---|---|---|
| Unit | Calculator rules, history logic, rounding | `PayrollCalculatorTests`, `ComponentHistoryTests` |
| Service/integration | Business rules on an in-memory database and a real Identity stack | `*ServiceTests`, `SeederTests`, `ReportTests` |
| Golden | Engine vs the Excel's own formulas, employee by employee | `PayrollGoldenTests` |
| Consistency | Every localization key exists in both languages; no hard-coded English in views; every POST protected | `LocalizationTests`, `SecurityTests` |
| End to end | The real site over HTTP: workflows, permissions, isolation, headers | `tests/e2e/*.sh` |
| Production smoke | The published package in Production over HTTPS | `tests/e2e/production-smoke.sh` |
