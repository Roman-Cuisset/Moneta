# MONETA — MISSION 58 : RAPPORT FINAL DE PÉRENNITÉ DU FORMAT, MIGRATIONS ATOMIQUES ET RÉCUPÉRATION

- **Date :** 2 janvier 2027
- **Dépôt :** `Roman-Cuisset/Moneta`
- **Branche de travail :** `m58/durable-format-recovery` (intégrée sur `main`)
- **Commit de référence initial (`main` clôture M57) :** `8aea13c` · Tag `v0.9.0` : `80dff0e6e224082081b30da08ab79c882211589c`
- **Version publique inchangée :** **Moneta `0.9.0 Beta`** *(aucune publication, aucun tag, aucun changement sur le catalogue public ou les deux sites web)*
- **Verdict final :** **GO**

---

## 1. Résumé exécutif

La Mission 58 consolide la pérennité pluriannuelle du stockage financier de **Moneta** en préparation de la version **1.0.0 Stable**, sans ajout de fonctionnalités hors périmètre ni refonte de l’architecture (SQLite, WPF, `MONETASE v1` / AES-256-GCM / PBKDF2 1 200 000 itérations, `MONETADR v2` et catalogue `format = 1` intégralement préservés).

Livrables qualifiés :
1. **Schéma SQLite 15 consolidé (`v14 → v15`) :** ajout unique de `Document.backup_family_id`, `Transfers.declared_rate` et de l’index `Attachments_Transaction(transaction_id)`.
2. **Identité stable `BackupFamilyId` :** cycle de vie explicite sur 12 opérations, confidentialité protégée (`secure-<SHA256("Moneta/protected-backup-family/v1:" + BackupFamilyId)>`, jamais dans l’en-tête `MONETASE v1`), préservation conservatrice des anciennes familles par sel, des générations sous ancien mot de passe et des sauvegardes ambiguës.
3. **Migration atomique sur place en 12 étapes (`InPlaceMigration`) :** dossiers ordinaires (y compris WAL chaud) et protégés, journal d’intention `.migration.journal.json`, sauvegarde préalable vérifiée, migration transactionnelle sur temporaire, validation structurelle/fonctionnelle/digests, `File.Replace` avec repli sûr deux temps `File.Move`, vérification finale et repli conservateur sur copie lorsque les préconditions manquent.
4. **Conservation des sauvegardes avant migration (`PreMigrationBackups`) :** stockage isolé `pre-migration/pm-<id>/` hors rotation ordinaire ; double condition obligatoire (**≥ 30 jours calendaires** avec garde anti-antidatage **ET** **sauvegarde indépendante vérifiée au nouveau format**), suppression exclusivement explicite par l’utilisateur, métadonnées non sensibles pour les dossiers protégés.
5. **Récupération déterministe après interruption (`MigrationRecovery`) :** classification exclusivement par empreintes SHA-256 et en-têtes (jamais par date de modification), préservation systématique en cas d’ambiguïté, qualifiée par **15 scénarios de crash réel `Environment.Exit(42)`** dans `Moneta.SecurityLab crash-migration`.
6. **Exactitude financière (reports M50/M52) :** regroupement d’actions (**reverse split inter-lots**, `AUD-040`) exact en `BigInteger` avec conservation intégrale des bases FIFO/moyen pondéré et soulte compensatoire explicite (`SplitCashInLieu`) ; conservation exacte du **taux de change déclaré** (`Transfers.declared_rate`) distinct des montants natifs et du taux effectif sans recalcul rétroactif.
7. **Interface WPF et 15 langues :** `MigrationDialog`, `RecoveryDialog`, onglet *Sauvegardes avant migration* dans `BackupHistoryWindow`, affichage du taux déclaré / écart d’arrondi dans `TransferWindow`, case soulte dans `InvestmentEditor`, **15 langues × 3 281 clés = 49 215 chaînes** (`0` anomalie), **20 captures FR/EN clair/sombre inspectées** (3 défauts visuels détectés, corrigés et re-vérifiés).
8. **Qualification complète :** **0 erreur, 0 avertissement** Debug & Release ; **`1 146 / 1 146`** tests Debug (`1 106` `Moneta.Tests` + `40` `Moneta.WpfTests`) et **`1 146 / 1 146`** tests Release ; **0 package NuGet vulnérable** sur 12/12 projets ; **`Moneta.SecurityLab`** Release (`crash` **7/7**, `crash-wal` **1/1**, `crash-migration` **15/15**) ; aucune régression mémoire protégée (`SaveProtected` `48,68 Mio` à **`2,26×`** vs `2,31×` M54 / `2,30×` M57).

---

## 2. État initial et commit de référence

Vérifié au démarrage de la mission avant toute modification :
- **Branche `main` :** commit `8aea13c` (`docs(m57): add Mission 57 report and update roadmap`), synchronisé avec `origin/main`, arbre propre.
- **Tag publié :** `v0.9.0` → `80dff0e6e224082081b30da08ab79c882211589c` (version publique : `Moneta 0.9.0 Beta`, publiée le 31 décembre 2026).
- **Socle technique initial :** .NET 10 LTS / WPF / MVVM, SQLite schéma 14, `MONETASE v1`, `MONETADR v2`, catalogue `format = 1`, `1 130` tests (`1 094` `Moneta.Tests` + `36` `Moneta.WpfTests`), 15 langues × `3 164` clés (`47 460` chaînes), 154 devises, 32 fournisseurs officiels.
- **Fixtures historiques disponibles et empreintes de référence relevées avant toute opération :**
  - `0.7.0` (`private/m45-qual/compat-070-fixtures/`, schéma 12) : `plain-070.moneta` (`f7879555...`, 0 PJ), `protected-070.moneta` (`2f25a603...`, `doc070.pdf` 31 B), `backup-070.moneta` (`b9ac83d8...`), `rotated-070.moneta` (`0ab4f937...`).
  - `0.9.0 Beta` (générées au démarrage de M58 depuis un worktree figé sur le tag `v0.9.0` `80dff0e`, puis conservées dans le répertoire scratch isolé avec le binaire figé `Gen090Fixtures.exe`) : 5 fixtures authentiques au schéma 14 (`plain-090-beta.moneta`, `plain-090-beta-backup.moneta`, `protected-090-beta.moneta` avec `doc090.pdf`, `protected-090-beta-backup.moneta`, `rotated-090-beta.moneta`).

