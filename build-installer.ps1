$ErrorActionPreference = 'Stop'

$root = $PSScriptRoot
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $csc)) {
    throw "Cannot find the .NET Framework C# compiler at $csc"
}

$appExe = Join-Path $root 'bin\Netflow.exe'
if (-not (Test-Path -LiteralPath $appExe)) {
    throw "Build the application first: $appExe was not found. Run build.ps1."
}

$iconPath = Join-Path $root 'assets\netflow.ico'
if (-not (Test-Path -LiteralPath $iconPath)) {
    throw "Cannot find the application icon at $iconPath"
}

$outExe = Join-Path $root 'bin\NetflowSetup.exe'
$setupSource = Join-Path $root 'installer\Setup.cs'

$compilerArgs = @(
    '/nologo',
    '/target:winexe',
    '/platform:anycpu',
    '/optimize+',
    '/warn:4',
    '/codepage:65001',
    "/out:$outExe",
    "/win32icon:$iconPath",
    "/resource:$appExe,Netflow.exe",
    '/r:System.dll',
    '/r:System.Core.dll',
    '/r:System.Drawing.dll',
    '/r:System.Windows.Forms.dll',
    $setupSource
)

& $csc @compilerArgs
if ($LASTEXITCODE -ne 0) {
    throw "Installer build failed (exit code $LASTEXITCODE)."
}

Write-Host "Built $outExe"
