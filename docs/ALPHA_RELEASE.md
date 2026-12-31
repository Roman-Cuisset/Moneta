# Préparer une release Moneta Alpha

## Règle linguistique des notes de publication (à partir de la 0.9.0 Beta)

À partir du cycle **0.9.0 Beta** (consigné en Mission 54, sans modification rétroactive des releases déjà publiées) :

- **Ordre des sections bilingues :** les notes de publication bilingues (`docs/releases/<version>.md`, page GitHub Release et champ `releaseNotes` du catalogue signé) placent l’**anglais en premier** (`## English`) et le **français en deuxième** (`## Français`), séparés par une règle horizontale Markdown (`---`).
- **Résolution dans Moneta :** `UpdateManifest.ResolveReleaseNotes` privilégie les notes correspondant à la langue active de l’interface lorsqu’elles existent (`localizedReleaseNotes` en priorité s’il est renseigné, puis extraction automatique de la section Markdown `## <Langue>` correspondante dans `releaseNotes`).
- **Langue de repli :** pour toute langue d’interface absente des notes de publication, Moneta sélectionne l’**anglais** comme langue de repli et affiche la notice explicite `UpdateWindow.ReleaseNotesFallbackNotice`.
- **15 langues préservées :** les 15 langues de l’interface Moneta restent intégralement prises en charge dans l’application et reconnues par le résolveur de sections de `UpdateManifest`.
- **Évolution du protocole reportée à la M56 :** l’extraction côté client fonctionne sans modifier le format de catalogue signé `format = 1` ni les releases publiées. En Mission 56, `format = 1` a été conservé strictement inchangé pour préserver la compatibilité des clients `0.8.0`–`0.8.2` ; la matrice de transitions (`UpdateTrack`), la provenance et la procédure durable pour M57+ sont documentées dans [RELEASE_PROCEDURE.md](RELEASE_PROCEDURE.md).

### Observations opérationnelles préservées pour les missions M55 et M56

- **Pour la M55 (site officiel et finitions UI/i18n) :** ajouter sur la page de téléchargement du site officiel l’avertissement relatif à la mise à niveau manuelle depuis la **0.7.1 Alpha**, en complément des corrections graphiques et linguistiques planifiées.
- **Pour la M56 (installateur, canal de mise à jour et qualification Windows) :** lors de l’installation réelle de la `0.8.2 Alpha`, le mainteneur a personnellement observé la boîte de dialogue Windows *« Fichier ouvert — Avertissement de sécurité »* signalant un **éditeur inconnu**. Cette observation **renforce l’hypothèse** selon laquelle ce dialogue Windows contribue au blocage de `Moneta.UpdateHost` en session non interactive en présence de la marque Internet (`ZoneId=3`), **sans toutefois la démontrer définitivement**. Les protections Windows (SmartScreen, avertissements de sécurité, `ZoneId=3`) ne doivent **jamais** être contournées, et la distinction reste absolue entre le **catalogue signé ECDSA P-256** (`moneta-update.json`) et l’absence de **signature Authenticode** de l’installateur (`NotSigned`).

## Distribution de la 0.5.0 Alpha

