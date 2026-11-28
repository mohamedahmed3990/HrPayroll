<#
.SYNOPSIS
  Restores a backup made by backup-hrpayroll.ps1 into a database you name.

.DESCRIPTION
  Always pass the target database name explicitly. There is no default on purpose, so nobody restores over the
  live database by accident. An existing database is only replaced with -Replace.

  Typical uses
    - Test a backup, or build a UAT copy with real data:   -TargetDatabase HrPayrollUAT
    - Recover after a disaster (replace the live database):  -TargetDatabase HrPayroll -Replace
      (stop the web application first, then start it again afterwards)

.EXAMPLE
  powershell -NoProfile -ExecutionPolicy Bypass -File restore-hrpayroll.ps1 -BackupFile "C:\...\HrPayroll_20261127_020000.bak" -TargetDatabase HrPayrollUAT
#>
param(
    [Parameter(Mandatory = $true)][string]$BackupFile,
    [Parameter(Mandatory = $true)][string]$TargetDatabase,
    [string]$Server = ".\SQLEXPRESS",
    [switch]$Replace
)

$ErrorActionPreference = "Stop"

function Invoke-Sql([string]$query, [string]$db = "master", [string]$separator = " ") {
    $out = & sqlcmd -S $Server -d $db -E -C -b -h -1 -W -s $separator -Q "SET NOCOUNT ON; $query" 2>&1
    if ($LASTEXITCODE -ne 0) { throw "sqlcmd failed: $($out -join ' ')" }
    return ($out | Out-String).Trim()
}

try {
    if ($TargetDatabase -notmatch '^[A-Za-z0-9_\-\.]+$') { throw "Unexpected characters in the target database name." }
    if (-not (Test-Path -LiteralPath $BackupFile)) { throw "Backup file not found: $BackupFile" }
    $sqlFile = (Resolve-Path -LiteralPath $BackupFile).Path.Replace("'", "''")

    $exists = (Invoke-Sql "SELECT COUNT(*) FROM sys.databases WHERE name = N'$TargetDatabase'") -eq "1"
    if ($exists -and -not $Replace) {
        throw "Database '$TargetDatabase' already exists. Choose another name, or add -Replace to overwrite it (this destroys its current data)."
    }

    Invoke-Sql "RESTORE VERIFYONLY FROM DISK = N'$sqlFile' WITH CHECKSUM" | Out-Null
    Write-Host "Backup file verified."

    # Logical file names stored in the backup, and where this instance keeps data files
    # Columns are separated by "|" because the physical path in the list contains spaces (C:\Program Files\...).
    # Column 1 = LogicalName, column 3 = Type (D = data, L = log).
    $list = Invoke-Sql "RESTORE FILELISTONLY FROM DISK = N'$sqlFile'" "master" "|"
    $files = @()
    foreach ($line in ($list -split "`r?`n")) {
        $cols = $line -split '\|'
        if ($cols.Count -ge 3 -and ($cols[2].Trim() -eq 'D' -or $cols[2].Trim() -eq 'L')) { $files += [pscustomobject]@{ Name = $cols[0].Trim(); Type = $cols[2].Trim() } }
    }
    $data = $files | Where-Object { $_.Type -eq 'D' } | Select-Object -First 1
    $log = $files | Where-Object { $_.Type -eq 'L' } | Select-Object -First 1
    if (-not $data -or -not $log) { throw "Could not read the file list of the backup." }

    $dataDir = (Invoke-Sql "SELECT CAST(SERVERPROPERTY('InstanceDefaultDataPath') AS NVARCHAR(500))").TrimEnd('\')
    $logDir = (Invoke-Sql "SELECT CAST(SERVERPROPERTY('InstanceDefaultLogPath') AS NVARCHAR(500))").TrimEnd('\')
    $mdf = "$dataDir\$TargetDatabase.mdf".Replace("'", "''")
    $ldf = "$logDir\${TargetDatabase}_log.ldf".Replace("'", "''")

    if ($exists) {
        Write-Host "Replacing existing database [$TargetDatabase] ..."
        Invoke-Sql "ALTER DATABASE [$TargetDatabase] SET SINGLE_USER WITH ROLLBACK IMMEDIATE" | Out-Null   # disconnect everyone
    }
    $replaceClause = if ($Replace) { ", REPLACE" } else { "" }
    Invoke-Sql ("RESTORE DATABASE [$TargetDatabase] FROM DISK = N'$sqlFile' WITH MOVE N'{0}' TO N'$mdf', MOVE N'{1}' TO N'$ldf', CHECKSUM, STATS = 25$replaceClause" -f $data.Name.Replace("'", "''"), $log.Name.Replace("'", "''")) | Out-Null
    Invoke-Sql "ALTER DATABASE [$TargetDatabase] SET MULTI_USER" | Out-Null

    $tables = Invoke-Sql "SELECT COUNT(*) FROM sys.tables" $TargetDatabase
    Write-Host "Restored into [$TargetDatabase] ($tables tables)."
    exit 0
}
catch {
    Write-Host "FAILED: $($_.Exception.Message)"
    exit 1
}
