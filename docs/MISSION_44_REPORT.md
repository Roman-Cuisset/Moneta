# Moneta 0.7.0 Alpha — Rapport consolidé de la mission 44

26 décembre 2026 · Windows x64 · Dossiers synthétiques uniquement

**Verdict final : GO** pour la publication de **Moneta 0.7.0 Alpha** (préversion GitHub, `v0.7.0`).

> Cet audit et cette qualification ont été réalisés par des outils et agents IA sur le code source réel, les tests et un environnement Windows Sandbox isolé. **Ils ne constituent pas une certification cryptographique externe indépendante.**

## 1. État initial des dépôts

- `moneta` (`main`, synchronisé `origin/main`) : HEAD `b15c4bc` (commits M42 `861afbd`, `3e36069`, `3690118` ; commits M43 `4f254b3`, `e04c470`, `b15c4bc`).
- `moneta-site` (`main`, synchronisé `origin/main`) : propre, 15 langues / 90 pages.
- `roman-cuisset` (`main`, synchronisé `origin/main`) : propre, 9 langues (`de`, `en`, `es`, `fr`, `it`, `ja`, `pt`, `ru`, `zh`).
- Environnement : Windows 11 Pro Insider (26H2, 10.0.26320.10270), .NET SDK `10.0.401`, Inno Setup `6.7.4`, CNG `Moneta.Release.Alpha.P256` (`ECDSA_P256`), 31,75 Gio RAM, droits administrateur non élevés (`Admin=False`).

## 2. Audit cryptographique et du format (`MONETASE v1`)

- **Primitives vérifiées** : `AES-256-GCM` (tag 16 octets), `PBKDF2-HMAC-SHA-256` (1 200 000 itérations fixes, sel aléatoire 32 octets), `HKDF-SHA-256` avec contextes distincts (`Moneta/image/v1` pour l’image, `Moneta/draft/v1` pour les brouillons), `RandomNumberGenerator.Fill` pour les sels et nonces de 96 bits à chaque écriture.
- **Validation pré-allocation / pré-KDF** : magic `MONETASE`, version `1`, usage (`0` dossier / `1` sauvegarde), profil `1`, itérations strictement égales à `1 200 000`, taille `[512 ; 256 Mio]` multiple de 512, octets réservés à zéro. Tous les octets `0..119` sont authentifiés comme AAD.
- **Vecteurs & fuzzing borné** : vecteurs officiels RFC 5869, RFC 7914 et AES-GCM vérifiés ; **250 mutations déterministes** d’en-tête/corps (`Mission44AuditTests`), itérations malveillantes (`0`, `-1`, `1`, `100 000`, `1 199 999`, `1 200 001`, `50 000 000`, `int.MaxValue`) et bornes de taille rejetées proprement sans crash ni allocation excessive.
- **Absence de clé universelle / porte dérobée** : aucune clé en dur, aucun contournement d’authentification. La perte du mot de passe entraîne la perte définitive d’accès.

## 3. Anomalies réelles détectées et corrigées en M44

1. **`DocumentWorkspace.HandleSessionInvalidated` (Élevé — rétention mémoire)** : lors de l’expiration automatique par inactivité, `ClearViewStateAfterLock()` n’était pas appelé ; `Model`, `SavedSnapshot` et `_pendingAttachments` restaient référencés en clair dans `DocumentWorkspace`. **Corrigé** avec `lock (_stateSync)` autour de `ClearViewStateAfterLock()`.
2. **`ProtectedSession.CheckInactivity` (Élevé — perte de brouillon à l’inactivité)** : ajout du callback optionnel `beforeInactivityLock` avec une fenêtre de grâce strictement limitée à `StageDraft` (`allowInactivityDraftStage`, réinitialisé en `finally`) afin de sceller les brouillons **avant** l’expiration et la fermeture de SQLite.
3. **`ProtectedSession.InvalidationFailed` (Moyen — concurrence)** : accès synchronisé par `Volatile.Read`/`Volatile.Write`.
4. **`MainWindow.Security.cs` (Élevé — `Win+L` / veille / perte silencieuse)** :
   - `_lockingInProgress` rendu atomique via `Interlocked.CompareExchange`/`Exchange`.
   - Capture du brouillon (`QuickTransaction.CaptureDraftState()`) désormais systématiquement exécutée sur le `Dispatcher` WPF (auparavant levait une exception cross-thread sur le fil `SystemEvents` lors de `Win+L`/veille et perdait le brouillon en silence).
   - Indicateur `_draftSealFailed` affiché explicitement sur l’écran verrouillé et après déverrouillage en cas d’échec de scellement (ex. > 64 Mio).
   - Demande explicite d’enregistrement avant `RemoveProtectionAsync` si des modifications sont en attente.
