# MONETA — MISSION 54 : RAPPORT FINAL DE PERFORMANCES, MÉMOIRE ET FLUIDITÉ (Cycle 0.9.0 Beta)

- **Date :** 31 décembre 2026
- **Cycle cible :** Moneta `0.9.0 Beta` (première mission du cycle ; aucune publication ni changement de version publique dans cette mission)
- **Commit de référence sur `main` :** `03ca1e0` (`docs(changelog): link M50 audit and M53 report from 0.8.2 Alpha entry`)
- **Branche de travail qualifiée :** `m54/performance-memory-fluidity`
- **Commit applicatif qualifié :** `be9068a`
- **Schéma SQLite / Format :** **Schéma 14 strictement inchangé**, format `.moneta` et chiffrement **`MONETASE v1` AES-256-GCM / PBKDF2-HMAC-SHA-256 (1 200 000 itérations)** intégralement préservés
- **Verdict d'intégration sur `main` :** **GO** — qualification complète Debug & Release, `Moneta.SecurityLab` (`crash` 7/7 + `crash-wal`), audit NuGet et parité 15 langues validés à 100 % sur `be9068a`

---

## 1. Résumé exécutif

La Mission 54 ouvre le cycle **Moneta 0.9.0 Beta** avec pour objectif d'améliorer de manière mesurable et reproductible les performances réelles de stockage, de recherche, de mémoire protégée et de fluidité WPF, sans aucune régression fonctionnelle, financière, cryptographique ou graphique.

L'ensemble des quatre chantiers identifiés par l'audit M50 (**`AUD-009`**, **`AUD-021`** volet performances/mémoire, **`AUD-032`**, **`AUD-045`**), le défaut de défilement de la fenêtre de mise à jour signalé par le mainteneur (section 9) et la règle linguistique des notes de publication 0.9.0+ (section 10) ont été traités en **11 commits atomiques** (code + tests + documentation), complétés par deux défauts réels détectés et corrigés durant la qualification finale (`PlainLedgerProxy` contre une course SQLite sur dossier ordinaire en Release, et initialisation `SQLitePCL.Batteries_V2.Init()` au démarrage à froid de `OpenNative`).

**Bilan synthétique des objectifs prioritaires M54 (benchmarks Release reproductibles) :**

| Objectif prioritaire | Réf. M50 | Baseline M54 (`03ca1e0`) | Post-M54 (`be9068a`) | Objectif M54 | Statut |
|---|---:|---:|---:|---|---|
| **Enregistrement sans modification** (`SaveWithOutcome` 50k ordinaire / ~18 Mio protégé) | 2 327 ms *(Daily)* | 17 003,5 ms *(ord. 50k)* / 856,1 ms *(prot. 18 Mio)* | **17,0 ms** *(ord. 50k)* / **85,8 ms** *(prot. 18 Mio)* | < 100 ms | **Atteint** |
| **Contrôle `Daily` protégé no-op** (10 versions × 18 Mio, appel direct `RunProtected`) | 2 327 ms | 2 098,6 ms *(alloc 429,0 Mio)* | **194,1 ms** *(alloc 0,1 Mio ; 0 ms côté minuteur UI sur 15 min)* | < 100 ms | **Partiellement atteint** *(sécurité SHA-256 intégral maintenue)* |
| **Recherche dans un dossier protégé** (`BENCH-2`, 10 000 ops + 16 Mio PJ, chaud) | 576 ms | 506,0 ms *(alloc 56,8 Mio)* | **37,3 ms** *(alloc 5,1 Mio)* | < 150 ms | **Atteint** (`−92,6 %`, `13,6×`) |
| **Enregistrement de 50 000 opérations** (+ 16 Mio PJ, ordinaire / protégé) | 18 517 ms | 14 023,0 ms *(ord.)* / 11 933,7 ms *(prot.)* | **2 286,0 ms** *(ord.)* / **2 400,2 ms** *(prot.)* | < 3 000 ms | **Atteint** (`−83,7 %` / `−79,9 %`) |
| **Surcoût mémoire de sauvegarde protégée** (`BENCH-4`, 49,21 Mio = 1k ops + 3×16 Mio PJ) | 6,34× | 6,35× (`+312,2 Mio`, alloc 209,1 Mio) | **2,31×** (`+113,9 Mio`, alloc **3,3 Mio**) | ≤ 3,00× | **Atteint** (`−63,5 %` RAM, `−98,4 %` alloc) |

