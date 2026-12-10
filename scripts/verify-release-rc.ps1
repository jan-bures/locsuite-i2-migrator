<#
.SYNOPSIS
    Static release-candidate gate for LocSuite I2 Migrator.

.DESCRIPTION
    Read-only verification of everything needed for a clean release
    candidate: package metadata, changelog/license parity, required docs and
    media, Editor-only asmdef hygiene, banned-pattern scans, Unity .meta file
    coverage/LF/GUID checks, and a clean git working tree.

    Fails with a non-zero exit code if ANY check fails.

    Pass -AllowDirty to skip the clean-git-status check (useful while
    iterating). Pass -RunUnityMatrix to additionally invoke
    scripts/run-unity-tests.ps1 across Unity 6000.0.85f2, 6000.3.11f1,
    and 6000.7.0f1 (enforcing 0 failures, 0 compiler errors/warnings,
    and 0 package warnings).

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File scripts/verify-release-rc.ps1 -AllowDirty

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File scripts/verify-release-rc.ps1 -RunUnityMatrix
#>
[CmdletBinding()]
param(
    [switch]$AllowDirty,
    [switch]$RunUnityMatrix
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

$repoRoot = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot "..")).Path
$packageDir = Join-Path $repoRoot "Packages\dev.janbures.locsuite.i2-migrator"
$packageJsonPath = Join-Path $packageDir "package.json"

$results = New-Object System.Collections.Generic.List[object]

function Add-Check {
    param(
        [Parameter(Mandatory = $true)][string]$Name,
        [Parameter(Mandatory = $true)][bool]$Passed,
        [string]$Detail = ""
    )
    $results.Add([pscustomobject]@{
        Check   = $Name
        Status  = $(if ($Passed) { "PASS" } else { "FAIL" })
        Detail  = $Detail
    }) | Out-Null
}

function Test-PathSafe {
    param([string]$Path)
    return (Test-Path -LiteralPath $Path)
}

function Get-NormalizedText {
    <#
    .SYNOPSIS
        Reads a file as text and normalizes line endings + trims trailing
        whitespace per line so CRLF/LF and trailing-space differences do not
        count as content differences.
    #>
    param([Parameter(Mandatory = $true)][string]$Path)
    $raw = [System.IO.File]::ReadAllText($Path)
    $raw = $raw -replace "`r`n", "`n" -replace "`r", "`n"
    $lines = $raw -split "`n"
    $normalized = foreach ($line in $lines) { $line.TrimEnd() }
    return ($normalized -join "`n").Trim()
}

function Get-MetaGuid {
    param([Parameter(Mandatory = $true)][string]$MetaPath)
    $content = [System.IO.File]::ReadAllText($MetaPath)
    if ($content -match '(?m)^guid:\s*([0-9a-fA-F]{32})\s*$') {
        return $Matches[1].ToLowerInvariant()
    }
    return $null
}

# ---------------------------------------------------------------------------
# Check 1: package.json metadata
# ---------------------------------------------------------------------------
$pkgOk = $false
$pkgDetail = ""
$pkgVersion = "unknown"
try {
    if (-not (Test-PathSafe $packageJsonPath)) {
        $pkgDetail = "package.json not found at $packageJsonPath"
    } else {
        $pkg = Get-Content -LiteralPath $packageJsonPath -Raw -Encoding UTF8 | ConvertFrom-Json
        $pkgVersion = [string]$pkg.version
        $problems = New-Object System.Collections.Generic.List[string]
        if ($pkgVersion -notmatch '^\d+\.\d+\.\d+$') { $problems.Add("version='$pkgVersion' (expected x.y.z)") }
        if ($pkg.unity -ne "6000.0") { $problems.Add("unity='$($pkg.unity)'") }
        if ($pkg.license -ne "MIT") { $problems.Add("license='$($pkg.license)'") }
        if ($null -eq $pkg.dependencies -or $pkg.dependencies.'com.unity.localization' -ne "1.5.14") {
            $problems.Add("dependencies.'com.unity.localization' != '1.5.14'")
        }
        if ($problems.Count -gt 0) {
            $pkgDetail = ($problems -join "; ")
        } else {
            $pkgOk = $true
            $pkgDetail = "version=$pkgVersion unity=6000.0 license=MIT localization=1.5.14"
        }
    }
} catch {
    $pkgDetail = "JSON parse failed: $($_.Exception.Message)"
}
Add-Check -Name "package.json metadata" -Passed $pkgOk -Detail $pkgDetail

