#requires -Version 7.2
[CmdletBinding()]
param(
    [switch]$ForceDownload
)

$ErrorActionPreference = 'Stop'
$expectedVersion = '6.7.4'
$expectedSha256 = 'a549929319f9120716677c685535ca4671e4b937b5fdc87e2585f32d8eb30e8c'
$expectedSigner = 'Pyrsys B.V.'
$downloadUri = 'https://github.com/jrsoftware/issrc/releases/download/is-6_7_4/innosetup-6.7.4.exe'

$toolRoot = Join-Path (Split-Path $PSScriptRoot) 'private/mission18/toolchain'
$null = New-Item -ItemType Directory -Force -Path $toolRoot
$download = Join-Path $toolRoot "innosetup-$expectedVersion.exe"
$compilerDirectory = Join-Path $toolRoot 'inno'

function Assert-InnoInstaller([string]$path) {
    $actualHash = (Get-FileHash -Algorithm SHA256 -LiteralPath $path).Hash.ToLowerInvariant()
    if ($actualHash -cne $expectedSha256) {
        throw "SHA-256 inattendu pour Inno Setup $expectedVersion (obtenu $actualHash, attendu $expectedSha256)."
    }
    $signature = Get-AuthenticodeSignature -LiteralPath $path
    if ($signature.Status -ne 'Valid' -or
        $signature.SignerCertificate.GetNameInfo([Security.Cryptography.X509Certificates.X509NameType]::SimpleName, $false) -ne $expectedSigner) {
        throw "Signature Authenticode du compilateur Inno Setup invalide ($($signature.Status))."
    }
}

$needDownload = $ForceDownload -or !(Test-Path -LiteralPath $download -PathType Leaf)
if (!$needDownload) {
    try {
        Assert-InnoInstaller $download
    } catch {
        Remove-Item -LiteralPath $download -Force -ErrorAction SilentlyContinue
        $needDownload = $true
    }
}

if ($needDownload) {
    $tempDownload = "$download.part"
    if (Test-Path -LiteralPath $tempDownload) { Remove-Item -LiteralPath $tempDownload -Force }
    try {
        Invoke-WebRequest -Uri $downloadUri -OutFile $tempDownload
        Assert-InnoInstaller $tempDownload
        Move-Item -LiteralPath $tempDownload -Destination $download -Force
    } catch {
        if (Test-Path -LiteralPath $tempDownload) { Remove-Item -LiteralPath $tempDownload -Force -ErrorAction SilentlyContinue }
        throw
    }
}

$isccPath = Join-Path $compilerDirectory 'ISCC.exe'
$needExtract = $ForceDownload -or !(Test-Path -LiteralPath $isccPath -PathType Leaf)
if ($needExtract) {
    $tool = Start-Process -FilePath $download -ArgumentList @(
        '/PORTABLE=1', '/CURRENTUSER', '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', ('/DIR="' + $compilerDirectory + '"')
    ) -Wait -PassThru -WindowStyle Hidden
    if ($tool.ExitCode -ne 0) { throw "Extraction du compilateur en échec ($($tool.ExitCode))." }
}
(Resolve-Path -LiteralPath $isccPath).Path
