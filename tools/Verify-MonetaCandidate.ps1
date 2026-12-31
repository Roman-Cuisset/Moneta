#requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$ArtifactDirectory,
    [string]$PublicKeyPath,
    [string]$AppDirectory,
    [switch]$RequireSignedCatalog,
    [switch]$AllowDirty,
    [string]$JsonOut
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot
$dir = (Resolve-Path -LiteralPath $ArtifactDirectory).Path
if (!$PublicKeyPath) { $PublicKeyPath = Join-Path $repo 'src/Moneta.Updates/release-key.spki' }
$keyPath = (Resolve-Path -LiteralPath $PublicKeyPath).Path

$checks = [System.Collections.Generic.List[object]]::new()
function Add-Check([string]$Name, [bool]$Passed, [string]$Detail) {
    $checks.Add([ordered]@{ name = $Name; passed = $Passed; detail = $Detail })
    if (!$Passed) { throw "Échec contrôle [$Name] : $Detail" }
}

$sumsPath = Join-Path $dir 'SHA256SUMS.txt'
Add-Check 'sha256sums-present' (Test-Path -LiteralPath $sumsPath -PathType Leaf) $sumsPath
$sumsLine = ([IO.File]::ReadAllText($sumsPath)).Trim()
if ($sumsLine -notmatch '^([0-9a-fA-F]{64})\s{2}(Moneta-\d+\.\d+\.\d+-win-x64\.exe)$') {
    throw "Format SHA256SUMS.txt invalide : $sumsLine"
}
$expectedHash = $Matches[1].ToLowerInvariant()
$installerName = $Matches[2]
$installerPath = Join-Path $dir $installerName
Add-Check 'installer-present' (Test-Path -LiteralPath $installerPath -PathType Leaf) $installerPath

$actualHash = (Get-FileHash -Algorithm SHA256 -LiteralPath $installerPath).Hash.ToLowerInvariant()
Add-Check 'installer-sha256' ($actualHash -ceq $expectedHash) "actual=$actualHash expected=$expectedHash"

$installerItem = Get-Item -LiteralPath $installerPath
$info = $installerItem.VersionInfo
$fileVersion = "$($info.FileMajorPart).$($info.FileMinorPart).$($info.FileBuildPart).$($info.FilePrivatePart)"
$expectedVersion = ($installerName -replace '^Moneta-', '' -replace '-win-x64\.exe$', '')
Add-Check 'installer-version' ($info.ProductName.TrimEnd() -ceq 'Moneta' -and $fileVersion -ceq "$expectedVersion.0") "product=$($info.ProductName.TrimEnd()) version=$fileVersion"

$authenticode = Get-AuthenticodeSignature -LiteralPath $installerPath
$authenticodeStatus = $authenticode.Status.ToString()
Add-Check 'installer-authenticode-status' ($authenticodeStatus -in @('Valid', 'NotSigned')) "status=$authenticodeStatus (NotSigned is distinct from ECDSA catalog signature)"

$provenancePath = Join-Path $dir 'PROVENANCE.json'
$provenance = $null
if (Test-Path -LiteralPath $provenancePath -PathType Leaf) {
    $provenance = Get-Content -Raw -LiteralPath $provenancePath | ConvertFrom-Json
    $cleanOk = $AllowDirty -or ($provenance.gitDirty -ne $true)
    Add-Check 'provenance-git-clean' $cleanOk "commit=$($provenance.gitCommit) dirty=$($provenance.gitDirty)"
    Add-Check 'provenance-match' (
        $provenance.version -ceq $expectedVersion -and
        $provenance.installer.file -ceq $installerName -and
        $provenance.installer.size -eq $installerItem.Length -and
        $provenance.installer.sha256 -ceq $actualHash
    ) "version=$($provenance.version) sha=$($provenance.installer.sha256)"
}

$catalogPath = Join-Path $dir 'moneta-update.json'
$hasSignedCatalog = Test-Path -LiteralPath $catalogPath -PathType Leaf
if ($RequireSignedCatalog -and !$hasSignedCatalog) {
    Add-Check 'catalog-present' $false 'moneta-update.json manquant'
}