5. **`ProtectedEnvelope.Read` (Moyen — course sur taille de flux)** : lecture unique de `stream.Length`, `checked((int)length)` et contrôle `stream.ReadByte() == -1` après `ReadExactly`.
6. **`MonetaFile.Protection.cs` (`ProtectCopy`, Moyen — lien symbolique)** : rejet explicite des `FileAttributes.ReparsePoint` sur le fichier source (testé et validé).
7. **`MainWindow.Backups.cs` & `BackupHistoryWindow.xaml.cs` (Moyen — verrouillage / cohérence)** : garde `if (_workspace.IsLocked)` dans `RefreshBackupUi()` et remplacement de la constante `12` par `MonetaFile.CurrentSchemaVersion`.
8. **`NewDocumentWindow.xaml.cs` & `PasswordDialog.xaml.cs` (Moyen — hygiène mémoire)** : zéro-effacement de `_password` et `_current` à la fermeture si `DialogResult != true`.
9. **`src/Moneta.App/Moneta.App.csproj`** : passage de `<VersionPrefix>` de `0.6.0` à `0.7.0`.

## 4. Résultats de qualification exécutés sur le candidat final

| Vérification | Résultat mesuré |
|---|---|
| Restauration (`NuGetAuditMode=all`) | 11 projets, SDK `10.0.401` |
| Build Debug (`Moneta.slnx`) | **0 erreur, 0 avertissement** |
| Tests Debug (`Moneta.Tests`, `M44-Debug.trx`) | **913/913 réussis** (0 échec, 0 ignoré, 2 min 20 s) — +9 nouveaux tests M44 |
| Build Release (`Moneta.slnx`) | **0 erreur, 0 avertissement** |
| Tests Release (`Moneta.Tests`, `M44-Release.trx`) | **913/913 réussis** (0 échec, 0 ignoré, 2 min 26 s) |
| Audit NuGet transitif | **0 paquet vulnérable** sur les 11 projets |
| `Moneta.DropDownTests` Release | **300/300** (0 échec) + duplication rapide `fr-FR`, `en-US`, `de` (**3/3**) |
| `Moneta.SecurityLab crash` Release | **7/7** interruptions réelles de processus (`create`, `protect`, `rotate`, `backup`, `restore`, `save`, `transaction`) |
| `Moneta.SecurityLab historical` | `legacy-v10` (`7F959E7D...`) et `migrated-v11` (`F1CF9922...`) intacts bit à bit ; digest schéma 12 identique `1ACD7939...` |
| Matrice visuelle (`--mission43-visual`) | **58/58 captures PNG**, 0 échec ; 12 captures clés inspectées directement (`FR`, `DE`, `RU`, `ZH-Hans`, `JA`, Clair/Sombre, DPI 200 %, `ReleaseNotesDocument`, `LoanWindow`) |
| Localisation (15 langues) | Parité >= 3 000 clés, Unicode NFC, 0 caractère CJK parasite hors `zh-Hans`/`ja`, coquille `en-US` corrigée |
| Échéanciers d’emprunt exacts | Référence M41 vérifiée (100 000 / 18 662,99 / 500 / 3 000 / 122 162,99 EUR, solde 0,00), taux zéro, bissextile `2024-02-29`, fin de mois, remboursement anticipé (`ReduceTerm`/`ReducePayment`, solde restant 80 000,00 EUR), `JPY`/`KWD`, rétrocompatibilité sans `AmountSchedule` |
| Recherche de clair (UTF-8 / UTF-16) | 0 fuite de mot de passe, libellé, compte, tiers, IBAN/adresse, note, pièce ou brouillon dans le conteneur, sauvegardes, lock et fichiers temporaires |
| Limites de capacité testées | Pièce jointe exactement 16 Mio acceptée, 16 Mio + 1 refusée sans perte ; brouillon > 64 Mio refusé en préservant le brouillon antérieur ; nom NFD refusé / NFC accepté |
| Windows Sandbox `10.0.26100.0` | **9/9 étapes PASS** : install `0.6.0`, préférences v7 (`Dark`, `en-US`, `CBR`, `RefreshRatesAtStartup=false`), vérification catalogue `0.7.0` et SHA-256, mise à niveau `0.6.0 → 0.7.0` (`0.7.0.0`, raccourci, `.moneta`), lancement/fermeture propre, migration préférences `v7 → v8` intégralement préservée, désinstallation propre avec conservation bit à bit `v10`/`v11`, installation propre `0.7.0` |

