# Backup and restore

Payroll data cannot be re-created from memory. This page sets up a daily backup, a copy off the machine, and shows how to
restore. **A backup you have never restored is a hope, not a backup: do the recovery drill (section 5) once, now.**

All scripts are in `deploy\` and were tested against a real database: backup with verification, restore into a new name,
restore over a damaged database while a session was connected, retention, and failure exit codes.

## 1. What gets backed up and how often

| | Recommendation |
|---|---|
| What | The `HrPayroll` database (everything: employees, pay, payslips, users, audit log). The application files are re-creatable from the package; keep your `appsettings.Production.json` somewhere safe too |
| Daily | Full backup at night (script below), kept 30 days |
| Extra | Take a backup **by hand right before** approving or locking a month and before any software update (takes seconds) |
| Month end | After **Lock**, copy that day's backup into an archive folder and keep it for the legal retention period (check your own rules; payroll records are usually kept for years) |
| Recovery point | Up to 24 hours of entries can be lost in a disaster (restore gives the state of the last backup). If that is too much, add transaction-log backups (needs FULL recovery; ask your DBA) |
| Recovery time | A restore of this database takes under a minute; the rest is reinstalling the package (section 6 of DEPLOYMENT.md) |

## 2. The backup script

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File deploy\backup-hrpayroll.ps1
```

| Option | Default | |
|---|---|---|
| `-Server` | `.\SQLEXPRESS` | |
| `-Database` | `HrPayroll` | |
| `-Folder` | SQL Server's own backup folder | Must be writable by the **SQL Server service** (the file is written by SQL Server, not by you) |
| `-KeepDays` | `30` | Older backups of this database are deleted, **never the newest** |

What it does: full backup with checksums, then **verifies** the file can be read back (`RESTORE VERIFYONLY`), applies retention, and appends to
`backup-hrpayroll.log` in the backup folder. It exits **non-zero on any failure** so the scheduler shows it as failed. It also warns in the log if the database is in FULL recovery mode
(only full backups are taken, so the transaction log would grow without limit: set `ALTER DATABASE HrPayroll SET RECOVERY SIMPLE;`).

Run it **on the SQL Server machine**. The account that runs it needs permission to back up the database (membership of `db_backupoperator`, or `sysadmin`).

## 3. Schedule it (every night at 02:00)

```powershell
schtasks /Create /TN "HrPayroll Backup" /SC DAILY /ST 02:00 /RU "DOMAIN\svc-backup" /RP * /RL HIGHEST ^
  /TR "powershell.exe -NoProfile -ExecutionPolicy Bypass -File C:\HrPayroll\deploy\backup-hrpayroll.ps1"
```

Use the account you granted backup rights to. Afterwards: *Task Scheduler > HrPayroll Backup > Run*, then check **Last Run Result = 0x0** and that a `.bak` file and a log line appeared.
Look at the log (or the task's *Last Run Result*) every week. A silent, failing backup is the usual way these projects lose data.

## 4. Copy it off the machine

A backup on the same disk as the database is lost together with it (disk failure, ransomware, fire). Add a second step to the same task, or a second task at 03:00:

```powershell
robocopy "C:\Program Files\Microsoft SQL Server\MSSQL16.SQLEXPRESS\MSSQL\Backup" "\\nas\hr-backups" HrPayroll_*.bak /XO /R:2 /W:5
```

(`/XO` copies only newer files; it does not delete anything on the destination.) Keep at least one copy **offline or on another site**, and encrypt it if it leaves your premises: these files hold every salary.
Only the people who may see salary data should be able to read the backup folders.

## 5. Restore, and the recovery drill

```powershell
# a) Test a backup, or build a copy for acceptance testing: restore under a NEW name (the live database is untouched)
powershell -NoProfile -ExecutionPolicy Bypass -File deploy\restore-hrpayroll.ps1 `
   -BackupFile "C:\...\Backup\HrPayroll_20261127_020000.bak" -TargetDatabase HrPayrollUAT

# b) Real recovery: replace the live database (stop the website first, start it afterwards)
powershell -NoProfile -ExecutionPolicy Bypass -File deploy\restore-hrpayroll.ps1 `
   -BackupFile "C:\...\Backup\HrPayroll_20261127_020000.bak" -TargetDatabase HrPayroll -Replace
```

Safety built in: the target name is **mandatory** (no default, so nobody restores over production by habit); an existing database is replaced only with `-Replace`;
the backup is verified before anything is touched; connections to the target are dropped when replacing.

**Recovery drill (do it once, then once a year):**
1. Run (a) with a recent backup into `HrPayrollDrill`.
2. Point a test copy of the site at it (or query it) and check the employee count and the latest month's totals against the live system.
3. Drop it: `DROP DATABASE HrPayrollDrill;`
4. Write down how long it took and who did it.

## 6. After a disaster: order of work

1. Stop the website. Do not "fix" things in the live database first.
2. Restore the newest good backup (b above).
3. Start the website, sign in, check the latest month's status and totals.
4. Work out what was entered after the backup (the month's monthly variables, approvals) and re-enter it. The audit log in the restored database tells you where it stops.
5. Find out why it happened, and take a fresh backup before continuing.
