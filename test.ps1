$ErrorActionPreference = 'Stop'

$root = $PSScriptRoot
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $csc)) {
    throw "Cannot find the .NET Framework C# compiler at $csc"
}

$outDir = Join-Path $root 'bin'
New-Item -ItemType Directory -Force -Path $outDir | Out-Null
$testExe = Join-Path $outDir 'NetTraffic.Tests.exe'

$sources = @(
    Get-ChildItem -LiteralPath (Join-Path $root 'src\Core') -Filter '*.cs' |
        Sort-Object FullName |
        ForEach-Object { $_.FullName }
)
$sources += (Join-Path $root 'tests\NetTraffic.Tests.cs')

$compilerArgs = @(
    '/nologo',
    '/target:exe',
    '/platform:anycpu',
    '/optimize+',
    '/warn:4',
    "/out:$testExe",
    '/r:System.dll',
    '/r:System.Core.dll',
    '/main:NetTraffic.Tests.Program'
) + $sources

& $csc @compilerArgs
if ($LASTEXITCODE -ne 0) {
    throw "Test build failed (exit code $LASTEXITCODE)."
}

& $testExe
if ($LASTEXITCODE -ne 0) {
    throw "Tests failed (exit code $LASTEXITCODE)."
}
