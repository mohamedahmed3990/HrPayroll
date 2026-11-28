# HR & Payroll

A web application that replaces the `Payroll_Setup` Excel workbook: employee records, fixed pay and monthly variables,
payroll calculation with approval and locking, payslips for employees, reports, and an audit trail.
Arabic and English (right-to-left and left-to-right), ASP.NET Core MVC on SQL Server.

| | |
|---|---|
| Stack | .NET 8, ASP.NET Core MVC, EF Core 8, SQL Server, ASP.NET Core Identity, Bootstrap 5, ClosedXML, Serilog |
| Architecture | 3 layers (`Web` -> `BLL` -> `DAL`) with Repository and Unit of Work |
| Languages | Arabic (default) and English, switchable per user |

## What each role can do

| Role | Default permissions |
|---|---|
| **Employee** | See **only their own** details and approved payslips (read-only), print a payslip |
| **Manager** | Employees and branches, fixed pay per employee, view payroll and reports |
| **Accounting** | Monthly variables (grid and Excel import), calculate / approve / lock payroll, view payroll and reports |
| **Admin** | Everything, always: users, roles and permissions, pay components, company insurance share, unlock a month, audit log |

Permissions of Manager, Accounting and Employee are editable at **Administration > Roles & Permissions** and apply immediately.

## Features

- **Employees and branches**: search, filter, effective-dated fixed pay (a raise never rewrites the past), import from the old Excel workbook.
- **Configurable pay components**: add an allowance or deduction from the screen, no code change. The insurance rate (11%) is a setting.
- **Monthly variables**: employees-by-components grid, Excel template download and import with a per-row validation report.
- **Payroll run**: calculate, review the sheet (same layout as the old `مسير الرواتب`), approve, lock. Stale-data guard, warnings (negative net, missing inputs, tax mismatch), Excel export.
- **Employee portal**: own details, current pay structure, payslip history, print / save as PDF.
- **Reports**: monthly trend, payroll by branch, earnings and deductions summary, company cost (admin only). Print and Excel export.
- **Dashboard** for staff, **audit log** for administrators.
- **Security**: role-based permissions checked on every request, anti-forgery on every POST, lockout, HTTPS-only cookies, security headers, no caching of salary data.

## Documentation

| Document | For |
|---|---|
| [docs/DEPLOYMENT.md](docs/DEPLOYMENT.md) | Installing on a server (IIS or Windows service), first start, updates, rollback |
| [docs/BACKUP-AND-RESTORE.md](docs/BACKUP-AND-RESTORE.md) | Daily backup, restore, off-site copy, recovery drill |
| [docs/OPERATIONS.md](docs/OPERATIONS.md) | The monthly payroll cycle (English and Arabic), everyday tasks, troubleshooting |
| [docs/UAT-CHECKLIST.md](docs/UAT-CHECKLIST.md) | User acceptance test on a copy of real data, with sign-off |
| [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) | How it is built and why, for developers |

## Run it locally (development)

Requirements: .NET 8 SDK (the repo also builds with newer SDKs), SQL Server or SQL Server Express (default `.\SQLEXPRESS`).

```powershell
dotnet run --project src/HrPayroll.Web
```

In Development the database is created and migrated automatically, and a first administrator is created from
`src/HrPayroll.Web/appsettings.Development.json` (`admin@hrpayroll.local`). **That file holds a known password: it is for
development only and is never included in the published package.**
Change the connection string in `appsettings.json` if your SQL Server is not `.\SQLEXPRESS`.

Then open the **Employees > Import from Excel** page and load `Payroll_Setup.xlsx` to see real data.

## Tests

```powershell
dotnet test                      # 200 unit and integration tests, no setup needed
```

Coverage of what matters: business layer **97%** of lines (88% of branches), data layer **95%** (excluding generated migrations).
The web layer is covered end to end instead (below).

End-to-end scripts run the real application over HTTP against a **throwaway database** (`HrPayrollE2E`, created and dropped by the script;
your own database is never touched). They need Git Bash, `curl`, `sqlcmd`, SQL Server Express and port 5099 free:

```bash
bash tests/e2e/phase3.sh   # employees, branches, pay components, company share, Excel import   (82 checks)
bash tests/e2e/phase4.sh   # pay component configuration                                        (66)
bash tests/e2e/phase5.sh   # monthly variables and Excel                                         (78)
bash tests/e2e/phase6.sh   # payroll run, approval, lock                                         (87)
bash tests/e2e/phase7.sh   # employee self-service, isolation between employees                  (85)
bash tests/e2e/phase8.sh   # reports, dashboard, audit, security headers, deactivation           (139)
bash tests/e2e/production-smoke.sh   # the published package in Production over HTTPS          (52)
```

The scripts build into a temporary folder and stop only the server they started, so a copy of the app running in Visual Studio is not disturbed.
The tests include a **golden test** that evaluates the formulas of the original Excel payroll sheet and checks that the application
gives the same gross, insurance, deductions and net for all 12 employees (`PayrollGoldenTests`; it runs when the workbook is on the machine).

## Repository layout

```
src/HrPayroll.DAL    entities, DbContext, migrations, repositories, unit of work, seeding
src/HrPayroll.BLL    services (rules), payroll calculator, Excel import/export, DTOs
src/HrPayroll.Web    controllers, views, localization (ar/en), security, Program.cs
tests/HrPayroll.Tests   unit and integration tests
tests/e2e               end-to-end and production smoke scripts
deploy/                 publish script, database script, backup and restore scripts, config sample
docs/                   documentation
```

## Payroll rules (same as the Excel sheet)

- **Gross** = all earnings. **Deductions** = all deductions. **Net** = gross - deductions.
- **Social insurance** = round(insured salary x 11%, 2), rounding halves away from zero like Excel. The insured salary is not part of gross.
- A fixed pay value applies from its **effective date**; a month uses the value in effect on its **last day** (no proration).
- Employees hired after the end of the month get no payslip for it.
- A negative net is **flagged, never blocked**. (In the November 2026 sample data 11 of 12 employees are negative because of large loan deductions: that is what the Excel formulas give too.)
- Month status: **Open -> Calculated -> Approved -> Locked**. Employees see a month only once it is approved.

## Known limits

No proration of mid-month changes, no attendance or leave, no tax brackets (tax is a fixed amount per employee), no bank transfer files,
no e-mail (an administrator resets forgotten passwords), no server-generated PDF (the print page's *Save as PDF* is used).
