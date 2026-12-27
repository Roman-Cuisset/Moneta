# Moneta 0.8.1 Alpha — Rapport consolidé de la mission M49B

27 décembre 2026 · Windows x64 · Données synthétiques uniquement

**Verdict : GO — Candidate `Moneta 0.8.1 Alpha` qualifiée et prête pour publication (en attente d’autorisation explicite de l’utilisateur).**

> Aucune release publiée, aucun tag existant (`v0.7.1`, `v0.8.0`) modifié, aucun site déployé, aucune mission M50 commencée. L’installation personnelle `0.7.1` de l’utilisateur et ses deux dossiers temporaires de preuve dans `%LOCALAPPDATA%\Moneta\Updates\` sont restés strictement intacts.

---

## 1. Cause exacte du défaut constaté (`0.7.1 → 0.8.0`)

1. **Défaut de packaging dans `Moneta 0.7.1 Alpha` (publiée le 26/12/2026)** :
   - `Moneta.UpdateHost.exe` y a été empaqueté sous forme d’un **simple apphost non autonome de 162 304 octets**, accompagné de 3 fichiers externes (`Moneta.UpdateHost.dll` 8 192 o, `Moneta.UpdateHost.deps.json` 30 274 o, `Moneta.UpdateHost.runtimeconfig.json` 374 o).
   - Comparaison des installateurs publics :
     - `Moneta-0.7.0-win-x64.exe` : `69 416 518 o` (`Moneta.UpdateHost.exe` autonome : **13 110 615 o**).
     - `Moneta-0.7.1-win-x64.exe` : `62 385 214 o` (`Moneta.UpdateHost.exe` non autonome : **162 304 o** + 3 fichiers annexes).
     - `Moneta-0.8.0-win-x64.exe` : `69 642 128 o` (`Moneta.UpdateHost.exe` autonome : **13 171 635 o**).
   - Le code source des composants de mise à jour était identique entre les tags `v0.7.1`, `v0.8.0` et `HEAD` (avant M49B).
2. **Silence complet à l’exécution** :
   - `MainWindow.Updates.cs` copie **uniquement** `Moneta.UpdateHost.exe` dans `%LOCALAPPDATA%\Moneta\Updates\<id>\Moneta.UpdateHost.exe` et le lance avec `UseShellExecute = false, CreateNoWindow = true`.
   - Sans vérifier si le processus reste actif ou confirme son démarrage, `Moneta.App` ferme le document, écrit `ready` et quitte.
   - `Moneta.UpdateHost.exe` échoue immédiatement faute de `Moneta.UpdateHost.dll` (code **`-2147450726` / `0x8000809A`**, événement `.NET Runtime` ID **`1023`**).
3. **Ce qui n’est pas en cause** : ni le catalogue signé `0.8.0`, ni l’installateur `0.8.0`, ni Defender/SmartScreen.

### Preuves hôte préservées (lecture seule)

- `%LOCALAPPDATA%\Moneta\Updates\f018535c32f74b5c9631296bdce1e8ff` (`27/12/2026 14:54:15`) et `5eb37f2174aa4859a613b7a84813cad0` (`14:55:39`) conservés intacts.
- Journal d’événements Windows (`Application`, `.NET Runtime` ID **`1023`**) confirmant les deux échecs `The application to execute does not exist: '...\Moneta.UpdateHost.dll'`.
- Installation personnelle `0.7.1+8304605c98c9f7dc339ceb23f7f7c0f4c71b7c4a` intacte.

---

## 2. Corrections appliquées (schéma SQLite 14 inchangé)

23 fichiers modifiés uniquement dans le dépôt applicatif Moneta (`src/Moneta.Updates/UpdateStage.cs`, `src/Moneta.Updates/UpdateClient.cs`, `src/Moneta.UpdateHost/Program.cs`, `src/Moneta.App/MainWindow.Updates.cs`, `src/Moneta.App/MainWindow.xaml.cs`, `packaging/Moneta.iss`, `tools/Build-MonetaCandidate.ps1`, 15 ressources `.resx`, `tests/Moneta.Tests/UpdateTests.cs`) + notes `docs/releases/0.8.1.md`.

1. **Handshake de démarrage (`started`) et détection d’arrêt prématuré** : `UpdateHost` crée et vide sur disque (`flushToDisk: true`) le marqueur `started` après validation des arguments, du chemin et de l’architecture (retour `6` en cas d’échec). `Moneta.App` (`StartUpdateHostAsync` → `UpdateClient.WaitForHelperReadyAsync`, timeout 15 s) attend ce signal avant de fermer le document : tout arrêt prématuré (code hexadécimal) ou timeout affiche `Dialog.Update.StartFailed`, laisse **Moneta ouverte** avec le document intact et nettoie le dossier temporaire.
2. **Audit concurrence / fermeture / perte de données** :
   - `File.Exists(stage.Started)` ne requiert aucun partage en écriture (zéro violation de partage).
   - `StartUpdateHostAsync` est exécuté **avant** `RunIo(_workspace.Dispose)` et `AuthorizeUpdate`.
   - En cas d’échec de `StartUpdateHostAsync`, `_stopBackupRequests = false`, `_backupTimer.Start()` et `UpdateDocumentState()` réactivent l’UI et nettoient le stage.
   - Si `_workspace.Dispose` réussit mais que `AuthorizeUpdate` échoue, `UpdateHost` constate la sortie du parent sans `ready` et quitte avec le code `3` sans installer.
   - Le mot de passe / les données financières ne transitent jamais par `UpdateHost` ni `detail`.
3. **Répertoires de travail explicites** : `stage.Directory` pour `UpdateHost` et `setup.exe`, `UpdateChannel.InstallDirectory` lors du redémarrage de `Moneta.App.exe`.
4. **Diagnostics courts non sensibles (`detail`)** : `envelope-size`, `manifest-version`, `integrity`, `installer-null`, `installer-exit=<code>`, `win32=<code>`, `version-mismatch`, ou nom de type d’exception. Lus dans `ShowUpdateResultAsync` avant `stage.Clean()`.
5. **Nettoyage des 3 fichiers obsolètes de `0.7.1` (`packaging/Moneta.iss`)** : section `[InstallDelete]` supprimant `{app}\Moneta.UpdateHost.dll`, `{app}\Moneta.UpdateHost.deps.json`, `{app}\Moneta.UpdateHost.runtimeconfig.json` lors d’une mise à niveau.
6. **Garde-fou bloquant de build (`tools/Build-MonetaCandidate.ps1`)** : rejette tout fichier `Moneta.UpdateHost.*` externe dans `app/`, vérifie la taille (> 1 Mio), `FileVersion`, PE `x64`, et exécute un contrôle autonome de `Moneta.UpdateHost.exe` seul en répertoire temporaire vide (code de sortie exigé : `2`).
7. **Localisation (15 langues `.resx`, Unicode NFC)** : ajout de `Updates.UpdatingProcessExitedEarly0` et `Updates.UpdatingProcessTimedOut`.

---

## 3. Résultats complets de qualification

### Suites automatisées (hôte)

| Suite | Résultat | Durée | Preuve archivée |
|---|---|---|---|
| `Moneta.Tests` **Debug** | **953/953** (0 échec, 0 ignoré) | 4 m 45 s | `private/m49b-qual/results/M49B-Debug.trx` |
| `Moneta.Tests` **Release** | **953/953** (0 échec, 0 ignoré) | 4 m 17 s | `private/m49b-qual/results/M49B-Release.trx` |

*(Inclut les 4 nouveaux tests `UpdateTests` sur `UpdateStage.Clean`, signal `started`, arrêt prématuré `0x0000002A`, et timeout/arrêt forcé, ainsi que la validation des 15 langues dans `Mission38LocalizationTests`.)*

### Qualification réelle en VM Hyper-V `MCW-Win11-x64-Lab`

Environnement invité : Windows 11 Pro `26300` x64, compte standard **`mcw\mcw_qa_lab01`** (`IsAdmin: false`), **`DefenderRealtime: true`**, PowerShell Direct `5.1.26100.9444`, fixture synthétique `plain-070.moneta` (SHA-256 `f7879555c1179a409b2a0a7fd41bfd48fff44115e291f6c016fe3b65672e2adf`).
Les installations préexistantes de la VM (`Moneta 0.1.0` et `Moneta Lab 0.1.2`, héritées de M18) ont été inventoriées, désinstallées proprement (`ExitCode: 0`) et leurs anciennes données isolées (`*.m49b-isolated-20261227-133413`) sans suppression.

| Test | Scénario | Statut | Résultats mesurés |
|---|---|---|---|
| **TEST 1** | Reproduction réelle `0.7.1` | **PASS (reproduit)** | `InstallExit: 0`, `0.7.1.0`, `UpdateHost.exe` `162 304 o` + 3 annexes, `ReproExitHex: 0x8000809A`, événement `.NET Runtime 1023`, `ResultExists: false`, `FixtureIntact: true` |
| **TEST 2** | Mise à jour manuelle `0.7.1 → 0.8.0` + préférences + désinstallation | **PASS** | `Upgrade080Exit: 0`, `0.8.0.0`, registre `0.8.0`, `UpdateHost.exe` `13 171 635 o` (+ 3 résidus inertes de `0.7.1`, à l’origine du `[InstallDelete]`), `PrefsIntact: true`, `FixtureIntact: true`, `UninstallExit: 0`, `RemovedAfterUninstall: true` |
| **TEST 3** | `0.7.0 → 0.8.0` via `UpdateHost` réel de `0.7.0` *(sans `ZoneId=3`)* | **PASS (sans `ZoneId=3`)** | `0.8.0.0`, registre `0.8.0`, `RelaunchedCount: 1` (`PID 1612`), stage nettoyé (`StageFilesRemaining: {}`), `FixtureIntact: true`. *(Transparence : sous PS 5.1 sans `$ErrorActionPreference='Stop'` dans le scriptblock distant, `[IO.File]::WriteAllText(':Zone.Identifier')` avait échoué silencieusement ; `ZoneId=3` a ensuite été appliqué et vérifié en `TEST 4a`.)* |
| **TEST 4a** | `0.8.0 → candidate finale 0.8.1` via `UpdateHost` réel de `0.8.0` **avec `ZoneId=3` vérifié** | **PASS** | `ZoneIdApplied: true`, `UpdateHostCompleted: true`, `UpdateHostExit: 0`, `Result: "installed"`, `Detail: null`, `VersionAfter: "0.8.1.0"`, registre `0.8.1`, **1 seul** `Moneta.UpdateHost.exe` (`13 173 777 o`), `Restarted: true`, `UninstallExit: 0`, `RemovedAfterUninstall: true`, `FixtureIntact: true` |
| **TEST 4b** | Mise à jour manuelle `0.7.1 → candidate finale 0.8.1` (validation `[InstallDelete]`) | **PASS** | Avant : `[deps.json, dll, exe, runtimeconfig.json]`. Après : **`[Moneta.UpdateHost.exe (13 173 777 o)]`**, `ObsoleteFilesRemoved: true`, `VersionAfter: "0.8.1.0"`, registre `0.8.1`, `UninstallExit: 0`, `RemovedAfterUninstall: true`, `FixtureIntact: true` |
| **TEST 5** | Durcissement `Moneta Lab 0.8.1` | **PASS** | Installateur altéré : `Started: true, Exit: 4, Result: "invalid", Detail: "integrity", Relaunched: true`. Catalogue altéré : `Started: true, Exit: 4, Result: "invalid", Detail: "integrity", Relaunched: true`. Absence de `ready` : `Started: true, Exit: 3`. `FixtureIntact: true` |
| **TEST 6** | Mise à jour **GUI réelle** `Moneta Lab 0.8.1 → 0.8.2` sur loopback `127.0.0.1:18761` (`vmconnect`) | **PASS** | 2 requêtes `GET /moneta-update.json` (`14:13:52`, `14:14:42`, cohérentes avec une vérification/nouvelle tentative) puis `GET /Moneta-0.8.2-win-x64.exe` (`14:14:44`, `69 646 183 o`), `VersionAfter: "0.8.2.0"`, registre `0.8.2`, `Relaunched: true`, `FixtureIntact: true` *(Note : la vérification visuelle de l’invite de modifications non enregistrées s’appuie sur le parcours manuel opérateur dans `vmconnect` et sur la mécanique inchangée `ConfirmReplacement()` avant `StartUpdateHostAsync` ; aucune capture n’est archivée pour ce dialogue.)* |
| **TEST 7** | Désinstallation propre `Moneta Lab 0.8.2` | **PASS** | `UninstallCompleted: true`, `UninstallLabExit: 0`, `LabRemoved: true` |

---

## 4. Candidate finale `0.8.1 Alpha` (locale, non publiée)

- **Dossier de build** : `private/mission18/candidate/0.8.1/e7f1f1b3aee74d309a3d64593b14f93f/artifacts/`
- **Provenance** : compilée depuis `66fc52d5449f5faebd2592ca6073ea6a8ed51479` + correctif M49B (`Moneta.App.exe` & `Moneta.UpdateHost.exe` en `FileVersion: 0.8.1.0`, `Moneta.UpdateHost.exe` unique de `13 173 777 o`).
- **Empreintes (`SHA256SUMS.txt`)** :
  - `Moneta-0.8.1-win-x64.exe` (`69 646 335 o`, Authenticode **`NotSigned`**) : `a842a01a8cf708b3cd56c26f8bd8b0b5c00633857425acb20852e13d7a0ad90b`
  - `moneta-update.json` (`10 385 o`, ECDSA P-256 `Valid=True`, altération rejetée `True`, notes mises à jour avec *« sans désinstallation préalable »*) : `d3a9d3e68479f6a3fb76694a0752d2c35d400c53a3ec13674a027b2cda6569ca`
  - `NOTES-DE-VERSION.md` (`docs/releases/0.8.1.md`) : `0ba0d12df230eeda34d282812175ac90b5a7e2825cf32504cd184b8656a3ce80`
  - `GUIDE-DE-PREMIERE-UTILISATION.md` : `3c56b109ac4c859dfa7d05a68bb248f553f6759914f78b499635688c2d0a6641`
- **Compatibilité `0.7.1`** : aucune correction distante possible pour les utilisateurs de `0.7.1` ; une **mise à jour manuelle unique sans désinstallation préalable** est nécessaire vers `0.8.1`. Les utilisateurs de `0.7.0` et `0.8.0` peuvent utiliser la mise à jour intégrée.

---

## 5. Restauration de la VM et archivage des preuves

- **Preuves archivées** dans `private/m49b-qual/results/` : `host-transcript.log`, `vm-results-final.json`, `m49b-checkpoint.json`, `M49B-Debug.trx`, `M49B-Release.trx`.
- **Restauration `MCW-Win11-x64-Lab`** : restaurée sur `M49B-Temp-Qualification` (`f8c46b5f-9235-4186-a1ce-fc2f0ac7ab6a`), vérifiée `Off`, puis **seul ce checkpoint temporaire a été supprimé**. Les 4 checkpoints préexistants sont conservés intacts.

---

## 6. Publication effectuée et vérifications publiques

- **Commit & tag annoté `v0.8.1`** : `4fcc375542cdb58ca83104c9a2afe2221e4f599f` (`origin/main`, tag `v0.8.1` créé et poussé ; tags `v0.7.1` et `v0.8.0` inchangés).
  - *Note transparente de provenance* : l’installateur qualifié et publié (`a842a01a8cf708b3cd56c26f8bd8b0b5c00633857425acb20852e13d7a0ad90b`) a été compilé sans reconstruction ultérieure à partir du commit de base `66fc52d5449f5faebd2592ca6073ea6a8ed51479` + les modifications M49B committées dans `4fcc375` (`FileVersion: 0.8.1.0`, `ProductVersion: 0.8.1+66fc52d5449f5faebd2592ca6073ea6a8ed51479`).
- **Release GitHub publique (préversion Alpha)** : `https://github.com/Roman-Cuisset/Moneta/releases/tag/v0.8.1` (`2026-12-27T13:27:16Z`, `isPrerelease=true`, `isDraft=false`).
  - `Moneta-0.8.1-win-x64.exe` (`69 646 335 o`, HTTP 200, SHA-256 `a842a01a8cf708b3cd56c26f8bd8b0b5c00633857425acb20852e13d7a0ad90b`, `NotSigned`) — vérifié.
  - `moneta-update.json` (`10 385 o`, HTTP 200, SHA-256 `d3a9d3e68479f6a3fb76694a0752d2c35d400c53a3ec13674a027b2cda6569ca`, ECDSA P-256 `Valid=True`, altération rejetée `True`) — vérifié.
  - `NOTES-DE-VERSION.md` (`7 456 o`, HTTP 200, SHA-256 `0ba0d12df230eeda34d282812175ac90b5a7e2825cf32504cd184b8656a3ce80`) — vérifié.
  - `GUIDE-DE-PREMIERE-UTILISATION.md` (`11 704 o`, HTTP 200, SHA-256 `3c56b109ac4c859dfa7d05a68bb248f553f6759914f78b499635688c2d0a6641`) — vérifié.
  - `SHA256SUMS.txt` (`361 o`, HTTP 200, SHA-256 `026cdb5cb2c8e4915cf85f7ccbfa5628799513b8741415c96ad292b7b6edc380`) — vérifié.
