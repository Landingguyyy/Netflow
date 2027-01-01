$ErrorActionPreference = 'Stop'

$root = $PSScriptRoot
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $csc)) {
    throw "Cannot find the .NET Framework C# compiler at $csc"
}

$outDir = Join-Path $root 'bin'
New-Item -ItemType Directory -Force -Path $outDir | Out-Null
$outExe = Join-Path $outDir 'Netflow.exe'
$iconPath = Join-Path $root 'assets\netflow.ico'
if (-not (Test-Path -LiteralPath $iconPath)) {
    throw "Cannot find the application icon at $iconPath"
}

$sources = @(
    Get-ChildItem -LiteralPath (Join-Path $root 'src') -Recurse -Filter '*.cs' |
        Sort-Object FullName |
        ForEach-Object { $_.FullName }
)

$compilerArgs = @(
    '/nologo',
    '/target:winexe',
    '/platform:anycpu',
    '/optimize+',
    '/warn:4',
    "/out:$outExe",
    "/win32icon:$iconPath",
    '/r:System.dll',
    '/r:System.Core.dll',
    '/r:System.Drawing.dll',
    '/r:System.Windows.Forms.dll'
) + $sources

& $csc @compilerArgs
if ($LASTEXITCODE -ne 0) {
    throw "Build failed (exit code $LASTEXITCODE)."
}

Write-Host "Built $outExe"