# ---------------------------------------------------------------------------
# Check 2: changelog + license files
# ---------------------------------------------------------------------------
$reqFiles = @(
    (Join-Path $repoRoot "CHANGELOG.md"),
    (Join-Path $packageDir "CHANGELOG.md"),
    (Join-Path $repoRoot "LICENSE"),
    (Join-Path $packageDir "LICENSE.md")
)
$missingReq = @($reqFiles | Where-Object { -not (Test-PathSafe $_) })
Add-Check -Name "required files exist (CHANGELOG x2, LICENSE x2)" `
    -Passed ($missingReq.Count -eq 0) `
    -Detail $(if ($missingReq.Count -eq 0) { "all present" } else { "missing: $($missingReq -join ', ')" })

$changelogOk = $false
$changelogDetail = ""
if ($missingReq.Count -eq 0 -and $pkgVersion -match '^\d+\.\d+\.\d+$') {
    $rootCl = Get-NormalizedText -Path (Join-Path $repoRoot "CHANGELOG.md")
    $pkgCl = Get-NormalizedText -Path (Join-Path $packageDir "CHANGELOG.md")
    $escapedVersion = [regex]::Escape($pkgVersion)
    if ($rootCl -match $escapedVersion -and $pkgCl -match $escapedVersion -and $rootCl -eq $pkgCl) {
        $changelogOk = $true
        $changelogDetail = "both CHANGELOG.md files mention $pkgVersion and match (normalized)"
    } elseif ($rootCl -ne $pkgCl) {
        $changelogDetail = "root and package CHANGELOG.md differ after normalization"
    } else {
        $changelogDetail = "one or both CHANGELOG.md files do not mention $pkgVersion"
    }
} else {
    $changelogDetail = "skipped - required files missing or invalid package version"
}
Add-Check -Name "CHANGELOG.md matches package version and stays in sync (root + package)" -Passed $changelogOk -Detail $changelogDetail

$licenseOk = $false
$licenseDetail = ""
if ($missingReq.Count -eq 0) {
    $licRoot = Get-NormalizedText -Path (Join-Path $repoRoot "LICENSE")
    $licPkg = Get-NormalizedText -Path (Join-Path $packageDir "LICENSE.md")
    if ($licRoot -eq $licPkg) {
        $licenseOk = $true
        $licenseDetail = "LICENSE and LICENSE.md MIT content matches (normalized)"
    } else {
        $licenseDetail = "LICENSE and LICENSE.md differ after normalization"
    }
} else {
    $licenseDetail = "skipped - required files missing"
}
Add-Check -Name "LICENSE MIT parity (root vs package)" -Passed $licenseOk -Detail $licenseDetail

# ---------------------------------------------------------------------------
# Check 3: required docs & media
# ---------------------------------------------------------------------------
$requiredDocs = @(
    "docs\getting-started.md",
    "docs\architecture.md",
    "docs\ci-compatibility.md",
    "docs\media\workflow-demo.gif",
    "docs\media\editor-window-source.png",
    "docs\media\editor-window-preview.png",
    "docs\media\editor-window-migrate.png",
    "docs\media\editor-window-report.png"
)
$missingDocs = @($requiredDocs | Where-Object { -not (Test-PathSafe (Join-Path $repoRoot $_)) })
Add-Check -Name "required docs & media exist" `
    -Passed ($missingDocs.Count -eq 0) `
    -Detail $(if ($missingDocs.Count -eq 0) { "all $($requiredDocs.Count) present" } else { "missing: $($missingDocs -join ', ')" })