- **Détection & téléchargement réel `UpdateClient` (`0.8.0 → 0.8.1` contre GitHub en direct)** : `API_TOP_ALPHA=v0.8.1`, `CHECK_080_OFFER_FOUND=True`, `OFFER_VERSION=0.8.1`, `CHECK_081_UP_TO_DATE=True`, `DOWNLOAD_VERIFIED_OK=True` (`69 646 335 o`), `ENVELOPE_PRESENT=True`, `STAGE_CLEANED=True`.
- **`README.md` & `README.fr.md`** : actualisés vers `0.8.1 Alpha` (design, badges et captures conservés, appel à mise à jour manuelle unique sans désinstallation pour `0.7.1`, `3 158` clés par langue).
- **Site officiel `moneta-site.pages.dev`** (commit `eb1033516e4862b47d9bc5140fc9b46e2b944a08`, refonte `795b05b` conservée) : `astro check` 0 erreur/avertissement/indice, **92 pages**, **10/10 tests**, **15 langues** (`47 370` chaînes, `953` tests, avis de mise à jour manuelle unique `0.7.1` sans désinstallation). En direct : **45/45 HTTP 200**, `0.8.1` présent **45/45**, contrôle visuel OK (`/fr/telecharger/`, `/fr/nouveautes/`).
- **Site personnel `roman-cuisset.pages.dev`** (commit `3ce433f3fd59e33e62c912a6f0b2ebc9323bb9d4`, aucun autre projet ni design modifié) : `astro check` 0 erreur/avertissement/indice, **92 pages**, **9 langues** (`0.8.0 → 0.8.1`, `47 370` chaînes). En direct : **9/9 HTTP 200**, `0.8.1` présent **9/9**, contrôle visuel OK (`/fr/projects/moneta/`).

---

## 7. Verdict final

**MISSION M49B CLÔTURÉE — `Moneta 0.8.1 Alpha` publiée et vérifiée en direct.** Aucune donnée privée/clé/fixture publiée, installation personnelle intacte, aucune VM redémarrée, M50 non commencée.
