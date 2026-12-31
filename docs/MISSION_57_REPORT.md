# MONETA — MISSION 57 : RAPPORT FINAL DE QUALIFICATION ET DE PUBLICATION (0.9.0 Beta)

- **Date de publication :** 31 décembre 2026
- **Version publiée :** **Moneta `0.9.0 Beta`** *(préversion publique Windows 11 x64 — non Stable)*
- **Commit source exact (tag `v0.9.0`) :** `80dff0e6e224082081b30da08ab79c882211589c`
- **Release GitHub :** <https://github.com/Roman-Cuisset/Moneta/releases/tag/v0.9.0>
- **Site officiel (15 langues) :** <https://moneta-site.pages.dev/>
- **Site personnel (9 langues réelles du dépôt) :** <https://roman-cuisset.pages.dev/>
- **Verdict final :** **GO — Moneta 0.9.0 Beta qualifiée, publiée et vérifiée**

---

## 1. Résumé exécutif

La Mission 57 marque le passage officiel de **Moneta** de la phase **Alpha** à la phase **Beta** avec la publication de **`Moneta 0.9.0 Beta`**, intégrant les acquis de fiabilité/exactitude **M50–M53** ainsi que les missions **M54** (performances, mémoire et fluidité), **M55** (interface, thème sombre, ergonomie et traductions) et **M56** (préparation du canal de mise à jour `1.0.0 Stable`, CI GitHub Actions, provenance, migrations `v1..v13 → v14` et qualification automatisée).

**Formats et sécurité inchangés :** schéma SQLite **14**, format `.moneta`, chiffrement **`MONETASE v1`** (`AES-256-GCM`, `PBKDF2-HMAC-SHA-256` 1 200 000 itérations, `HKDF-SHA-256`), brouillons scellés **`MONETADR v2`**, catalogue de mise à jour signé **`format = 1`**, **15 langues × 3 164 clés (`47 460` chaînes)**, **154 devises ISO 4217** et **32 fournisseurs officiels de taux**.

---

## 2. Provenance et artefacts publiés