## 5. Artefacts qualifiés

- Installateur : `Moneta-0.7.0-win-x64.exe` (**69 416 518 octets**)
- SHA-256 : `38a051335c9348bd711031ecdb6b95920199503b24acbbfe084ecde0122d0b24`
- Catalogue signé : `moneta-update.json` (ECDSA P-256 `Moneta.Release.Alpha.P256`, `ECDSA_VALID=True`, `TAMPERED_REJECTED=True`)
- Authenticode Windows : **`NotSigned`** (non signé, documenté explicitement dans les notes, le README et les sites)
- Notes de version : `docs/releases/0.7.0.md`

## 6. Limites non bloquantes et contrôles non réalisés

- **Élévation administrateur absente (`Admin=False`)** : la création/montage d’un VHDX saturé et les coupures électriques de VM Hyper-V n’ont pas pu être exécutés dans cette session (compensés par 7/7 interruptions réelles de processus enfant et injections `0x80070070` / `AccessDenied`).
- **Essais physiques non réalisés** : machine dédiée 8 Gio RAM, transitions matérielles `Win+L`/veille-reprise, multi-DPI physique, multi-écrans physiques, lecteur d’écran et imprimante physique.
- **Limites d’architecture v1** : dossier protégé 256 Mio max, pièces 16 Mio unitaire / 128 Mio cumulés / 4 096 max, brouillons 64 Mio en RAM (volatils sur arrêt brutal), réécriture complète O(taille) à l’enregistrement (~22,1 s mesurés en M42 à 100 000 opérations).
- **TOCTOU Win32** : fenêtre inhérente entre `CheckOriginal` et `File.Move` hors NTFS transactionnel.
- **Effacement physique / sorties** : non garanti sur NTFS/SSD ; pagination Windows, dumps mémoire, presse-papiers, spouleur, `notes.txt` et exports explicites sortent du périmètre chiffré.
- **Langues** : pas de relecture humaine native des 13 langues ajoutées ni des chaînes de sécurité M43.
- **Certification** : aucun audit cryptographique professionnel externe.

## 7. Publication, sites et transmission

Les détails de publication GitHub (`v0.7.0`), vérification anonyme des artefacts, déploiement `moneta-site` (15 langues) et `roman-cuisset` (9 langues) sont suivis dans le compte rendu final de mission 44. Point de départ 0.8.0 : [VERSION_0_8_0_HANDOFF.md](VERSION_0_8_0_HANDOFF.md).

---

## 8. Complément final de qualification M44 (26 décembre 2026)

Complément réalisé sur la version **0.7.0 Alpha déjà publiée** (`3a9f698`, tag `v0.7.0`, installateur `Moneta-0.7.0-win-x64.exe` SHA-256 `38a051335c9348bd711031ecdb6b95920199503b24acbbfe084ecde0122d0b24`), **sans modification de `src/` ni de `tests/`, sans reconstruction, sans déplacement du tag `v0.7.0` et sans début de développement 0.8.0**.

