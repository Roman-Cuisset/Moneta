#requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Repository,
    [Parameter(Mandatory)][string]$Tag,
    [Parameter(Mandatory)][string]$ExpectedVersion,
    [string]$ExpectedCommit,
    [string]$ExpectedSha256,
    [switch]$ExpectPrerelease,
    [switch]$FullDownload,
    [string]$OfficialSiteBaseUrl,
    [string]$PersonalSiteBaseUrl,
    [string]$JsonOut
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path $PSScriptRoot
$publicKeyPath = Join-Path $repoRoot 'src/Moneta.Updates/release-key.spki'
$checks = [System.Collections.Generic.List[object]]::new()

function Add-Check([string]$Name, [bool]$Passed, [string]$Detail) {
    $checks.Add([ordered]@{ name = $Name; passed = $Passed; detail = $Detail })
    if (!$Passed) { throw "Échec vérification publication [$Name] : $Detail" }
}

$release = gh release view $Tag --repo $Repository --json tagName,targetCommitish,isDraft,isPrerelease,assets | ConvertFrom-Json
Add-Check 'release-not-draft' (!$release.isDraft) "isDraft=$($release.isDraft)"
Add-Check 'release-tag' ($release.tagName -ceq $Tag) "tag=$($release.tagName)"
Add-Check 'release-prerelease-flag' ($release.isPrerelease -eq [bool]$ExpectPrerelease) "isPrerelease=$($release.isPrerelease)"
if ($ExpectedCommit) {
    Add-Check 'release-commit' ($release.targetCommitish -ceq $ExpectedCommit) "commit=$($release.targetCommitish)"
}

$installerName = "Moneta-$ExpectedVersion-win-x64.exe"
$requiredAssets = @($installerName, 'moneta-update.json', 'SHA256SUMS.txt', 'NOTES-DE-VERSION.md')
foreach ($assetName in $requiredAssets) {
    $asset = $release.assets | Where-Object { $_.name -ceq $assetName }
    Add-Check "asset-present-$assetName" ($null -ne $asset) "size=$($asset.size)"
}

