<#
.SYNOPSIS
    Compiles and runs the pure-C# subset of the LocSuite I2 Migrator test
    suite with the .NET SDK only. No Unity Editor, no Unity assemblies,
    no license required.

.DESCRIPTION
    The LocSuite I2 Migrator package is Editor-only, but a subset of its
    sources and NUnit tests are deliberately free of UnityEngine /
    UnityEditor / TMPro / Unity.Localization types (parsers, scanners,
    planner, report exporter, CLI argument parser, and the model types).
    This script compiles exactly that subset into an isolated temporary
    .NET 8 project and runs it under `dotnet test` (NUnit 3).

    The script FAILS (non-zero exit) when:
      - the temporary project fails to build (warnings are errors),
      - any test fails,
      - zero tests execute.

    The temporary directory is always removed on success; pass
    -KeepTempOnFailure to preserve it for inspection when the run fails.

    Covered production sources (pure C#):
      Editor/AssemblyInfo.cs
      Editor/Batch/CliArguments.cs
      Editor/Execution/MigrationPlanner.cs
      Editor/Execution/ReportExporter.cs
      Editor/Model/*.cs
      Editor/Parsing/*.cs
      Editor/Scanning/CSharpUsageScanner.cs
      Editor/Scanning/YamlScenePrefabScanner.cs

    Covered test suites (pure C# NUnit):
      CSharpUsageScannerTests, I2CsvParserTests, I2ParameterConverterTests,
      I2YamlSourceParserTests, MigrationPlannerTests, ReportExporterTests,
      YamlScenePrefabScannerTests

    NOT covered here (require the Unity Editor and run as Unity EditMode
    tests via scripts/run-unity-tests.ps1):
      AssemblyGuardTests, I2MigratorCliTests, I2MigratorWindowTests,
      I2ParameterConverterSmartFormatTests (Unity.Localization.SmartFormat),
      MigrationEngineIntegrationTests, TestDoubles/SyntheticLocalizeStubAsset.

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File scripts/run-pure-csharp-tests.ps1

.EXAMPLE
    pwsh -NoProfile -File scripts/run-pure-csharp-tests.ps1 -Configuration Release
#>
[CmdletBinding()]
param(
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Release",
    [string]$TempRoot = "",
    [switch]$KeepTempOnFailure
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

$repoRoot = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot "..")).Path
$packageDir = Join-Path $repoRoot "Packages/dev.janbures.locsuite.i2-migrator"
if (-not (Test-Path -LiteralPath $packageDir)) {
    throw "Package directory not found: $packageDir"
}

# --- Pure-C# file inventory (verified: zero UnityEngine/UnityEditor/TMPro/
#     Unity.Localization references; see docs/ci-compatibility.md) ---
$pureSourceRelative = @(
    "Editor/AssemblyInfo.cs",
    "Editor/Batch/CliArguments.cs",
    "Editor/Execution/MigrationPlanner.cs",
    "Editor/Execution/ReportExporter.cs",
    "Editor/Model/I2SourceModel.cs",
    "Editor/Model/ManualReviewItem.cs",
    "Editor/Model/MigrationOptions.cs",
    "Editor/Model/MigrationPlan.cs",
    "Editor/Parsing/I2CsvParser.cs",
    "Editor/Parsing/I2ParameterConverter.cs",
    "Editor/Parsing/I2YamlSourceParser.cs",
    "Editor/Scanning/CSharpUsageScanner.cs",
    "Editor/Scanning/YamlScenePrefabScanner.cs"
)

$pureTestRelative = @(
    "Tests/Editor/CSharpUsageScannerTests.cs",
    "Tests/Editor/I2CsvParserTests.cs",
    "Tests/Editor/I2ParameterConverterTests.cs",
    "Tests/Editor/I2YamlSourceParserTests.cs",
    "Tests/Editor/MigrationPlannerTests.cs",
    "Tests/Editor/ReportExporterTests.cs",
    "Tests/Editor/YamlScenePrefabScannerTests.cs"
)

# Sanity guard: fail loudly if a listed file disappears or a Unity-dependent
# file is accidentally added to the lists above.
$unityPattern = 'UnityEngine|UnityEditor|TMPro|Unity\.Localization'
foreach ($rel in @($pureSourceRelative + $pureTestRelative)) {
    $full = Join-Path $packageDir ($rel -replace '/', [IO.Path]::DirectorySeparatorChar)
    if (-not (Test-Path -LiteralPath $full)) {
        throw "Expected pure-C# file missing: $rel"
    }
    $text = [System.IO.File]::ReadAllText($full)
    foreach ($line in ($text -split "`n")) {
        if ($line -match '^\s*using\s+(UnityEngine|UnityEditor|TMPro|Unity\.Localization)') {
            throw "Pure-C# file '$rel' unexpectedly imports a Unity namespace: $($line.Trim())"
        }
    }
}

# --- Isolated temp project -------------------------------------------------
if ($TempRoot -eq "") {
    $base = [System.IO.Path]::GetTempPath()
} else {
    $base = $TempRoot
}
$tempName = "locsuite-pure-csharp-" + [Guid]::NewGuid().ToString("N").Substring(0, 12)
$workDir = Join-Path $base $tempName
$pkgRootInTemp = Join-Path $workDir "Packages/dev.janbures.locsuite.i2-migrator"

$keepWorkDir = $false
try {
    New-Item -ItemType Directory -Force -Path $pkgRootInTemp | Out-Null

    foreach ($rel in @($pureSourceRelative + $pureTestRelative)) {
        $src = Join-Path $packageDir ($rel -replace '/', [IO.Path]::DirectorySeparatorChar)
        $dst = Join-Path $pkgRootInTemp ($rel -replace '/', [IO.Path]::DirectorySeparatorChar)
        New-Item -ItemType Directory -Force -Path (Split-Path -Parent $dst) | Out-Null
        Copy-Item -LiteralPath $src -Destination $dst -Force
    }

    # Tests locate fixtures by walking up from the test assembly directory
    # looking for Packages/dev.janbures.locsuite.i2-migrator/Tests/Editor/Fixtures.
    # Reproduce that layout inside the temp dir (fixtures only, no .meta files).
    $fixtureSrc = Join-Path $packageDir "Tests/Editor/Fixtures"
    $fixtureDst = Join-Path $pkgRootInTemp "Tests/Editor/Fixtures"
    New-Item -ItemType Directory -Force -Path $fixtureDst | Out-Null
    Get-ChildItem -LiteralPath $fixtureSrc -File |
        Where-Object { $_.Extension -ne ".meta" } |
        ForEach-Object { Copy-Item -LiteralPath $_.FullName -Destination $fixtureDst -Force }

    $csprojPath = Join-Path $workDir "LocSuite.PureCSharp.Tests.csproj"
    $nunitVersion = "3.14.0"
    $adapterVersion = "4.5.0"
    $testSdkVersion = "17.11.1"
    $csproj = @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net8.0</TargetFramework>
    <LangVersion>9.0</LangVersion>
    <Nullable>disable</Nullable>
    <ImplicitUsings>disable</ImplicitUsings>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
    <IsPackable>false</IsPackable>
    <AssemblyName>LocSuite.I2Migrator.PureCSharp.Tests</AssemblyName>
    <RootNamespace>LocSuite.I2Migrator.Editor.Tests</RootNamespace>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="NUnit" Version="$nunitVersion" />
    <PackageReference Include="NUnit3TestAdapter" Version="$adapterVersion" />
    <PackageReference Include="Microsoft.NET.Test.Sdk" Version="$testSdkVersion" />
  </ItemGroup>
</Project>
"@
    [System.IO.File]::WriteAllText($csprojPath, $csproj, (New-Object System.Text.UTF8Encoding($false)))

    Write-Host "=== Pure-C# test build ($Configuration) ===" -ForegroundColor Cyan
    Write-Host "    Work dir: $workDir"
    Write-Host "    Sources:  $($pureSourceRelative.Count) production + $($pureTestRelative.Count) test files"

    Push-Location $workDir
    try {
        & dotnet build $csprojPath -c $Configuration --nologo
        if ($LASTEXITCODE -ne 0) {
            throw "dotnet build failed with exit code $LASTEXITCODE"
        }

        $trxName = "pure-csharp-$Configuration.trx"
        & dotnet test $csprojPath -c $Configuration --no-build --nologo `
            --logger "trx;LogFileName=$trxName" `
            --logger "console;verbosity=normal"
        $testExit = $LASTEXITCODE

        # The TRX logger writes under TestResults/ relative to the project.
        $trxFile = Get-ChildItem -LiteralPath (Join-Path $workDir "TestResults") -Filter "*.trx" -File -ErrorAction SilentlyContinue |
            Select-Object -First 1

        $executed = 0
        $total = 0
        $trxFailed = 0
        if ($null -ne $trxFile) {
            [xml]$trx = Get-Content -LiteralPath $trxFile.FullName -Raw -Encoding UTF8
            $counters = $trx.TestRun.ResultSummary.Counters
            if ($null -ne $counters) {
                $executed = [int]$counters.executed
                $total = [int]$counters.total
                $trxFailed = [int]$counters.failed + [int]$counters.error
            }
        }

        Write-Host ""
        Write-Host ("    dotnet test exit: {0} | TRX executed: {1} | TRX total: {2} | TRX failed+error: {3}" -f $testExit, $executed, $total, $trxFailed)

        if ($testExit -ne 0 -or $trxFailed -gt 0) {
            throw "Pure-C# tests failed (dotnet test exit $testExit, TRX failed+error $trxFailed)."
        }
        # Discovered-but-never-executed tests (executed=0, total>0) must fail:
        # `total` alone counts discovered tests, not actual executions.
        if ($executed -le 0) {
            throw "Pure-C# test run executed zero tests - the suite is empty or misconfigured."
        }
        if ($executed -ne $total) {
            throw "Pure-C# TRX mismatch: executed=$executed but total=$total discovered tests - some tests never ran."
        }
        Write-Host ("    Executed {0} of {1} tests, 0 failures." -f $executed, $total) -ForegroundColor Green
    } finally {
        Pop-Location
    }
} catch {
    if ($KeepTempOnFailure) {
        $keepWorkDir = $true
        Write-Warning "Keeping temp dir for inspection: $workDir"
    }
    throw
} finally {
    if (-not $keepWorkDir -and (Test-Path -LiteralPath $workDir)) {
        Remove-Item -LiteralPath $workDir -Recurse -Force -ErrorAction SilentlyContinue
    }
}

Write-Host "RESULT: PASSED" -ForegroundColor Green
exit 0
