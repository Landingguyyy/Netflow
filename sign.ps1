<#
.SYNOPSIS
Signs the Netflow executable with a local code-signing certificate.

.DESCRIPTION
For a release intended for other computers you should sign with a certificate
issued by a trusted public CA. This script supports a self-signed certificate
for local development and Windows SmartScreen testing. Use -CreateCert once to
create it and -TrustLocal to trust it in the current user's certificate stores.
#>
param(
    [string]$ExePath = (Join-Path $PSScriptRoot 'bin\Netflow.exe'),
    [string]$CertificateOut = (Join-Path $PSScriptRoot 'release\Netflow-CodeSigning.cer'),
    [switch]$CreateCert,
    [switch]$TrustLocal,
    [string]$Subject = 'CN=Netflow Local Publisher, O=Netflow'
)

$ErrorActionPreference = 'Stop'

if (-not (Test-Path -LiteralPath $ExePath)) {
    throw "Executable not found: $ExePath"
}

$cert = Get-ChildItem Cert:\CurrentUser\My -CodeSigningCert -ErrorAction SilentlyContinue |
    Where-Object { $_.Subject -eq $Subject -and $_.NotAfter -gt (Get-Date) } |
    Sort-Object NotAfter -Descending |
    Select-Object -First 1

if (-not $cert -and $CreateCert) {
    $cert = New-SelfSignedCertificate `
        -Type CodeSigningCert `
        -Subject $Subject `
        -FriendlyName 'Netflow Local Code Signing' `
        -KeyAlgorithm RSA `
        -KeyLength 3072 `
        -HashAlgorithm SHA256 `
        -KeyExportPolicy Exportable `
        -KeyUsage DigitalSignature `
        -NotAfter (Get-Date).AddYears(5) `
        -CertStoreLocation Cert:\CurrentUser\My
    Write-Host "Created code-signing certificate $($cert.Thumbprint)"
}

if (-not $cert) {
    throw "No Netflow code-signing certificate in the current user's Personal store. Run with -CreateCert first."
}

$certDir = Split-Path -Parent $CertificateOut
if ($certDir) { New-Item -ItemType Directory -Force -Path $certDir | Out-Null }
$publicCert = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2 -ArgumentList (,[byte[]]$cert.RawData)
[System.IO.File]::WriteAllBytes($CertificateOut, $publicCert.Export([System.Security.Cryptography.X509Certificates.X509ContentType]::Cert))

if ($TrustLocal) {
    foreach ($storeName in @('Root', 'TrustedPublisher')) {
        $store = New-Object System.Security.Cryptography.X509Certificates.X509Store($storeName, 'CurrentUser')
        $store.Open('ReadWrite')
        try {
            if (-not ($store.Certificates | Where-Object { $_.Thumbprint -eq $cert.Thumbprint })) {
                $store.Add($publicCert)
            }
        }
        finally {
            $store.Close()
        }
    }
    Write-Host "Trusted the Netflow certificate for the current user (Root + TrustedPublisher)."
}

$signature = Set-AuthenticodeSignature -FilePath $ExePath -Certificate $cert -HashAlgorithm SHA256 -TimestampServer 'http://timestamp.digicert.com'
if ($signature.Status -ne 'Valid') {
    # Timestamping can fail behind restrictive networks; a valid signature
    # without a timestamp is still usable for local testing.
    Write-Host "Timestamped signing returned $($signature.Status); retrying without a timestamp."
    $signature = Set-AuthenticodeSignature -FilePath $ExePath -Certificate $cert -HashAlgorithm SHA256
}

Write-Host "Signature status: $($signature.Status)"
if ($signature.Status -ne 'Valid') {
    throw "Signing failed: $($signature.StatusMessage)"
}
Get-AuthenticodeSignature -FilePath $ExePath | Format-List Status, StatusMessage, SignerCertificate, TimeStamperCertificate