> Session non élevée (`Admin=False`) : Windows 11 Pro Insider (26H2, 10.0.26320.10270), `C:\` ~29,9 Gio libres (94 % utilisé), `D:\` ~413,3 Gio libres (exFAT), `E:\` ~133,5 Gio libres (FAT32). Aucun fichier personnel ni aucune VM d’un autre projet (notamment RFW) n’a été touché.

### 8.1 Guide de première utilisation (5e artefact release `v0.7.0`)

- Fichier ajouté : [GUIDE-DE-PREMIERE-UTILISATION.md](GUIDE-DE-PREMIERE-UTILISATION.md) (installation, mise à jour, migration sur copie `v11 → v12`, chiffrement facultatif, absence de récupération, choix de phrase de passe, verrouillage et brouillons dont la limite Base64 ~47,9 Mio, sauvegardes/restauration, changement de mot de passe, pièces jointes, limites v1, limites des exports, statut Alpha, `NotSigned` Authenticode, absence de certification externe).
- Téléversé sur la release `v0.7.0` sans modifier les 4 artefacts existants (`Moneta-0.7.0-win-x64.exe`, `moneta-update.json`, `NOTES-DE-VERSION.md`, `SHA256SUMS.txt`).
- Téléchargement anonyme vérifié : **`HTTP 200`**, **`10 788 octets`**, SHA-256 **`c143ee76ed49a943e1b4dc7acc579311b62536a9295108ec9286a140d074d50b`**.

### 8.2 Mise à jour intégrée publique réelle (`0.6.0 → 0.7.0`, Windows Sandbox avec réseau)

Preuve : `private/m44-sandbox-online/proof/Online070.json` (harnais `Check070` référençant la vraie DLL `Moneta.Updates.dll` de `0.6.0`).

- **PASS — Étape 1** : installation de `0.6.0` publique, préférences v7 (`Dark`, `en-US`, `CBR`, `RefreshRatesAtStartup=false`), ouverture/fermeture propre d’un dossier `v11` (`SHA-256 f1cf99223af1933319e912156d61d24eb8d55dfaa46add13d59e0af069b70be2`).
- **PASS — Étape 2** : vrai `UpdateClient` `0.6.0` interrogeant l’API GitHub réelle, vérification **ECDSA P-256** du catalogue public, téléchargement HTTPS réel de `Moneta-0.7.0-win-x64.exe` (**69 416 518 octets**, 101 étapes de progression), contrôle **SHA-256** conforme (`38a051335c9348bd711031ecdb6b95920199503b24acbbfe084ecde0122d0b24`), rejets confirmés (version identique, brouillon GitHub, catalogue tronqué, signature altérée).
- **PASS — Étape 3** : vrai `Moneta.UpdateHost.exe` embarqué de `0.6.0` installant **`0.7.0.0`**, redémarrage automatique de `Moneta.App.exe`, préférences v7 → v8 intégralement conservées, original `v11` intact bit à bit.
- **NON CONCLU (harnais UIA) — Étape 4** : la validation automatique du dialogue UI `v11 → v12` dans la Sandbox a expiré (`Timeout: dialogue migration`) car `Windows-Of` dans `QualifyOnline070.ps1` ne parcourait que `TreeScope::Children` (manquant les fenêtres WPF filles possédées). Une relance ciblée (`Moneta44-mig.wsb`) n’a pas produit de log `mig-ps.log` dans le délai imparti de 3 min. La migration API `v11 → v12` sur copie reste prouvée par `Moneta.SecurityLab historical` (M44 : `migrated-v11` intact, digest schéma 12 `1ACD7939...`).

### 8.3 Verrouillage pendant opération active (DLL publiées `0.7.0`)

- **FAIL — Anomalie réelle (Moyen–Élevé, concurrence post-commit / UX) dans `DocumentWorkspace.Save()`** (`private/m44-compl/Probe070`, mode `lock-save-backup`) :
  - Exception reproduite : `DocumentException` dans `ProtectedSession.ConfirmSavedOrDiscarded()` appelée après `session.Use(...)` (`"Authentification impossible ou fichier endommagé."`).
  - Cause (`src/Moneta.App/DocumentWorkspace.cs`, lignes 473–480 ; schéma similaire dans la branche `newPath is not null`, lignes 461–468) : si `session.Lock()` survient après la fin de `session.Use(...)` (qui a déjà écrit et validé le fichier sur disque), la reprise hors verrou réaffecte `_savedSnapshot`, `_committedAttachmentCounts`, appelle `model.SetLedgerSource(...)`, `model.AcceptSaved(saved)`, puis `session.ConfirmSavedOrDiscarded()` qui lève `DocumentError.Locked`.
  - Impact réel : **aucune corruption ni perte disque**, mais message d’erreur alarmant et faux + réaffectation transitoire de `_savedSnapshot` sur un espace verrouillé.
  - Décision (section 15) : **aucun correctif silencieux dans `0.7.0`**, tag `v0.7.0` inchangé. Correction ciblée proposée pour une éventuelle **`0.7.1`** après validation utilisateur.
- **PASS — Verrouillage pendant sauvegarde active (`backup-lock`, 24 Mio protégé)** : `bakOutcome="cancelled"`, `lockElapsedMs=147,5 ms`, `lockedOk=true` (`Model is null`), `unlockedAccounts=1`, `backupExists=false` (aucune archive partielle laissée sur disque), `sourceExists=true`.
- **Observation mineure** : `new CancellationTokenSource(TimeSpan.FromSeconds(2))` non disposé dans `MainWindow.Security.cs:132` (`CaptureAndStageDraftOnDispatcher`).

### 8.4 Seuil de scellement des brouillons (`draft-threshold.json`)

- L’encodage **Base64** des pièces jointes en attente dans `DraftSnapshot` fait atteindre le plafond sérialisé de **64 Mio** vers **~47,9 Mio bruts** :
  - `47,0 MiB` bruts → `65 713 562` octets (~62,67 Mio JSON) : `serOk=true`, `stageOk=true`.
  - `48,0 MiB` et `48,5 MiB` bruts → refus propre `SizeLimit` (`serOk=false`, `stageOk=false`).
- Tentative à `65 MiB` : refus `SizeLimit`, **`sentinelPreserved=true`** (le brouillon précédemment scellé est conservé).
- Comportement `_draftSealFailed` : aucune donnée en clair ne reste accessible (interface purgée, `Model` mis à `null`), mais les modifications non enregistrées depuis le dernier `Ctrl+S` (ou dernier scellement réussi) sont abandonnées au verrouillage. Le titre `Security.DraftSealFailedTitle` (« Protection du brouillon impossible ») gagnerait à préciser explicitement cette perte en `0.7.1`. Les fenêtres modales encore ouvertes ne sont pas capturées dans `DraftSnapshot`.

### 8.5 Limites de capacité (DLL publiées `0.7.0`, `capacity-limits.json`)

- **Unitaire 16 Mio** : `16 MiB - 1` accepté, `16 MiB` exact accepté, `16 MiB + 1` refusé.
- **Cumul 128 Mio** (`8 × 16 MiB`, `134 217 728` octets, `fileBytes=134 668 288`, `diskBytes=134 668 424`, `36,1 s`) : +1 octet refusé ; sauvegarde (`134 668 424` octets) et restauration exactes (`8` pièces, `134 217 728` octets) ; changement de mot de passe + verrouillage/déverrouillage OK.
- **Nombre 4 096** (`65 536` octets, `1 253 512` octets disque, `5,5 s`) : 4 097e pièce refusée.
- **Dossier 256 Mio (`268 435 456` octets)** : constante et rejet d’enveloppe vérifiés en M44 (base SQLite synthétique de ~255 Mio non générée).

### 8.6 Benchmarks mesurés sur les DLL publiées `0.7.0` (`bench-070-published.json`)

Moyenne de 2 essais (temps en ms, RSS moyen et pic process en Mio ; matériel hôte i5-1235U, 31,75 Gio RAM, `Admin=False`).

| Opération | 10k Clair | 10k Protégé | 50k Clair | 50k Protégé | 100k Clair | 100k Protégé |
|---|---:|---:|---:|---:|---:|---:|
| `open` | 2 206,1 | 654,9 | 16 910,3 | 3 585,2 | 25 368,5 | 6 809,0 |
| `first_page` | 54,3 | 22,6 | 209,8 | 110,8 | 314,3 | 147,3 |
| `offset_page` | 67,4 | 116,9 | 304,6 | 168,1 | 455,8 | 235,8 |
| `search` | 708,7 | 265,3 | 1 913,4 | 1 316,0 | 2 797,9 | 2 492,1 |
| `totals` | 200,7 | 57,5 | 458,5 | 260,0 | 721,3 | 642,4 |
| `report` | 96,9 | 87,8 | 421,0 | 248,5 | 801,8 | 675,7 |
| `save` | 1 938,8 | 1 815,6 | 14 487,4 | 9 067,4 | 24 781,8 | 20 784,0 |
| `backup` | 3 450,4 | 2 123,0 | 12 398,6 | 10 131,0 | 28 825,2 | 18 637,6 |
| `restore` | 6 432,0 | 3 185,6 | 42 109,0 | 12 546,8 | 90 201,1 | 18 400,9 |
| `draft_seal` | — | 1,2 | — | 0,1 | — | 0,1 |
| `lock` | — | 4,4 | — | 14,6 | — | 24,6 |
| `unlock` | — | 677,7 | — | 5 154,4 | — | 6 987,4 |
| Pic mémoire max | 196,3 Mio | 194,6 Mio | 743,1 Mio | 743,1 Mio | 1 380,6 Mio | 1 380,6 Mio |

### 8.7 Matrice visuelle complémentaire 15 × 2 (`visual-15x2-summary.json`)

- **PASS — 184 captures, 0 échec, 0 clé brute** : les **15 langues** × **2 thèmes** (`Light`/`Dark`) sur `SecurityCenterWindow`, `NewDocumentWindow`, `PasswordDialog` (`Unlock`, `Change`, `ConfirmRemove`) et `AttachmentsWindow`, plus `BackupHistoryWindow` (`fr-FR`/`en-US`, Clair/Sombre).
- 6 captures des nouvelles langues inspectées directement (`security-Dark-be.png`, `security-Light-uk.png`, `newdoc-Dark-pl.png`, `attachments-Dark-cs.png`, `removepwd-Dark-nl.png`, `changepwd-Light-tr.png`) : rendu net, zéro troncature ni débordement.

### 8.8 Vérification en ligne des sites

- **`moneta-site`** : **90/90 pages** HTTP 200, zéro mention obsolète de `0.6.0 Alpha`, limites `256 Mio`, `16 Mio`, `128 Mio`, `4 096` et `64 Mio` présentes sur `/fr/documentation/`. *Remarque* : `/fr/documentation/` pointe vers `docs/ALPHA_GUIDE.md` et pas encore vers `docs/GUIDE-DE-PREMIERE-UTILISATION.md`.
- **`roman-cuisset`** : **9/9 fiches Moneta** (`/{fr,en,ru,de,es,it,pt,zh,ja}/projects/moneta/`) HTTP 200, toutes à jour (`0.7.0=True`, `0.6.0=False`, liens `moneta-site.pages.dev` et `github.com/Roman-Cuisset/Moneta` présents).

### 8.9 Contrôles réellement impossibles sans élévation / matériel dédié (`Admin=False`)

Non exécutés et **non comptés comme réussis** :

- Saturation disque réelle sur volume VHDX dédié (script prêt : `private/m44-compl/Test-M44VhdxSaturation.ps1`, crée/monte/démonte/supprime un VHDX NTFS 64 Mio `MONETA_SAT_TEST` dans `D:\MonetaQA\` sans jamais toucher `C:\`).
- Coupure brutale d’une VM Hyper-V dédiée (aucune VM d’un autre projet modifiée).
- Essais de pression mémoire dans une VM Windows dédiée de 8 Gio de RAM.
- Transitions physiques `Win+L` et veille/reprise matérielle sur l’hôte.

### 8.10 Verdict du complément M44

- **État public `v0.7.0` conservé** (aucun rebuild, aucun remplacement, tag inchangé, 5 artefacts dont le guide utilisateur).
- **Suite recommandée (validation utilisateur requise avant toute action)** : une mise à jour corrective **`0.7.1`** est recommandée pour corriger la course post-commit `DocumentWorkspace.Save()` / `Lock()`, améliorer le libellé `Security.DraftSealFailedTitle`, et disposer le `CancellationTokenSource` de `CaptureAndStageDraftOnDispatcher`.
- **Aucune tâche 0.8.0 démarrée.**