---

## 3. Problèmes identifiés et références aux audits

| Référence | Problème identifié avant M58 | Traitement en M58 |
|---|---|---|
| **M48 / M50** | Migration uniquement sur copie (`Dossier migré`, `Dossier migré2`), obligeant l’utilisateur à gérer manuellement un nouveau chemin à chaque évolution de schéma. | Migration atomique sur place en 12 étapes (`InPlaceMigration`) avec sauvegarde préalable vérifiée et repli explicite sur copie si précondition manquante. |
| **M48 / M50** | Sauvegardes protégées rattachées par `SHA256(salt)` : toute rotation de mot de passe ou restauration brisait la lignée de sauvegarde ; à l’inverse, `SaveAs` conservait le même `DocumentId` en clair avec risque de rotation croisée. | `Document.backup_family_id` (schéma 15) avec cycle de vie explicite sur 12 opérations et hachage par domaine `secure-<SHA256("Moneta/protected-backup-family/v1:" + id)>` ; préservation conservatrice des anciennes familles. |
| **M48** | Politique de conservation des sauvegardes avant migration (≥ 30 jours + nouvelle sauvegarde vérifiée, suppression explicite) consignée en décision mais non implémentée. | `PreMigrationBackups` isolé dans `pre-migration/pm-<id>/`, double condition cumulative contrôlée par `TimeProvider` + garde anti-antidatage, interface dédiée dans `BackupHistoryWindow`. |
| **M48 / M49 / M51** | Absence de journal d’intention et de mécanisme de récupération déterministe couvrant chaque phase d’une migration interrompue (swap, nettoyage, crash, WAL résiduel, ambiguïté). | `MigrationRecovery` + `RecoveryDialog` + 15 scénarios réels `Moneta.SecurityLab crash-migration`. |
| **M50 (`AUD-040`) / M52** | Regroupement d’actions (reverse split) rejetant certains cas légitimes où plusieurs lots FIFO produisent individuellement des fractions alors que le total agrégé est exact (ou avec soulte compensatoire). | Consolidation FIFO inter-lots déterministe en `BigInteger` (`InvestmentEngine`) + support explicite de la soulte (`SplitCashInLieu`, `capital = 1`). |
| **M48 / M52** | Impossibilité de conserver séparément le taux de change déclaré par l’utilisateur avant arrondi monétaire d’un virement multidevise. | `Transfers.declared_rate` (`TEXT NULL` décimal canonique) distinct des montants natifs et du taux effectif, sans recalcul rétroactif historique. |
| **M54 (`AUD-032`)** | Absence d’index SQLite sur `Attachments(transaction_id)` reportée au prochain changement de schéma. | Index `Attachments_Transaction(transaction_id)` consolidé dans l’unique migration `v14 → v15`. |

---

## 4. Décisions architecturales et justifications

1. **Une seule évolution de schéma consolidée (`14 → 15`) :** toutes les nécessités structurelles de la 1.0.0 (`backup_family_id`, `declared_rate`, index `Attachments_Transaction`) sont réunies dans une unique migration `v14 → v15` (`durable-format-v15`), évitant toute multiplication de versions intermédiaires.
2. **Stabilité des couches cryptographiques et de mise à jour :** `MONETASE v1`, `MONETADR v2` et le catalogue `format = 1` restent strictement inchangés (aucune introduction de SQLCipher ni Argon2id ; aucune rupture de compatibilité avec `0.8.x`/`0.9.0`).
3. **Confidentialité de `BackupFamilyId` :** jamais écrit dans l’en-tête en clair de `MONETASE v1` ; stocké uniquement dans la base authentifiée et transformé par hachage à domaine séparé (`Moneta/protected-backup-family/v1:`) pour le nommage du répertoire de sauvegarde protégée.
4. **Déterminisme conservateur en récupération :** toute décision de `MigrationRecovery` s’appuie sur la correspondance exacte d’empreintes SHA-256 et d’en-têtes consignés dans `.migration.journal.json`, **jamais** sur les dates de modification système (`LastWriteTimeUtc`). Toute situation ambiguë conserve tous les fichiers intacts.
5. **Conception mémoire bornée :** aucune copie intégrale supplémentaire en RAM lors des migrations protégées ; la connexion SQLite en mémoire est libérée immédiatement après l’écriture chiffrée en flux (`WriteEncryptedNativeWithProbe`) et avant la passe de validation indépendante.
6. **Durcissements issus de la qualification réelle M58 :** quatre anomalies réelles interceptées par nos propres tests avant livraison ont été corrigées dans le code de production :
   - hachage de `-wal` déplacé **avant** `OpenStableRead` (conflit `FileShare.Read` vs Windows VFS `ReadWrite` de SQLite sur WAL chaud) ;
   - validation finale SQLite en lecture seule **avant** ouverture de la connexion WAL modifiable et nettoyage (sinon l’en-tête SQLite muté en WAL faisait basculer un `FinalVerified` en `NeedsRollback`), et prise en compte sécurisée de `PlainSchemaVersion == TargetSchemaVersion` en `FinalizableCleanup` ;
   - retry borné sur verrous transitoires Windows Defender / minifilter (`ERROR_ACCESS_DENIED` / `ERROR_SHARING_VIOLATION`, 7 paliers `15..250 ms`, excluant lecture seule et disque plein) dans `MigrationRecovery.WriteJournalAtomic` lors des 7 remplacements consécutifs rapides du journal ;
   - rejet explicite (`ArgumentException`) de `TransferDraft.DeclaredRate != null` sur virement en même devise dans `MainViewModel.Transfers.cs`.

---

## 5. Implémentation de `BackupFamilyId`