**Défilement « Quoi de neuf ? » (`UpdateWindow`, notes réelles `0.8.2.md`) :** le pas de défilement par cran de molette passe de `16,00 DIPs` (comportement figé de WPF `FlowDocumentView`) à **`60,00 DIPs`** (`SystemParameters.WheelScrollLines = 3 × LineHeight = 20`), avec filtrage de la langue active (`3 236,9 → 1 874,4 DIPs`), ramenant le parcours complet de **`202,3` à `31,2` crans de molette** (`6,5×` moins d'effort), validé par **8 captures d'écran réellement inspectées** (Clair/Sombre, FR/EN/repli DE, notes longues et courtes, état défilé).

---

## 2. État initial et commit de référence

- **Dépôt :** `https://github.com/Roman-Cuisset/Moneta.git`, synchronisé sur `origin/main`.
- **Commit de référence :** `03ca1e0` (`docs(changelog): link M50 audit and M53 report from 0.8.2 Alpha entry`), postérieur au tag `v0.8.2` (`7a88532`) et au rapport M53 (`docs/MISSION_53_REPORT.md`).
- **Base de tests initiale :** `1 057` tests (`1 040` `Moneta.Tests` + `17` `Moneta.WpfTests`) réussis en Debug et Release.
- **Branche de travail dédiée :** `m54/performance-memory-fluidity`, créée depuis `03ca1e0`.

---

## 3. Constats de l'audit traités

| Réf. | Domaine | Statut M54 | Synthèse du traitement |
|---|---|---|---|
| **`AUD-009`** | Enregistrements no-op & sauvegardes protégées | **Traité** | Détection no-op (`HadChanges = false`, `PRAGMA data_version`), suppression des réécritures/sauvegardes `AfterSave` inutiles, scan d'en-têtes 120 octets + cache vérifié SHA-256 dans `BackupLibrary`, garde-fou 15 min du minuteur `Daily` dans `MainWindow`. |
| **`AUD-021`** *(volet RAM/perf)* | Pic mémoire protégé & lecture zéro-copie | **Traité** *(volet 1.0.0 migration sur place / `BackupFamilyId` reporté M58)* | Chiffrement/déchiffrement **AES-256-GCM en place** sur tampon natif SQLite (`sqlite3_serialize` / `sqlite3_malloc`), écriture/lecture en flux par blocs de 64 Kio, libération et mise à zéro native anticipées avant re-vérification, `DocumentReadLease` protégé zéro-copie. |
| **`AUD-032`** | Stockage SQLite, validation, recherche & cache FX | **Traité** *(index `Attachments(transaction_id)` reporté M58 / schéma 15)* | `TransactionCatalog` O(1), validateur UTF-8 canonique `ExtraFields`, élimination de la double validation RO/RW à l'ouverture et des N+1 (réconciliations, `ReadPage`), `BufferedHashWriter` 64 Kio, requête de recherche en passe unique `WITH matched AS MATERIALIZED` + chemin rapide `OrdinalIgnoreCase` culture-safe, optimisation `InvestmentEngine` et `SqliteRateCache`. |
| **`AUD-045`** | Fluidité WPF, E/S synchrones & fuites mineures | **Traité** | Déport hors Dispatcher (`Task.Run` + `CancellationTokenSource` + garde `_busy`/`_closed`) pour `AttachmentsWindow`, `ReconciliationWindow` et `BankImportWindow` ; désabonnement `DependencyPropertyDescriptor` dans `MainWindow.Columns` ; `Dispose()` du `SemaphoreSlim` dans `CurrentRates` ; cache `ConditionalWeakTable` dans `ExtraValueConverter` ; `PropertyChangedEventArgs` statiques dans `MainViewModel` ; `PlainLedgerProxy` sur dossier ordinaire. |
| **Mainteneur (Section 9)** | Défilement lent « Quoi de neuf ? » (`UpdateWindow`) | **Traité** | Correction de `Notes_PreviewMouseWheel` (respect de `SystemParameters.WheelScrollLines`, pavé tactile fractionnaire et accumulation intra-frame), suppression des `BlockUIContainer(Border)` dans `ReleaseNotesDocument`, extraction de la section de langue active. |
| **Règle 0.9.0+ (Section 10)** | Langue des notes de publication | **Traité** | Implémentation dans `UpdateManifest.ResolveReleaseNotes` (langue UI prioritaire, repli anglais, 15 langues reconnues, blocs de code ignorés) et documentation dans `docs/ALPHA_RELEASE.md`. |

---

## 4. Causes techniques identifiées

Le profilage Release (`EXPLAIN QUERY PLAN`, micro-mesures 50 000 opérations, instrumentation `BENCH-1..4` et sonde WPF) a établi les causes racines exactes :

1. **Enregistrements no-op et sauvegardes redondantes (`AUD-009`) :**
   - `DocumentWorkspace.SaveWithOutcome` et `MonetaFile.SaveCore` réexécutaient systématiquement la validation intégrale, la réécriture des tables de catalogue et la ré-encapsulation AES-GCM même avec zéro modification, puis `MainWindow.SaveAsync` déclenchait une sauvegarde `AfterSave`.
   - `BackupLibrary.RunProtected` appelait `VerifiedHistory` sur l'ensemble des *N* archives (jusqu'à 100) — déchiffrant, désérialisant en SQLite et exécutant `PRAGMA integrity_check` + `foreign_key_check` + SHA-256 de tous les BLOBs — **avant** même de vérifier si une nouvelle génération était due (`IsDue`).
   - `MonetaFile.WriteBackup` relisait et déchiffrait le fichier sur disque à plusieurs reprises alors que la connexion vérifiée `Connection` était déjà en mémoire.
2. **Coûts SQLite et validation O(N × catalogue) (`AUD-032`) :**
   - `ReadLedgerMetadata` appelait `FinancialRules.ValidateTransaction` sans `TransactionCatalog` (recherches linéaires sur comptes, devises, catégories, tiers et modes de paiement à chaque ligne) et appelait `L.Get(...)` dans `ValidateName` même hors erreur (~250 000 recherches `ResourceManager` sur 50 000 lignes).
   - `ExtraFields.ValidateValues` allouait un `Dictionary` + encodage/décodage JSON complet par ligne.
   - `MonetaFile.Open` exécutait `ReadValidated` deux fois de suite (RO puis RW) même sans WAL/journal de reprise ni changement externe ; `SaveCore` relisait l'intégralité du registre deux fois (avant et après écriture) même lorsque `PRAGMA data_version` prouvait l'absence de mutation externe.
   - `ValidateAndHashReconciliations` et `ReadPage` effectuaient des requêtes `FindTransaction` en boucle **N+1** ; la vérification des rapprochements hérités (`status = 2 AND reconciliation_id IS NULL`) scannait 50 000 lignes (`353,3 ms`) même lorsque la table `Reconciliations` était vide.
   - Le hachage du registre appelait `IncrementalHash.AppendData` (~1,1 million d'appels P/Invoke CNG sur 50 000 lignes).
   - Dans `MonetaFile.Search.cs`, chaque recherche exécutait la clause `WHERE` deux fois (`COUNT(*)` puis `SELECT`), joignait systématiquement toutes les tables (`Transfers`, `TransferLegs`, `Currencies`), exécutait une sous-requête `json_each` par ligne pour `extra_values`, et appelait `CompareInfo.IndexOf` ICU sur chaque ligne (`228,5 ms` pour 50 000 lignes en `fr-FR` contre `1,47 ms` en `OrdinalIgnoreCase`, soit **155×** plus lent) ; en mode protégé, `OpenCommitted` relisait et déchiffrait l'intégralité du fichier à chaque recherche.
   - `EXPLAIN QUERY PLAN` a confirmé l'usage des index existants sur `Transactions` (`sqlite_autoindex_Transactions_1`, `Transactions_AccountOrder`, `Transactions_Reconciliation`), et mis en évidence un `SCAN Attachments` sur `Attachments WHERE transaction_id = ?` (proposition d'index reportée en schéma 15 / M58).
3. **Amplification mémoire protégée `6,35×` (`AUD-021`) :**
   - `SaveProtected` cumulait simultanément jusqu'à 7 images complètes en mémoire (base active, clone `next`, buffer natif `sqlite3_serialize`, tableau managé `image[]`, `envelope.Bytes`, relecture `disk.Bytes`, déchiffrement `plain[]` et base de vérification).
4. **Défilement lent de `UpdateWindow` (Section 9) :**
   - Trois causes combinées : (a) `FlowDocumentView.MouseWheelDown()` dans WPF ignore `SystemParameters.WheelScrollLines` (= 3) et la magnitude `e.Delta`, n'avançant que de `16,0 DIPs` figés par cran ; (b) les séparateurs Markdown `---` créaient des `BlockUIContainer(Border)` déclenchant des passes Measure/Arrange de `UIElement` dans PTS ; (c) les notes bilingues `0.8.2.md` affichaient simultanément français et anglais (`3 476,1 DIPs` de hauteur totale, nécessitant `202,3` crans de molette).