# ---------------------------------------------------------------------------
# Check 4: asmdef Editor-only + no I2 references
# ---------------------------------------------------------------------------
$asmdefPaths = @(
    (Join-Path $packageDir "Editor\LocSuite.I2Migrator.Editor.asmdef"),
    (Join-Path $packageDir "Tests\Editor\LocSuite.I2Migrator.Editor.Tests.asmdef")
)
$asmdefProblems = New-Object System.Collections.Generic.List[string]
foreach ($asmdefPath in $asmdefPaths) {
    $asmdefName = Split-Path -Leaf $asmdefPath
    if (-not (Test-PathSafe $asmdefPath)) {
        $asmdefProblems.Add("$asmdefName missing")
        continue
    }
    try {
        $asmdef = Get-Content -LiteralPath $asmdefPath -Raw -Encoding UTF8 | ConvertFrom-Json
        $platforms = @($asmdef.includePlatforms)
        if ($platforms.Count -ne 1 -or $platforms[0] -ne "Editor") {
            $asmdefProblems.Add("$asmdefName includePlatforms=$($platforms -join ',')")
        }
        $refs = @($asmdef.references)
        $i2Ref = @($refs | Where-Object { $_ -match '(^|\.)I2(\.|$)' })
        if ($i2Ref.Count -gt 0) {
            $asmdefProblems.Add("$asmdefName references I2: $($i2Ref -join ',')")
        }
    } catch {
        $asmdefProblems.Add("$asmdefName JSON parse failed: $($_.Exception.Message)")
    }
}
Add-Check -Name "asmdefs are Editor-only with no I2 references" `
    -Passed ($asmdefProblems.Count -eq 0) `
    -Detail $(if ($asmdefProblems.Count -eq 0) { "both asmdefs includePlatforms=[Editor], no I2 refs" } else { $asmdefProblems -join "; " })

# ---------------------------------------------------------------------------
# Check 5: banned patterns in package sources
# ---------------------------------------------------------------------------
$editorCsFiles = @(Get-ChildItem -LiteralPath (Join-Path $packageDir "Editor") -Recurse -Filter "*.cs" -File)
$bannedFindings = New-Object System.Collections.Generic.List[string]

