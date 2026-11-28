<#
.SYNOPSIS
  Full backup of the HR payroll database, verified, with simple retention. Safe to run from Task Scheduler.

.DESCRIPTION
  1. Writes a full backup (with page checksums) to the backup folder.
  2. Verifies the file with RESTORE VERIFYONLY (a backup that cannot be read back is worthless).
  3. Deletes this database's backups older than -KeepDays, but never the newest one.
  4. Appends one line per run to backup-hrpayroll.log in the same folder and exits non-zero on any failure,
     so Task Scheduler shows the run as failed.

  Run it ON the SQL Server machine: the .bak file is written by the SQL Server service, so the folder must be
  writable by that service. The default folder (SQL Server's own backup folder) always is.
  A backup that lives only on the same disk as the database is not a backup: copy the folder off the machine
  (see docs/BACKUP-AND-RESTORE.md).

.EXAMPLE
  powershell -NoProfile -ExecutionPolicy Bypass -File backup-hrpayroll.ps1

.EXAMPLE
  powershell -NoProfile -ExecutionPolicy Bypass -File backup-hrpayroll.ps1 -Folder "D:\HrBackups" -KeepDays 60
#>
param(
    [string]$Server = ".\SQLEXPRESS",
    [string]$Database = "HrPayroll",
    [string]$Folder = "",
    [int]$KeepDays = 30,
    [switch]$SkipVerify
)

$ErrorActionPreference = "Stop"

function Invoke-Sql([string]$query, [string]$db = "master") {
    # -b: a SQL error becomes a non-zero exit code. -C: trust the server certificate (typical for a local instance).
    $out = & sqlcmd -S $Server -d $db -E -C -b -h -1 -W -Q "SET NOCOUNT ON; $query" 2>&1
    if ($LASTEXITCODE -ne 0) { throw "sqlcmd failed: $($out -join ' ')" }
    return ($out | Out-String).Trim()
}

function Write-Log([string]$message, [string]$logFile) {
    $line = "{0:yyyy-MM-dd HH:mm:ss}  {1}" -f (Get-Date), $message
    Write-Host $line
    if ($logFile) { try { Add-Content -Path $logFile -Value $line } catch { } }
}

$logFile = $null
try {
    if (-not (Get-Command sqlcmd -ErrorAction SilentlyContinue)) { throw "sqlcmd was not found. Install the SQL Server command line utilities." }
    if ($Database -notmatch '^[A-Za-z0-9_\-\.]+$') { throw "Unexpected characters in the database name." }

    if ([string]::IsNullOrWhiteSpace($Folder)) {
        $Folder = Invoke-Sql "SELECT CAST(SERVERPROPERTY('InstanceDefaultBackupPath') AS NVARCHAR(500))"
    }
    if ([string]::IsNullOrWhiteSpace($Folder)) { throw "Could not determine a backup folder; pass -Folder." }
    if (-not (Test-Path -LiteralPath $Folder)) { New-Item -ItemType Directory -Path $Folder -Force | Out-Null }
    $logFile = Join-Path $Folder "backup-hrpayroll.log"

    $exists = Invoke-Sql "SELECT COUNT(*) FROM sys.databases WHERE name = N'$Database'"
    if ($exists -ne "1") { throw "Database '$Database' does not exist on $Server." }

    $stamp = Get-Date -Format "yyyyMMdd_HHmmss"
    $file = Join-Path $Folder "${Database}_$stamp.bak"
    $sqlFile = $file.Replace("'", "''")

    Write-Log "Backing up [$Database] on $Server to $file" $logFile
    Invoke-Sql "BACKUP DATABASE [$Database] TO DISK = N'$sqlFile' WITH FORMAT, INIT, CHECKSUM, NAME = N'$Database full $stamp'" | Out-Null

    if (-not $SkipVerify) {
        Invoke-Sql "RESTORE VERIFYONLY FROM DISK = N'$sqlFile' WITH CHECKSUM" | Out-Null
        Write-Log "Verified: the backup can be read back." $logFile
    }

    $size = (Get-Item -LiteralPath $file).Length
    Write-Log ("OK  {0}  ({1:N1} MB)" -f $file, ($size / 1MB)) $logFile

    # This script takes FULL backups only. A database in FULL recovery mode that is never log-backed-up keeps every
    # transaction in its log file forever, so the log grows until the disk is full. Tell the operator (it is not an error).
    $recovery = Invoke-Sql "SELECT recovery_model_desc FROM sys.databases WHERE name = N'$Database'"
    if ($recovery -eq "FULL") {
        Write-Log "WARNING: [$Database] is in FULL recovery mode but only full backups are taken, so its log file will keep growing. Run: ALTER DATABASE [$Database] SET RECOVERY SIMPLE;  (or add transaction-log backups if you need point-in-time recovery)." $logFile
    }

    # Retention: only this database's own files, only older than the limit, never the newest
    $cutoff = (Get-Date).AddDays(-$KeepDays)
    $all = Get-ChildItem -LiteralPath $Folder -Filter "${Database}_*.bak" | Sort-Object LastWriteTime -Descending
    $old = $all | Select-Object -Skip 1 | Where-Object { $_.LastWriteTime -lt $cutoff }
    foreach ($f in $old) {
        Remove-Item -LiteralPath $f.FullName -Force
        Write-Log "Removed old backup $($f.Name)" $logFile
    }
    exit 0
}
catch {
    Write-Log "FAILED: $($_.Exception.Message)" $logFile
    exit 1
}
