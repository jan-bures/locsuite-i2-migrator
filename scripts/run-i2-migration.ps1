<#
.SYNOPSIS
    Runs the LocSuite I2 -> Unity Localization migration in Unity batchmode.

.DESCRIPTION
    Launches Unity.exe with -batchmode -executeMethod
    LocSuite.I2Migrator.Editor.Batch.I2MigratorCli.RunFromCommandLine and forwards
    the migration flags as --* arguments. The CLI always previews with a dry run
    first; pass -Mode execute to apply the migration.

    Unity's exit code is returned unchanged: 0 = success, 1 = failure,
    2 = success but action-required manual review items remain (with
    -FailOnReview).

    -Sources accepts a PowerShell array or a single comma/semicolon delimited
    string, so both of these forms work:

        -Sources @("Assets/I2/source1.csv", "Assets/I2/source2.asset")
        -Sources "Assets/I2/source1.csv,Assets/I2/source2.asset"

    NOTE: do not use Start-Process -Wait here. In Windows PowerShell 5.1 -Wait
    also waits for descendant processes, and Unity leaves its Roslyn
    VBCSCompiler server (dotnet.exe) running after exit, which would hang the
    script forever. Process.WaitForExit() waits for Unity.exe only.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File scripts/run-i2-migration.ps1 -Sources "Assets/I2/Terms.csv"

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File scripts/run-i2-migration.ps1 -Sources "Assets/I2/Terms.csv" -Mode execute -ReportDir "Reports/Migration"
#>
[CmdletBinding()]
param(
    [string]$UnityVersion = "6000.3.11f1",
    [string]$UnityExe = "",
    [string]$ProjectPath = "TestProject",
    [object[]]$Sources = @(),
    [ValidateSet("dry-run", "execute")][string]$Mode = "dry-run",
    [string]$OutputDir = "",
    [string]$ReportDir = "",
    [ValidateSet("single", "prefix", "regex")][string]$Split = "",
    [string]$DefaultTable = "",
    [string]$CustomRegex = "",
    [string[]]$LocaleMaps = @(),
    [switch]$RemoveI2Components,
    [switch]$NoSmartStrings,
    [switch]$OverwriteExisting,
    [switch]$IncludeDisabledLanguages,
    [switch]$NoScanScenes,
    [switch]$NoScanScripts,
    [string[]]$AssetRoots = @(),
    [string[]]$ExplicitAssets = @(),
    [string[]]$ExplicitScripts = @(),
    [switch]$FailOnReview,
    [string]$LogPath = "",
    [bool]$NoGraphics = $true
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

$repoRoot = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot "..")).Path

# Flatten comma/semicolon delimited entries so both in-shell arrays and
# `powershell -File ... -Sources "a,b"` (which binds as one element) produce
# the same source list.
$normalizedSources = New-Object System.Collections.Generic.List[string]
foreach ($entry in @($Sources)) {
    if ($null -eq $entry) { continue }
    foreach ($piece in ($entry -split '[,;]')) {
        $trimmed = $piece.Trim()
        if ($trimmed -ne "") {
            $normalizedSources.Add($trimmed)
        }
    }
}
$Sources = $normalizedSources.ToArray()

