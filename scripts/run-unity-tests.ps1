<#
.SYNOPSIS
    Runs the LocSuite I2 Migrator EditMode test suite in Unity batchmode
    across one or more Unity 6 Editor versions.

.DESCRIPTION
    For each requested Unity version this script:
      1. Points TestProject/ProjectSettings/ProjectVersion.txt at that version
         (the original file content is restored afterwards, even on failure).
      2. Launches Unity.exe with -batchmode -nographics -runTests -testPlatform EditMode
         (no -quit: -runTests already exits when finished).
      3. Parses the NUnit XML results and scans the Editor log for compiler
         errors and for warnings/errors referencing this package.
      4. Prints a per-version summary table.

    The script exits non-zero if any Unity run fails, produces no tests,
    reports failed tests, emits compiler errors, or emits package warnings.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File scripts/run-unity-tests.ps1

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File scripts/run-unity-tests.ps1 -UnityVersions 6000.3.11f1 -TestFilter AssemblyGuardTests
#>
[CmdletBinding()]
param(
    [string[]]$UnityVersions = @("6000.3.11f1", "6000.6.8f1"),
    [string]$TestFilter = "",
    [string]$ResultsDir = "TestProject/TestResults",
    [switch]$FailOnAnyWarning
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

if ($UnityVersions.Count -eq 0) {
    throw "No Unity versions specified. Pass -UnityVersions."
}

$repoRoot = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot "..")).Path
$projectPath = Join-Path $repoRoot "TestProject"
$projectVersionPath = Join-Path $projectPath "ProjectSettings\ProjectVersion.txt"

if ([System.IO.Path]::IsPathRooted($ResultsDir)) {
    $resultsDirFull = $ResultsDir
} else {
    $resultsDirFull = Join-Path $repoRoot $ResultsDir
}

# Back up ProjectVersion.txt so the multi-version loop leaves it untouched.
$hadProjectVersionFile = Test-Path -LiteralPath $projectVersionPath
$originalProjectVersion = $null
if ($hadProjectVersionFile) {
    $originalProjectVersion = [System.IO.File]::ReadAllText($projectVersionPath)
}

function Get-XmlAttributeAsInt {
    param($Node, [string]$Name)
    if ($null -eq $Node) { return 0 }
    $attr = $Node.Attributes[$Name]
    if ($null -eq $attr) { return 0 }
    $value = 0
    [void][int]::TryParse($attr.Value, [ref]$value)
    return $value
}

function Get-DedupedLineCount {
    param([string[]]$Lines)
    $set = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)
    foreach ($line in $Lines) {
        if ($null -ne $line) { [void]$set.Add($line) }
    }
    return $set.Count
}

$summaryRows = New-Object System.Collections.Generic.List[object]
$overallFailed = $false