L’installateur autonome Windows 11 x64 embarque .NET et WPF 10.0.16 et SQLite 3.55.0. Le catalogue signé est distribué dans moneta-update.json. L’installateur a le statut Authenticode NotSigned. Le dossier 0.4.0 au schéma 9 reste disponible après migration vers une copie au schéma 10. [Release v0.5.0](https://github.com/Roman-Cuisset/Moneta/releases/tag/v0.5.0) · [Notes de version](releases/0.5.0.md)

## Distribution de l’Alpha 0.4.0

L’installateur Windows 11 x64 autonome `Moneta-0.4.0-win-x64.exe` inclut .NET 10.0.16, WPF 10.0.16, Microsoft.Data.Sqlite 10.0.16 et SQLite 3.55.0 (SQLitePCLRaw 3.0.5). Il se distribue comme préversion avec un catalogue ECDSA P-256 (`moneta-update.json`), la somme SHA-256 (`SHA256SUMS.txt`) et les notes de version. [Release v0.4.0](https://github.com/Roman-Cuisset/Moneta/releases/tag/v0.4.0) · [Notes de version](releases/0.4.0.md)

L’empreinte SHA-256 publiée dans `SHA256SUMS.txt` et sur le site officiel correspond exactement à l’installateur téléchargé depuis la release. Le catalogue signé authentifie la version `0.4.0`, l’architecture `win-x64`, la taille et l’empreinte de cet installateur ainsi que le texte des notes de version ; la clé privée de production reste non exportable dans le magasin CNG du compte signataire (`Moneta.Release.Alpha.P256`). **L’installateur n’a pas de signature Authenticode** : `Get-AuthenticodeSignature` retourne `NotSigned`. Le catalogue signé n’est pas une signature Authenticode. Windows conserve ses contrôles, dont SmartScreen, et peut afficher un avertissement d’éditeur inconnu.

Le canal Alpha de la 0.3.0 découvre les préversions publiées sur GitHub (`prerelease=true`, tag canonique, catalogue présent), vérifie le catalogue signé et propose la 0.4.0. La 0.4.0 conserve l’installation par utilisateur dans `%LOCALAPPDATA%\Programs\Moneta` et refuse la rétrogradation. Les dossiers 0.3.0 au schéma 8 sont migrés vers une copie distincte après sauvegarde `avant-migration` ; l’original reste ouvrable par la 0.3.0, tandis qu’une copie au schéma 9 ne doit pas être ouverte par l’ancienne Alpha. Les préférences locales passent au schéma 5 sans écraser une valeur historique `RefreshRatesAtStartup=false`.

## Distribution historique de l’Alpha 0.3.0

L’installateur Windows 11 x64 autonome inclut .NET 10.0.16, WPF 10.0.16 et SQLite 3.55.0. Le SHA-256 de Moneta-0.3.0-win-x64.exe est 32fdbef11e803371eada15fc805797d0d4e038e5b72511c1c130cc3e806ccb4e. Le catalogue ECDSA authentifie la version proposée et l’empreinte du paquet téléchargé. L’installateur est dépourvu de signature Authenticode.

> Ce guide conserve les commandes historiques de l’Alpha 0.1.0. Pour une nouvelle version, remplacez le numéro, les chemins, les empreintes et les notes par les artefacts qualifiés du candidat.

## Construction du candidat Windows

Le paquet Inno Setup 6.7.4 contient Moneta, le runtime WindowsDesktop .NET 10 x64 et le lanceur de mise à jour autonome. L’amorce Inno est un PE x86. Le paquet impose Windows x64 et installe les exécutables x64. L’application s’installe dans `%LOCALAPPDATA%\Programs\Moneta`, par utilisateur, avec un raccourci Démarrer et une entrée de désinstallation dans HKCU. Les dossiers financiers restent à l’emplacement choisi, et les préférences, sauvegardes et cache demeurent dans les données du profil. Les migrations financières utilisent les copies contrôlées de Moneta.

```powershell
$compiler = & ./tools/Get-MonetaBuildTools.ps1
$artefacts = & ./tools/Build-MonetaCandidate.ps1 -Version 0.1.0 -InnoCompiler $compiler | Select-Object -Last 1
& ./tools/Sign-MonetaCandidate.ps1 -ArtifactDirectory $artefacts
```

Les trois scripts vérifient l’éditeur du compilateur, le runtime et la version du produit, les notices, les empreintes et la correspondance de la clé de signature. Les binaires et fichiers de qualification restent dans `private/mission18`. Le même script repart de sorties isolées à chaque exécution. Comparez les versions de SDK et de compilateur, les entrées et le résultat. Les horodatages et signatures font partie des limites de la comparaison octet à octet.

**Fichiers de livraison.** `Moneta-0.1.0-win-x64.exe`, `SHA256SUMS.txt`, `moneta-update.json` et le [guide de première utilisation](ALPHA_GUIDE.md). Les [notes de version](releases/0.1.0.md) alimentent la page de release et le catalogue signé. Le fichier `moneta-update.unsigned.json` reste un intermédiaire local. Le candidat utilise le schéma SQLite 8.

## Mises à jour et contrôle de sécurité

Depuis la 0.2.0, le canal Alpha consulte les 30 publications récentes du dépôt via l’API publique GitHub en HTTPS. Il cherche la version numérique la plus élevée parmi les préversions publiées portant un tag canonique `vX.Y.Z` et un catalogue chargé. La politique de sélection est propre au canal Alpha. Le client construit l’URL officielle à partir du tag et vérifie que le catalogue signé désigne exactement cette version. [API GitHub Releases](https://docs.github.com/en/rest/releases/releases#list-releases)

Le client valide le catalogue avec une clé publique ECDSA P‑256 intégrée, limite les redirections aux hôtes GitHub nécessaires et refuse les versions égales ou antérieures. Le catalogue authentifie la taille, le SHA‑256 de l’installateur, le produit, l’architecture, la version et le texte de publication. Le lanceur répète les contrôles avant de lancer le fichier via Windows. Il garde le fichier ouvert en lecture pour empêcher son remplacement entre le contrôle et le lancement. Les téléchargements de production conservent la marque Internet pour les vérifications de Windows.

Moneta propose d’enregistrer les brouillons, attend la fin des sauvegardes et ferme le dossier. Le lanceur n’agit qu’après la décision de fermer et la fin du processus. L’installation attend sa propre fin avant de vérifier la version et relancer Moneta. En cas d’annulation ou d’échec, le résultat est affiché au redémarrage si l’application demeure disponible. L’installateur impose le dossier de programme, refuse la rétrogradation et demande la fermeture des autres instances.

La clé privée de production est non exportable dans le magasin CNG du compte signataire Windows, sous `Moneta.Release.Alpha.P256`. Git et les Actions disposent uniquement de la clé publique. Préserver l’accès au compte signataire fait partie de l’exploitation du canal Alpha. Si cet accès est perdu, une nouvelle chaîne de confiance et une réinstallation vérifiée seront nécessaires. Une signature Authenticode du binaire, si disponible, doit précéder le calcul définitif des empreintes et la signature du catalogue. Le candidat utilise actuellement la signature du catalogue et laisse Windows appliquer ses propres contrôles d’exécution.

Le laboratoire compile une autre clé, un autre identifiant d’installation et une URL fixe `http://127.0.0.1:18761/`. Les fichiers lab restent réservés à l’essai isolé 0.1.0 → 0.1.1. La clé de production signe uniquement les candidats issus du profil production.

## Publication après autorisation

Le workflow manuel **Préparer un candidat Moneta** produit des artefacts de contrôle sans clé privée. La première livraison utilise les fichiers scellés dans `private/mission18b/candidate/artifacts` sur le poste de qualification. Une reconstruction change potentiellement le SHA-256. Le propriétaire doit autoriser explicitement la visibilité publique du dépôt, la distribution et la publication de la release avant les commandes correspondantes. Un push sur `main` ne déclenche aucune publication.

La release historique `v0.1.0` reste une préversion. Ce client utilise `releases/latest`, qui exclut les préversions. Le passage de 0.1.0 à 0.2.0 se fait en téléchargeant et en exécutant une fois l’installateur officiel. À partir de 0.2.0, le catalogue signé est publié avec l’installateur à l’URL de chaque nouveau tag Alpha. [Comportement de Latest](https://docs.github.com/en/rest/releases/releases#get-the-latest-release) · [Qualification et audit](ALPHA_QUALIFICATION.md)

### Vérification en PowerShell 7 depuis la racine du dépôt

```powershell
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$repo = 'Roman-Cuisset/Moneta'
$tag = 'v0.1.0'
$dir = (Resolve-Path private/mission18b/candidate/artifacts).Path
$installer = Join-Path $dir 'Moneta-0.1.0-win-x64.exe'
$catalog = Join-Path $dir 'moneta-update.json'
$sums = Join-Path $dir 'SHA256SUMS.txt'
$notes = Join-Path $dir 'NOTES-DE-VERSION.md'
$sha = 'b367f55d5412d594f925611e24cf1ea6d520e86b56428af3042cef66630db4ae'
$catalogHash = '0a518befe8cfee671cccade2da97de23620eb8c1d7efe78c2ab59b8063ca87af'
gh auth status
$remote = gh repo view $repo --json visibility,defaultBranchRef | ConvertFrom-Json
if ($remote.visibility -ne 'PRIVATE' -or $remote.defaultBranchRef.name -ne 'main') {
    throw 'Visibilité ou branche par défaut inattendue.'
}
if (git status --porcelain) { throw 'Arbre Git non propre.' }
$commit = git rev-parse HEAD
$mainRef = git ls-remote origin refs/heads/main
if (($mainRef -split '\s+')[0] -ne $commit) { throw 'HEAD diffère de origin/main.' }
if (git ls-remote origin "refs/tags/$tag") { throw 'Tag déjà présent.' }
if ((gh api "repos/$repo/releases?per_page=100" --jq length) -ne '0') {
    throw 'Historique des releases à contrôler.'
}
if ((Get-Item -LiteralPath $installer).Length -ne 63380176 -or
    (Get-FileHash -LiteralPath $installer).Hash -ne $sha -or
    (Get-FileHash -LiteralPath $catalog).Hash -ne $catalogHash -or
    (Get-Content -Raw -LiteralPath $sums).Trim() -ne "$sha  Moneta-0.1.0-win-x64.exe") {
    throw 'Le lot ne correspond pas au candidat contrôlé.'
}
$envelope = Get-Content -Raw -LiteralPath $catalog | ConvertFrom-Json
$payload = [Convert]::FromBase64String($envelope.payload)
$signature = [Convert]::FromBase64String($envelope.signature)
$key = [Convert]::FromBase64String((Get-Content -Raw src/Moneta.Updates/release-key.spki).Trim())
$ecdsa = [Security.Cryptography.ECDsa]::Create()
try {
    $read = 0
    $ecdsa.ImportSubjectPublicKeyInfo($key, [ref]$read)
    if ($read -ne $key.Length -or $ecdsa.KeySize -ne 256 -or
        !$ecdsa.VerifyData($payload, $signature, [Security.Cryptography.HashAlgorithmName]::SHA256)) {
        throw 'Signature du catalogue invalide.'
    }
} finally { $ecdsa.Dispose() }
$manifest = [Text.Encoding]::UTF8.GetString($payload) | ConvertFrom-Json
if ($manifest.format -ne 1 -or $manifest.version -ne '0.1.0' -or $manifest.architecture -ne 'win-x64' -or
    $manifest.installer -ne (Split-Path -Leaf $installer) -or $manifest.sha256 -ne $sha -or
    $manifest.size -ne (Get-Item -LiteralPath $installer).Length -or
    $manifest.releaseNotes -cne (Get-Content -Raw -LiteralPath $notes).Trim() -or
    $manifest.releaseNotes -cne (Get-Content -Raw docs/releases/0.1.0.md).Trim()) {
    throw 'Métadonnées du lot incohérentes.'
}
```

### Après autorisation du propriétaire

Dans la même session, contrôler que le commit est celui de l’audit, que GitHub reconnaît la licence MIT et que les surfaces exposées comme les journaux Actions ont été examinées. Préparer et vérifier le brouillon avant de rendre le dépôt public. [Visibilité GitHub](https://docs.github.com/en/repositories/managing-your-repositorys-settings-and-features/managing-repository-settings/setting-repository-visibility) · [Créer une release](https://cli.github.com/manual/gh_release_create)

```powershell
if ((gh api "repos/$repo/license" --jq .license.spdx_id) -ne 'MIT') {
    throw 'Licence MIT non reconnue.'
}
$publication = Join-Path $env:TEMP ('moneta-release-' + [guid]::NewGuid().ToString('N'))
$verified = Join-Path $publication 'verified'
$null = New-Item -ItemType Directory -Path $verified
$guide = Join-Path $publication 'GUIDE-DE-PREMIERE-UTILISATION.md'
$guideText = (Get-Content -Raw docs/ALPHA_GUIDE.md).Replace(
    '](BANKPERFECT_QUALIFICATION_10E.md)',
    "](https://github.com/$repo/blob/$commit/docs/BANKPERFECT_QUALIFICATION_10E.md)").Replace(
    '](../LICENSE)', "](https://github.com/$repo/blob/$commit/LICENSE)")
$license = (Get-Content -Raw LICENSE).Trim()
$licenseHeading = "`n`n## Texte de la licence MIT`n`n"
$fence = [string]::new([char]96, 3)
[IO.File]::WriteAllText($guide, $guideText.TrimEnd() + $licenseHeading + $fence + "`n$license`n" + $fence + "`n")
$assets = @($installer, $catalog, $sums, $guide)
gh release create $tag @assets --repo $repo --target $commit --draft --prerelease --latest=false --title 'Moneta Alpha 0.1.0' --notes-file $notes
$draft = gh release view $tag --repo $repo --json isDraft,isPrerelease,tagName,targetCommitish,body,apiUrl | ConvertFrom-Json
if (!$draft.isDraft -or !$draft.isPrerelease -or $draft.tagName -ne $tag -or $draft.targetCommitish -ne $commit -or
    $draft.body.Trim() -cne $manifest.releaseNotes) {
    throw 'Le brouillon ne correspond pas à la livraison prévue.'
}
$draftEndpoint = ([uri]$draft.apiUrl).AbsolutePath.TrimStart('/')
if ($draftEndpoint -notmatch "^repos/$repo/releases/[0-9]+$") {
    throw 'Point d’accès du brouillon inattendu.'
}
gh release download $tag --repo $repo --pattern '*' --dir $verified
foreach ($asset in $assets) {
    $roundTrip = Join-Path $verified (Split-Path -Leaf $asset)
    if ((Get-FileHash -LiteralPath $roundTrip).Hash -ne (Get-FileHash -LiteralPath $asset).Hash) {
        throw "Fichier GitHub différent de la copie locale : $roundTrip"
    }
}
gh repo edit $repo --visibility public --accept-visibility-change-consequences
if ((gh repo view $repo --json visibility --jq .visibility) -ne 'PUBLIC') {
    throw 'Visibilité publique non confirmée.'
}
$release = gh api --method PATCH $draftEndpoint -F draft=false -F prerelease=true -f make_latest=false | ConvertFrom-Json
if ($release.draft -or !$release.prerelease -or $release.tag_name -ne $tag) {
    throw 'Préversion publique non confirmée.'
}
```

Depuis un Windows 11 x64, ouvrir les deux URL en navigation sans compte GitHub. Télécharger l’installateur et le catalogue et comparer leurs SHA-256 aux valeurs ci-dessus. Noter la présence de la marque Internet et le texte de tout avertissement Windows. Suivre la protection affichée et interrompre le parcours en cas de blocage. Si Windows permet l’installation, vérifier le raccourci, le lancement et **Aide → Rechercher les mises à jour**. Au lancement de l’Alpha, seule la préversion étant publiée, la commande doit indiquer qu’aucune version plus récente n’est disponible. [Catalogue signé 0.1.0](https://github.com/Roman-Cuisset/Moneta/releases/download/v0.1.0/moneta-update.json) · [Installateur 0.1.0](https://github.com/Roman-Cuisset/Moneta/releases/download/v0.1.0/Moneta-0.1.0-win-x64.exe)

## Licences et redistribution

Le code source original de Moneta est sous [licence MIT](../LICENSE). Le fichier `LICENSE` est copié à la racine de l’application installée et reste accessible depuis **À propos**. Le guide livré avec l’installateur reprend aussi le texte complet et la mention de copyright. L’identité graphique a été créée pour le projet. Les composants tiers gardent leurs propres licences.

Le dossier `ThirdPartyNotices` livré contient les licences et notices de WindowsDesktop/.NET 10, Microsoft.Data.Sqlite 10.0.12, SQLitePCLRaw 3.0.5, SQLite 3.53.4, Inno Setup 6.7.4 et la notice MIT du codec BankPerfect V5. Le script de construction échoue si l’un de ces fichiers obligatoires manque. Inno Setup sert à construire l’installateur ; ses conditions de redistribution binaire sont documentées dans la notice jointe. [Inno Setup](https://jrsoftware.org/inno-setup/downloads) · [SQLitePCLRaw 3.0.5](https://github.com/ericsink/SQLitePCL.raw/releases/tag/v3.0.5) · [SQLite](https://sqlite.org/copyright.html) · [Notice BankPerfect](../src/Moneta.BankPerfect/THIRD-PARTY-NOTICE.md)

## Revue des dépendances — mission 30

Le 10 décembre 2026, `dotnet list Moneta.slnx package --vulnerable --include-transitive` avec NuGet.org n’a signalé aucune dépendance vulnérable. Une compilation autonome locale `win-x64` a confirmé **Microsoft.NETCore.App 10.0.12** et **Microsoft.WindowsDesktop.App 10.0.12** dans le manifeste et les DLL. La version native SQLite observée par `sqlite_version()` est **3.53.4**, avec Microsoft.Data.Sqlite **10.0.12** et SQLitePCLRaw **3.0.5**. Les deux vérifications couvrent des couches différentes. [Correctifs .NET 10](https://dotnet.microsoft.com/en-us/download/dotnet/10.0) · [Résolution du bundle SQLite](https://www.nuget.org/packages/SQLitePCLRaw.bundle_e_sqlite3)

L’amont SQLite publie des correctifs plus récents, dont certains concernent le chargement de schémas SQLite non fiables. Moneta refuse les objets hors du schéma attendu avant la lecture des tables métier, désactive les extensions et utilise `trusted_schema=OFF`. Le moteur natif intervient déjà lors de l’ouverture. La liste blanche et le résultat NuGet ont donc une portée limitée pour des bases malveillantes. Avant de distribuer la 0.3.0, vérifier les nouvelles versions stables du paquet natif et la version réellement embarquée dans le candidat. [Avis SQLite](https://www.sqlite.org/cves.html) · [Versions SQLite](https://www.sqlite.org/chronology.html) · [Paquets SQLitePCLRaw](https://www.nuget.org/profiles/SQLitePCLRaw)