| Élément | Valeur vérifiée |
|---|---|
| Commit source exact (`PROVENANCE.json` / tag `v0.9.0`) | `80dff0e6e224082081b30da08ab79c882211589c` (`gitDirty: false`, branche `m57/release-0.9.0-beta` intégrée par fast-forward sur `main`) |
| SDK / Runtime / Inno Setup | .NET SDK `10.0.401`, runtime embarqué `.NET / WPF 10.0.16`, Inno Setup `6.7.4` (`SHA-256: f02fa0e5f237b47d7ed1edae9b991866ec94fe02af61eb6a73e94f92fe8e0604`) |
| `Moneta.App.exe` | `182 272` octets · `FileVersion 0.9.0.0` · `ProductVersion 0.9.0+80dff0e6e224082081b30da08ab79c882211589c` · `SHA-256: 62d38ca62795228ae5749b3be69d7f75c6d2572d066da962a9276ae2ef4fcd9d` |
| `Moneta.UpdateHost.exe` | `13 182 209` octets · autonome single-file x64 (0 fichier annexe) · `FileVersion 0.9.0.0` · smoke test dossier vide exit `2` · `SHA-256: 17e53898187d3747ca10fdf9d6aef6dae10d50517ff841e10d26d0eef4e8b408` |
| **`Moneta-0.9.0-win-x64.exe`** | **`69 709 268` octets** · `FileVersion 0.9.0.0` · `Authenticode: NotSigned` · `SHA-256: 2fd40fc6f3d76be4caa415d423e2c45abaae18db65e6b7d525602214ed89f37d` |
| **`moneta-update.json`** (ECDSA P-256 `Moneta.Release.Alpha.P256`) | **`24 081` octets** · `format = 1` · `SHA-256: 3579d1f4462df31ccfa09a1ccd83a05ba5515d30cffa84130ed043c1f430005f` |
| Copyright incorporé | `Copyright (c) 2026–2027 Roman Cuisset` (vérifié dans `Moneta.App.exe`, `Moneta.UpdateHost.exe` et fenêtre À propos) |
| Licences & notices | `LICENSE` (`1 077` octets, `8d5cbac57d816e51079b96c27047a51d623d979f0d34a45bbd5f8659b8b3d44a`) + **`20`** fichiers dans `ThirdPartyNotices\` (dont `BankPerfect-V5.NOTICE.md`) = **`21`** fichiers requis |
| Contrôles d'altération candidat | `Verify-MonetaCandidate.ps1`: **18/18 OK** ; payload altéré rejeté, signature altérée rejetée, installateur altéré rejeté (`installer-sha256`) |

**Assets publiés sur la préversion GitHub `v0.9.0` (`draft=false`, `prerelease=true`, `latest=false`) :**
`Moneta-0.9.0-win-x64.exe`, `moneta-update.json`, `SHA256SUMS.txt`, `NOTES-DE-VERSION.md` *(anglais en premier, français en deuxième)*, `GUIDE-DE-PREMIERE-UTILISATION.md` *(avec licence MIT intégrée)*.

*Aucun secret, clé privée, donnée personnelle ou fixture de laboratoire n'a été publié. L'installateur publié est exactement celui qui a été qualifié, sans reconstruction.*

---

## 3. Qualification technique, CI, sécurité et performances

### 3.1 Compilations, tests et CI GitHub Actions

| Contrôle | Résultat |
|---|---|
| GitHub Actions CI (run `53011822172`, commit `80dff0e`) | **`success`** (syntaxe PS, build Release, audit NuGet, tests séquentiels `Moneta.Tests` + `Moneta.WpfTests`, smoke test `Moneta.UpdateHost`) |
| Compilation `Moneta.slnx` **Debug** (12 projets) | **0 erreur, 0 avertissement** (`1 m 01 s`) |
| `Moneta.Tests` / `Moneta.WpfTests` **Debug** (séquentiels) | **`1 094 / 1 094`** (`3 m 43 s`) + **`36 / 36`** (`1 m 01 s`) = **`1 130 / 1 130`** (0 échec, 0 ignoré) |
| Compilation `Moneta.slnx` **Release** (12 projets) | **0 erreur, 0 avertissement** (`32 s`) |
| `Moneta.Tests` / `Moneta.WpfTests` **Release** (séquentiels) | **`1 094 / 1 094`** (`3 m 39 s`) + **`36 / 36`** (`51 s`) = **`1 130 / 1 130`** (0 échec, 0 ignoré) |
| Audit NuGet (`--vulnerable --include-transitive`) | **0 dépendance vulnérable** sur les **12 / 12** projets |
| `Moneta.SecurityLab.exe crash` (7 processus isolés) | **7 / 7 réussis** (`create`, `protect`, `rotate`, `backup`, `restore`, `save`, `transaction`) |
| `Moneta.SecurityLab.exe crash-wal` | **Réussi** (WAL récupéré, compagnons fermés) |
| Parité des ressources de localisation | **15 langues × 3 164 clés = `47 460` chaînes** (`AboutWindow.VersionFormat` mis à jour vers Beta dans les 15 langues) |

### 3.2 Contrôles ciblés de performances et mémoire (M54 préservé)

`git diff --stat be9068a..HEAD -- src/Moneta.Infrastructure/ src/Moneta.Core/` confirme **0 modification** du moteur SQLite/chiffrement/recherche depuis M54 (seul `ProtectedSession.cs` a été complété en M55 pour le changement dynamique du délai de verrouillage automatique).

| Contrôle ciblé (Release, corpus synthétiques) | Mesure M57 | Réf. M54 / Objectif |
|---|---:|---|
| Recherche protégée 10 000 ops + 16 Mio PJ (chaud) | **`61,0 ms` / `53,8 ms`** | `< 150 ms` (M50 : `576 ms`) |
| Enregistrement ordinaire 50 000 ops + 16 Mio PJ — **NO-OP** | **`2,2 ms`** | `< 100 ms` (baseline M54 : `14 224,9 ms`) |
| Enregistrement ordinaire 50 000 ops + 16 Mio PJ — **1 op** | **`1 340,2 ms`** | `< 3 000 ms` (M50 : `18 517 ms`) |
| `BENCH-4` isolé (49,04 Mio, processus vierge) — Ouverture | **`+54,3 Mio` (`1,11×`)** | M54 : `1,08×` (M50 : `3,13×`) |
| `BENCH-4` isolé (49,04 Mio, processus vierge) — Save 1 op | **`1 152,7 ms` · `+112,6 Mio` (`2,30×`)** | `≤ 3,00×` (M54 : `2,31×`, M50 : `6,34×`) |

*Note : ces mesures synthétiques dépendent du matériel, du disque et de l'antivirus et ne constituent pas des garanties universelles.*

---

## 4. Qualification des migrations

**Distinction explicite :**
- **Fixtures synthétiques (suite automatisée M56 incluse dans les 1 130 tests) :** matrice paramétrée `v1..v13 → v14` (`13/13`), `v10 → v14`, `v12` protégé → `v14`, refus propre des schémas futurs (`v15`/`v99`).
- **Fixtures réellement générées par les DLL `0.7.0` (`private/m45-qual/compat-070-fixtures/`, copies uniquement) :**
  - `plain-070.moneta` (`f7879555...`, `schema = 12`, **0 pièce jointe**) → schéma `14`, solde `1 204,33 EUR`, sauvegarde préalable créée, original intact bit à bit.
  - `protected-070.moneta` (`2f25a603...`, `schema = 12`, **`doc070.pdf` 31 octets**) → schéma `14`, solde `1 204,33 EUR`, `doc070.pdf` conservée, sauvegarde préalable créée, original intact bit à bit.
  - `backup-070.moneta` (`RestoreProtected`) → schéma `14`, solde `1 204,33 EUR`, `doc070.pdf` conservée, original intact bit à bit.
  - `rotated-070.moneta` (mot de passe `pw2`) → schéma `14`, solde `1 204,33 EUR`, `doc070.pdf` conservée, sauvegarde préalable créée, original intact bit à bit.
- **Compatibilité `0.8.0`/`0.8.1`/`0.8.2` :** schéma 14 inchangé ; formules Extra historiques (`/3`, `/0`) préservées (`Mission53QualificationTests`).

---

## 5. Qualification Hyper-V (`MCW-Win11-x64-Lab`) et vérifications interactives

Environnement : VM existante `MCW-Win11-x64-Lab`, compte standard **`mcw\mcw_qa_lab01`** (`IsAdmin: false`), `Windows 11 Pro (26300 64-bit)`, PowerShell Direct `5.1.26100.9444`. Aucune nouvelle VM créée, aucun accès à `RFW-Windows-Test`, aucune protection Windows modifiée.

### 5.1 Résultats des scénarios automatisés et interactifs

| Scénario | Statut | Preuve |
|---|---|---|
| **Installation propre `0.9.0 Beta` (`TEST A`)** | **Réussi** | `InstallExit=0`, `0.9.0.0`, `ProductVersion=0.9.0+80dff0e...`, `Copyright (c) 2026–2027 Roman Cuisset`, registre `Moneta version 0.9.0`, `Moneta.UpdateHost.exe` unique (`13 182 209` B, smoke exit `2`), lancement `SmokeLaunchAlive=true`, désinstallation propre (`UninstallExit=0`, `RemovedAfterUninstall=true`) |
| **Mise à niveau `0.8.2 → 0.9.0` (`TEST B`)** | **Réussi** | `0.8.2.0 → 0.9.0.0`, `UpgradeExit=0`, `PrefsIntact=true`, `FixtureIntact=true`, `Moneta.UpdateHost.exe` unique (`13 182 209` B) |
| **Tests négatifs et retry (`UpdateHost` direct vs `0.8.2.0`)** | **Réussi** | `TamperedCatalog` (`exit 4`, `invalid/integrity`), `MissingReady` (`exit 3`), `TamperedInstaller_vs_082` (`exit 4`, `invalid/integrity`, `0.8.2.0` maintenue, relance OK), `TruncatedInstaller_vs_082` (`exit 4`, `invalid/integrity`, `0.8.2.0` maintenue, relance OK), `RetryValid_082_to_090_DirectUpdateHost` (`exit 0`, `installed`, `0.9.0.0`, relance OK, préférences & fixtures `plain-070`/`protected-070` intactes) |
| **Vérification interactive Session 1 (opérateur)** | **Réussi** | Confirmation `OK-ABOUT-LICENSE-MIGRATION-PLAIN-PROTECTED-ATTACHMENT-ZONEID3` : À propos **`Bêta 0.9.0`**, `Projet indépendant — Roman Cuisset`, licence MIT via *Voir la licence* (`LICENSE` dans Bloc-notes, `Copyright (c) 2026–2027 Roman Cuisset`), migration interactive `plain-070.moneta` (`1 204,33 EUR` / pointé `1 250,00 EUR` / débit `45,67 EUR` / `10/05/2026` / `Fournisseur 070` / `Achat 070` / `Alimentation` + sauvegarde avant migration + JSON), migration interactive **`protected-070.moneta`** (`1 204,33 EUR`, `Achat 070`, **`doc070.pdf` 31 octets `Enregistrée`** associée correctement) |
| **Installateur manuel avec `ZoneId=3`** | **Réussi** | `Moneta-0.9.0-ZoneId3.exe` lancé en Session 1 sans désactiver les protections : dialogue SmartScreen (*SmartScreen can't be reached right now*, *Unknown Publisher*, *Run / Don't Run*), confirmation manuelle, détection de l'instance Moneta ouverte, fermeture normale, mise à jour et redémarrage réussis *(ne vaut pas qualification complète du parcours automatique via `UpdateHost`)* |

### 5.2 Diagnostic exact des trois anomalies initiales du harnais (0 défaut produit)

1. **Pièce jointe `doc070.pdf` absente dans `plain-070.moneta` :** la lecture SQLite en lecture seule des preuves hôte et VM (`plain-070.moneta` `f7879555...`, `Dossier migré.avant-migration.moneta` `93601016...`, `Dossier migré.moneta` `a25e7af6...`) prouve **`Attachments count = 0`** dans les trois fichiers, conformément à `private/m45-qual/Gen070Fixtures/Program.cs` qui n'attache `doc070.pdf` qu'à `protected-070.moneta`, `backup-070.moneta` et `rotated-070.moneta`. La vérification interactive ultérieure sur `protected-070.moneta` a confirmé la conservation intégrale de `doc070.pdf` (`31` octets, `Enregistrée`).
2. **`LicensePresent: false` (et `NoticeCount: 21` vs `20`) dans `TEST A` :** dans `Invoke-M57VmQualification.ps1`, `Test-Path "$appDir\LICENSE"` avait été évalué **après** l'exécution de `unins000.exe` (preuve involontaire de suppression à la désinstallation). L'audit complémentaire sur l'installation `0.9.0.0` active (`installed090LicenseAudit`) a confirmé `LicenseExists: true` (`1 077` B, `8d5cbac5...`) et exactement **`20`** fichiers dans `ThirdPartyNotices\` (dont `BankPerfect-V5.NOTICE.md`), soit **`21`** fichiers requis. *(Le chiffre `21` relevé dans `TEST A` reflétait probablement un résidu antérieur dans le checkpoint avant désinstallation propre.)*
3. **`TamperedInstaller` / `TruncatedInstaller` retournant `invalid/manifest-version` :** `TEST B` avait d'abord mis à jour la VM en **`0.9.0.0`** avant de tester le catalogue **`0.9.0`** ; `Moneta.UpdateHost/Program.cs` (l. 95–100) vérifie `manifest.IsNewerThan(previous)` avant `OpenVerifiedInstaller`. Rejoués contre **`0.8.2.0`** dans le script complémentaire, les deux scénarios ont retourné **`exit 4`, `invalid/integrity`**, suivis d'un retry valide réussi (`exit 0`, `installed`, `0.9.0.0`).

*Le harnais durable `tools/Test-MonetaWindowsQualification.ps1` (`VmPlan`) a été mis à jour dans le commit `083431a` pour intégrer ces enseignements.*

### 5.3 Limite honnête concernant `FINAL_UNINSTALL`

Le dernier appel de désinstallation dans `Invoke-M57VmQualification.ps1` a retourné **`ExitCode: 0`, `Removed: false`**. Contrairement à `TEST A` (qui fermait le processus smoke avant désinstallation et a vérifié **`UninstallExit: 0, RemovedAfterUninstall: true`**), `finalUninstall` n'a pas fermé `Moneta.App.exe` au préalable, n'a pas activé de `/LOG` de désinstallation et n'a attendu qu'une seconde (`Start-Sleep -Seconds 1`). La suppression finale post-session interactive n'est donc **pas comptabilisée comme intégralement vérifiée** ; en revanche, la restauration Hyper-V ultérieure a intégralement remis la VM à son état initial propre.

### 5.4 Distinction explicite des niveaux de validation (modifications non enregistrées)

- **Tests automatisés WPF STA (`Mission56WpfTests`, 7/7 réussis Debug, Release et CI) :** parcours `MainWindow.OnClosing` avec `_pendingUpdate` → `ConfirmReplacement` (Annuler / Ne pas enregistrer / Enregistrer, dossier ordinaire, protégé, pièce jointe en attente, `QuickEntry` invalide, échec d'enregistrement simulé, garde `_busy`).
- **Tests directs `UpdateHost` (VM M57) :** validation protocolaire/cryptographique (`TamperedCatalog`, `TamperedInstaller`, `TruncatedInstaller`, `MissingReady`, `RetryValid_082_to_090_DirectUpdateHost`, sans `ZoneId=3`).
- **Parcours manuel interactif `ZoneId=3` (VM M57) :** dialogue SmartScreen observé et respecté, détection d'instance ouverte, fermeture normale, installation et relance.
- **Catalogue public après publication :** vérifié via `Verify-MonetaRelease.ps1 -FullDownload` et `UpdateClient` isolé (voir § 7).
- **Non rejoué en M57 :** parcours GUI interactif complet déclenché par un serveur HTTP Lab loopback (le binaire de production ne cible que GitHub HTTPS, sans reconstruction `-p:MonetaLab=true`).

### 5.5 Restauration Hyper-V et inventaire des checkpoints

Vérifié le **31 décembre 2026 à 18:42:57 UTC (`21:42:57+03:00`)** :
- **`VmStateAfterRestore: Off`**
- **Checkpoint temporaire créé puis supprimé exclusivement :** `M57-Temp-Qualification` (`3f58685d-431a-497e-87d1-0e8b8b27dc80`) — **`TempCheckpointRemoved: true`**
- **Checkpoints préexistants (`PreCount: 4` → `PostCount: 4`, `PreExistingCheckpointsIntact: true`) :**
  1. `04798105-5553-41a8-90c1-06930f1319c7` — `01 - Windows 11 x64 propre`
  2. `ebd19ff8-bc8b-43d2-8f6e-84842612f07c` — `Avant essais Moneta Alpha 0.1.0`
  3. `59744115-1c52-4499-8941-809d9d19907c` — `Avant qualification produit MCW 20261123-165324`
  4. `14b1edf1-3a19-405b-b8d9-42f39b0e651d` — `04 - Avant qualification consolidee 2aae176`

---

## 6. Qualification visuelle (application et sites web)

- **Application `Moneta 0.9.0 Beta` (10/10 captures générées et inspectées) :** `MainWindow` (FR/EN, Clair/Sombre `1280×720`), `AboutWindow` (FR Sombre **`Bêta 0.9.0`**, EN Clair **`Beta 0.9.0`**), `UpdateWindow` (notes réelles `0.9.0.md` : EN Sombre, FR Clair, repli DE Sombre vers anglais avec notice explicite) et `SettingsWindow` (FR Sombre). Contraste net, 0 menu vide, 0 régression M55. *Remarque cosmétique mineure non bloquante :* le libellé `"rapproché hérité..."` / `"reconciled in so..."` est tronqué par points de suspension en `1280×720`.
- **Sites web en direct (captures Chrome headless inspectées) :** l'inspection visuelle initiale de `moneta-site` a intercepté des badges/titres `Alpha 0.9.0` encore codés en dur dans `Footer.astro`, `Home.astro`, `InnerPage.astro`, `Layout.astro` et certains paragraphes de statut. Tous ont été corrigés vers **`Beta 0.9.0`** dans le commit `3ea0c8c` (en préservant `0.7.1 Alpha` et `0.8.0 Alpha`), re-déployés et re-vérifiés visuellement.

---

## 7. Vérifications post-publication et déploiements web

### 7.1 GitHub Release `v0.9.0`
- **`tools/Verify-MonetaRelease.ps1 -FullDownload` :** **`RELEASE VERIFY OK`** (`mode=FULL_STREAM_VERIFIED`, **`13/13`** contrôles : non-brouillon, tag `v0.9.0`, `isPrerelease=true`, commit `80dff0e6e224082081b30da08ab79c882211589c`, présence des 5 assets, téléchargement intégral HTTP 200 des **69 709 268 octets**, SHA-256 `2fd40fc6...`, digest API GitHub, signature ECDSA P-256 du catalogue).
- **`UpdateClient` isolé (zéro écriture dans `%LOCALAPPDATA%\Moneta`) :**
  - `CheckAsync(0.8.2)` → détecte **`0.9.0`** (`sha=2fd40fc6...`, `size=69709268`).
  - `CheckAsync(0.9.0)` (canal `Prerelease` par défaut) → **`null`** *(à jour)*.
  - `CheckAsync(0.9.0, UpdateTrack.Stable)` → **`null`** *(aucune rétrogradation ni préversion)*.

### 7.2 Site officiel (`Roman-Cuisset/moneta-site` — 15 langues)
- **URL :** <https://moneta-site.pages.dev/>
- **Commits :** `d0dd66c` → `3ea0c8c` (poussés sur `main`, `astro check` 0 erreur/0 avertissement/0 indice, `astro build` 92 pages, `npm test` **10/10**).
- **Vérification en direct Cloudflare Pages :** **`15 / 15`** pages d'accueil HTTP 200 affichant **`Beta 0.9.0`** (zéro `Alpha 0.9.0`) + avertissement `id="upgrade-071"` vérifié sur `en/download/` et `fr/telecharger/`.

### 7.3 Site personnel (`Roman-Cuisset/roman-cuisset` — 9 langues réelles du dépôt)
- **URL :** <https://roman-cuisset.pages.dev/>
- **Langues réelles présentes et actualisées (9/9) :** `fr`, `en`, `ru`, `de`, `es`, `it`, `pt`, `zh`, `ja`. *(Transparence : le dépôt contient le japonais `ja` plutôt que l'ukrainien `uk` ; aucune langue n'a été supprimée ni ajoutée, et aucun autre projet — `MicCamWatch`, `OctetLedger`, `Octelyo`, `RFW Windows` — n'a été modifié.)*
- **Commit :** `7f81f5e` (poussé sur `main`, `astro check` 0 erreur/0 avertissement/0 indice, `astro build` 92 pages).
- **Vérification en direct Cloudflare Pages :** **`9 / 9`** pages `/projects/moneta/` HTTP 200 affichant `0.9.0` et `Beta` (`Bêta`).

---

## 8. Liste des commits et pushes des trois dépôts

- **`Roman-Cuisset/Moneta` (`main`) :**
  - `fc9693b` — `chore(release): bump version to 0.9.0 and label About dialog as Beta across 15 languages`
  - `80dff0e` — `docs(release): add 0.9.0 Beta notes (EN-first/FR-second) and update release docs` *(**tag `v0.9.0`**)*
  - `0180560` — `docs(readme): update EN and FR READMEs for Moneta 0.9.0 Beta`
  - `083431a` — `fix(qual): document M57 harness lessons in VmPlan (LICENSE timing, older-version negatives, attachments, uninstall wait)`
  - *(commit final)* — `docs(m57): add Mission 57 report and update roadmap`
- **`Roman-Cuisset/moneta-site` (`main`) :**
  - `d0dd66c` — `feat: update official site to Moneta 0.9.0 Beta across 15 languages (M57)`
  - `3ea0c8c` — `fix: replace remaining current-release Alpha badges and labels with Beta 0.9.0 across templates and 15 languages`
- **`Roman-Cuisset/roman-cuisset` (`main`) :**
  - `7f81f5e` — `content(moneta): update Moneta entry to 0.9.0 Beta across 9 languages (M57)`

---

## 9. Limitations connues et scénarios non vérifiés

- **Absence de signature Authenticode (`NotSigned`) :** Windows SmartScreen affiche un avertissement d'éditeur inconnu lors du téléchargement manuel (`ZoneId=3`). La signature ECDSA P-256 du catalogue ne remplace pas Authenticode.
- **Aucune récupération de mot de passe** sur les dossiers protégés (`MONETASE v1`) et les sauvegardes chiffrées.
- **Mise à niveau depuis `0.7.1 Alpha` :** procédure manuelle requise une seule fois (sans désinstallation préalable).
- **`FINAL_UNINSTALL`** après la session interactive : `ExitCode: 0`, `Removed: false` après 1 s faute de fermeture préalable de `Moneta.App.exe` et d'un `/LOG` (désinstallation propre vérifiée dans `TEST A`, VM restaurée à `Off`).
- **Hors périmètre M57 :** `Audit` cryptographique externe indépendant, relecture linguistique native des 13 langues ajoutées, test lecteur d'écran (NVDA/Narrateur), bascule multi-DPI physique (100/150/200 %), machine physique 8 Gio RAM avec dossier ≥ 256 Mio, parcours GUI interactif via serveur HTTP Lab dédié.

---

## 10. Transmission concise vers M58 (préparation 1.0.0 Stable)

- **Point de départ :** `main` (et `v0.9.0` publié sur `80dff0e`), **schéma SQLite 14**, **`MONETASE v1`**, **`MONETADR v2`**, catalogue **`format = 1`**, **`1 130 / 1 130`** tests Debug & Release, CI `push`/`PR` active.
- **Périmètre M58 :** contrat permanent 1.0.0 — migration atomique sur place (ordinaire & protégé), journal d'intention et reprise sur coupure, rétention vérifiée 30 jours, `BackupFamilyId` stable indépendant du sel PBKDF2, et consolidation unique du **schéma SQLite 15** (incluant l'index `Attachments(transaction_id)` proposé en M54).
- **Périmètre M59 :** installateur Inno Setup multilingue, relecture native des 13 langues restantes, `packages.lock.json`, attestations CI, accessibilité clavier/lecteur d'écran, multi-DPI physique et qualification matérielle 8 Gio RAM.
- **Périmètre M60 :** qualification RC et publication de **Moneta 1.0.0 Stable** (`prerelease: false`).