try {
    New-Item -ItemType Directory -Force -Path $resultsDirFull | Out-Null

    foreach ($version in $UnityVersions) {
        $unityExe = "C:\Program Files\Unity\Hub\Editor\$version\Editor\Unity.exe"
        if (-not (Test-Path -LiteralPath $unityExe)) {
            throw "Unity Editor '$version' not found at '$unityExe'. Install it via Unity Hub or adjust -UnityVersions."
        }

        $xmlPath = Join-Path $resultsDirFull "EditMode-$version.xml"
        $logPath = Join-Path $resultsDirFull "unity-$version.log"
        foreach ($stale in @($xmlPath, $logPath)) {
            if (Test-Path -LiteralPath $stale) { Remove-Item -LiteralPath $stale -Force }
        }

        # Pin the test project to this Unity version (restored in finally).
        [System.IO.File]::WriteAllText($projectVersionPath, "m_EditorVersion: $version`n")

        $unityArgs = "-batchmode -nographics -projectPath `"$projectPath`" -runTests -testPlatform EditMode -testResults `"$xmlPath`" -logFile `"$logPath`""
        if ($TestFilter -ne "") {
            $unityArgs += " -testFilter `"$TestFilter`""
        }

        Write-Host ""
        Write-Host "=== Unity $version : EditMode tests ===" -ForegroundColor Cyan
        Write-Host "    Unity:   $unityExe"
        Write-Host "    Project: $projectPath"
        Write-Host "    Results: $xmlPath"

        $process = Start-Process -FilePath $unityExe -ArgumentList $unityArgs -Wait -PassThru -NoNewWindow
        $exitCode = $process.ExitCode
        Write-Host "    Exit code: $exitCode"

        # --- Parse NUnit XML results ---
        $xmlMissing = $false
        $total = 0
        $passed = 0
        $failedCount = 0
        $skipped = 0
        $inconclusive = 0
        $runResult = ""
        $failedTestDetails = New-Object System.Collections.Generic.List[string]

        if (Test-Path -LiteralPath $xmlPath) {
            try {
                [xml]$xml = Get-Content -LiteralPath $xmlPath -Raw -Encoding UTF8
                $testRun = $xml.SelectSingleNode("/test-run")
                if ($null -eq $testRun) {
                    $xmlMissing = $true
                } else {
                    $total = Get-XmlAttributeAsInt -Node $testRun -Name "total"
                    $passed = Get-XmlAttributeAsInt -Node $testRun -Name "passed"
                    $failedCount = Get-XmlAttributeAsInt -Node $testRun -Name "failed"
                    $skipped = Get-XmlAttributeAsInt -Node $testRun -Name "skipped"
                    $inconclusive = Get-XmlAttributeAsInt -Node $testRun -Name "inconclusive"
                    $runResult = $testRun.GetAttribute("result")
                    if ($runResult -eq "") { $runResult = "Unknown" }

                    $failedNodes = $xml.SelectNodes("//*[local-name()='test-case' and @result='Failed']")
                    foreach ($failedNode in $failedNodes) {
                        $name = $failedNode.GetAttribute("fullname")
                        if ($name -eq "") { $name = $failedNode.GetAttribute("name") }
                        $message = ""
                        $messageNode = $failedNode.SelectSingleNode("./*[local-name()='failure']/*[local-name()='message']")
                        if ($null -ne $messageNode) {
                            $message = ($messageNode.InnerText -replace "\s+", " ").Trim()
                        }
                        $failedTestDetails.Add($name + " :: " + $message)
                    }
                }
            } catch {
                $xmlMissing = $true
                Write-Warning "Could not parse test results XML '$xmlPath': $($_.Exception.Message)"
            }
        } else {
            $xmlMissing = $true
        }

        # --- Scan the Editor log for diagnostics ---
        $compilerErrorLines = New-Object System.Collections.Generic.List[string]
        $compilerWarningLines = New-Object System.Collections.Generic.List[string]
        $genericErrorLines = New-Object System.Collections.Generic.List[string]
        $genericWarningLines = New-Object System.Collections.Generic.List[string]

        if (Test-Path -LiteralPath $logPath) {
            foreach ($match in @(Select-String -LiteralPath $logPath -Pattern 'error CS\d+')) {
                $compilerErrorLines.Add($match.Line)
            }
            foreach ($match in @(Select-String -LiteralPath $logPath -Pattern 'warning CS\d+')) {
                $compilerWarningLines.Add($match.Line)
            }
            foreach ($match in @(Select-String -LiteralPath $logPath -Pattern 'error:')) {
                $genericErrorLines.Add($match.Line)
            }
            foreach ($match in @(Select-String -LiteralPath $logPath -Pattern 'warning:')) {
                $genericWarningLines.Add($match.Line)
            }
        } else {
            Write-Warning "Unity log file not found: $logPath"
        }

        $packagePattern = 'dev\.janbures\.locsuite\.i2-migrator|LocSuite\.I2Migrator'
        $allDiagnosticLines = @($compilerErrorLines) + @($compilerWarningLines) +
                              @($genericErrorLines) + @($genericWarningLines)
        $packageErrorLines = @($allDiagnosticLines | Where-Object { $_ -match 'error' -and $_ -match $packagePattern })
        $packageWarningLines = @($allDiagnosticLines | Where-Object { $_ -match 'warning' -and $_ -match $packagePattern })

        $compilerErrorCount = Get-DedupedLineCount -Lines (@($compilerErrorLines) + $packageErrorLines)
        $packageWarningCount = Get-DedupedLineCount -Lines $packageWarningLines
        $anyWarningCount = Get-DedupedLineCount -Lines (@($compilerWarningLines) + @($genericWarningLines) + $packageWarningLines)

        # --- Evaluate pass/fail ---
        $status = "PASS"
        $reasons = New-Object System.Collections.Generic.List[string]
        if ($exitCode -ne 0) { $reasons.Add("Unity exit code $exitCode") }
        if ($xmlMissing) { $reasons.Add("missing or unparseable test results XML") }
        if (-not $xmlMissing -and $total -eq 0) { $reasons.Add("no tests ran (total = 0)") }
        if ($failedCount -gt 0) { $reasons.Add("$failedCount failed test(s)") }
        if ($compilerErrorCount -gt 0) { $reasons.Add("$compilerErrorCount compiler error(s) in log") }
        if ($packageWarningCount -gt 0) { $reasons.Add("$packageWarningCount package warning/error line(s) in log") }
        if ($FailOnAnyWarning -and $anyWarningCount -gt 0) { $reasons.Add("$anyWarningCount warning line(s) in log (-FailOnAnyWarning)") }

        if ($reasons.Count -gt 0) {
            $status = "FAIL"
            $overallFailed = $true
        }

        foreach ($detail in $failedTestDetails) {
            Write-Host "    FAILED TEST: $detail" -ForegroundColor Red
        }
        if ($reasons.Count -gt 0) {
            foreach ($reason in $reasons) {
                Write-Host "    - $reason" -ForegroundColor Yellow
            }
        } else {
            Write-Host "    Result: $runResult | $passed passed, $failedCount failed, $skipped skipped, $inconclusive inconclusive (total $total)" -ForegroundColor Green
        }

        $summaryRows.Add([pscustomobject]@{
            UnityVersion    = $version
            ExitCode        = $exitCode
            Total           = $total
            Passed          = $passed
            Failed          = $failedCount
            Skipped         = $skipped
            PackageWarnings = $packageWarningCount
            CompilerErrors  = $compilerErrorCount
            Status          = $status
        })
    }
} finally {
    # Always restore the original ProjectVersion.txt.
    if ($hadProjectVersionFile) {
        [System.IO.File]::WriteAllText($projectVersionPath, $originalProjectVersion)
    } elseif (Test-Path -LiteralPath $projectVersionPath) {
        Remove-Item -LiteralPath $projectVersionPath -Force
    }
}

Write-Host ""
Write-Host "=== Test summary ===" -ForegroundColor Cyan
$summaryRows | Format-Table -AutoSize | Out-Host

if ($overallFailed) {
    Write-Host "RESULT: FAILED" -ForegroundColor Red
    exit 1
}

Write-Host "RESULT: PASSED" -ForegroundColor Green
exit 0