$tmp = Join-Path ([IO.Path]::GetTempPath()) ('Moneta-relverify-' + [guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Force -Path $tmp
try {
    # Always download small metadata assets completely.
    $catalogPath = Join-Path $tmp 'moneta-update.json'
    $sumsPath = Join-Path $tmp 'SHA256SUMS.txt'
    $baseDownload = "https://github.com/$Repository/releases/download/$Tag"
    Invoke-WebRequest -Uri "$baseDownload/moneta-update.json" -OutFile $catalogPath -TimeoutSec 30
    Invoke-WebRequest -Uri "$baseDownload/SHA256SUMS.txt" -OutFile $sumsPath -TimeoutSec 30

    $sumsText = ([IO.File]::ReadAllText($sumsPath)).Trim()
    if ($sumsText -notmatch '^([0-9a-fA-F]{64})\s{2}(Moneta-\d+\.\d+\.\d+-win-x64\.exe)$') {
        throw "SHA256SUMS.txt invalide : $sumsText"
    }
    $sumsHash = $Matches[1].ToLowerInvariant()
    if ($ExpectedSha256) {
        Add-Check 'sha256-matches-expected' ($sumsHash -ceq $ExpectedSha256.ToLowerInvariant()) "sums=$sumsHash"
    }

    $envelope = Get-Content -Raw -LiteralPath $catalogPath | ConvertFrom-Json
    $payload = [Convert]::FromBase64String($envelope.payload)
    $signature = [Convert]::FromBase64String($envelope.signature)
    $keyBytes = [Convert]::FromBase64String(([IO.File]::ReadAllText($publicKeyPath)).Trim())
    $ecdsa = [Security.Cryptography.ECDsa]::Create()
    try {
        $consumed = 0
        $ecdsa.ImportSubjectPublicKeyInfo($keyBytes, [ref]$consumed)
        Add-Check 'catalog-ecdsa-valid' ($consumed -eq $keyBytes.Length -and $ecdsa.VerifyData($payload, $signature, [Security.Cryptography.HashAlgorithmName]::SHA256)) 'ECDSA P-256 valid'
    } finally { $ecdsa.Dispose() }

    $manifest = [Text.Encoding]::UTF8.GetString($payload) | ConvertFrom-Json
    Add-Check 'catalog-matches-release' (
        $manifest.format -eq 1 -and
        $manifest.version -ceq $ExpectedVersion -and
        $manifest.installer -ceq $installerName -and
        $manifest.sha256.ToLowerInvariant() -ceq $sumsHash
    ) "version=$($manifest.version) sha=$($manifest.sha256)"

    $installerAsset = $release.assets | Where-Object { $_.name -ceq $installerName }
    $apiDigest = [string]$installerAsset.digest
    if ($apiDigest) {
        Add-Check 'github-api-digest' ($apiDigest -ceq "sha256:$sumsHash") "digest=$apiDigest"
    }

    $downloadMode = 'METADATA_AND_API_DIGEST_ONLY'
    if ($FullDownload) {
        $installerPath = Join-Path $tmp $installerName
        Invoke-WebRequest -Uri "$baseDownload/$installerName" -OutFile $installerPath -TimeoutSec 600
        $actual = (Get-FileHash -Algorithm SHA256 -LiteralPath $installerPath).Hash.ToLowerInvariant()
        Add-Check 'full-download-sha256' ($actual -ceq $sumsHash) "actual=$actual"
        $downloadMode = 'FULL_STREAM_VERIFIED'
    } else {
        Write-Warning "Téléchargement intégral de l'installateur non demandé (-FullDownload). Note : une vérification API/Range ne remplace pas un téléchargement complet."
    }

    if ($OfficialSiteBaseUrl) {
        $langs = @('fr', 'en', 'ru', 'de', 'es', 'it', 'pt', 'pl', 'be', 'uk', 'nl', 'cs', 'zh-Hans', 'ja', 'tr')
        foreach ($lang in $langs) {
            $url = "$($OfficialSiteBaseUrl.TrimEnd('/'))/$lang/"
            $resp = Invoke-WebRequest -Uri $url -TimeoutSec 30
            Add-Check "official-site-$lang" ($resp.StatusCode -eq 200 -and $resp.Content -like "*$ExpectedVersion*") "$url HTTP $($resp.StatusCode)"
        }
    }

    if ($PersonalSiteBaseUrl) {
        $langs = @('fr', 'en', 'ru', 'de', 'es', 'it', 'pt', 'zh', 'ja')
        foreach ($lang in $langs) {
            $url = "$($PersonalSiteBaseUrl.TrimEnd('/'))/$lang/projects/moneta/"
            $resp = Invoke-WebRequest -Uri $url -TimeoutSec 30
            Add-Check "personal-site-$lang" ($resp.StatusCode -eq 200 -and $resp.Content -like "*$ExpectedVersion*") "$url HTTP $($resp.StatusCode)"
        }
    }

    $report = [ordered]@{
        verifiedUtc = [DateTimeOffset]::UtcNow.ToString('O')
        repository = $Repository
        tag = $Tag
        version = $ExpectedVersion
        downloadVerificationMode = $downloadMode
        checks = $checks
        passed = $true
    }
    if ($JsonOut) {
        $parent = Split-Path -Parent $JsonOut
        if ($parent) { $null = New-Item -ItemType Directory -Force -Path $parent }
        [IO.File]::WriteAllText($JsonOut, ($report | ConvertTo-Json -Depth 6))
    }
    Write-Host "RELEASE VERIFY OK: $Repository $Tag | mode=$downloadMode | checks=$($checks.Count)"
} finally {
    if (Test-Path -LiteralPath $tmp) { Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue }
}