foreach ($file in $editorCsFiles) {
    $lines = [System.IO.File]::ReadAllLines($file.FullName)
    for ($i = 0; $i -lt $lines.Count; $i++) {
        $line = $lines[$i]
        $rel = $file.FullName.Substring($repoRoot.Length).TrimStart('\', '/')
        # "using I2" as a C# using directive (string literals like "using I2.Loc"
        # inside the scanner are not directives and are allowed).
        if ($line -match '^\s*using\s+I2(\.|\s|;)') {
            $bannedFindings.Add("$rel`:$($i + 1): using I2 directive -> $($line.Trim())")
        }
        if ($line -match 'EditorApplication\.update') {
            $bannedFindings.Add("$rel`:$($i + 1): EditorApplication.update -> $($line.Trim())")
        }
        if ($line -match 'AppDomain\.CurrentDomain\.GetAssemblies') {
            $bannedFindings.Add("$rel`:$($i + 1): AppDomain.CurrentDomain.GetAssemblies -> $($line.Trim())")
        }
        if ($line -match 'GetInstanceID\(') {
            $bannedFindings.Add("$rel`:$($i + 1): GetInstanceID( -> $($line.Trim())")
        }
    }
}
Add-Check -Name "Editor sources: zero banned patterns" `
    -Passed ($bannedFindings.Count -eq 0) `
    -Detail $(if ($bannedFindings.Count -eq 0) { "scanned $($editorCsFiles.Count) files, clean" } else { $bannedFindings -join " | " })

$testCsFiles = @(Get-ChildItem -LiteralPath (Join-Path $packageDir "Tests") -Recurse -Filter "*.cs" -File)
$testBanned = New-Object System.Collections.Generic.List[string]
foreach ($file in $testCsFiles) {
    $lines = [System.IO.File]::ReadAllLines($file.FullName)
    for ($i = 0; $i -lt $lines.Count; $i++) {
        $line = $lines[$i]
        $rel = $file.FullName.Substring($repoRoot.Length).TrimStart('\', '/')
        if ($line -match 'AppDomain\.CurrentDomain\.GetAssemblies') {
            $testBanned.Add("$rel`:$($i + 1): AppDomain.CurrentDomain.GetAssemblies -> $($line.Trim())")
        }
        if ($line -match 'GetInstanceID\(') {
            $testBanned.Add("$rel`:$($i + 1): GetInstanceID( -> $($line.Trim())")
        }
    }
}
Add-Check -Name "Test sources: no AppDomain/GetInstanceID workarounds" `
    -Passed ($testBanned.Count -eq 0) `
    -Detail $(if ($testBanned.Count -eq 0) { "scanned $($testCsFiles.Count) files, clean" } else { $testBanned -join " | " })

# ---------------------------------------------------------------------------
# Check 6: Unity .meta coverage, LF endings, unique GUIDs
# ---------------------------------------------------------------------------
$metaProblems = New-Object System.Collections.Generic.List[string]

$allItems = @(Get-ChildItem -LiteralPath $packageDir -Recurse -Force |
    Where-Object { $_.Name -ne $packageDir.Split('\')[-1] })

# Map every non-.meta file/dir to its required .meta sibling.
$assets = @($allItems | Where-Object { $_.Name -notlike "*.meta" -and $_.Name -ne ".git" })
foreach ($asset in $assets) {
    $metaPath = "$($asset.FullName).meta"
    if (-not (Test-PathSafe $metaPath)) {
        $rel = $asset.FullName.Substring($repoRoot.Length).TrimStart('\', '/')
        $metaProblems.Add("missing .meta for $rel")
    }
}

# Every .meta must have a real asset and satisfy LF + GUID rules.
$metaFiles = @(Get-ChildItem -LiteralPath $packageDir -Recurse -Filter "*.meta" -File)
$guidOwners = @{}
foreach ($meta in $metaFiles) {
    $assetPath = $meta.FullName.Substring(0, $meta.FullName.Length - 5) # strip ".meta"
    if (-not (Test-PathSafe $assetPath)) {
        $rel = $meta.FullName.Substring($repoRoot.Length).TrimStart('\', '/')
        $metaProblems.Add("orphan .meta: $rel")
        continue
    }

    $bytes = [System.IO.File]::ReadAllBytes($meta.FullName)
    if ($bytes -contains 13) {
        $rel = $meta.FullName.Substring($repoRoot.Length).TrimStart('\', '/')
        $metaProblems.Add("CRLF/CR in .meta: $rel")
    }

    $guid = Get-MetaGuid -MetaPath $meta.FullName
    if ($null -eq $guid) {
        $rel = $meta.FullName.Substring($repoRoot.Length).TrimStart('\', '/')
        $metaProblems.Add("missing/invalid guid in $rel")
    } else {
        if ($guidOwners.ContainsKey($guid)) {
            $metaProblems.Add("duplicate guid $guid : $($guidOwners[$guid]) and $($meta.FullName.Substring($repoRoot.Length).TrimStart('\','/'))")
        } else {
            $guidOwners[$guid] = $meta.FullName.Substring($repoRoot.Length).TrimStart('\', '/')
        }
    }
}

# package.json.meta must remain a PackageManifestImporter (sanity: not a text meta).
$pkgMetaPath = Join-Path $packageDir "package.json.meta"
if (Test-PathSafe $pkgMetaPath) {
    $pkgMetaText = [System.IO.File]::ReadAllText($pkgMetaPath)
    if ($pkgMetaText -notmatch 'PackageManifestImporter') {
        $metaProblems.Add("package.json.meta lost PackageManifestImporter header")
    }
}

Add-Check -Name "Unity .meta coverage / LF / unique GUIDs" `
    -Passed ($metaProblems.Count -eq 0) `
    -Detail $(if ($metaProblems.Count -eq 0) { "$($metaFiles.Count) .meta files clean, $($assets.Count) assets covered" } else { $metaProblems -join " | " })

# ---------------------------------------------------------------------------
# Check 7: clean git status
# ---------------------------------------------------------------------------
$gitStatus = ""
$gitOk = $true
try {
    $gitStatus = (& git -C $repoRoot status --porcelain 2>&1 | Out-String).Trim()
    if ($gitStatus -ne "") { $gitOk = $false }
} catch {
    $gitOk = $false
    $gitStatus = "git status failed: $($_.Exception.Message)"
}
if ($AllowDirty) {
    Add-Check -Name "clean git status" -Passed $true -Detail "SKIPPED (-AllowDirty); status: $(if ($gitStatus -eq '') {'clean'} else {'dirty'})"
} else {
    Add-Check -Name "clean git status" -Passed $gitOk -Detail $(if ($gitOk) { "working tree clean" } else { "dirty: $gitStatus" })
}

# ---------------------------------------------------------------------------
# Print results table
# ---------------------------------------------------------------------------
Write-Host ""
Write-Host ("=== LocSuite I2 Migrator v{0} Release-Candidate Gate ===" -f $pkgVersion) -ForegroundColor Cyan
Write-Host ("Repo: {0}" -f $repoRoot)
Write-Host ""

$failCount = 0
foreach ($row in $results) {
    $color = $(if ($row.Status -eq "PASS") { "Green" } else { "Red" })
    Write-Host ("[{0}] {1}" -f $row.Status, $row.Check) -ForegroundColor $color
    if ($row.Detail -ne "") {
        Write-Host ("       {0}" -f $row.Detail)
    }
    if ($row.Status -ne "PASS") { $failCount++ }
}

# ---------------------------------------------------------------------------
# Check 8 (optional): Unity test matrix
# ---------------------------------------------------------------------------
$unityOk = $true
if ($RunUnityMatrix) {
    Write-Host ""
    Write-Host "=== Unity test matrix (6000.0.85f2, 6000.3.11f1, 6000.7.0f1) ===" -ForegroundColor Cyan
    $testScript = Join-Path $repoRoot "scripts\run-unity-tests.ps1"
    & powershell -NoProfile -ExecutionPolicy Bypass -File $testScript `
        -UnityVersions "6000.0.85f2,6000.3.11f1,6000.7.0f1"
    $unityOk = ($LASTEXITCODE -eq 0)
    Add-Check -Name "Unity EditMode matrix (6000.0.85f2 + 6000.3.11f1 + 6000.7.0f1, 0 compiler/package warnings)" `
        -Passed $unityOk -Detail "run-unity-tests.ps1 exit code $LASTEXITCODE"
    Write-Host ""
    Write-Host "=== Final results (incl. Unity matrix) ===" -ForegroundColor Cyan
    foreach ($row in $results) {
        if ($row.Check -like "Unity EditMode matrix*") {
            $color = $(if ($row.Status -eq "PASS") { "Green" } else { "Red" })
            Write-Host ("[{0}] {1}" -f $row.Status, $row.Check) -ForegroundColor $color
            if ($row.Detail -ne "") { Write-Host ("       {0}" -f $row.Detail) }
        }
    }
}

Write-Host ""
if ($failCount -gt 0 -or -not $unityOk) {
    Write-Host "RESULT: FAILED ($failCount static check(s) failed$(if (-not $unityOk) { ', Unity matrix failed' }))" -ForegroundColor Red
    exit 1
}
Write-Host "RESULT: PASSED" -ForegroundColor Green
exit 0
