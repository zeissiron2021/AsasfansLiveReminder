#requires -Version 5.1
[CmdletBinding()]
param(
    [switch]$Clean,
    [switch]$SkipTests
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$dist = Join-Path $root 'dist'
$buildDir = Join-Path $root 'build'
$version = '1.2.4'

$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) {
    $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
}
if (-not (Test-Path $csc)) {
    throw 'The .NET Framework 4.x C# compiler (csc.exe) was not found.'
}

$icon = Join-Path $root 'assets\app.ico'
$manifest = Join-Path $root 'src\app.manifest'
$exe = Join-Path $dist 'AsasfansLiveReminder.exe'
$sources = @(Get-ChildItem (Join-Path $root 'src\*.cs') | ForEach-Object { $_.FullName })

if ($Clean) {
    if (Test-Path $dist) { Remove-Item $dist -Recurse -Force }
    if (Test-Path $buildDir) { Remove-Item $buildDir -Recurse -Force }
}
New-Item -ItemType Directory -Force -Path $dist | Out-Null
New-Item -ItemType Directory -Force -Path $buildDir | Out-Null

Write-Host 'Compiling AsasfansLiveReminder.exe ...'
$cscArgs = @(
    '/nologo',
    '/codepage:65001',
    '/target:winexe',
    '/platform:anycpu',
    '/optimize+',
    "/out:$exe",
    "/win32icon:$icon",
    "/win32manifest:$manifest",
    '/r:System.dll',
    '/r:System.Core.dll',
    '/r:System.Drawing.dll',
    '/r:System.Windows.Forms.dll',
    '/r:System.Web.Extensions.dll'
) + $sources
& $csc $cscArgs
if ($LASTEXITCODE -ne 0) { throw "C# compilation failed with exit code $LASTEXITCODE." }

New-Item -ItemType Directory -Force -Path (Join-Path $dist 'assets') | Out-Null
Copy-Item $icon (Join-Path $dist 'assets\app.ico') -Force
$iconSource = Join-Path $root 'assets\app-icon-source.png'
if (Test-Path $iconSource) { Copy-Item $iconSource (Join-Path $dist 'assets\app-icon-source.png') -Force }
Copy-Item (Join-Path $root 'README.md') $dist -Force
Copy-Item (Join-Path $root 'LICENSE') $dist -Force
Copy-Item (Join-Path $root 'NOTICE.md') $dist -Force
Copy-Item (Join-Path $root 'build.ps1') $dist -Force

# Ship the sources and tests with the binary so the GPL-2.0 correspond-
# ing source is always next to the executable.
$distSrc = Join-Path $dist 'src'
$distTest = Join-Path $dist 'test'
$distDocs = Join-Path $dist 'docs'
if (Test-Path $distSrc) { Remove-Item $distSrc -Recurse -Force }
if (Test-Path $distTest) { Remove-Item $distTest -Recurse -Force }
if (Test-Path $distDocs) { Remove-Item $distDocs -Recurse -Force }
Copy-Item (Join-Path $root 'src') $distSrc -Recurse -Force
Copy-Item (Join-Path $root 'test') $distTest -Recurse -Force
if (Test-Path (Join-Path $root 'docs')) {
    Copy-Item (Join-Path $root 'docs') $distDocs -Recurse -Force
}

if (-not $SkipTests) {
    Write-Host 'Compiling and running core tests ...'
    $coreSources = @(
        (Join-Path $root 'src\Model.cs'),
        (Join-Path $root 'src\IcsParser.cs'),
        (Join-Path $root 'src\EventClassifier.cs'),
        (Join-Path $root 'src\ReminderPlanner.cs'),
        (Join-Path $root 'src\AppConfig.cs'),
        (Join-Path $root 'src\Theme.cs'),
        (Join-Path $root 'src\FiredStore.cs'),
        (Join-Path $root 'src\AppLog.cs'),
        (Join-Path $root 'src\CalendarFeed.cs'),
        (Join-Path $root 'src\LiveApi.cs'),
        (Join-Path $root 'src\LiveMonitor.cs'),
        (Join-Path $root 'test\CoreTests.cs')
    )
    $testDir = Join-Path $buildDir 'tests'
    New-Item -ItemType Directory -Force -Path $testDir | Out-Null
    $testExe = Join-Path $testDir 'CoreTests.exe'
    $testArgs = @(
        '/nologo',
        '/codepage:65001',
        '/target:exe',
        "/out:$testExe",
        '/r:System.dll',
        '/r:System.Core.dll',
        '/r:System.Drawing.dll',
        '/r:System.Web.Extensions.dll'
    ) + $coreSources
    & $csc $testArgs
    if ($LASTEXITCODE -ne 0) { throw "Test compilation failed with exit code $LASTEXITCODE." }
    Copy-Item (Join-Path $root 'test\fixtures\calendar.ics') $testDir -Force
    # Run the tests with a writable temp dir under build/ so the harness never
    # depends on %TEMP% being writable (locked-down / sandboxed machines).
    $testTemp = Join-Path $buildDir 'temp'
    New-Item -ItemType Directory -Force -Path $testTemp | Out-Null
    $prevTemp = $env:TEMP
    $prevTmp = $env:TMP
    $env:TEMP = $testTemp
    $env:TMP = $testTemp
    try {
        & $testExe
        if ($LASTEXITCODE -ne 0) { throw "Core tests failed with exit code $LASTEXITCODE." }
    }
    finally {
        $env:TEMP = $prevTemp
        $env:TMP = $prevTmp
    }
}

$zip = Join-Path $root ("AsasfansLiveReminder-v{0}-win-x64.zip" -f $version)
if (Test-Path $zip) { Remove-Item $zip -Force }
Compress-Archive -Path (Join-Path $dist '*') -DestinationPath $zip -CompressionLevel Optimal -Force
$zipHash = (Get-FileHash $zip -Algorithm SHA256).Hash
Set-Content -Path ($zip + '.sha256') -Value ("{0}  {1}" -f $zipHash, (Split-Path $zip -Leaf)) -Encoding ASCII

Write-Host ''
Write-Host 'Build complete.'
Write-Host ("  EXE : {0}" -f $exe)
Write-Host ("  ZIP : {0}" -f $zip)
Write-Host ("  SHA256 EXE: {0}" -f (Get-FileHash $exe -Algorithm SHA256).Hash)
Write-Host ("  SHA256 ZIP: {0}" -f $zipHash)
