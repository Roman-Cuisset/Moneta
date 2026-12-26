# Moneta 0.7.1 Alpha — Rapport consolidé de la mission 45

26 décembre 2026 · Windows x64 · Données synthétiques uniquement

**Verdict : GO — Moneta `0.7.1` Alpha qualifiée et autorisée à la publication** (selon le périmètre révisé par l’utilisateur : report à `0.9.0 Beta` de la VM Hyper-V dédiée / coupures brutales de VM, de la machine réelle 8 Gio RAM et des transitions physiques `Win+L` / veille-reprise).

> Aucune modification du tag `v0.7.0` ni de ses 5 artefacts publics. Aucun développement `0.8.0` commencé. Aucune VM existante (`RFW-Windows-Test`, `MCW-Win11-x64-Lab`) modifiée.

> Cet audit et cette qualification ont été réalisés par des outils et agents IA. **Ils ne constituent pas une certification cryptographique externe indépendante.**

## 1. État initial du dépôt et de l’environnement

- **Dépôt** : `C:\Users\stcui\Documents\moneta` (tag `v0.7.0` : `3a9f6987a3141aa5e2face713322f178eb15854b`, complément M44 : `8304605`).
- **Preuves M44 vérifiées présentes** : `draft-threshold.json`, `capacity-limits.json`, `bench-070-published.json`, `Online070.json`, `visual-15x2/` (184 PNG), `Test-M44VhdxSaturation.ps1`.
- **Sites** : `../moneta-site` (`3e8cedd`), `../roman-cuisset` (`92747c5`).
- **Environnement hôte** : Windows 11 Professionnel Insider Preview `10.0.26320` (12 processeurs logiques, 31,75 Gio RAM).
  - `C:\` (NTFS) : ~25,9–27,8 Gio libres (95 % utilisé — non saturé).
  - `D:\` (exFAT externe) : ~277,5–278,0 Gio libres.
  - `E:\` (FAT32 externe) : ~133,5 Gio libres.
  - `Check-M45HyperV.ps1` : Hyper-V disponible, `MCW-Win11-x64-Lab` et `RFW-Windows-Test` arrêtées (non modifiées). Services `CmService`, `HvHost`, `vmcompute`, `vmms` tous `Running`.
  - .NET SDK : `10.0.401`, `11.0.101` ; runtimes `10.0.16`.
  - Inno Setup `6.7.4` : `private/mission18/toolchain/inno/ISCC.exe`.
  - Clé CNG : `Moneta.Release.Alpha.P256` (`ECDSA_P256`).

## 2. Reproduction déterministe et correction de la course `Save`/`Lock`

- **Reproduction déterministe sur 0.7.0 inchangé** (`Mission45Tests.SaveThenConcurrentLockAfterDiskCommit_ReproAndFix`) via `MonetaFile.PublicationProbe` (`stage == "verified"`), sans `Thread.Sleep` :
  - `DocumentException: Authentification impossible ou fichier endommagé.`
  - `ProtectedSession.RequireOpen()` (l. 93) → `ProtectedSession.ConfirmSavedOrDiscarded()` (l. 139) → `DocumentWorkspace.Save()` (l. 483).
- **Architecture de la correction** :
  - **Ordre de verrouillage strict documenté** : `ProtectedSession.sync` → `DocumentWorkspace._stateSync` (jamais inversé ; aucun appel WPF `Dispatcher` ni événement sous verrou).
  - **`ProtectedSession.cs`** : `IsLockRequested`, `CommitEpoch` monotone, `UseCommit(Action<MonetaFile, Action, CancellationToken>)` (purge le brouillon obsolète et incrémente `CommitEpoch` sous `sync` après validation disque, même si `locking != 0`), et `StageDraftIfCurrent(payload, expectedCommitEpoch)`.
  - **`DocumentWorkspace.cs`** : `SaveState` (`NotStarted`, `InProgress`, `Committed`, `Failed`, `CommittedThenLocked`) et `SaveOutcome` via `SaveWithOutcome`. Aucune fausse erreur ni réaffectation de `_savedSnapshot`/`_committedAttachmentCounts`/`Model` si verrouillé après commit. `SaveProtectedAs` dispose immédiatement `copy` en cas de verrouillage concurrent. `Unlock` refuse de réintroduire `Model` si verrouillé en parallèle. Détachement/libération de stockage hors `_stateSync`. `_stateSync` protège `_pendingAttachments` / `_committedAttachmentCounts`.
  - **`MainWindow.Security.cs` & `MainWindow.xaml.cs`** : `LockNowAsync` capture brouillon + `CommitEpoch` + états des fenêtres modales sur le `Dispatcher`, applique immédiatement `ApplyLockedVisualState`, puis scelle sur thread de fond (zéro blocage de 20 s du `Dispatcher`). `SaveAsync` ne déclenche `BackupKind.AfterSave` que sur `Committed`.

## 3. Brouillons binaires v2 (`MONETADR`) et suppression du surcoût Base64

- Nouveau format binaire interne **`MONETADR` v2** dans `DraftSnapshot.cs` : en-tête 16 octets (`MONETADR`, version `2`, longueur JSON), métadonnées JSON UTF-8 sans Base64, table binaire brute des pièces jointes.
- **Compatibilité** : lecture stricte v2 + ancien format JSON v1. Rejet des troncatures (< 16 octets inclus), octets excédentaires, versions inconnues, longueurs malveillantes (`int.MaxValue`, `-1`) et JSON invalide sous `DocumentException(DocumentError.Corrupt)`.
- **Pré-contrôle avant intégration** : `DocumentWorkspace.StageAttachmentAdd` appelle `DraftSnapshot.MeasureBinarySize` et refuse proprement (`Security.DraftCapacityRefused`) toute pièce faisant dépasser **64 Mio** *avant* admission.
- **Mesures `DRAFT_V2` (`private/m45-qual/results/bench-071.json`)** :
  - `16 MiB` → `13,2 ms` sérialisation / `16,5 ms` scellement AES-GCM.
  - `47 MiB` → `26,0 ms` / `51,5 ms` (vs `62,67 MiB` en v1).
  - `48 MiB` → `16,2 ms` / `40,5 ms` (**refusé** en v1 Base64).
  - `56 MiB` → `32,0 ms` / `68,9 ms` (**refusé** en v1 Base64).

## 4. Conservation des fenêtres modales financières (`IRecoverableModal`)

- Interface `IRecoverableModal` + enregistrement non-WPF versionné `ModalDraftState` (aucune référence WPF vivante, aucun mot de passe ni secret capturé).
- Implémentée sur **7 fenêtres financières** : `TransactionWindow`, `TransferWindow`, `ReconciliationWindow`, `BudgetEditorWindow`, `ScheduleEditorWindow`, `RulesWindow`, `LoanWindow`.
- Au verrouillage : capture puis fermeture immédiate de toutes les fenêtres possédées (y compris `BackupHistoryWindow` via `ForceCloseForLock()`).
- Au déverrouillage : contrôle de `DocumentId` et de la révision, restauration **sans validation automatique**, notification `Security.ModalRestoredNotice`.

## 5. Corrections secondaires et localisation (15 langues)

- `MainWindow.Security.cs` : `using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));`.
- `BackupHistoryWindow.xaml.cs` : `_windowCts` (passé à `_loadProtected`, annulé/libéré à la fermeture) + `ForceCloseForLock()`.
- `MainWindow.Backups.cs` : snapshot de `IsProtected` et `SessionGeneration` dans `BackupJob`.
- **7 clés** mises à jour/ajoutées dans les **15 `.resx`** en Unicode NFC : `Security.DraftSealFailedTitle`, `Security.DraftSealFailedDetail`, `Security.DraftCapacityRefused`, `Security.SavedBeforeLockNotice`, `Security.SavedCopyBeforeLockNotice`, `Security.BackupSkippedLocked`, `Security.ModalRestoredNotice`.

## 6. Résultats de qualification (candidat `0.7.1`)

| Vérification | Statut | Résultat mesuré / Preuve |
|---|---|---|
| Restauration & Audit NuGet (`NuGetAuditMode=all`) | **PASS** | 0 paquet vulnérable sur les 11 projets |
| Build & Suite Debug (`M45-Debug.trx`) | **PASS** | 0 erreur, 0 avertissement · **922/922** (3 m 29 s, +9 tests M45) |
| Build & Suite Release (`M45-Release.trx`) | **PASS** | 0 erreur, 0 avertissement · **922/922** (3 m 32 s) |
| `Moneta.DropDownTests` Release | **PASS** | **300/300** + duplication rapide `fr-FR`, `en-US`, `de` (**3/3**) |
| `Moneta.SecurityLab crash` Release | **PASS** | **7/7** interruptions réelles de processus |
| `Moneta.SecurityLab historical` | **PASS** | `legacy-v10` & `migrated-v11` intacts bit à bit, digest schéma 12 `1ACD7939...` |
| Dossier réel SQLite **> 256 Mio** (`near-256mib.json`) | **PASS** | `351,39 Mio` (`52 000` op. + `128 Mio` pièces) rejeté proprement (`SizeLimit`) |
| Dossier réel SQLite **244,22 Mio** (`near-256mib-under.json`) | **PASS** | `27 000` op. + `128 Mio` pièces : `ProtectCopy` **14,9 s**, `Save` **13,75 s**, `Backup` **7,72 s**, dépassement rejeté (`InvalidAttachment`), `Restore` **13,60 s**, `ChangePassword` **6,67 s**, `Lock/Unlock` **OK** |
| Benchmarks 100k protégés (`bench-071.json`, moy. 2 essais) | **PASS** | `open` 7,27 s · `first_page` 266 ms · `search` 4,17 s · `totals` 1,04 s · `report` 1,22 s · `save` **18,57 s** (vs 20,8 s en 0.7.0) · `backup` **18,60 s** · `restore` 25,24 s · `draft_seal` 0,6 ms · `lock` 38,8 ms · `unlock` 8,07 s |
| Compatibilité réelle **0.7.0 → 0.7.1** (`compat-070.json`) | **PASS** | **4/4** fixtures créées par les vraies DLL 0.7.0 (`plain-070`, `protected-070` + pièce, `backup-070`, `rotated-070`), toutes `unchanged: true` bit à bit |
| **Saturation réelle VHDX** (`vhdx-sat-results.json`, `vhdx-sat-transcript.log`) | **PASS** | VHDX NTFS dynamique 128 Mio `MONETA_M45_SAT` (`D:\MonetaQA\`, monté en `F:\`, démonté et supprimé en `finally`). **7 scénarios = 8 opérations réelles** (`create-protected` à `86 016` o libres, `save-protected`, `protect-copy`, `remove-protection-copy`, `backup-and-rotation` vérifiant sauvegarde + rotation `!RotationIncomplete && !File.Exists(baseline)`, `restore-protected`, `change-password`) : tous `WriteFailed`, `failedAsExpected=True`, `integrityOk=True`, `recoveryOk=True`, `leftovers=[]`. *(Observation mineure : le libellé `Strings.resx:4125` se termine par ` : ` sans détail interne concaténé dans `dex.Message`.)* |
| **Migration graphique réelle `v11 → v12`** (`0.7.1` réel, `LOCALAPPDATA` isolé) | **PASS** | `MIGRATED_EXISTS=True`, `RECOVERY_EXISTS=True`, `MANIFEST_EXISTS=True`, `ROWS_DISPLAYED=4`, `V11_BIT_IDENTICAL=True`, `Dark`/`fr-FR`/`CBR` conservés. *(Windows Sandbox a échoué à l’initialisation avec `System.Exception` sans détail ; voir § 7.)* |
| **Qualification visuelle ciblée `VISUAL_071`** (`visual-071/visual-071-summary.json`) | **PASS** | **30/30** captures (15 langues × 2 thèmes), 0 échec, 0 clé brute ; 4 inspectées (`Dark-fr-FR`, `Light-de`, `Dark-ru`, `Light-ja`). Les 184 captures M44 restent applicables aux écrans inchangés. |
| Packaging `Moneta-0.7.1-win-x64.exe` | **PASS** | **62 385 214 octets**, SHA-256 `56c63ded33fed3fa53ddb50653ecefc731bd43a77c0971b75e7d3bb52bb1f97a` (reproductible bit à bit D:/C:), Authenticode **`NotSigned`**, app 168 699 105 octets (458 fichiers, 15 langues, `Moneta.UpdateHost.exe`, `LICENSE`, `ThirdPartyNotices`) |
| Catalogue signé `moneta-update-0.7.1.json` | **PASS** | `9 541` octets, clé CNG `Moneta.Release.Alpha.P256`, **`CATALOG_ECDSA_VALID=True`**, **`CATALOG_TAMPER_REJECTED=True`** |

## 7. Diagnostic Windows Sandbox et contrôles reportés à `0.9.0 Beta`

- **Windows Sandbox (`Moneta45-Sandbox.wsb`)** : échec d’initialisation (`System.Exception`). Les services hôtes (`CmService`, `HvHost`, `vmcompute`, `vmms`) sont tous `Running` et le journal `Microsoft-Windows-Containers-Wcifs/Operational` montre des enregistrements réussis. Conformément à la consigne de ne pas consacrer une longue enquête à la réparation du Bac à sable Windows sur Insider `10.0.26320`, la migration graphique `v11 → v12` a été exécutée avec le véritable exécutable `0.7.1` dans un `LOCALAPPDATA` isolé, sans aucune écriture dans `Documents`. L’installation / désinstallation propre dans un Bac à sable Windows fonctionnel et la vérification complète `UpdateHost` en session vierge restent suivies avec les tests de VM en `0.9.0 Beta`.
- **Reportés explicitement à `0.9.0 Beta` (non équivalents aux tests locaux)** :
  1. VM Hyper-V dédiée à Moneta et coupures brutales de VM (en complément des 7/7 interruptions réelles de processus).
  2. Qualification sur une véritable machine / VM Windows de 8 Gio de RAM.
  3. Transitions Windows physiques (`Win+L`, veille/reprise) sur machine de test.
  4. Installation / désinstallation dans Windows Sandbox sain.

## 8. Risques résiduels

- **Installateur non signé Authenticode (`NotSigned`)** : SmartScreen peut avertir ; vérifier impérativement le SHA-256 publié.
- **Brouillons volatils en cas de coupure brutale** : le format `MONETADR` v2 reste en RAM chiffrée uniquement (pas de persistance disque non demandée).
- **Traductions non relues intégralement par des locuteurs natifs** pour les 13 langues ajoutées en 0.6.0.
- **Observation mineure de message `WriteFailed`** : `Strings.resx:4125` affiche `Impossible de traiter le dossier Moneta : ` sans message système concaténé dans `dex.Message` pour les `DocumentException` levées sans détail texte ; aucun impact sur l’intégrité ni la récupération.

## 9. Publication, vérification publique, sites, nettoyage et transmission

- **Commit & tag `v0.7.1`** : `56c5a233a3f7e467dbe1240f0736d8cae8a892ad` (`origin/main`, tag annoté `v0.7.1` intact). Tag `v0.7.0` (`3a9f6987a3141aa5e2face713322f178eb15854b`) et ses 5 artefacts inchangés.
- **Release GitHub publique (prerelease Alpha)** : `https://github.com/Roman-Cuisset/Moneta/releases/tag/v0.7.1` (`2026-12-26T20:18:30Z`, `prerelease=true`, `draft=false`).
  - `Moneta-0.7.1-win-x64.exe` (`62 385 214` o, SHA-256 `56c63ded33fed3fa53ddb50653ecefc731bd43a77c0971b75e7d3bb52bb1f97a`, Authenticode `NotSigned`) — HTTP 200 anonyme OK.
  - `moneta-update.json` (`9 541` o, SHA-256 `2eb10ac5f6fe8aa9c52ec9bbb577f03999413a219ba192c1d9b2220dec6058b2`, ECDSA P-256 valide, altération rejetée) — HTTP 200 anonyme OK.
  - `NOTES-DE-VERSION.md` (`6 829` o, SHA-256 `bfc170fc507af80203a48be931f415e56ae9284c13d5e3f8d477e3dcf89205ca`) — HTTP 200 anonyme OK.
  - `GUIDE-DE-PREMIERE-UTILISATION.md` (`10 911` o, SHA-256 `fa585822012f44ee194f3a3bb4c504adb849998f66a7159756b80d74f41b1311`) — HTTP 200 anonyme OK.
  - `SHA256SUMS.txt` (`360` o, SHA-256 `12cc2571af94ddb86d32ce4df292a51e8268ee773d7ea2d79d9db282c1a413cb`) — HTTP 200 anonyme OK.
