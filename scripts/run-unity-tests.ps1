<#
.SYNOPSIS
    Runs the LocSuite I2 Migrator EditMode test suite in Unity batchmode
    across one or more Unity 6 Editor versions.

.DESCRIPTION
    For each requested Unity version this script:
      1. Resolves Unity.exe from Unity Hub or D:\Unity\Editors (or $env:UNITY_EDITORS_DIR).
      2. If -UseDisposableProject is specified OR the target major.minor version
         differs from TestProject/ProjectSettings/ProjectVersion.txt (for example
         running 6000.0.85f2 or 6000.6.8f1 against a 6000.3.11f1 root project),
         creates a clean disposable project outside the repository without
         modifying TestProject/ProjectSettings/ProjectVersion.txt.
         Otherwise runs against TestProject cleanly.
      3. Launches Unity.exe with -batchmode -nographics -runTests -testPlatform EditMode
         (no -quit: -runTests already exits when finished).
      4. Parses NUnit XML results and scans the Editor log for compiler errors,
         compiler warnings, generic error:/warning: lines, Debug.LogError /
         LogException / LogAssertion, and Debug.LogWarning / Logger.LogWarning
         occurrences (tracking direct LocSuite.I2Migrator package warnings
         separately from upstream package warnings).
      5. Prints a per-version summary table and fails unless all checks pass.

    A run passes by default only when:
      - Unity exits 0
      - NUnit XML reports Passed with > 0 passed, 0 failed, and clean package suite
      - Editor log is present and readable
      - CompilerErrors = 0, CompilerWarnings = 0, PackageWarnings = 0

    Pass -FailOnAnyWarning to ALSO fail on any upstream Unity LogWarning
    or generic warning: line anywhere in the Editor log.

    Use -EvaluateOnly with -XmlPath/-LogPath/-UnityExitCode to push a saved
    NUnit XML + Editor log pair through the same pass/fail gate without
    launching Unity (used by the gate self-checks).

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File scripts/run-unity-tests.ps1

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File scripts/run-unity-tests.ps1 -UnityVersions "6000.0.85f2,6000.3.11f1,6000.6.8f1"

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File scripts/run-unity-tests.ps1 -UnityVersions 6000.3.11f1 -TestFilter AssemblyGuardTests
#>
[CmdletBinding()]
param(
    [string[]]$UnityVersions = @("6000.0.85f2", "6000.3.11f1", "6000.6.8f1"),
    [string]$TestFilter = "",
    [string]$ResultsDir = "TestProject/TestResults",
    [switch]$FailOnAnyWarning,
    [switch]$UseDisposableProject,
    [switch]$EvaluateOnly,
    [string]$XmlPath = "",
    [string]$LogPath = "",
    [int]$UnityExitCode = 0
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

# Flatten comma/semicolon delimited entries so both in-shell arrays and
# `powershell -File ... -UnityVersions "a,b"` (which binds as one element)
# produce the same version list.
$normalizedVersions = New-Object System.Collections.Generic.List[string]
foreach ($entry in @($UnityVersions)) {
    if ($null -eq $entry) { continue }
    foreach ($piece in ($entry -split '[,;]')) {
        $trimmed = $piece.Trim()
        if ($trimmed -ne "") {
            $normalizedVersions.Add($trimmed)
        }
    }
}
$UnityVersions = $normalizedVersions.ToArray()

if ($UnityVersions.Count -eq 0) {
    throw "No Unity versions specified. Pass -UnityVersions (e.g. -UnityVersions `"6000.0.85f2,6000.3.11f1,6000.6.8f1`")."
}

$repoRoot = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot "..")).Path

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

    throw "Unity Editor '$Version' not found. Checked: $($candidates -join '; '). Install it or adjust -UnityVersions."
}

function Get-MajorMinorVersion {
    param([string]$Version)
    if ($Version -match '^(\d+\.\d+)') {
        return $Matches[1]
    }
    return $Version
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
        if (-not [string]::IsNullOrWhiteSpace($line)) { [void]$set.Add($line.Trim()) }
    }
    return $set.Count
}

function Read-LogLinesShared {
    param([Parameter(Mandatory = $true)][string]$Path)

    $lastEx = $null
    for ($attempt = 0; $attempt -lt 15; $attempt++) {
        try {
            $fs = New-Object System.IO.FileStream($Path, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::ReadWrite)
            try {
                $sr = New-Object System.IO.StreamReader($fs, [System.Text.Encoding]::UTF8, $true)
                try {
                    $list = New-Object System.Collections.Generic.List[string]
                    while (-not $sr.EndOfStream) {
                        $list.Add($sr.ReadLine())
                    }
                    return ,$list.ToArray()
                } finally {
                    $sr.Dispose()
                }
            } finally {
                $fs.Dispose()
            }
        } catch {
            $lastEx = $_
            Start-Sleep -Milliseconds 200
        }
    }
    throw $lastEx
}

function New-DisposableTestProject {
    param(
        [Parameter(Mandatory = $true)][string]$RepoRoot,
        [Parameter(Mandatory = $true)][string]$BaseProjectPath,
        [Parameter(Mandatory = $true)][string]$UnityVersion
    )

    $tmpBase = "D:\Projects\.t3\tmp"
    if (-not (Test-Path -LiteralPath (Split-Path -Parent $tmpBase))) {
        $tmpBase = [System.IO.Path]::GetTempPath()
    }
    $guid = [Guid]::NewGuid().ToString("N").Substring(0, 12)
    $disposableRoot = Join-Path $tmpBase "locsuite-editmode-$UnityVersion-$guid"

    New-Item -ItemType Directory -Force -Path $disposableRoot | Out-Null
    Copy-Item -LiteralPath (Join-Path $BaseProjectPath "Assets") -Destination (Join-Path $disposableRoot "Assets") -Recurse -Force

    New-Item -ItemType Directory -Force -Path (Join-Path $disposableRoot "Packages") | Out-Null
    $baseManifestPath = Join-Path $BaseProjectPath "Packages\manifest.json"
    $manifestRaw = [System.IO.File]::ReadAllText($baseManifestPath)
    $pkgFullForward = (Join-Path $RepoRoot "Packages\dev.janbures.locsuite.i2-migrator").Replace('\', '/')
    $rewrittenManifest = $manifestRaw.Replace("file:../../Packages/dev.janbures.locsuite.i2-migrator", "file:$pkgFullForward")
    $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
    [System.IO.File]::WriteAllText((Join-Path $disposableRoot "Packages\manifest.json"), $rewrittenManifest, $utf8NoBom)

    New-Item -ItemType Directory -Force -Path (Join-Path $disposableRoot "ProjectSettings") | Out-Null
    [System.IO.File]::WriteAllText((Join-Path $disposableRoot "ProjectSettings\ProjectVersion.txt"), "m_EditorVersion: $UnityVersion`n", $utf8NoBom)

    return $disposableRoot
}

function Invoke-TestRunEvaluation {
    <#
    .SYNOPSIS
        Evaluates one Unity EditMode run from its NUnit XML results and Editor
        log, returning a verdict object. This is the single pass/fail gate used
        both by the per-version loop and by -EvaluateOnly self-checks.
    #>
    param(
        [Parameter(Mandatory = $true)][string]$XmlPath,
        [Parameter(Mandatory = $true)][string]$LogPath,
        [int]$UnityExitCode = 0,
        [string]$TestFilter = "",
        [switch]$FailOnAnyWarning
    )

    # --- Parse NUnit XML results ---
    $xmlMissing = $false
    $total = 0
    $passed = 0
    $failedCount = 0
    $skipped = 0
    $inconclusive = 0
    $runResult = ""
    $packageSuitePassed = -1
    $packageSuiteFailed = -1
    $packageSuiteMissing = $false
    $failedTestDetails = New-Object System.Collections.Generic.List[string]

    if (Test-Path -LiteralPath $XmlPath) {
        try {
            [xml]$xml = Get-Content -LiteralPath $XmlPath -Raw -Encoding UTF8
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

                $packageSuiteNode = $xml.SelectSingleNode("//*[local-name()='test-suite' and @type='Assembly' and @name='LocSuite.I2Migrator.Editor.Tests.dll']")
                if ($null -eq $packageSuiteNode) {
                    $packageSuiteMissing = $true
                } else {
                    $packageSuitePassed = Get-XmlAttributeAsInt -Node $packageSuiteNode -Name "passed"
                    $packageSuiteFailed = Get-XmlAttributeAsInt -Node $packageSuiteNode -Name "failed"
                }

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
            Write-Warning "Could not parse test results XML '$XmlPath': $($_.Exception.Message)"
        }
    } else {
        $xmlMissing = $true
    }

    # --- Scan the Editor log for compiler, package, and Unity Log diagnostics ---
    $logMissing = $false
    $logUnreadable = $false
    $compilerErrorLines = New-Object System.Collections.Generic.List[string]
    $compilerWarningLines = New-Object System.Collections.Generic.List[string]
    $genericErrorLines = New-Object System.Collections.Generic.List[string]
    $genericWarningLines = New-Object System.Collections.Generic.List[string]
    $unityLogErrorLines = New-Object System.Collections.Generic.List[string]
    $unityLogWarningMessages = New-Object System.Collections.Generic.List[string]
    $packageErrorLines = New-Object System.Collections.Generic.List[string]
    $packageWarningLines = New-Object System.Collections.Generic.List[string]

    $packagePattern = 'dev\.janbures\.locsuite\.i2-migrator|LocSuite\.I2Migrator'
    $stackBoilerplatePattern = '^(UnityEngine\.(Debug|Logger|DebugLogHandler|StackTraceUtility):|\(Filename:)'

    if (Test-Path -LiteralPath $LogPath) {
        try {
            $lines = @(Read-LogLinesShared -Path $LogPath)
            for ($i = 0; $i -lt $lines.Length; $i++) {
                $line = $lines[$i]

                $isCompilerErr = ($line -match 'error [A-Za-z]+\d+')
                $isCompilerWarn = ($line -match 'warning [A-Za-z]+\d+')
                $isGenericErr = ($line -match 'error:') -and ($line -notmatch '^\[Licensing::Module\] Error: Access token is unavailable')
                $isGenericWarn = ($line -match 'warning:')
                $isUnityLogErr = ($line -match 'UnityEngine\.Debug:Log(Error|Exception|Assertion)(Format)?\s*\(')

                $isUnityLogWarn = $false
                if ($line -match 'UnityEngine\.Debug:LogWarning(Format)?\s*\(') {
                    $isUnityLogWarn = $true
                } elseif ($line -match 'UnityEngine\.Logger:LogWarning\s*\(') {
                    $hasRecentDebugWarn = $false
                    $backStart = [Math]::Max(0, $i - 3)
                    for ($b = $backStart; $b -lt $i; $b++) {
                        if ($lines[$b] -match 'UnityEngine\.Debug:LogWarning(Format)?\s*\(') {
                            $hasRecentDebugWarn = $true
                            break
                        }
                    }
                    if (-not $hasRecentDebugWarn) {
                        $isUnityLogWarn = $true
                    }
                }

                if ($isCompilerErr) {
                    $compilerErrorLines.Add($line)
                    if ($line -match $packagePattern) { $packageErrorLines.Add($line) }
                }
                if ($isCompilerWarn) {
                    $compilerWarningLines.Add($line)
                    if ($line -match $packagePattern) { $packageWarningLines.Add($line) }
                }
                if ($isGenericErr) {
                    $genericErrorLines.Add($line)
                    if ($line -match $packagePattern) { $packageErrorLines.Add($line) }
                }
                if ($isGenericWarn) {
                    $genericWarningLines.Add($line)
                    if ($line -match $packagePattern) { $packageWarningLines.Add($line) }
                }
                if ($isUnityLogErr) {
                    $msg = ""
                    for ($k = $i - 1; $k -ge [Math]::Max(0, $i - 12); $k--) {
                        $cand = $lines[$k].Trim()
                        if ($cand -eq "" -or $cand -match $stackBoilerplatePattern) { continue }
                        $msg = $cand
                        break
                    }
                    $emitter = ""
                    for ($k = $i + 1; $k -le [Math]::Min($lines.Length - 1, $i + 8); $k++) {
                        $cand = $lines[$k].Trim()
                        if ($cand -eq "") { break }
                        if ($cand -match '^UnityEngine\.(Debug|Logger|DebugLogHandler):') { continue }
                        $emitter = $cand
                        break
                    }
                    $entry = if ($msg -ne "") { $msg } else { $line.Trim() }
                    $unityLogErrorLines.Add($entry)
                    if ($emitter -match $packagePattern -or $msg -match $packagePattern) {
                        $packageErrorLines.Add($entry)
                    }
                }
                if ($isUnityLogWarn) {
                    $msg = ""
                    for ($k = $i - 1; $k -ge [Math]::Max(0, $i - 12); $k--) {
                        $cand = $lines[$k].Trim()
                        if ($cand -eq "" -or $cand -match $stackBoilerplatePattern) { continue }
                        $msg = $cand
                        break
                    }
                    $emitter = ""
                    for ($k = $i + 1; $k -le [Math]::Min($lines.Length - 1, $i + 8); $k++) {
                        $cand = $lines[$k].Trim()
                        if ($cand -eq "") { break }
                        if ($cand -match '^UnityEngine\.(Debug|Logger|DebugLogHandler):') { continue }
                        $emitter = $cand
                        break
                    }
                    $entry = if ($msg -ne "") { $msg } else { $line.Trim() }
                    $unityLogWarningMessages.Add($entry)
                    if ($emitter -match $packagePattern -or $msg -match $packagePattern) {
                        $packageWarningLines.Add("[line $($i + 1)] $entry")
                    }
                }
            }
        } catch {
            $logUnreadable = $true
            Write-Warning "Could not read Unity log file '$LogPath': $($_.Exception.Message)"
        }
    } else {
        $logMissing = $true
    }

    $compilerErrorCount = (Get-DedupedLineCount -Lines (@($compilerErrorLines) + @($genericErrorLines))) + $unityLogErrorLines.Count
    $compilerWarningCount = Get-DedupedLineCount -Lines $compilerWarningLines
    $genericWarningCount = Get-DedupedLineCount -Lines $genericWarningLines
    $unityLogWarningCount = $unityLogWarningMessages.Count
    $packageWarningCount = $packageWarningLines.Count + $packageErrorLines.Count
    $anyWarningCount = $compilerWarningCount + $genericWarningCount + $unityLogWarningCount

    # --- Evaluate pass/fail ---
    $runPassed = [string]::Equals($runResult, "Passed", [System.StringComparison]::OrdinalIgnoreCase)
    $status = "PASS"
    $reasons = New-Object System.Collections.Generic.List[string]
    if ($UnityExitCode -ne 0) { $reasons.Add("Unity exit code $UnityExitCode") }
    if ($xmlMissing) {
        $reasons.Add("missing or unparseable test results XML")
    } else {
        if (-not $runPassed) {
            $reasons.Add("test run result was '$runResult' (expected 'Passed')")
        }
        if ($total -eq 0) { $reasons.Add("no tests ran (total = 0)") }
        if ($passed -le 0) { $reasons.Add("no tests passed (passed = $passed)") }
        if ($failedCount -gt 0) { $reasons.Add("$failedCount failed test(s)") }
        if ($TestFilter -eq "") {
            if ($packageSuiteMissing) {
                $reasons.Add("test suite 'LocSuite.I2Migrator.Editor.Tests.dll' not found in results XML")
            } else {
                if ($packageSuitePassed -le 0) {
                    $reasons.Add("package test suite reported $packageSuitePassed passed test(s)")
                }
                if ($packageSuiteFailed -gt 0) {
                    $reasons.Add("package test suite reported $packageSuiteFailed failed test(s)")
                }
            }
        }
    }
    if ($logMissing) { $reasons.Add("missing Unity log file: $LogPath") }
    if ($logUnreadable) { $reasons.Add("could not read Unity log file: $LogPath") }
    if ($compilerErrorCount -gt 0) { $reasons.Add("$compilerErrorCount compiler/log error(s) in log") }
    if ($compilerWarningCount -gt 0) { $reasons.Add("$compilerWarningCount compiler warning(s) in log") }
    if ($packageWarningCount -gt 0) { $reasons.Add("$packageWarningCount package warning/error line(s) in log") }
    if ($FailOnAnyWarning -and $anyWarningCount -gt 0) { $reasons.Add("$anyWarningCount warning(s) in log (-FailOnAnyWarning)") }

    if ($reasons.Count -gt 0) {
        $status = "FAIL"
    }

    $warningBreakdown = New-Object System.Collections.Generic.List[string]
    if ($unityLogWarningMessages.Count -gt 0) {
        $groups = $unityLogWarningMessages | Group-Object | Sort-Object Count -Descending
        foreach ($grp in $groups) {
            $warningBreakdown.Add("$($grp.Count)x $($grp.Name)")
        }
    }

    return [pscustomobject]@{
        XmlMissing           = $xmlMissing
        Total                = $total
        Passed               = $passed
        Failed               = $failedCount
        Skipped              = $skipped
        Inconclusive         = $inconclusive
        RunResult            = $runResult
        PackageSuitePassed   = $packageSuitePassed
        PackageSuiteFailed   = $packageSuiteFailed
        PackageSuiteMissing  = $packageSuiteMissing
        LogMissing           = $logMissing
        LogUnreadable        = $logUnreadable
        FailedTestDetails    = $failedTestDetails
        CompilerErrorCount   = $compilerErrorCount
        CompilerWarningCount = $compilerWarningCount
        GenericWarningCount  = $genericWarningCount
        UnityLogWarningCount = $unityLogWarningCount
        PackageWarningCount  = $packageWarningCount
        AnyWarningCount      = $anyWarningCount
        WarningBreakdown     = $warningBreakdown
        Status               = $status
        Reasons              = $reasons
    }
}

if ($EvaluateOnly) {
    if ($XmlPath -eq "" -or $LogPath -eq "") {
        throw "-EvaluateOnly requires -XmlPath and -LogPath."
    }

    Write-Host "Parsed -UnityVersions: $($UnityVersions -join ', ')"
    $eval = Invoke-TestRunEvaluation -XmlPath $XmlPath -LogPath $LogPath -UnityExitCode $UnityExitCode -TestFilter $TestFilter -FailOnAnyWarning:$FailOnAnyWarning

    foreach ($detail in $eval.FailedTestDetails) {
        Write-Host "    FAILED TEST: $detail" -ForegroundColor Red
    }
    foreach ($reason in $eval.Reasons) {
        Write-Host "    - $reason" -ForegroundColor Yellow
    }
    Write-Host ("    Result: {0} | {1} passed, {2} failed, {3} skipped, {4} inconclusive (total {5}) | CompilerWarnings={6} PackageWarnings={7} UnityLogWarnings={8} CompilerErrors={9}" -f `
        $eval.RunResult, $eval.Passed, $eval.Failed, $eval.Skipped, $eval.Inconclusive, $eval.Total,
        $eval.CompilerWarningCount, $eval.PackageWarningCount, $eval.UnityLogWarningCount, $eval.CompilerErrorCount)
    foreach ($wb in $eval.WarningBreakdown) {
        Write-Host "    LogWarning: $wb" -ForegroundColor DarkYellow
    }

    if ($eval.Status -eq "FAIL") {
        Write-Host "GATE: FAIL" -ForegroundColor Red
        exit 1
    }
    Write-Host "GATE: PASS" -ForegroundColor Green
    exit 0
}

$projectPath = Join-Path $repoRoot "TestProject"
$projectVersionPath = Join-Path $projectPath "ProjectSettings\ProjectVersion.txt"

$baseEditorVersion = ""
if (Test-Path -LiteralPath $projectVersionPath) {
    $pvRaw = [System.IO.File]::ReadAllText($projectVersionPath)
    if ($pvRaw -match 'm_EditorVersion:\s*(\S+)') {
        $baseEditorVersion = $Matches[1]
    }
}
$baseMajorMinor = Get-MajorMinorVersion -Version $baseEditorVersion

if ([System.IO.Path]::IsPathRooted($ResultsDir)) {
    $resultsDirFull = $ResultsDir
} else {
    $resultsDirFull = Join-Path $repoRoot $ResultsDir
}

$summaryRows = New-Object System.Collections.Generic.List[object]
$overallFailed = $false

New-Item -ItemType Directory -Force -Path $resultsDirFull | Out-Null

foreach ($version in $UnityVersions) {
    $unityExe = Resolve-UnityEditorExe -Version $version
    $targetMajorMinor = Get-MajorMinorVersion -Version $version
    $useDisposable = $UseDisposableProject.IsPresent -or ($baseMajorMinor -ne "" -and $targetMajorMinor -ne $baseMajorMinor)

    $xmlPath = Join-Path $resultsDirFull "EditMode-$version.xml"
    $logPath = Join-Path $resultsDirFull "unity-$version.log"
    foreach ($stale in @($xmlPath, $logPath)) {
        if (Test-Path -LiteralPath $stale) { Remove-Item -LiteralPath $stale -Force }
    }

    $runProjectPath = $projectPath
    $disposableCreated = $null

    try {
        if ($useDisposable) {
            $disposableCreated = New-DisposableTestProject -RepoRoot $repoRoot -BaseProjectPath $projectPath -UnityVersion $version
            $runProjectPath = $disposableCreated
        }

        $unityArgs = "-batchmode -nographics -projectPath `"$runProjectPath`" -runTests -testPlatform EditMode -testResults `"$xmlPath`" -logFile `"$logPath`""
        if ($TestFilter -ne "") {
            $unityArgs += " -testFilter `"$TestFilter`""
        }

        Write-Host ""
        Write-Host "=== Unity $version : EditMode tests ===" -ForegroundColor Cyan
        Write-Host "    Unity:   $unityExe"
        Write-Host "    Project: $runProjectPath$(if ($useDisposable) { ' (disposable)' } else { '' })"
        Write-Host "    Results: $xmlPath"

        # NOTE: do not use Start-Process -Wait here. In Windows PowerShell 5.1
        # -Wait also waits for descendant processes, and Unity leaves its Roslyn
        # VBCSCompiler server (dotnet.exe) running after exit, which would hang
        # the script forever. Process.WaitForExit() waits for Unity.exe only.
        # -NoNewWindow is also avoided: in PS 5.1 it yields a Process object
        # whose ExitCode stays null after exit. Unity runs -batchmode
        # -nographics, so no window is created either way.
        $process = Start-Process -FilePath $unityExe -ArgumentList $unityArgs -PassThru
        $process.WaitForExit()
        $exitCode = $process.ExitCode
        Write-Host "    Exit code: $exitCode"

        $verdict = Invoke-TestRunEvaluation -XmlPath $xmlPath -LogPath $logPath -UnityExitCode $exitCode -TestFilter $TestFilter -FailOnAnyWarning:$FailOnAnyWarning

        foreach ($detail in $verdict.FailedTestDetails) {
            Write-Host "    FAILED TEST: $detail" -ForegroundColor Red
        }
        foreach ($wb in $verdict.WarningBreakdown) {
            Write-Host "    LogWarning: $wb" -ForegroundColor DarkYellow
        }
        if ($verdict.Status -eq "FAIL") {
            foreach ($reason in $verdict.Reasons) {
                Write-Host "    - $reason" -ForegroundColor Yellow
            }
            $overallFailed = $true
        } else {
            Write-Host ("    Result: {0} | {1} passed, {2} failed, {3} skipped, {4} inconclusive (total {5})" -f `
                $verdict.RunResult, $verdict.Passed, $verdict.Failed, $verdict.Skipped, $verdict.Inconclusive, $verdict.Total) -ForegroundColor Green
        }

        $summaryRows.Add([pscustomobject]@{
            UnityVersion     = $version
            ExitCode         = $exitCode
            Total            = $verdict.Total
            Passed           = $verdict.Passed
            Failed           = $verdict.Failed
            Skipped          = $verdict.Skipped
            CompilerWarnings = $verdict.CompilerWarningCount
            PackageWarnings  = $verdict.PackageWarningCount
            UnityLogWarnings = $verdict.UnityLogWarningCount
            CompilerErrors   = $verdict.CompilerErrorCount
            Status           = $verdict.Status
        })
    } finally {
        if ($null -ne $disposableCreated -and (Test-Path -LiteralPath $disposableCreated)) {
            Remove-Item -LiteralPath $disposableCreated -Recurse -Force -ErrorAction SilentlyContinue
        }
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