- **Stockage :** colonne `Document.backup_family_id TEXT NOT NULL` (UUID canonique, validé à l’ouverture et à l’enregistrement, inclus dans le digest canonique v15).
- **Rétrocompatibilité (`v1..v14`) :** lors de la lecture ou migration d’un document `< v15`, `BackupFamilyId` est initialisé à `Document.Id`, garantissant la continuité transparente des bibliothèques existantes `<DocumentId>`.
- **Routage des bibliothèques (`BackupLibrary.cs`) :**
  - Dossier ordinaire : `versions-moneta/<BackupFamilyId>/v-<SnapshotId>/` (`version.json` format 2 portant `BackupFamilyId`, lecture rétrocompatible format 1).
  - Dossier protégé : `versions-moneta/secure-<SHA256("Moneta/protected-backup-family/v1:" + BackupFamilyId)>/<Generation>.moneta` (sans exposer `DocumentId` ni `BackupFamilyId`).
- **Confidentialité et découverte conservatrice (`ProtectedHistoryDetailed`) :**
  - `MONETASE v1` conserve son en-tête exact de 120 octets : deux fichiers protégés déplacés ou copiés ne présentent aucun identifiant familial corrélable de l’extérieur.
  - À la consultation de l’historique, Moneta reconnaît le dossier de la famille active, les générations chiffrées sous un ancien mot de passe (`PriorPasswordKey`) et les anciens répertoires historiques fondés sur le sel (`LegacySaltFolder`) ; aucun de ces fichiers n’est supprimé automatiquement par la rotation.

---

## 6. Règles de duplication et de restauration

| Opération | `DocumentId` | `BackupFamilyId` | Comportement vérifié |
|---|---|---|---|
| **Nouveau dossier** | Nouveau UUID | `= DocumentId` | Nouvelle lignée autonome. |
| **Déplacement / renommage** | Conservé | **Conservé** | Historique et rétention intacts quel que soit le chemin. |
| **Sauvegarde manuelle / automatique** | Conservé | **Conservé** | Publiée dans la lignée courante. |
| **Migration de schéma** | Conservé | **Conservé** *(initialisé à `DocumentId` si `< v15`)* | Continuité complète avant/après migration. |
| **Rotation du mot de passe (`ChangePassword`)** | Conservé | **Conservé** | Même dossier `secure-<familyHash>` ; archives de l’ancien mot de passe conservées et listées (`PriorPasswordKey`). |
| **Restauration** | Conservé | **Conservé** | La copie restaurée poursuit la famille de son dossier d’origine. |
| **Enregistrer sous (`SaveAs`)** | Conservé | **Nouveau UUID** | Isole la nouvelle copie de l’historique d’origine (zéro suppression croisée). |
| **Copie indépendante (`DuplicateIndependent`)** | Nouveau UUID | **Nouveau UUID** | Identité documentaire et lignée entièrement indépendantes. |
| **Protection (`ProtectCopy`)** | Conservé | **Nouveau UUID** | Rompt toute corrélation entre sauvegardes claires et protégées. |
| **Déprotection (`RemoveProtectionCopy`)** | Conservé | **Nouveau UUID** | Isole les nouvelles sauvegardes claires des archives protégées existantes. |
| **Import BankPerfect V5** | Nouveau UUID | `= DocumentId` | Nouvelle lignée Moneta distincte de la source `.bp`. |

---

## 7. Migration atomique sur place

Implémentée dans `src/Moneta.Infrastructure/Storage/InPlaceMigration.cs` (`Assess`, `MigratePlainInPlace`, `MigrateProtectedInPlace`) :

1. **Pré-évaluation (`Assess`) :** identifie le format réel et le schéma, rejette les `ReparsePoint` (jonctions/liens), contrôle l’absence d’état de récupération en attente, les droits d’écriture, la lecture seule, les verrous concurrents et l’espace disque libre sur le volume cible et le volume de sauvegarde. Retourne `CanMigrateInPlace` et `CanFallbackToCopy` avec raison localisée.
2. **Séquence en 12 étapes (`MigrationStep`) :**
   1) Identification format/schéma · 2) Contrôle droits/verrous/exclusivité · 3) Contrôle espace disque · 4) Sauvegarde préalable vérifiée + journal `PreparingBackup → BackupVerified` · 5) Préparation temporaire sur même volume (`.<nom>.<id>.migrated.tmp`) · 6) Migration transactionnelle (`BEGIN IMMEDIATE`, ou en mémoire + écriture chiffrée streaming en protégé) · 7) Validation structurelle et fonctionnelle indépendante (`integrity_check`, `foreign_key_check`, AEAD en protégé) · 8) Vérification conservation des données (digests, identités, pièces jointes, recontrôle de la sauvegarde préalable) · 9) Contrôle anti-modification externe + consolidation WAL/SHM en clair + `SafeReplace` (`File.Replace` avec repli sûr deux temps `File.Move` uniquement si les 3 chemins restent intacts) · 10) Vérification finale en lecture seule + `FinalVerified` · 11) Nettoyage maîtrisé de `.pre-swap.bak` et `.migration.journal.json` (échec non fatal signalé) · 12) Conservation durable de la sauvegarde préalable.
3. **Repli conservateur :** lorsque la migration sur place ne peut pas s’exécuter sûrement (fichier lecture seule, disque cible insuffisant, emplacement non remplaçable), `MigrationDialog` masque/désactive le bouton sur place et propose par défaut **Migrer vers une nouvelle copie…** sans altérer l’original.

---

## 8. Politique de conservation des sauvegardes

Implémentée dans `src/Moneta.Infrastructure/Storage/PreMigrationBackups.cs` et exposée dans `BackupHistoryWindow` :

- **Emplacement isolé :** `versions-moneta/pre-migration/pm-<migrationId>/` (archive + `pre-migration.json`, totalement exclu de la rotation ordinaire `VersionsToKeep`).
- **Métadonnées fiables :** `FormatVersion`, `MigrationId`, `FamilyKey` (`BackupFamilyId` en clair, `secure-<familyHash>` en protégé), `IsProtected`, `SourceSchemaVersion`, `TargetSchemaVersion`, `CreatedUtc`, `Verified`, `Sha256`, `Length`, `Role`, et champs optionnels (`DocumentId`, `OriginalFileName`) **strictement `null` pour un dossier protégé** afin de ne fuiter aucune métadonnée financière en clair.
- **Règle de rétention cumulative (`EvaluateRetention`) :**
  - Condition 1 : `(nowUtc - effectiveCreatedUtc) >= 30 jours`, avec `effectiveCreatedUtc = max(meta.CreatedUtc, db.MigrationHistory.applied_utc)` (anti-antidatage / horloge reculée).
  - Condition 2 : existence d’au moins une **sauvegarde indépendante vérifiée** de la même famille au schéma `>= TargetSchemaVersion` (distincte de l’archive avant migration).
  - Les **deux** conditions doivent être vraies simultanément.
