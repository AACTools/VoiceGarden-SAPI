# Builds and runs the tests for SynthesisPipeline.h — the text cutting, piece
# sizing and audio/event ordering the SAPI adapter speaks with — without an
# engine, a model or SAPI. Mirrors .github/workflows/msbuild.yml.
param(
    [string]$Configuration = "Release"
)
$ErrorActionPreference = "Stop"
$RepoRoot = Split-Path -Parent $PSScriptRoot
$Source = Join-Path $RepoRoot "VoiceGardenSAPIAdapter\Tests\SynthesisPipelineTests.cpp"
if (!(Test-Path $Source)) { throw "Test source not found: $Source" }

function Resolve-VS {
    $vswhere = Join-Path ${env:ProgramFiles(x86)} "Microsoft Visual Studio\Installer\vswhere.exe"
    if (Test-Path $vswhere) {
        $path = & $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath 2>$null | Select-Object -First 1
        if ($path) { return $path.Trim() }
    }
    $candidate = Join-Path $env:ProgramFiles "Microsoft Visual Studio\18\Community"
    if (Test-Path (Join-Path $candidate "VC\Auxiliary\Build\vcvars64.bat")) { return $candidate }
    throw "Visual Studio with the C++ tools was not found."
}

$vs = Resolve-VS
$vcvars = Join-Path $vs "VC\Auxiliary\Build\vcvars64.bat"
$outDir = Join-Path $RepoRoot "pipeline-tests\$Configuration"
New-Item -ItemType Directory -Path $outDir -Force | Out-Null
$exe = Join-Path $outDir "SynthesisPipelineTests.exe"
$cmdFile = Join-Path $outDir "build.cmd"
# A batch file: the compiler needs the environment vcvars64.bat sets up.
$cmd = "@echo off`r`ncall `"$vcvars`" >nul 2>&1`r`nif errorlevel 1 exit /b 2`r`ncl /nologo /EHsc /std:c++17 /W4 /WX /Od /Zi /utf-8 /Fe:`"$exe`" /Fo:`"$outDir\\`" `"$Source`"`r`nexit /b %errorlevel%`r`n"
[System.IO.File]::WriteAllText($cmdFile, $cmd, [System.Text.Encoding]::Default)

Write-Host "[synthesis-pipeline tests] building $Source" -ForegroundColor Cyan
& cmd.exe /c "`"$cmdFile`""
if ($LASTEXITCODE -ne 0) { throw "Building the synthesis pipeline tests failed ($LASTEXITCODE)." }

Write-Host "[synthesis-pipeline tests] running" -ForegroundColor Cyan
& $exe
$code = $LASTEXITCODE
if ($code -ne 0) { throw "The synthesis pipeline tests failed: $code check(s)." }
Write-Host "  passed" -ForegroundColor Green