- **Vérification réelle `UpdateClient` `0.7.0 → 0.7.1` & `0.6.0 → 0.7.1`** (`Moneta.Updates.dll` publié en 0.7.0 contre GitHub en direct) : `CHECK_070_FOUND=True`, `OFFER_070_VERSION=0.7.1`, `TAMPER_REJECTED=True`, `DOWNLOAD_OK=True` (`62 385 214` o, SHA-256 et version Windows vérifiés), `STAGE_ENVELOPE_OK=True`, `STAGE_CLEANED=True`, `CHECK_060_FOUND=True` (`0.7.1`). *(Note : l’exécution physique d’`UpdateHost` en session vierge Sandbox reste reportée à `0.9.0 Beta`.)*
- **Site officiel `moneta-site` (`65d4069`, 15 langues, 90 pages)** : mis à jour vers `0.7.1 Alpha` (`45 300` chaînes, lien `GUIDE-DE-PREMIERE-UTILISATION.md` ajouté dans les 15 langues), build 92 pages + `tests/site.test.mjs` **9/9 PASS**. Vérification en direct : **90/90 HTTP 200**, **0 échec**, lien `GUIDE-DE-PREMIERE-UTILISATION.md` présent **15/15**, `0.7.1` présent sur téléchargement/nouveautés **30/30**.
- **Site personnel `roman-cuisset` (`696dc6f`, 9 langues, fiche Moneta uniquement)** : `catalog.ts` + `currentState` des 9 langues mis à jour (aucun autre projet modifié), build 92 pages + `astro check` **0 erreur / 0 avertissement / 0 indice**. Vérification en direct : **9/9 HTTP 200**, `0.7.1` présent **9/9**.
- **Nettoyage & espace disque final** : ~399 Mio de doublons temporaires supprimés (`private/m45-anon-verify`, `private/m45-release`, `private/m45-candidate/app`, `private/m45-sandbox/input/Moneta-0.7.1-win-x64.exe`, `D:\MonetaQA\m45-candidate\dist`), aucun `.vhdx` résiduel. Preuves (`private/m45-qual/results/`) et scripts reproductibles (`Test-M45VhdxSaturation.ps1`, `QualRunner`) conservés. Espace libre final : **`C:\` 26,34 Gio**, **`D:\` 277,52 Gio**, **`E:\` 133,51 Gio**.
- **Transmission vers 0.8.0** : voir [VERSION_0_8_0_HANDOFF.md](VERSION_0_8_0_HANDOFF.md). Aucune fonctionnalité `0.8.0` commencée.
