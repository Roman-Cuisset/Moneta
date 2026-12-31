#requires -Version 7.2
[CmdletBinding()]
param(
    [ValidateSet('SelfTest', 'Local', 'VmPlan')]
    [string]$Mode = 'SelfTest',
    [string]$ArtifactDirectory,
    [string]$AppDirectory,
    [string]$PublicKeyPath,
    [string]$TargetVersion,
    [string]$VmName,
    [string]$OutputJson,
    [string]$ResumeFrom,
    [switch]$AllowDirty,
    [switch]$ConfirmVmAuthorization
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot

# Strict safety constants learned from M49B & M53.
$forbiddenVms = @('RFW-Windows-Test')
$prodUninstallKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\{5FB38575-937B-41C4-9581-F984E825178E}_is1'
$labUninstallKey  = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\{71B65119-0CF2-460F-BC50-3AD64DBF6460}_is1'
$prodInstallDirName = 'Moneta'
$labInstallDirName  = 'Moneta Lab'

if ($VmName -and ($forbiddenVms -contains $VmName)) {
    throw "INTERDIT : la VM '$VmName' ne doit jamais être touchée."
}

function New-ValidSettingsJson([string]$Theme = 'Dark', [string]$Language = 'fr-FR', [bool]$CheckUpdatesAtStartup = $false) {
    # Valid SettingsStore schema 8 JSON — avoids the M53 synthetic invalid settings.json pitfall.
    [ordered]@{
        SchemaVersion = 8
        Theme = $Theme
        Language = $Language
        RegionalFormat = 'auto'
        CompactRegister = $false
        SignedRegisterAmount = $false
        RegisterNewestFirst = $false
        CheckUpdatesAtStartup = $CheckUpdatesAtStartup
        RefreshRatesAtStartup = $false
        RefreshRatesAtStartupChosen = $true
        RateSource = 'NBRB'
        AutoLockMinutes = 10
        Backups = [ordered]@{
            Enabled = $false
            Daily = $false
            AfterSave = $false
            VersionsToKeep = 5
            Destination = ''
        }
    } | ConvertTo-Json -Depth 4
}

function Test-SettingsTemplate([string]$Json) {
    $parsed = $Json | ConvertFrom-Json
    if ($parsed.SchemaVersion -ne 8) { throw 'SchemaVersion doit être 8.' }
    if ($parsed.Theme -notin @('Light', 'Dark')) { throw 'Theme invalide.' }
    if ($null -eq $parsed.CheckUpdatesAtStartup) { throw 'CheckUpdatesAtStartup requis.' }
    if ($parsed.RateSource -notin @('NBRB', 'CBR')) { throw 'RateSource invalide.' }
    if ($null -eq $parsed.Backups) { throw 'Backups requis.' }
    if ($parsed.AutoLockMinutes -notin @(0, 1, 5, 10, 15, 30)) { throw 'AutoLockMinutes invalide.' }
    return $true
}

$state = [ordered]@{
    schemaVersion = 1
    harness = 'Test-MonetaWindowsQualification.ps1'
    mode = $Mode
    startedUtc = [DateTimeOffset]::UtcNow.ToString('O')
    targetVersion = $TargetVersion
    registry = [ordered]@{
        productionKey = $prodUninstallKey
        labKey = $labUninstallKey
        productionDir = $prodInstallDirName
        labDir = $labInstallDirName
    }
    completedSteps = [System.Collections.Generic.List[string]]::new()
    steps = [System.Collections.Generic.List[object]]::new()
    interactiveStepsRequired = @(
        'GUI update confirmation with ZoneId=3 in Session 1 (Windows security dialog / UAC if shown)',
        'Visual check of About dialog version and copyright',
        'Visual check of ConfirmReplacement (Save/Discard/Cancel) in real interactive updater flow when Lab server is enabled'
    )
    vmTouched = $false
    status = 'running'
}

if ($ResumeFrom -and (Test-Path -LiteralPath $ResumeFrom -PathType Leaf)) {
    $previous = Get-Content -Raw -LiteralPath $ResumeFrom | ConvertFrom-Json
    foreach ($done in @($previous.completedSteps)) {
        if ($done) { $state.completedSteps.Add([string]$done) }
    }
}

function Invoke-Step([string]$Id, [string]$Scope, [scriptblock]$Action) {
    if ($state.completedSteps.Contains($Id)) {
        $state.steps.Add([ordered]@{ id = $Id; scope = $Scope; status = 'skipped-resumed'; elapsedMs = 0; detail = 'already completed' })
        return
    }
    $sw = [Diagnostics.Stopwatch]::StartNew()
    try {
        $detail = & $Action
        $sw.Stop()
        $state.completedSteps.Add($Id)
        $state.steps.Add([ordered]@{ id = $Id; scope = $Scope; status = 'passed'; elapsedMs = $sw.ElapsedMilliseconds; detail = [string]$detail })
    } catch {
        $sw.Stop()
        $state.status = 'failed'
        $state.steps.Add([ordered]@{ id = $Id; scope = $Scope; status = 'failed'; elapsedMs = $sw.ElapsedMilliseconds; detail = $_.Exception.Message })
        if ($OutputJson) {
            $parent = Split-Path -Parent $OutputJson
            if ($parent) { $null = New-Item -ItemType Directory -Force -Path $parent }
            [IO.File]::WriteAllText($OutputJson, ($state | ConvertTo-Json -Depth 6))
        }
        # Preserve all stage/log files on failure so evidence is never erased prematurely.
        throw
    }
}

switch ($Mode) {
    'SelfTest' {
        Invoke-Step 'check-registry-separation' 'harness-unit' {
            if ($prodUninstallKey -ceq $labUninstallKey) { throw 'Collision de clés de registre Moneta / Moneta Lab.' }
            if ($prodInstallDirName -ceq $labInstallDirName) { throw 'Collision de dossiers Moneta / Moneta Lab.' }
            'Production and Lab registry GUIDs and directories are distinct'
        }
        Invoke-Step 'check-settings-schema8-template' 'harness-unit' {
            $json = New-ValidSettingsJson -Theme 'Dark' -Language 'fr-FR' -CheckUpdatesAtStartup $false
            [void](Test-SettingsTemplate $json)
            'Valid schema 8 settings.json template verified'
        }
        Invoke-Step 'check-forbidden-vm-guard' 'harness-unit' {
            if ($forbiddenVms -notcontains 'RFW-Windows-Test') { throw 'Garde RFW-Windows-Test absente.' }
            'RFW-Windows-Test blocked unconditionally'
        }
        Invoke-Step 'check-resume-roundtrip' 'harness-unit' {
            $tmp = Join-Path ([IO.Path]::GetTempPath()) ('moneta-qual-resume-' + [guid]::NewGuid().ToString('N') + '.json')
            try {
                [IO.File]::WriteAllText($tmp, (@{ completedSteps = @('step-a') } | ConvertTo-Json))
                $r = Get-Content -Raw -LiteralPath $tmp | ConvertFrom-Json
                if ($r.completedSteps[0] -cne 'step-a') { throw 'Resume round-trip failed.' }
                'Resume JSON round-trip verified'
            } finally {
                if (Test-Path -LiteralPath $tmp) { Remove-Item -LiteralPath $tmp -Force -ErrorAction SilentlyContinue }
            }
        }
        Invoke-Step 'check-tools-syntax' 'harness-unit' {
            $files = Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.ps1' -File
            foreach ($f in $files) {
                $parseErrors = $null
                $tokens = $null
                [System.Management.Automation.Language.Parser]::ParseFile($f.FullName, [ref]$tokens, [ref]$parseErrors) | Out-Null
                if ($parseErrors.Count -gt 0) {
                    throw "Syntax error in $($f.Name): $($parseErrors.Message -join '; ')"
                }
            }
            "Parsed $($files.Count) PowerShell tool scripts cleanly"
        }
    }

    'Local' {
        if (!$ArtifactDirectory) { throw '-ArtifactDirectory est requis pour -Mode Local.' }
        Invoke-Step 'verify-candidate-artifacts' 'local-isolated' {
            $verifyArgs = @{ ArtifactDirectory = $ArtifactDirectory }
            if ($PublicKeyPath) { $verifyArgs['PublicKeyPath'] = $PublicKeyPath }
            if ($AppDirectory) { $verifyArgs['AppDirectory'] = $AppDirectory }
            if ($AllowDirty) { $verifyArgs['AllowDirty'] = $true }
            $verifyOut = Join-Path ([IO.Path]::GetTempPath()) ('moneta-verify-' + [guid]::NewGuid().ToString('N') + '.json')
            try {
                $verifyArgs['JsonOut'] = $verifyOut
                & (Join-Path $PSScriptRoot 'Verify-MonetaCandidate.ps1') @verifyArgs | Out-Null
                $v = Get-Content -Raw -LiteralPath $verifyOut | ConvertFrom-Json
                "Verified $($v.installer) sha256=$($v.sha256) auth=$($v.authenticode) checks=$($v.checks.Count)"
            } finally {
                if (Test-Path -LiteralPath $verifyOut) { Remove-Item -LiteralPath $verifyOut -Force -ErrorAction SilentlyContinue }
            }
        }
        Invoke-Step 'prepare-valid-settings-fixture' 'local-isolated' {
            $json = New-ValidSettingsJson -Theme 'Dark' -Language 'en-US' -CheckUpdatesAtStartup $false
            [void](Test-SettingsTemplate $json)
            'Schema 8 synthetic preferences fixture ready'
        }
    }

    'VmPlan' {
        if (!$VmName) { $VmName = 'MCW-Win11-x64-Lab' }
        if ($ConfirmVmAuthorization) {
            throw "Ce script ne pilote pas directement Hyper-V sans session autorisée par le mainteneur. Utilisez ce mode uniquement pour générer le plan regroupé avant demande d'autorisation."
        }
        Invoke-Step 'emit-bundled-vm-plan' 'plan-only' {
            $plan = @(
                '1. Snapshot existing checkpoints list (must remain intact)',
                '2. Create temporary checkpoint <Mission>-Temp-Qualification',
                '3. Verify installer SHA-256 and Authenticode status inside guest',
                '4. Clean install candidate -> check FileVersion/ProductVersion, registry GUID, LICENSE & ThirdPartyNotices BEFORE uninstall, standalone Moneta.UpdateHost.exe',
                '5. Upgrade from previous version without uninstall -> verify obsolete 0.7.1 UpdateHost files deleted, valid schema 8 settings.json and BOTH plain and attachment-bearing protected .moneta fixtures preserved',
                '6. Interactive Session 1 update with ZoneId=3 -> verify relaunch, installed version, stage cleanup, and ConfirmReplacement (Save/Discard/Cancel)',
                '7. Negative cases (DirectUpdateHost) executed AGAINST AN OLDER INSTALLED VERSION (so target > installed passes manifest-version): tampered installer (integrity), truncated installer (integrity), tampered catalog (integrity), missing ready marker (exit 3), and retry after failure -> verify exit codes and diagnostics',
                '8. Close Moneta.App.exe cleanly, run uninstaller with /LOG=... and wait for detached Inno worker before verifying Moneta.App.exe removal (keeping Moneta Lab distinct)',
                '9. Restore temporary checkpoint, verify VM Off and all pre-existing checkpoints intact, remove only <Mission>-Temp-Qualification'
            ) -join ' | '
            "VM=$VmName (NOT TOUCHED) | $plan"
        }
    }
}

$state.completedUtc = [DateTimeOffset]::UtcNow.ToString('O')
$state.status = 'passed'
if ($OutputJson) {
    $parent = Split-Path -Parent $OutputJson
    if ($parent) { $null = New-Item -ItemType Directory -Force -Path $parent }
    [IO.File]::WriteAllText($OutputJson, ($state | ConvertTo-Json -Depth 6))
}
Write-Host "QUALIFICATION HARNESS OK | Mode=$Mode | Steps=$($state.steps.Count) | VmTouched=$($state.vmTouched)"