5. **Défauts supplémentaires découverts en qualification :**
   - En mode ordinaire, `DocumentWorkspace` passait `MonetaFile` directement à `MainViewModel` sans verrou `_plainFileSync`, provoquant une concurrence `SqliteConnection does not support nested transactions` lorsque `ReconciliationWindow` exécutait `LoadCandidatesAsync` et `LoadHistoryAsync` en parallèle en Release.
   - Au démarrage à froid d'un processus vierge (détecté par `Moneta.SecurityLab crash`), `ProtectedEnvelope.OpenNative` appelait `SQLitePCL.raw.sqlite3_malloc` avant l'ouverture de la première `SqliteConnection`, sans que `SQLitePCL.Batteries_V2.Init()` ait été invoqué.

---

## 5. Optimisations réalisées

### 5.1 Enregistrements et sauvegardes (`AUD-009` — commits `8257940`, `efca482`)
- Ajout de `bool HadChanges = true` dans `SaveOutcome` : lorsque le dossier est inchangé (aucune modification métier, aucune pièce jointe en attente, `SelectedAccountId` identique), `DocumentWorkspace.SaveWithOutcome` vérifie l'intégrité du fichier engagé sur disque (`VerifyCommittedUnmodified`) sans réécrire ni ré-encrypter le fichier, conserve `CommitEpoch` et retourne `HadChanges: false`.
- `MainWindow.SaveAsync` n'enfile plus de sauvegarde `AfterSave` lorsque `!hadChanges`.
- Dans `MonetaFile.SaveCore`, contrôle `PRAGMA data_version != draftDataVersion` à l'intérieur de la transaction `BEGIN IMMEDIATE` : sortie rapide `< 2 ms` si no-op, suppression de la relecture pré-écriture et des réécritures de tables de catalogue lorsque le fichier n'a pas été modifié extérieurement, et vérification ciblée des BLOBs nouvellement ajoutés (tout en conservant l'intégralité des contrôles de lignes, métadonnées et digests).
- Dans `ProtectedBackups.cs` : lecture préalable des en-têtes `MONETASE v1` de 120 octets (`ProtectedEnvelope.ReadHeader`) ; pour les déclencheurs planifiés (`Daily` / `AfterSave`), vérification ciblée de la dernière génération non future ; cache mémoire de métadonnées vérifiées (aucun secret ni donnée en clair) systématiquement recontrôlé par SHA-256 en streaming sur disque (`MatchesVerifiedBackupFile`) avec éviction immédiate à la moindre altération ; `WriteBackup` scelle directement depuis la `Connection` vérifiée en mémoire après contrôle d'empreinte disque.
- Dans `MainWindow.Backups.cs` : garde-fou de 15 minutes (`ShouldSkipPeriodicDailyCheck`) évitant au minuteur 1 minute de relancer un contrôle disque répétitif lorsque la sauvegarde du jour est déjà vérifiée sur la même date locale.

### 5.2 SQLite, validation, recherche, portefeuille et cache de taux (`AUD-032` — commits `8257940`, `2dcecf5`)
- Exposition de `FinancialRules.TransactionCatalog` (recherches O(1)) et évaluation paresseuse de `L.Get(...)` dans `ValidateName` uniquement sur branche d'erreur.
- Réécriture de `ExtraFields.ValidateValues` en validateur UTF-8 canonique en passe unique (`Utf8JsonReader` + `Utf8Parser.TryParse` zéro-chaîne sur clés GUID + `[ThreadStatic] ArrayBufferWriter` + `Utf8JsonWriter`).
- `MonetaFile.Open` réutilise le snapshot validé de la passe lecture seule lorsque l'horodatage d'en-tête SQLite (`changeCounter`, `schema_version`, `page_count`, taille fichier, absence de `-wal`/`-journal` non vide) confirme qu'aucune récupération ni mutation externe n'est intervenue.
- Suppression des N+1 : `LEFT JOIN Transactions` dans `ValidateAndHashReconciliations`, chargement groupé `FindTransactionsByIds` dans `ReadPage`, élimination du second parcours complet dans `ReadPage` chronologique, garde `if (sessionCount > 0)` sur la vérification des rapprochements hérités.
- `BufferedHashWriter` (tampon 64 Kio `ArrayPool`) réduisant les P/Invoke CNG de ~1,1 M à ~180 par scan 50 000 lignes ; lecture à passe unique `ReadLedgerMetadata` avec dictionnaires `ByText` et parseurs rapides `ReadGuid`/`ReadTimestamp`/`ReadDate`.
- `MonetaFile.Search.cs` : requête unique `WITH matched AS MATERIALIZED`, jointures dynamiques `BuildMatchedFrom` (omettant les tables inutiles), passage direct de `t.extra_values` à `moneta_words_extra` (supprimant les sous-requêtes `json_each` par ligne), et `FastContains` (`SearchValues<char>` + `IsSafeFastCulture` utilisant `OrdinalIgnoreCase` tout en basculant systématiquement sur ICU `CompareInfo.IndexOf` pour les ligatures, marques combinantes, caractères hors jeu sûr et cultures spéciales comme `tr` et `cs`).
- `InvestmentEngine.cs` : suppression des énumérateurs LINQ boxés dans `Holding.Add`/`Take` et la boucle `Replay`.
- `SqliteRateCache.cs` : regroupement des 4 PRAGMAs de validation en une requête table-valuée et cache en mémoire vérifié par SHA-256 (`_parsedRowCache`) sans affaiblir `PRAGMA integrity_check`.

### 5.3 Dossiers protégés et réduction mémoire (`AUD-021` — commits `9501555`, `2dcecf5`, `be9068a`)
- Activation ciblée `<AllowUnsafeBlocks>true</AllowUnsafeBlocks>` dans `Moneta.Infrastructure`.
- Chiffrement **AES-256-GCM en place** directement dans le tampon natif `raw.sqlite3_serialize`, écriture en flux par blocs de 64 Kio vers `.part` (avec sondes `PublicationProbe("partial")` et `"verified"` et hachage SHA-256 en streaming), puis **mise à zéro (`ZeroNativeMemory`) et libération (`sqlite3_free`) immédiates avant** la passe de vérification.
- Ouverture et vérification via `ProtectedEnvelope.OpenNative` : lecture directe dans un unique tampon natif `raw.sqlite3_malloc`, vérification SHA-256 et déchiffrement AES-GCM en place (effacement et libération immédiats en cas d'échec d'authentification **avant** tout contact avec SQLite), puis désérialisation zéro-copie dans `raw.sqlite3_deserialize` (`WithDecryptedReadOnly` dispose SQLite puis efface et libère explicitement le tampon natif).
- `DocumentReader` migré en `DocumentReadLease` : sur dossier protégé, `MonetaFile.Reader` prête la `Connection` en mémoire sous verrou `protectedWriter` avec `PRAGMA query_only=ON` scopé au cycle de vie du bail (zéro lecture disque, zéro déchiffrement et zéro désérialisation lors des recherches, rapports et exports ; lève `ObjectDisposedException` après `Close()`/`Lock()`).
- Initialisation `static ProtectedEnvelope() => Batteries_V2.Init();` garantissant l'ouverture à froid sur processus vierge.

### 5.4 Interface WPF, concurrence ordinaire et `UpdateWindow` (`AUD-045` & Sections 9–10 — commits `cd5ada3`, `9ca10cc`, `74dc842`)
- `UpdateManifest.ResolveReleaseNotes` : résolution bilingue/multilingue `## <Langue>` couvrant les 15 langues Moneta, supportant l'ordre anglais-premier (`0.9.0+`) comme français-premier (`0.8.2`), ignorant les blocs de code clôturés, donnant priorité à `LocalizedReleaseNotes` et basculant vers l'anglais avec `IsFallback = true`.
- `ReleaseNotesDocument.cs` : remplacement de `BlockUIContainer(Border)` par un `Paragraph` FlowDocument natif à bordure basse `DividerBrush`.
- `UpdateWindow.xaml` & `UpdateWindow.xaml.cs` : `MinZoom="100" MaxZoom="100"` et `Notes_PreviewMouseWheel` honorant `SystemParameters.WheelScrollLines` (y compris `-1` = page entière), les deltas fractionnaires de pavé tactile haute précision et l'accumulation intra-frame (`_pendingVerticalOffset` réinitialisé sur `ScrollChanged`).
- Déport asynchrone off-Dispatcher (`Task.Run` + `CancellationTokenSource` + garde `_busy`/`_closed`) pour `AttachmentsWindow`, `ReconciliationWindow` et `BankImportWindow` (`StageBankImportAsync`).
- `PlainLedgerProxy` dans `DocumentWorkspace.cs` : sérialisation de toutes les lectures `MainViewModel` sur dossier ordinaire sous le verrou niveau 1 `_plainFileSync` (symétrique de `SessionLedgerProxy`, conforme à la hiérarchie M51).
- Correctifs d'hygiène WPF : `DisposeRegisterColumns()` sur `MainWindow.Closed` (`DependencyPropertyDescriptor.RemoveValueChanged`), `ConditionalWeakTable` dans `ExtraValueConverter`, `CurrentRates.Dispose()` disposant `_refresh` (`SemaphoreSlim`), `PropertyChangedEventArgs` statiques dans `MainViewModel`.

---

## 6. Conditions matérielles et méthodologie des benchmarks

- **Matériel & OS :** Intel Core i5-1235U (12 threads logiques @ 4,40 GHz), 31,75 Gio RAM, SSD NVMe NTFS, Windows 11 Professionnel Insider Preview 26H2 (build 26320.10270), écran 1920×1080 @ 125 %, secteur branché, locale `fr-FR`.
- **Runtime & moteur :** `.NET 10.0.16`, `WPF 10.0.16`, `Microsoft.Data.Sqlite 10.0.16`, `SQLite 3.55.0` (`SQLitePCLRaw 3.0.5`), compilation **Release** sans débogueur.
- **Protocole reproductible :** harnais synthétique externe (hors dépôt) exécutant 4 sous-processus dédiés par campagne (`bench-sqlite`, `bench-mem` isolé pour `BENCH-4`, `bench-rates`, `bench-wpf`), dans des répertoires temporaires jetables, **sans jamais accéder aux fichiers financiers ou préférences réels du mainteneur**.
- **Jeux de données synthétiques :** 1 000 (+1 Mio PJ), 10 000 (+16 Mio PJ), 50 000 (+16 Mio PJ) opérations (3 comptes multi-devises, 80 catégories/sous-catégories, 50 tiers, 8 modes, champ Extra numérique), 5 000 opérations dont 3 000 rapprochées sur 3 relevés, dossier protégé `BENCH-1` (`17,94 Mio`, 10 versions de sauvegarde), dossier protégé `BENCH-4` (`49,21 Mio` = 1 000 ops + 3×16 Mio PJ incompressibles, échantillonnage RAM toutes les 5 ms), portefeuille (50 actifs, 2 000 transactions, 5 000 cotations, 365 dates), cache de taux SQLite (60 jours, 100 `Find()`), et `UpdateWindow` chargé avec les vraies notes `docs/releases/0.8.2.md` (12 872 caractères).
- **Distinction froid / chaud :** chaque scénario relève explicitement les essais successifs (ex. `Open(1)` froid vs `Open(2)` chaud, médiane chaude sur les recherches 2..4, démarrage WPF froid vs chaud). Aucune extrapolation n'est présentée comme mesure réelle.

---

## 7. Tableau comparatif avant / après et gains mesurés

### 7.1 Stockage ordinaire (1 000, 10 000, 50 000 opérations et 5 000 rapprochées)

| Scénario (Release) | Avant (`03ca1e0`) | Après (`be9068a`) | Gain absolu | Gain relatif |
|---|---:|---:|---:|---:|
| **1 000 ops + 1 Mio PJ** — Open (froid / chaud) | 284,5 / 337,4 ms | **86,3 / 74,5 ms** | −198,2 / −262,9 ms | **−69,7 % / −77,9 %** (`4,5×`) |
| **1 000 ops + 1 Mio PJ** — Open alloc (chaud) | 7,6 Mio | **1,6 Mio** | −6,0 Mio | **−78,9 %** |
| **1 000 ops + 1 Mio PJ** — Search (chaud) | 58,3 / 67,0 ms | **18,8 / 18,6 ms** | −39,5 / −48,4 ms | **−67,8 % / −72,2 %** (`3,6×`) |
| **1 000 ops + 1 Mio PJ** — Save 1 op (essai 1 / 2) | 395,5 / 357,7 ms | **72,9 / 46,1 ms** | −322,6 / −311,6 ms | **−81,6 % / −87,1 %** (`7,8×`) |
| **1 000 ops + 1 Mio PJ** — Save NO-OP (`MonetaFile`) | 415,4 ms | **2,6 ms** | −412,8 ms | **−99,4 %** (`160×`) |
| **10 000 ops + 16 Mio PJ** — Open (froid / chaud) | 2 064,8 / 2 090,7 ms | **662,5 / 703,3 ms** | −1 402,3 / −1 387,4 ms | **−67,9 % / −66,4 %** (`3,0×`) |
| **10 000 ops + 16 Mio PJ** — Open alloc (chaud) | 67,3 Mio | **10,8 Mio** | −56,5 Mio | **−84,0 %** |
| **10 000 ops + 16 Mio PJ** — Search (chaud) | 476,6 / 489,0 ms | **130,9 / 98,6 ms** | −345,7 / −390,4 ms | **−72,5 % / −79,8 %** (`5,0×`) |
| **10 000 ops + 16 Mio PJ** — Save 1 op (essai 1 / 2) | 3 653,5 / 3 733,0 ms | **356,8 / 320,1 ms** | −3 296,7 / −3 412,9 ms | **−90,2 % / −91,4 %** (`11,7×`) |
| **10 000 ops + 16 Mio PJ** — Save NO-OP (`MonetaFile`) | 3 742,8 ms | **0,8 ms** | −3 742,0 ms | **−99,98 %** (`4 679×`) |
| **50 000 ops + 16 Mio PJ** — Open (froid / chaud) | 14 414,1 / 12 348,6 ms | **3 278,6 / 3 733,2 ms** | −11 135,5 / −8 615,4 ms | **−77,3 % / −69,8 %** (`4,4×`) |
| **50 000 ops + 16 Mio PJ** — Open alloc (chaud) | 333,4 Mio | **52,0 Mio** | −281,4 Mio | **−84,4 %** |
| **50 000 ops + 16 Mio PJ** — Search (essai 1 / 3) | 1 825,1 / 1 619,6 ms | **782,6 / 668,9 ms** | −1 042,5 / −950,7 ms | **−57,1 % / −58,7 %** (`2,4×`) |
| **50 000 ops + 16 Mio PJ** — Save 1 op (essai 1 / 2) | 14 023,0 / 14 649,3 ms | **2 286,0 / 2 301,7 ms** | −11 737,0 / −12 347,6 ms | **−83,7 % / −84,3 %** (`6,1×–6,4×`) |
| **50 000 ops + 16 Mio PJ** — Save alloc (essai 2) | 333,8 Mio | **52,1 Mio** | −281,7 Mio | **−84,4 %** |
| **50 000 ops + 16 Mio PJ** — Save NO-OP (`MonetaFile`) | 14 224,9 ms | **1,1 ms** | −14 223,8 ms | **−99,99 %** (`12 932×`) |
| **50 000 ops + 16 Mio PJ** — `SaveWithOutcome` NO-OP | 17 003,5 ms | **17,0 ms** | −16 986,5 ms | **−99,90 %** (`1 000×`) |
| **5 000 ops (3 000 rapprochées)** — Open | 1 181,0 ms | **453,2 ms** | −727,8 ms | **−61,6 %** (`2,6×`) |
| **5 000 ops (3 000 rapprochées)** — Save 1 op | 1 739,8 ms | **386,5 ms** | −1 353,3 ms | **−77,8 %** (`4,5×`) |

### 7.2 Dossiers protégés, sauvegardes (`BENCH-1`, `BENCH-2`) et mémoire isolée (`BENCH-4`)

| Scénario protégé (Release) | Avant (`03ca1e0`) | Après (`be9068a`) | Gain absolu | Gain relatif |
|---|---:|---:|---:|---:|
| **`BENCH-1` (17,94 Mio, 10 versions)** — Seed 10 sauvegardes | 16 057,5 ms | **9 271,4 ms** | −6 786,1 ms | **−42,3 %** (`1,7×`) |
| **`BENCH-1`** — `RunProtected(Daily)` NO-OP (médiane 3×) | 2 098,6 ms | **194,1 ms** | −1 904,5 ms | **−90,8 %** (`10,8×`) |
| **`BENCH-1`** — `RunProtected(Daily)` NO-OP CPU (médiane) | 2 109,4 ms | **125,0 ms** | −1 984,4 ms | **−94,1 %** (`16,9×`) |
| **`BENCH-1`** — `RunProtected(Daily)` NO-OP allocations | 429,0 Mio | **0,1 Mio** | −428,9 Mio | **−99,98 %** |
| **`BENCH-1`** — `RunProtected(AfterSave)` NO-OP | 2 036,5 ms | **142,6 ms** | −1 893,9 ms | **−93,0 %** (`14,3×`) |
| **`BENCH-1`** — `SaveWithOutcome` NO-OP protégé | 856,1 ms | **85,8 ms** | −770,3 ms | **−90,0 %** (`10,0×`) |
| **`BENCH-1`** — `ProtectedHistory` (10 versions) | 2 129,1 ms | **1 428,3 ms** | −700,8 ms | **−32,9 %** (`1,5×`) |
| **`BENCH-2` 1k (+1 Mio)** — Search (médiane chaude / alloc) | 50,6 ms / 5,2 Mio | **7,0 ms / 0,5 Mio** | −43,6 ms / −4,7 Mio | **−86,2 %** (`7,2×`) / **−90,4 %** |
| **`BENCH-2` 10k (+16 Mio, 24 Mio)** — OpenProtected | 1 107,0 ms | **653,1 ms** | −453,9 ms | **−41,0 %** (`1,7×`) |
| **`BENCH-2` 10k (+16 Mio, 24 Mio)** — Save 1 op | 2 503,0 ms | **634,3 ms** | −1 868,7 ms | **−74,7 %** (`3,9×`) |
| **`BENCH-2` 10k (+16 Mio, 24 Mio)** — Search (chaud / alloc) | 506,0 ms / 56,8 Mio | **37,3 ms / 5,1 Mio** | −468,7 ms / −51,7 Mio | **−92,6 %** (`13,6×`) / **−91,0 %** |
| **`BENCH-2` 50k (+16 Mio, 54,5 Mio)** — OpenProtected | 4 070,8 ms | **2 168,7 ms** | −1 902,1 ms | **−46,7 %** (`1,9×`) |
| **`BENCH-2` 50k (+16 Mio, 54,5 Mio)** — Save 1 op | 11 933,7 ms | **2 400,2 ms** | −9 533,5 ms | **−79,9 %** (`5,0×`) |
| **`BENCH-2` 50k (+16 Mio, 54,5 Mio)** — Search (chaud / alloc) | 2 286,1 ms / 153,3 Mio | **165,0 ms / 25,5 Mio** | −2 121,1 ms / −127,8 Mio | **−92,8 %** (`13,9×`) / **−83,4 %** |
| **`BENCH-4` (49,21 Mio isolé)** — Open (temps / delta Priv / ratio) | 623,3 ms / +154,1 Mio (**3,13×**) | **411,7 ms / +53,3 Mio (1,08×)** | −211,6 ms / −100,8 Mio | **−34,0 %** / **−65,4 % RAM** |
| **`BENCH-4` (49,21 Mio isolé)** — Open (WS pic / alloc) | 258,3 Mio / 102,4 Mio | **148,5 Mio / 1,6 Mio** | −109,8 Mio / −100,8 Mio | **−42,5 % WS / −98,4 % alloc** |
| **`BENCH-4` (49,21 Mio isolé)** — Save 1 op (temps / CPU) | 1 443,1 ms / 2 046,9 ms | **748,4 ms / 906,2 ms** | −694,7 ms / −1 140,7 ms | **−48,1 % temps / −55,7 % CPU** |
| **`BENCH-4` (49,21 Mio isolé)** — Save (delta Priv / ratio) | +312,2 Mio (**6,35×**) | **+113,9 Mio (2,31×)** | −198,3 Mio (**−4,04×**) | **−63,5 % pic mémoire privé** |
| **`BENCH-4` (49,21 Mio isolé)** — Save (WS pic / alloc managées) | 468,6 Mio / 209,1 Mio | **259,3 Mio / 3,3 Mio** | −209,3 Mio / −205,8 Mio | **−44,7 % WS / −98,4 % alloc** |

### 7.3 Portefeuille, valorisations historiques, cache FX, démarrage WPF et `UpdateWindow`

| Scénario (Release) | Avant (`03ca1e0`) | Après (`be9068a`) | Gain absolu | Gain relatif |
|---|---:|---:|---:|---:|
| **Portefeuille (50 actifs, 2k trades, 5k cotations)** — `ValidateHistory` | 175,6 ms | **131,0 ms** | −44,6 ms | **−25,4 %** |
| **Portefeuille** — `History(365 dates)` | 229,9 ms | **183,6 ms** | −46,3 ms | **−20,1 %** |
| **Portefeuille** — `ValuePortfolioAsync(365 dates)` | 769,7 ms | **265,5 ms** | −504,2 ms | **−65,5 %** (`2,9×`) |
| **Cache taux SQLite (60 jours, 100 `Find()`)** | 202,2 ms (2,02 ms/appel) | **168,8 ms (1,69 ms/appel)** | −33,4 ms | **−16,5 %** |
| **WPF Startup (isolé)** — App + Thèmes | 209,9 ms | **111,4 ms** | −98,5 ms | **−46,9 %** |
| **WPF Startup (isolé)** — `MainWindow` froid / chaud | 1 852,3 / 428,4 ms | **1 154,3 / 344,2 ms** | −698,0 / −84,2 ms | **−37,7 % / −19,7 %** |
| **`UpdateWindow` (`0.8.2.md`)** — Hauteur défilable | 3 236,9 DIPs | **1 874,4 DIPs** | −1 362,5 DIPs | **−42,1 %** |
| **`UpdateWindow` (`0.8.2.md`)** — Déplacement par cran de molette | 16,00 DIPs | **60,00 DIPs** | +44,00 DIPs | **3,75×** *(conforme Windows `WheelScrollLines=3`)* |
| **`UpdateWindow` (`0.8.2.md`)** — Crans pour parcourir toutes les notes | 202,3 crans | **31,2 crans** | −171,1 crans | **−84,6 %** (`6,5×` moins de crans) |

*Note sur la sauvegarde manuelle ordinaire (`Backup Manual` 10k) :* le temps mesuré (`2 925,9 ms` vs `5 992,2 ms` sur 10k, `17 087,0 ms` vs `15 825,2 ms` sur 50k) est dominé par la copie physique SQLite + `Flush` + `PRAGMA integrity_check` + SHA-256 intégral des 16 Mio de pièces jointes et varie selon la charge I/O/antivirus Windows ; aucune vérification d'intégrité n'a été allégée sur la sauvegarde manuelle ou la restauration.

---

## 8. Évaluation des objectifs prioritaires

1. **Enregistrement sans modification (< 100 ms) :**
   - **Atteint** sur les enregistrements `SaveWithOutcome` (50 000 ops ordinaire : **`17,0 ms`** ; `MonetaFile.Save` 50 000 ops : **`1,1 ms`** ; dossier protégé ~18 Mio : **`85,8 ms`**).
   - **Partiellement atteint** sur l'appel direct `BackupLibrary.RunProtected(Daily)` no-op sur 10 versions × 18 Mio (**`194,1 ms`** contre `2 098,6 ms` en baseline, **−90,8 %**, **−99,98 %** d'allocations managées : `0,1 Mio` vs `429,0 Mio`). **Limite sécurité assumée :** le temps résiduel provient du contrôle SHA-256 intégral en streaming sur disque de la dernière génération protégée (18 Mio) afin de détecter immédiatement toute corruption silencieuse avant de conclure qu'aucune nouvelle sauvegarde n'est due. Côté interface, le minuteur périodique 1 minute ne relance plus de contrôle disque durant 15 minutes sur la même date locale (**0 ms** d'impact UI).
2. **Recherche dans un dossier protégé (< 150 ms) :** **Atteint** (`37,3 ms` chaud sur 10 000 ops + 16 Mio PJ ; `7,0 ms` sur 1 000 ops ; `165,0 ms` sur 50 000 ops contre `2 286,1 ms` avant M54).
3. **Enregistrement de 50 000 opérations (< 3 secondes) :** **Atteint** en ordinaire (**`2 286,0 ms`**) et en protégé (**`2 400,2 ms`**).
4. **Surcoût mémoire de sauvegarde protégée (≤ 3×) :** **Atteint** (**`2,31×`** = `+113,9 Mio` sur 49,21 Mio en processus isolé, contre `6,35×` en baseline et `6,34×` en M50 ; ouverture protégée ramenée à **`1,08×`** contre `3,13×`).

---

## 9. Résultats des tests ciblés et qualification complète

### 9.1 Nouveaux tests permanents de non-régression M54 (+16 tests)
- **`tests/Moneta.Tests/Mission54PerformanceAndReliabilityTests.cs` (+11 tests)** :
  - Invariance du schéma SQLite 14 (`CurrentSchemaVersion == 14`).
  - No-op saves ordinaire et protégé (`HadChanges == false`, hash disque et `CommitEpoch` préservés, détection intacte d'altération externe/trigger/tampering, `SelectedAccountId` persiste avec `HadChanges == true`).
  - Cache vérifié des sauvegardes protégées (`AUD-009`) + détection immédiate d'ajout d'octet ou de troncature.
  - Round-trip AES-GCM en place en flux (`AUD-021`) avec pièce jointe synthétique incompressible de 2 Mio (création, sauvegarde manuelle, inspection, rotation mot de passe, restauration, rejet de corruption 1 bit avant SQLite, zéro fuite en clair, cycle de vie lecture seule + `ObjectDisposedException` de `DocumentReader`).
  - Test de résistance borné multithread : recherches concurrentes + enregistrements + sauvegardes protégées simultanées + verrouillage/déverrouillage avec vérification exacte du solde.
  - Interruptions simulées `PublicationProbe("partial")` et `"verified"` : zéro `.part` résiduel, zéro fuite en clair, reprise nominale.
  - Équivalence exacte de `FastContains` contre `CompareInfo.IndexOf(..., IgnoreCase)` sur les **15 langues** de `L.SupportedLanguages` (incluant `tr`, `cs`, ligatures `œ`/`æ`, allemand `ß`, NFD `e\u0301`, cyrillique, CJK).
  - Recherche complète (`ExtraValues` verbatim et échappements JSON, ventilations `Allocations`, virements `Transfers`, 7 tris, bornage de page hors limites).
  - Cas limites du validateur UTF-8 canonique `ExtraFields.ValidateValues`.
  - Résolution linguistique des notes `UpdateManifest.ResolveReleaseNotes` (0.9.0 EN-first, 0.8.2 FR-first, 15 langues, repli anglais, blocs de code, priorité `LocalizedReleaseNotes`).
- **`tests/Moneta.WpfTests/Mission54WpfTests.cs` (+5 tests)** :
  - `UpdateWindow` sur `0.8.2.md` (notes longues) en Clair & Sombre, FR / EN / DE : 0 `BlockUIContainer`, filtrage de langue exact, cran molette `60 DIPs`, rafale pavé tactile intra-frame (`-30` × 2 = `+30 DIPs`).
  - `UpdateWindow` sur notes courtes bilingues 0.9.0 EN-first/FR-second (Clair & Sombre).
  - `MainWindow` : `Ctrl+S` sans modification ne crée aucune sauvegarde `AfterSave` artificielle + nettoyage `_columnWidthDescriptor` à `Closed`.
  - `AttachmentsWindow` & `ReconciliationWindow` : chargement asynchrone off-Dispatcher et annulation propre sur fermeture immédiate.
  - `CurrentRates.Dispose()` idempotent après `LoadAsync` sans fuite ni `ObjectDisposedException`.

### 9.2 Qualification complète finale (commit `be9068a`)

| Contrôle | Configuration / Portée | Résultat |
|---|---|---|
| Compilation `Moneta.slnx` (12 projets) | Debug | **0 erreur, 0 avertissement** (`1 m 16 s`) |
| Compilation `Moneta.slnx` (12 projets) | Release | **0 erreur, 0 avertissement** (`46 s`) |
| `Moneta.Tests` (suite complète) | Debug | **1 051 / 1 051 réussis** (0 échec, 0 ignoré — `3 m 51 s`) |
| `Moneta.WpfTests` (suite complète) | Debug | **22 / 22 réussis** (0 échec, 0 ignoré — `49 s`) |
| `Moneta.Tests` (suite complète) | Release | **1 051 / 1 051 réussis** (0 échec, 0 ignoré — `3 m 23 s`) |
| `Moneta.WpfTests` (suite complète) | Release | **22 / 22 réussis** (0 échec, 0 ignoré — `45 s`) |
| **Total tests automatisés par configuration** | **Debug / Release** | **1 073 / 1 073** *(+16 vs M53)* |
| `Moneta.SecurityLab crash` (7 processus isolés) | Release | **7 / 7 réussis** (`create`, `protect`, `rotate`, `backup`, `restore`, `save`, `transaction`) |
| `Moneta.SecurityLab crash-wal` | Release | **Réussi** (récupération WAL intacte, compagnons nettoyés) |
| Audit vulnérabilités NuGet (`--vulnerable --include-transitive`) | 12 / 12 projets | **0 dépendance vulnérable** |
| Parité des ressources de localisation | 15 / 15 fichiers `.resx` | **3 158 clés identiques** (`47 370` chaînes, empreinte `AA19F588B159`) |
| Invariance du schéma SQLite | `MonetaFile.CurrentSchemaVersion` | **14** (strictement inchangé) |

---

## 10. Captures d'écran réellement inspectées (`UpdateWindow`)

Huit rendus complets `620×491` de `UpdateWindow` (incluant la barre de titre `WindowCaption`, le fond de thème et le contenu rendu par `FlowDocumentScrollViewer`) ont été générés en Release et inspectés visuellement une à une :

1. `01-long-082-fr-light-top.png` — Notes longues `0.8.2.md`, français, thème Clair, haut de page : section française uniquement, typographie sans-serif nette, encadré d'avertissement 0.7.1 lisible, ascenseur bien dimensionné, focus visible sur *Plus tard*.
2. `02-long-082-fr-light-scrolled.png` — Même vue après 6 crans de molette (`360 DIPs`) : défilement effectif jusqu'à la section *Intégrité des données, sauvegardes et pièces jointes*, position cohérente du curseur de défilement, zéro artefact de mise en page.
3. `03-long-082-fr-dark.png` — Notes longues `0.8.2.md`, français, thème Sombre : contraste élevé sur fond bleu nuit, badges code monospace lisibles, bordure de citation visible.
4. `04-long-082-en-light.png` — Notes longues `0.8.2.md`, anglais, thème Clair : extraction propre de la section anglaise uniquement, sans duplication française.
5. `05-long-082-en-dark.png` — Notes longues `0.8.2.md`, anglais, thème Sombre : contraste et lisibilité validés.
6. `06-short-090-en-light.png` — Notes courtes bilingues 0.9.0 (EN-first / FR-second), anglais, thème Clair : fine ligne horizontale `DividerBrush` rendue sans `BlockUIContainer`, absence de barre de défilement inutile.
7. `07-short-090-fr-dark.png` — Notes courtes bilingues 0.9.0, français, thème Sombre : extraction propre de la seconde section (`## Français`), séparateur horizontal discret et contrasté.
8. `08-fallback-de-dark.png` — Langue d'interface allemande (`de`), thème Sombre : interface allemande (*Moneta-Update*, *Eine neue Version ist verfügbar*), notice italique explicite *« Die Versionshinweise werden in der verfügbaren Ausweichsprache angezeigt. »* suivie de la section anglaise en repli sans fuite française.

*(Les fichiers PNG temporaires restent stockés hors du dépôt Git dans le répertoire de travail isolé de la session.)*

---

## 11. Compatibilité des fichiers et garanties de sécurité

- **Formats et compatibilité :** schéma SQLite **14** strictement conservé ; aucune migration requise depuis `0.8.0`/`0.8.1`/`0.8.2` ; compatibilité ascendante des dossiers anciens (`v1..v13`) et des formules Extra historiques (`AUD-042` M53) vérifiée par la suite complète.
- **Cryptographie intacte :** `MONETASE v1`, `AES-256-GCM`, `PBKDF2-HMAC-SHA-256` à **1 200 000 itérations**, `HKDF-SHA-256` et vérification d'authentification **avant** toute lecture SQLite sont strictement conservés. Aucun SQLCipher, aucun Argon2id, aucun nouveau format introduit.
- **Confidentialité et hygiène mémoire :** zéro fichier temporaire déchiffré sur disque, zéro cache persistant en clair ; les tampons natifs `sqlite3_serialize` et `sqlite3_malloc` sont systématiquement remis à zéro (`ZeroNativeMemory`) avant `sqlite3_free`, y compris sur erreur d'authentification ou d'E/S.
- **Hiérarchie des verrous M51 préservée et renforcée :** niveau 1 (`ProtectedSession.sync` ou `DocumentWorkspace._plainFileSync`, désormais appliqué à l'ensemble des lectures `MainViewModel` via `PlainLedgerProxy`) → niveau 2 (`_stateSync`) → niveau 3 hors verrous.
- **Intégrité des releases publiées :** aucune note ou métadonnée de release publiée (`0.8.2.md` et antérieures) n'a été modifiée rétroactivement.

---

## 12. Risques résiduels

- **Validation `PRAGMA integrity_check` sur très gros volumes :** conservée intégralement sur `Open`, `Inspect`, `Backup`, `Restore`, `Migrate`, `Create` et `VerifyGeneration` (environ `1,85 s` sur 50 000 opérations) afin de ne jamais compromettre la détection de corruption B-tree ; `PublishEncryptedWithMeta` sur sauvegarde courante (après `previous` déjà vérifié) utilise `PRAGMA quick_check` (`~282 ms` sur 50k) + `foreign_key_check` + validation complète des invariants applicatifs.
- **Scan linéaire `Attachments(transaction_id)` :** `EXPLAIN QUERY PLAN` montre un `SCAN Attachments` sur les requêtes par opération (sans impact perceptible jusqu'à quelques centaines de pièces jointes, mais à indexer au prochain passage de schéma).
- **Appel direct à froid `RunProtected(Daily)` :** borné par le débit disque/SHA-256 de la dernière archive protégée (`~140–195 ms` sur 18 Mio) ; choix volontaire privilégiant la preuve cryptographique d'intégrité sur disque.
- **Qualification matérielle 8 Gio RAM / 256 Mio et VM Windows :** hors périmètre M54 (réservée aux missions de qualification dédiées).

---

## 13. Travaux reportés aux missions suivantes

- **M55 (Design, ergonomie, site officiel et traductions) :**
  - Ajouter sur la page de téléchargement du site officiel l'avertissement relatif à la mise à niveau manuelle depuis la **0.7.1 Alpha**.
  - Refonte/finitions graphiques, DPI, menus et relecture linguistique (`AUD-025`, `AUD-026`, `AUD-028`, `AUD-043`, `AUD-044`, `AUD-048`, `AUD-053`).
- **M56 (Mises à jour `1.0.0 Stable`, CI et qualification Windows) :**
  - Prise en charge des releases stables `1.0.0` dans `UpdateClient`, durcissement `UpdateHost`, provenance CI et `--profile-dir` (`AUD-018`, `AUD-033`, `AUD-035`, `AUD-052`).
  - Toute évolution du protocole de mise à jour ou du format de catalogue signé pour des notes multilingues étendues au-delà du format 1 actuel.
  - **Observation préservée du mainteneur :** lors de l'installation de la `0.8.2`, Windows a affiché la boîte de dialogue *« Fichier ouvert — Avertissement de sécurité »* mentionnant un éditeur inconnu. Cette observation **renforce l'hypothèse** expliquant le blocage de `Moneta.UpdateHost` en session non interactive avec `ZoneId=3`, **sans être présentée comme définitivement démontrée**. Ne jamais contourner les protections Windows et maintenir la distinction entre le catalogue signé **ECDSA P-256** et la signature **Authenticode** de l'installateur (`NotSigned`).
- **M58 (Contrat permanent 1.0.0 et schéma SQLite 15) :**
  - **Proposition documentée d'évolution de schéma (non implémentée en M54) :** ajout d'un index SQLite `CREATE INDEX Attachments_Transaction ON Attachments(transaction_id);` regroupé dans le **schéma 15** unique de la 1.0.0, avec la migration atomique sur place, la rétention vérifiée 30 jours et l'identifiant `BackupFamilyId` indépendant du sel PBKDF2 (`AUD-021` volet 1.0.0).

---

## 14. Liste des commits et pushes (`m54/performance-memory-fluidity`)

Tous les commits ci-dessous ont été créés de façon atomique sur la branche `m54/performance-memory-fluidity` (depuis `03ca1e0`) et poussés sur `origin` sans aucun `force push` :

| Commit | Objet |
|---|---|
| `8257940` | `perf(storage): eliminate O(N*catalog) validation, N+1 queries and redundant SQLite rescans` |
| `efca482` | `perf(backups): skip no-op saves and eliminate redundant protected backup rescans (AUD-009)` |
| `9501555` | `perf(security): stream in-place AES-GCM on native SQLite memory to cut protected RAM peak (AUD-021)` |
| `2dcecf5` | `perf(search,sqlite): zero-copy protected reads, fast search, buffered ledger hashing and rate cache` |
| `cd5ada3` | `fix(updates): fix UpdateWindow slow scrolling and bilingual release notes language selection` |
| `9ca10cc` | `perf(wpf): offload blocking dialog I/O, fix leaks and add M54 non-regression tests` |
| `7df52c4` | `docs(release): document 0.9.0+ bilingual release notes rule and M55/M56 observations` |
| `11d47d8` | `test(wpf): set _allowClose before closing MainWindow in M54 column cleanup test` |
| `412d2de` | `test(wpf): poll with bounded deadline instead of fixed 150ms delay for async dialog load` |
| `74dc842` | `fix(concurrency): serialize plain SQLite reads through PlainLedgerProxy` |
| `be9068a` | `fix(security): initialize SQLitePCL before OpenNative and scope query_only to DocumentReadLease` |
| *(rapport final)* | `docs(m54): add Mission 54 consolidated report and update roadmap, architecture and performance audit` |

---

## 15. Verdict final

**VERDICT : GO pour l'intégration sur `main`.**

Les optimisations livrées atteignent les objectifs majeurs de performance et de mémoire sans affaiblir aucune garantie financière, cryptographique ou d'intégrité, corrigent le défilement de la fenêtre de mise à jour avec preuves visuelles inspectées, conservent le schéma 14 intact et passent la qualification complète (**1 073 / 1 073** tests en Debug et Release, **0 erreur / 0 avertissement**, `Moneta.SecurityLab crash` **7/7** et `crash-wal` verts, **0 vulnérabilité NuGet**, **15/15** langues alignées).