$catalogSummary = $null
if ($hasSignedCatalog) {
    $envelope = Get-Content -Raw -LiteralPath $catalogPath | ConvertFrom-Json
    $payload = [Convert]::FromBase64String($envelope.payload)
    $signature = [Convert]::FromBase64String($envelope.signature)
    $keyBytes = [Convert]::FromBase64String(([IO.File]::ReadAllText($keyPath)).Trim())
    $ecdsa = [Security.Cryptography.ECDsa]::Create()
    try {
        $consumed = 0
        $ecdsa.ImportSubjectPublicKeyInfo($keyBytes, [ref]$consumed)
        Add-Check 'catalog-key-p256' ($consumed -eq $keyBytes.Length -and $ecdsa.KeySize -eq 256) "keySize=$($ecdsa.KeySize)"
        Add-Check 'catalog-signature-valid' ($ecdsa.VerifyData($payload, $signature, [Security.Cryptography.HashAlgorithmName]::SHA256)) 'ECDSA P-256 SHA-256'

        $tamperedPayload = [byte[]]$payload.Clone()
        $tamperedPayload[0] = $tamperedPayload[0] -bxor 0x01
        Add-Check 'catalog-tampered-payload-rejected' (!$ecdsa.VerifyData($tamperedPayload, $signature, [Security.Cryptography.HashAlgorithmName]::SHA256)) 'bit-flip payload rejected'

        $tamperedSig = [byte[]]$signature.Clone()
        $tamperedSig[0] = $tamperedSig[0] -bxor 0x01
        Add-Check 'catalog-tampered-signature-rejected' (!$ecdsa.VerifyData($payload, $tamperedSig, [Security.Cryptography.HashAlgorithmName]::SHA256)) 'bit-flip signature rejected'
    } finally {
        $ecdsa.Dispose()
    }

    $manifest = [Text.Encoding]::UTF8.GetString($payload) | ConvertFrom-Json
    Add-Check 'catalog-manifest-valid' (
        $manifest.format -eq 1 -and
        $manifest.architecture -ceq 'win-x64' -and
        $manifest.version -ceq $expectedVersion -and
        $manifest.installer -ceq $installerName -and
        $manifest.size -eq $installerItem.Length -and
        $manifest.sha256.ToLowerInvariant() -ceq $actualHash -and
        ![string]::IsNullOrWhiteSpace($manifest.releaseNotes) -and
        $manifest.releaseNotes.Length -le 24000
    ) "format=$($manifest.format) version=$($manifest.version) size=$($manifest.size)"

    $notesPath = Join-Path $dir 'NOTES-DE-VERSION.md'
    if (Test-Path -LiteralPath $notesPath -PathType Leaf) {
        $notesDisk = ([IO.File]::ReadAllText($notesPath)).Trim()
        Add-Check 'catalog-notes-match' ($manifest.releaseNotes -ceq $notesDisk) "length=$($notesDisk.Length)"
    }
    $catalogSummary = [ordered]@{
        format = $manifest.format
        version = $manifest.version
        size = $manifest.size
        sha256 = $manifest.sha256.ToLowerInvariant()
        ecdsaVerified = $true
    }
}

if ($AppDirectory) {
    $appDir = (Resolve-Path -LiteralPath $AppDirectory).Path
    $loose = @(Get-ChildItem -LiteralPath $appDir -File | Where-Object { $_.Name -like 'Moneta.UpdateHost.*' -and $_.Name -ne 'Moneta.UpdateHost.exe' })
    Add-Check 'updatehost-no-loose-files' ($loose.Count -eq 0) "loose=$($loose.Name -join ',')"
    $hostPath = Join-Path $appDir 'Moneta.UpdateHost.exe'
    Add-Check 'updatehost-present' (Test-Path -LiteralPath $hostPath -PathType Leaf) $hostPath
    $hostItem = Get-Item -LiteralPath $hostPath
    Add-Check 'updatehost-singlefile-size' ($hostItem.Length -ge 1048576) "bytes=$($hostItem.Length)"
    Add-Check 'updatehost-version' ($hostItem.VersionInfo.FileVersion -ceq "$expectedVersion.0") "version=$($hostItem.VersionInfo.FileVersion)"

    $smokeDir = Join-Path ([IO.Path]::GetTempPath()) ('Moneta-verify-host-' + [guid]::NewGuid().ToString('N'))
    try {
        $null = New-Item -ItemType Directory -Force -Path $smokeDir
        $hostCopy = Join-Path $smokeDir 'Moneta.UpdateHost.exe'
        Copy-Item -LiteralPath $hostPath -Destination $hostCopy
        $proc = Start-Process -FilePath $hostCopy -WorkingDirectory $smokeDir -NoNewWindow -Wait -PassThru
        Add-Check 'updatehost-standalone-smoke' ($proc.ExitCode -eq 2) "exitCode=$($proc.ExitCode)"
    } finally {
        if (Test-Path -LiteralPath $smokeDir) { Remove-Item -LiteralPath $smokeDir -Recurse -Force -ErrorAction SilentlyContinue }
    }
}

$report = [ordered]@{
    verifiedUtc = [DateTimeOffset]::UtcNow.ToString('O')
    version = $expectedVersion
    installer = $installerName
    size = $installerItem.Length
    sha256 = $actualHash
    authenticode = $authenticodeStatus
    signedCatalog = $catalogSummary
    provenancePresent = ($null -ne $provenance)
    checks = $checks
    passed = $true
}
if ($JsonOut) {
    $parent = Split-Path -Parent $JsonOut
    if ($parent) { $null = New-Item -ItemType Directory -Force -Path $parent }
    [IO.File]::WriteAllText($JsonOut, ($report | ConvertTo-Json -Depth 6))
}
Write-Host "VERIFY OK: Moneta $expectedVersion | $($installerItem.Length) octets | SHA-256 $actualHash | Authenticode=$authenticodeStatus | Catalog=$(if ($hasSignedCatalog) { 'ECDSA-OK' } else { 'unsigned' }) | Checks=$($checks.Count)"