- **Suppression explicite uniquement :** aucune suppression automatique ; `DeletePreMigrationBackup` refuse toute suppression tant que les deux conditions ne sont pas réunies, et l’interface exige une confirmation destructive explicite.
- **Cas dégradés :** sauvegarde déplacée, renommée, corrompue, sans métadonnées ou aux métadonnées invalides → signalée comme anormale/non vérifiée et **conservée sans suppression automatique**.

---

## 9. Récupération après interruption

Implémentée dans `src/Moneta.Infrastructure/Storage/MigrationRecovery.cs` et `src/Moneta.App/RecoveryDialog.xaml(.cs)` :

- **Journal atomique :** `<dossier>.moneta.migration.journal.json`, mis à jour par écriture `.tmp` + `Flush(flushToDisk: true)` + `MoveWithTransientRetry`.
- **Classification déterministe par empreintes SHA-256 (jamais par mtime) :**
  - `CleanableBeforeSwap` · `InterruptedBeforeSwapWithVerifiedTemp` · `InterruptedDuringSwapTargetMissing` · `FinalizableAfterSwap` · `FinalizableCleanup` · `NeedsRollback` · `CorruptJournal` · `ProtectedWithStrayCompanions` · `Ambiguous`.
- **Actions conservatrices :**
  - Avant bascule (même avec temporaire vérifié) : l’action recommandée par défaut conserve l’original (`KeepOriginalAndCleanTemp`).
  - Bascule interrompue avec cible manquante : restauration immédiate de l’original vérifié depuis `.pre-swap.bak`.
  - Après bascule : finalisation vérifiée par défaut, retour arrière (`RollbackToOriginal`) protégé par style destructif et dialogue de confirmation.
  - Journal corrompu, fichiers orphelins, compagnons SQLite résiduels près d’un dossier protégé ou ambiguïté : **`PreserveAllForManualInspection`** par défaut + `CopyArtifactToNewFile` permettant d’exporter un exemplaire choisi sans modifier ni supprimer aucun fichier existant.
  - En `NeedsRollback`, un fichier cible corrompu existant est mis de côté (`.preserved-corrupt`) au lieu d’être écrasé.