if ($Sources.Count -eq 0) {
    throw "No I2 sources specified. Pass -Sources (e.g. -Sources `"Assets/I2/Terms.csv`")."
}

function Resolve-UnityEditorExe {
    param([Parameter(Mandatory = $true)][string]$Version)

    $candidates = New-Object System.Collections.Generic.List[string]
    if (-not [string]::IsNullOrWhiteSpace($env:UNITY_EDITORS_DIR)) {
        $candidates.Add((Join-Path $env:UNITY_EDITORS_DIR "$Version\Editor\Unity.exe"))
    }
    $candidates.Add("C:\Program Files\Unity\Hub\Editor\$Version\Editor\Unity.exe")
    $candidates.Add("D:\Unity\Editors\$Version\Editor\Unity.exe")

    foreach ($candidate in $candidates) {
        if (Test-Path -LiteralPath $candidate) {
            return $candidate
        }
    }

    return $candidates[0]
}

if ($UnityExe -eq "") {
    $UnityExe = Resolve-UnityEditorExe -Version $UnityVersion
}
if (-not (Test-Path -LiteralPath $UnityExe)) {
    throw "Unity Editor '$UnityVersion' not found at '$UnityExe'. Pass -UnityExe or adjust -UnityVersion."
}

if ([System.IO.Path]::IsPathRooted($ProjectPath)) {
    $projectFull = $ProjectPath
} else {
    $projectFull = Join-Path $repoRoot $ProjectPath
}
if (-not (Test-Path -LiteralPath $projectFull)) {
    throw "Unity project path '$projectFull' does not exist. Pass -ProjectPath."
}

if ($LogPath -eq "") {
    $logDirectory = Join-Path $projectFull "TestResults"
    New-Item -ItemType Directory -Force -Path $logDirectory | Out-Null
    $LogPath = Join-Path $logDirectory ("i2-migration-" + (Get-Date -Format "yyyyMMdd-HHmmss") + ".log")
} elseif (-not [System.IO.Path]::IsPathRooted($LogPath)) {
    $LogPath = Join-Path $repoRoot $LogPath
}

# Exact Win32 CommandLineToArgvW quoting: double backslashes before embedded
# quotes and double trailing backslashes before the closing quote.
function Format-Win32Arg {
    param([AllowEmptyString()][string]$Value)

    if ($null -eq $Value) {
        return '""'
    }

    $escaped = [regex]::Replace($Value, '(\\*)"', '$1$1\"')
    $escaped = [regex]::Replace($escaped, '(\\*)$', '$1$1')
    return '"' + $escaped + '"'
}

$cliArgs = New-Object System.Collections.Generic.List[string]
foreach ($source in $Sources) {
    $cliArgs.Add("--source " + (Format-Win32Arg $source))
}
$cliArgs.Add("--mode " + (Format-Win32Arg $Mode))
if ($OutputDir -ne "") { $cliArgs.Add("--output-dir " + (Format-Win32Arg $OutputDir)) }
if ($ReportDir -ne "") { $cliArgs.Add("--report-dir " + (Format-Win32Arg $ReportDir)) }
if ($Split -ne "") { $cliArgs.Add("--split " + (Format-Win32Arg $Split)) }
if ($DefaultTable -ne "") { $cliArgs.Add("--default-table " + (Format-Win32Arg $DefaultTable)) }
if ($CustomRegex -ne "") { $cliArgs.Add("--custom-regex " + (Format-Win32Arg $CustomRegex)) }
foreach ($map in @($LocaleMaps)) {
    if ($null -ne $map -and $map.Trim() -ne "") {
        $cliArgs.Add("--locale-map " + (Format-Win32Arg $map.Trim()))
    }
}
if ($RemoveI2Components) { $cliArgs.Add("--remove-i2-components") }
if ($NoSmartStrings) { $cliArgs.Add("--no-smart-strings") }
if ($OverwriteExisting) { $cliArgs.Add("--overwrite-existing") }
if ($IncludeDisabledLanguages) { $cliArgs.Add("--include-disabled-languages") }
if ($NoScanScenes) { $cliArgs.Add("--no-scan-scenes") }
if ($NoScanScripts) { $cliArgs.Add("--no-scan-scripts") }
foreach ($root in @($AssetRoots)) {
    if ($null -ne $root -and $root.Trim() -ne "") {
        $cliArgs.Add("--asset-root " + (Format-Win32Arg $root.Trim()))
    }
}
foreach ($asset in @($ExplicitAssets)) {
    if ($null -ne $asset -and $asset.Trim() -ne "") {
        $cliArgs.Add("--explicit-asset " + (Format-Win32Arg $asset.Trim()))
    }
}
foreach ($script in @($ExplicitScripts)) {
    if ($null -ne $script -and $script.Trim() -ne "") {
        $cliArgs.Add("--explicit-script " + (Format-Win32Arg $script.Trim()))
    }
}
if ($FailOnReview) { $cliArgs.Add("--fail-on-review") }

$unityArgs = "-batchmode"
if ($NoGraphics) { $unityArgs += " -nographics" }
$unityArgs += " -quit"
$unityArgs += " -projectPath " + (Format-Win32Arg $projectFull)
$unityArgs += " -executeMethod LocSuite.I2Migrator.Editor.Batch.I2MigratorCli.RunFromCommandLine"
$unityArgs += " -logFile " + (Format-Win32Arg $LogPath)
$unityArgs += " " + ($cliArgs -join " ")

Write-Host "=== I2 migration: $Mode ===" -ForegroundColor Cyan
Write-Host "    Unity:   $UnityExe"
Write-Host "    Project: $projectFull"
Write-Host "    Sources: $($Sources -join ', ')"
Write-Host "    Log:     $LogPath"

# NOTE: do not use Start-Process -Wait here. In Windows PowerShell 5.1 -Wait
# also waits for descendant processes, and Unity leaves its Roslyn
# VBCSCompiler server (dotnet.exe) running after exit, which would hang the
# script forever. Process.WaitForExit() waits for Unity.exe only.
# -NoNewWindow is also avoided: in PS 5.1 it yields a Process object whose
# ExitCode stays null after exit. Unity runs -batchmode -nographics, so no
# window is created either way.
$process = Start-Process -FilePath $UnityExe -ArgumentList $unityArgs -PassThru
$process.WaitForExit()
$exitCode = $process.ExitCode
Write-Host "    Unity exit code: $exitCode"

# Surface the CLI's own output lines and any Unity errors from the log.
if (Test-Path -LiteralPath $LogPath) {
    $cliLines = @(Select-String -LiteralPath $LogPath -Pattern '\[LocSuite\.I2Migrator\]' |
        ForEach-Object { $_.Line } | Select-Object -Last 40)
    if ($cliLines.Count -gt 0) {
        Write-Host "    --- CLI output (tail) ---" -ForegroundColor DarkGray
        foreach ($line in $cliLines) { Write-Host "    $line" }
    }

    $errorLines = @(Select-String -LiteralPath $LogPath -Pattern 'error:|error CS|Exception' |
        Select-Object -Last 20)
    if ($errorLines.Count -gt 0) {
        Write-Host "    --- Log errors (tail) ---" -ForegroundColor Yellow
        foreach ($match in $errorLines) { Write-Host "    $($match.Line)" -ForegroundColor Yellow }
    }
} else {
    Write-Warning "Unity log file not found at '$LogPath'."
}

switch ($exitCode) {
    0 { Write-Host "RESULT: migration finished (exit 0)" -ForegroundColor Green }
    1 { Write-Host "RESULT: migration failed (exit 1)" -ForegroundColor Red }
    2 { Write-Host "RESULT: migration finished with action-required review items (exit 2)" -ForegroundColor Yellow }
    default { Write-Host "RESULT: unexpected Unity exit code $exitCode" -ForegroundColor Red }
}

exit $exitCode