- **Documentation utilisateur concise :** livrée dans [docs/FORMAT_DURABILITY_AND_RECOVERY.md](FORMAT_DURABILITY_AND_RECOVERY.md#6-états-dinterruption-et-procédure-de-récupération-utilisateur).

---

## 10. Corrections d’exactitude financière

### 10.1 Regroupement d’actions et reverse split inter-lots (`AUD-040`)
- Implémenté dans `src/Moneta.Core/Investments.cs` (`InvestmentEngine`, `ApplySplit`, `Lot.Fragment`) et `src/Moneta.Infrastructure/Storage/MonetaFile.Investments.cs` (`capital = 1` pour les regroupements avec soulte), avec case explicite `SplitCashInLieu` dans `InvestmentEditor.cs`.
- Calcul exact en arithmétique rationnelle `BigInteger` (unités de `1 / (denominator × 10^places)`), consolidant de manière déterministe les résidus fractionnaires inter-lots dans l’ordre FIFO en lots ponts exacts.
- Garanties vérifiées par tests : conservation exacte du coût d’acquisition total et de la base en devise de cotation (0 centime créé ou perdu), cohérence exacte entre **FIFO** et **coût moyen pondéré**, rejet si un rompu non représentable subsiste sans règlement compensatoire, et traitement explicite de la **soulte compensatoire en espèces** (`Gross > 0` sur `Split` : sortie prorata exacte du rompu et comptabilisation du réalisé correspondant).

### 10.2 Taux de change explicitement déclaré (`Transfers.declared_rate`)
- Implémenté dans `src/Moneta.Core/Transfers.cs` (`Transfer.DeclaredRate`, `TransferDraft.DeclaredRate`, `TransferRules.NormalizeRate`, `TransferRules.ComputeRoundingDifference`), `MainViewModel.Transfers.cs`, `MonetaFile.Transfers.cs` et `TransferWindow.xaml(.cs)`.
- Distingue explicitement : taux déclaré (décimal canonique strictement positif, interdit en même devise), taux effectif exact (`crédit / débit` hors frais), écart d’arrondi monétaire (`crédit réel − débit × taux déclaré`), frais séparés, source et date du taux.
- Les montants natifs stockés demeurent l’unique vérité comptable ; aucun recalcul rétroactif n’est effectué sur les virements historiques (`v5..v14` conservent `declared_rate = NULL`), et toute retouche manuelle d’un montant dans `TransferWindow` efface `_declaredRate` pour empêcher toute incohérence.

---

## 11. Décision concernant le schéma 15

**Décision : introduction consolidée du schéma SQLite 15 (`v14 → v15`, `durable-format-v15`), justifiée par trois besoins démontrés non réalisables sans évolution de schéma :**
1. `Document.backup_family_id TEXT NOT NULL` : requis pour une identité durable de famille indépendante du sel cryptographique et du `DocumentId` sur copie/protection/déprotection, authentifiée à l’intérieur de SQLite.
2. `Transfers.declared_rate TEXT NULL` : requis pour conserver exactement le taux déclaré par l’utilisateur séparément des montants natifs et du taux effectif sans altérer l’historique.
3. `CREATE INDEX Attachments_Transaction ON Attachments(transaction_id)` : indexation structurelle SQLite reportée de M54 (`AUD-032`), validée par `EXPLAIN QUERY PLAN` (`SEARCH Attachments USING COVERING INDEX`).

**Conteneurs inchangés :** `MONETASE v1`, `MONETADR v2` et catalogue de mise à jour `format = 1` n’ont subi aucune modification.

---

## 12. Compatibilité des formats

| Scénario de compatibilité | Statut | Niveau de preuve |
|---|---|---|
| Matrice synthétique `v1..v14 → v15` (`14/14` schémas) | **Réussi** | Tests permanents `Mission56MigrationMatrixTests` (Debug & Release) |
| Migration `v12 → v15` sur copies des **4 fixtures réelles `0.7.0`** | **Réussi** | Tests permanents `Mission58DurableFormatAndRecoveryTests` (`plain-070` 0 PJ, `protected-070` / `backup-070` / `rotated-070` avec `doc070.pdf` 31 B) |
| Migration `v14 → v15` sur copies des **5 fixtures réelles `0.9.0 Beta`** | **Réussi** | Tests permanents `Mission58DurableFormatAndRecoveryTests` (plain, backup, protected avec `doc090.pdf`, rotated) |
| Refus propre d’un dossier **schéma 15** par le **binaire figé `0.9.0 Beta`** | **Réussi** | Exécution réelle de `Gen090Fixtures.exe --verify-refuse-v15` (compilé depuis tag `v0.9.0` `80dff0e`) sur v15 ordinaire et v15 protégé → `REFUSED:UnsupportedVersion:UNCHANGED=True` (0 octet modifié) |
| Refus propre des **schémas futurs (`v16`, `v99`)** par M58 | **Réussi** | Tests permanents Debug & Release → `DocumentError.UnsupportedVersion`, 0 octet modifié |
| Absence de rétrogradation silencieuse | **Réussi** | Contrôles `user_version` / `schema_version` / `MigrationHistory` + tests |

---

## 13. Tests ajoutés et résultats

**+16 tests permanents nets** (`1 130 → 1 146`), aucun test ignoré ni désactivé :

- **`tests/Moneta.Tests/Mission58DurableFormatAndRecoveryTests.cs` (11 méthodes, 11/11 réussies Debug & Release) :**
  1. `BackupFamilyId_Lifecycle_MoveRenameMigrateRotateRestore_AndIsolation` (les 12 opérations, confidentialité protégée `secure-<familyHash>`, non-exposition dans l’en-tête `MONETASE v1`, conservation des sauvegardes sous ancien mot de passe et familles héritées par sel).
  2. `RealHistoricalFixtures_070And090Beta_MigrateCleanlyAnd090BetaRefusesV15` (4 fixtures réelles `0.7.0` + 5 fixtures réelles `0.9.0 Beta` sur copies, empreintes des originaux vérifiées avant/après, preuve de refus v15 par binaire figé `0.9.0 Beta`, conservation de `doc070.pdf` et `doc090.pdf`).
  3. `InPlaceMigration_PlainAndProtected_WithAttachments_PreservesPathDataAndCreatesVerifiedPreMigrationBackup` (chemin/nom conservés, identités, comptes, écritures, Extra, virements, investissements, pièces jointes, index `Attachments_Transaction`, sauvegarde préalable vérifiée).
  4. `InPlaceMigration_PlainWithHotWal_ConsolidatesSafelyAndLeavesNoStaleCompanions` (WAL chaud non checkpointé migré sans perte, 0 `-wal`/`-shm` résiduel).
  5. `InPlaceMigration_Preconditions_DiskFull_ReadOnly_Locked_ReplaceFallback_ExternalEdit_WrongPassword_Tampered_ReparsePoint` (disque plein simulé via `FreeSpaceProbe`, lecture seule, fichier verrouillé/lecteur concurrent, mot de passe erroné, AEAD altéré, modification externe concurrente avant swap, repli `File.Replace` → deux temps `File.Move`, jonction NTFS `ReparsePoint` rejetée).
  6. `PreMigrationRetention_30DaysAndIndependentNewFormatBackup_ExplicitDeleteOnly_WithFakeClock` (horloge contrôlable `FakeClock`, jour 29 + nouvelle sauvegarde → refus ; jour 35 sans nouvelle sauvegarde → refus ; jour 35 + nouvelle sauvegarde vérifiée → éligible ; suppression explicite uniquement ; protection anti-antidatage ; exclusion de la rotation ordinaire ; métadonnées non sensibles en mode protégé).
  7. `PreMigrationRetention_MissingCorruptInvalidMetadataAndUnknownFiles_PreservedConservatively` (archive manquante, altérée, métadonnées JSON corrompues, fichiers inconnus → jamais supprimés automatiquement).
  8. `DeterministicRecovery_EveryInterruptionPhase_AndAmbiguousStates_NeverPicksByTimestamp` (toutes les phases `before-backup` à `during-cleanup`, `mid-two-step-swap`, rollback protégé, journal corrompu, état ambigu avec timestamp artificiellement plus récent de +2 ans jamais choisi automatiquement, `CopyArtifactToNewFile`, dossier protégé avec `-wal` parasite).
  9. `ReverseSplitInterLots_FifoAndWeightedAverage_ConservesTotalBasisAndSupportsCashInLieu` (2×1 → 1:2, 3+3 → 1:2 inter-lots pont FIFO vs coût moyen pondéré, rompu rejeté sans soulte, soulte compensatoire `SplitCashInLieu` + persistance SQLite `capital=1`).
  10. `DeclaredExchangeRate_PersistedSeparately_NoRetroactiveRecalculation_AndDistinguishesEffectiveAndRounding` (taux déclaré vs effectif vs arrondi vs frais, rejet sur même devise, v14 historique `declared_rate = NULL` inchangé).
  11. `FutureSchema_V16AndV99_RefusedWithoutModifyingFile` (plain et protégé, empreinte inchangée).
- **`tests/Moneta.Tests/Mission56MigrationMatrixTests.cs` (+1 cas `DataRow(14)` → matrice `v1..v14 → v15` 14/14).**
- **`tests/Moneta.WpfTests/Mission58WpfTests.cs` (4 tests STA, 4/4 réussis Debug & Release) :**
  1. `MigrationDialog_ReadyAndBlockedFallback_AndHonestStepProgress_InFrAndEnLightAndDark`
  2. `RecoveryDialog_AfterSwapAndAmbiguous_NavigationAndConservativeDefaults_InFrAndEnLightAndDark`
  3. `BackupHistoryWindow_PreMigrationTab_ShowsRetentionAndGatesExplicitDeletion`
  4. `TransferWindow_DeclaredRateDisplayAndModalDraftRoundTrip`
- **Échecs initiaux honnêtement constatés et résolus avant qualification finale :**
  - 1er passage `Mission58DurableFormatAndRecoveryTests` : 6/11 (conflit `FileShare.Read` sur `-wal` ouvert par `OpenStableRead` ; `MainViewModel.Transfers` filtrant `DeclaredRate` au lieu de rejeter en même devise ; zérotage du tampon `pdfBytes` par `DocumentWorkspace.Save` ; assertion test `mid-two-step-swap` ; suppression de jonction NTFS au cleanup).
  - 2e passage : 10/11 (défaut réel `FinalVerified` vs WAL header mutation corrigé dans `InPlaceMigration` et `MigrationRecovery`).
  - 3e passage : 7/11 (race Windows Defender `ERROR_ACCESS_DENIED` sur 7 `File.Move` consécutifs rapides de `.migration.journal.json`, durci par `MoveWithTransientRetry`).
  - 1er passage complet `Moneta.WpfTests` : 36/40 (`Mission58WpfTests.ApplyTheme` supprimait `Controls.xaml` après réordonnancement par un test précédent, corrigé en ciblant uniquement `Light.xaml`/`Dark.xaml`).
  - Tous corrigés proprement → **100 % vert en Debug et Release**.

---

## 14. Résultats Debug et Release

Exécution strictement séquentielle (`Moneta.Tests` puis `Moneta.WpfTests`) afin d’éviter toute contention CPU sur le thread STA WPF :

| Contrôle | Configuration | Résultat | Durée |
|---|---|---|---|
| `dotnet build Moneta.slnx -m:1 -nr:false` (12 projets) | **Debug** | **0 erreur, 0 avertissement** | `1 m 13 s` |
| `dotnet test tests/Moneta.Tests` (`--no-build`) | **Debug** | **`1 106 / 1 106` réussis** (0 échec, 0 ignoré) | `6 m 14 s` |
| `dotnet test tests/Moneta.WpfTests` (`--no-build`) | **Debug** | **`40 / 40` réussis** (0 échec, 0 ignoré) | `56 s` |
| `dotnet build Moneta.slnx -m:1 -nr:false` (12 projets) | **Release** | **0 erreur, 0 avertissement** | `30,60 s` |
| `dotnet test tests/Moneta.Tests` (`--no-build`) | **Release** | **`1 106 / 1 106` réussis** (0 échec, 0 ignoré) | `3 m 30 s` |
| `dotnet test tests/Moneta.WpfTests` (`--no-build`) | **Release** | **`40 / 40` réussis** (0 échec, 0 ignoré) | `52 s` |
| `dotnet list Moneta.slnx package --vulnerable --include-transitive` | **12/12 projets** | **0 dépendance vulnérable** | — |
| Parité des ressources de localisation (`L.ValidateAllResources`) | **15 langues** | **`15 × 3 281 = 49 215` chaînes, 0 anomalie** | — |

---

## 15. Résultats des scénarios de crash

Exécutés sur le binaire **Release** `tools\Moneta.SecurityLab\bin\Release\net10.0\Moneta.SecurityLab.exe` (processus enfants isolés interrompus brutalement par `Environment.Exit` réel) :

- **`Moneta.SecurityLab.exe crash` : `7 / 7` réussis** (`create`, `protect`, `rotate`, `backup`, `restore`, `save`, `transaction`).
- **`Moneta.SecurityLab.exe crash-wal` : `1 / 1` réussi** (WAL récupéré après arrêt brutal, compagnons fermés).
- **`Moneta.SecurityLab.exe crash-migration` : `15 / 15` réussis** (arrêt brutal réel `exit 42` en sous-processus, inspection déterministe et reprise complète vérifiée) :
  - **Ordinaire (8/8) :** `before-backup` (`CleanableBeforeSwap`), `after-backup` (`CleanableBeforeSwap`), `during-migrate` (`CleanableBeforeSwap`), `before-swap` (`InterruptedBeforeSwapWithVerifiedTemp`), `during-swap` (`InterruptedBeforeSwapWithVerifiedTemp`), `mid-two-step-swap` (`InterruptedDuringSwapTargetMissing`), `after-swap` (`FinalizableAfterSwap`), `during-cleanup` (`FinalizableCleanup`).
  - **Protégé `MONETASE v1` (7/7) :** `before-backup` (`CleanableBeforeSwap`), `after-backup` (`CleanableBeforeSwap`), `before-swap` (`InterruptedBeforeSwapWithVerifiedTemp`), `during-swap` (`InterruptedBeforeSwapWithVerifiedTemp`), `mid-two-step-swap` (`InterruptedDuringSwapTargetMissing`), `after-swap` (`FinalizableAfterSwap`), `during-cleanup` (`FinalizableCleanup`).

*Distinction méthodologique : ces essais exécutent de véritables terminaisons brutales de processus OS (`Environment.Exit(42)`), mais ne simulent pas une coupure électrique matérielle ni une défaillance du cache disque physique (voir § 21).*

---

## 16. Résultats des migrations historiques

Toutes les migrations historiques ont été exécutées **exclusivement sur des copies temporaires**. Les empreintes SHA-256 des originaux ont été contrôlées avant et après qualification — **9 / 9 originaux strictement inchangés bit à bit** :

| Famille | Fichier d’origine | Taille | SHA-256 vérifié avant & après | Résultat sur copie |
|---|---|---:|---|---|
| **0.7.0** (v12) | `plain-070.moneta` *(0 PJ)* | `319 488 B` | `f7879555c1179a409b2a0a7fd41bfd48...` | Migré v15 sur place, solde `1 204,33 EUR`, 0 PJ, sauvegarde préalable vérifiée |
| **0.7.0** (v12) | `protected-070.moneta` *(`doc070.pdf` 31 B)* | `319 624 B` | `2f25a603c4b4c2e0a43b0ef5e83e24fd...` | Migré v15 sur place, solde `1 204,33 EUR`, **`doc070.pdf` 31 B intacte**, sauvegarde préalable chiffrée vérifiée |
| **0.7.0** (v12) | `backup-070.moneta` *(`doc070.pdf` 31 B)* | `319 624 B` | `b9ac83d8af5f1c895a85906f00c21943...` | Restauré + migré v15, `doc070.pdf` intacte |
| **0.7.0** (v12) | `rotated-070.moneta` *(pw2, `doc070.pdf`)* | `319 624 B` | `0ab4f9371b58a8602e75a506b5a16273...` | Migré v15 sur place, `doc070.pdf` intacte |
| **0.9.0 Beta** (v14) | `plain-090-beta.moneta` | `368 640 B` | `4139c3ebde529c138345ad5b064db47f...` | Migré v15 sur place, refusé en v15 par binaire figé `0.9.0 Beta` (`UNCHANGED=True`) |
| **0.9.0 Beta** (v14) | `plain-090-beta-backup.moneta` | `368 640 B` | `6ea9dcdc95f8294b823496a92a3d3117...` | Restauré + migré v15, intégrité et soldes vérifiés |
| **0.9.0 Beta** (v14) | `protected-090-beta.moneta` *(`doc090.pdf`)* | `368 776 B` | `90eb70f39407c2c139ae779bc8c59460...` | Migré v15 sur place, `doc090.pdf` intacte, refusé en v15 par binaire figé `0.9.0 Beta` (`UNCHANGED=True`) |
| **0.9.0 Beta** (v14) | `protected-090-beta-backup.moneta` | `368 776 B` | `183dd4e542a740cd38f756d2b84a56ca...` | Restauré + migré v15, `doc090.pdf` intacte |
| **0.9.0 Beta** (v14) | `rotated-090-beta.moneta` *(pw2)* | `368 776 B` | `088a1b99f5fd3d9cae214d94b03400f6...` | Migré v15 sur place, `doc090.pdf` intacte |

---

## 17. Sécurité et confidentialité

- **Cryptographie inchangée :** `MONETASE v1` (`AES-256-GCM`, `PBKDF2-HMAC-SHA-256` 1 200 000 itérations, `HKDF-SHA-256`), vérification AEAD préalable à SQLite, effacement systématique des tampons et clés sensibles (`CryptographicOperations.ZeroMemory`, `PasswordPolicy.ZeroChars`).
- **Confidentialité des sauvegardes protégées et avant migration :**
  - `BackupFamilyId` absent de l’en-tête `MONETASE v1` (120 octets inchangés).
  - Répertoire `secure-<SHA256("Moneta/protected-backup-family/v1:" + BackupFamilyId)>` non corrélable sans le mot de passe.
  - Transition clair ↔ protégé génère un nouveau `BackupFamilyId`.
  - `pre-migration.json` en mode protégé ne contient ni nom de dossier, ni chemin source, ni `DocumentId` en clair.
- **Hiérarchie de verrous M51 et protections filesystem :** conservées intégralement ; rejet des `ReparsePoint` (jonctions/symlinks) sur dossiers actifs, journaux et bibliothèques ; rejet des compagnons SQLite parasites près d’un dossier protégé ; **0 donnée financière personnelle, 0 secret, 0 clé privée** publiés ou versionnés.

---

## 18. Performances et mémoire

Mesures **Release** en processus enfants isolés sur poste Windows 11 x64 (`Core i5-1235U`, `32 Gio` RAM, SSD NTFS, données synthétiques) :

| Chemin critique (Release) | Corpus | Temps | Delta mémoire privée (pic) | Comparaison M54 / M57 |
|---|---|---:|---:|---|
| `OpenProtected` (schéma 15) | `48,68 Mio` (`500` ops + `3×16 Mio` PJ) | **`1 204,7 ms`** | **`+55,5 Mio` (`1,14×`)** | M54 `1,08×` · M57 `1,11×` (stable) |
| `SaveProtected` 1 op (schéma 15) | `48,68 Mio` (`500` ops + `3×16 Mio` PJ) | **`1 075,2 ms`** | **`+110,1 Mio` (`2,26×`)** | M54 `2,31×` · M57 `2,30×` (**0 régression**, `≤ 3,00×`) |
| `InPlaceMigration` ordinaire `v14 → v15` | `21,96 Mio` (`10 000` ops + `16 Mio` PJ) | **`10 564,8 ms`** | **`+27,8 Mio` (`1,27×`)** | Nouveau chemin (sauvegarde + temp + 2× validation) |
| `InPlaceMigration` protégée `v14 → v15` | `48,68 Mio` (`500` ops + `3×16 Mio` PJ) | **`10 746,7 ms`** | **`+162,8 Mio` (`3,34×` à froid ; pic total `169,9 Mio`)** | Pic total `<` `SaveProtected` (`172,9 Mio`) |
| `InPlaceMigration` protégée `v14 → v15` | `21,96 Mio` (`10 000` ops + `16 Mio` PJ) | **`7 318,9 ms`** | **`+89,7 Mio` (`4,09×` à froid ; pic total `96,8 Mio`)** | Inclut `~24 Mio` d’amorçage runtime/SQLite/10k ops |
| Index `Attachments_Transaction` | `10 000` ops + `16 Mio` PJ (`1 000` requêtes) | **`4,36 ms`** (`4,36 µs`/req.) | — | `SEARCH Attachments USING COVERING INDEX Attachments_Transaction (transaction_id=?)` |

*Note : ces mesures synthétiques sur un poste unique ne constituent pas des garanties universelles ; la qualification matérielle sur machine 8 Gio RAM avec dossier ≥ 256 Mio reste au périmètre M59/M60.*

---

## 19. Captures réellement inspectées

**20 captures PNG générées par `Mission58WpfTests` (`RenderTargetBitmap` sur le vrai runtime WPF)** et **effectivement inspectées visuellement en haute résolution** (FR et EN, thèmes Clair et Sombre) :
- `migration-ready-{fr,en}-{light,dark}.png` (4 captures)
- `migration-blocked-{fr,en}-{light,dark}.png` (4 captures)
- `recovery-afterswap-{fr,en}-{light,dark}.png` (4 captures)
- `recovery-ambiguous-{fr,en}-{light,dark}.png` (4 captures)
- `backup-history-premig-{fr,en}-{light,dark}.png` (4 captures)

**Défauts visuels détectés lors de la 1re inspection, corrigés puis re-inspectés :**
1. `MigrationDialog` : troncature par points de suspension du chemin long `Dossier financier` masquant le nom `.moneta` → passage à `TextWrapping="Wrap"` (chemin complet lisible).
2. `RecoveryDialog` : colonne `Rôle` affichant les identifiants internes anglais (`Target`, `SwapBackup`, `PreMigrationBackup`) en français et colonne `Chemin complet` masquant la fin du chemin → ajout de 10 clés localisées `Recovery.Role.*` dans les 15 langues, largeur `196 px`, formatage de chemin préservant le dossier parent et le nom de fichier + infobulle complète.
3. `BackupHistoryWindow` (onglet *Sauvegardes avant migration*) : colonnes `Type` et `Format / schéma` légèrement tronquées et résumé de pied affichant *"Aucune version publiée dans cet emplacement."* (compteur de l’onglet ordinaire) → élargissement à `1080 px` / colonnes `188` et `130 px`, ajout de `PreMigration.CountSummary` dans les 15 langues, mise à jour dynamique du pied au changement d’onglet.

*Toutes les captures corrigées ont été régénérées et re-inspectées visuellement (contraste, hiérarchie, actions destructrices, thèmes clair et sombre FR/EN validés).*

---

## 20. Commits et état Git

Commits atomiques sur la branche `m58/durable-format-recovery` (depuis `main` `8aea13c`) :
1. `ac7b93b` — `feat(storage,core): introduce Schema 15 with BackupFamilyId, declared FX rate, attachment index and inter-lot reverse split`
2. `3109f81` — `feat(backups): route libraries by BackupFamilyId and enforce 30-day pre-migration retention policy`
3. `8ebb310` — `feat(storage): implement 12-step atomic in-place migration and deterministic crash recovery`
4. `0615623` — `feat(ui,l10n): add migration and recovery dialogs, pre-migration backup UI, financial fields and 15-language keys`
5. `ff908bb` — `fix(storage,core,ui,l10n): harden WAL hashing, FinalVerified cleanup recovery, Windows journal retry, same-currency declared_rate guard and dialog polish`
6. `6dc84a3` — `test(m58): add durable format, BackupFamilyId, retention, recovery, financial, WPF and SecurityLab crash-migration tests`
7. `0c0f098` — `fix(wpf-tests): preserve Controls.xaml when toggling themes in Mission58WpfTests`
8. *(commit de documentation et rapport final M58 + intégration sur `main`)*

**Contrôles d’hygiène Git :** zéro force push, zéro tag créé ou modifié, zéro modification du catalogue public ou des sites web, zéro fichier personnel, secret ou artefact temporaire suivi dans le dépôt.

---

## 21. Limites et risques résiduels

- **Coupure électrique physique et supports externes réels :** les 15 crashs `Moneta.SecurityLab crash-migration` exercent de vraies terminaisons brutales de processus OS (`Environment.Exit(42)`), et le disque plein est simulé via `FreeSpaceProbe` (VHDX/VM exclus par consigne M58). La qualification sur saturation disque réelle (VHDX/VM), volumes externes amovibles (exFAT/FAT32/NTFS) et coupure d’alimentation reste hors portée de ce poste sans VM et est transmise à M60.
- **Relecture linguistique native :** les 117 nouvelles clés M58 ajoutées dans les 15 langues sont syntaxiquement et structurellement vérifiées (`0` anomalie), mais les 13 langues autres que le français et l’anglais n’ont pas fait l’objet d’une relecture linguistique native exhaustive (périmètre M59).
- **Accessibilité lecteur d’écran et multi-DPI physique :** les propriétés `AutomationProperties`, `LiveSetting` et la navigation clavier sont en place, mais la qualification complète NVDA/Narrateur et multi-DPI physique relève de M59.
- **Environnement réseau / synchronisation cloud :** un dossier actif ouvert sur partage SMB/NAS ou répertoire synchronisé (OneDrive/Dropbox) demeure non pris en charge par SQLite WAL et hors garantie.
- **Aucune récupération de mot de passe :** la perte du mot de passe d’un dossier ou d’une sauvegarde protégée demeure irréversible.

---

## 22. Points à transmettre à M59 et M60

### Pour M59 (Internationalisation complète, accessibilité et finitions)
- Relecture native et harmonisation terminologique des **3 281 clés** dans les 13 langues additionnelles (incluant les **117 nouvelles clés M58** : `Migration.*`, `Recovery.*`, `PreMigration.*`, `TransferWindow.DeclaredRate*`, `Investments.SplitCashInLieu`).
- Qualification d’accessibilité complète (NVDA / Narrateur Windows, contraste élevé système, ordre de tabulation) sur `MigrationDialog`, `RecoveryDialog`, `BackupHistoryWindow` (onglet *Sauvegardes avant migration*), `TransferWindow` et `InvestmentEditor`.
- Installateur Inno Setup multilingue, `packages.lock.json`, attestations CI et vérification multi-DPI physique (100 / 125 / 150 / 200 %).

### Pour M60 (Qualification RC et publication `1.0.0 Stable`)
- Qualification en VM Windows 11 x64 (`MCW-Win11-x64-Lab`) : mise à niveau réelle `0.9.0 Beta → 1.0.0 RC`, migration interactive sur place de dossiers `0.7.0` et `0.9.0 Beta` (ordinaires et protégés avec pièces jointes), test de saturation disque réelle (VHDX) pendant une migration sur place, et vérification des supports externes.
- Qualification sur machine physique 8 Gio RAM avec dossier protégé volumineux (≥ 256 Mio) incluant migration sur place `v14 → v15`.
- Vérification de l’expérience utilisateur lorsqu’un binaire `0.9.0 Beta` tente d’ouvrir un dossier déjà migré en `1.0.0` (schéma 15) et décision sur les notes de version 1.0.0 (en soulignant l’absence de rétrogradation).

---

## 23. Verdict

**VERDICT : GO**

Toutes les exigences fonctionnelles, architecturales, de durabilité, de sécurité, d’exactitude financière, d’interface, de qualification Debug/Release (`1 146 / 1 146` tests, 0 avertissement, 0 vulnérabilité NuGet), de crash-reprise (`SecurityLab` `7/7` + `1/1` + `15/15`), de migrations historiques (`0.7.0` et `0.9.0 Beta` sur copies, originaux intacts, refus v15 prouvé sur le binaire figé `0.9.0 Beta`) et de documentation durable sont satisfaites. La branche `m58/durable-format-recovery` est prête pour intégration propre sur `main` et vérification de la CI GitHub Actions.
