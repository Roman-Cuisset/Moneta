# Moneta — Pérennité du format, migrations atomiques et récupération

> Politique durable introduite en **Mission 58** en préparation de **Moneta 1.0.0 Stable**. Ce document décrit les garanties réellement implémentées, leurs limites matérielles et système, le cycle de vie de `BackupFamilyId`, la migration atomique sur place, la politique de conservation des sauvegardes avant migration et la procédure de récupération utilisateur.

---

## 1. Garanties du format stable (Schéma SQLite 15)

Moneta vise une conservation pluriannuelle fiable des données financières personnelles, sans dépendance cloud ni format opaque. Le format consolidé pour la version 1.0.0 repose sur :

| Couche | Contrat figé | Détails |
|---|---|---|
| Base financière | **Schéma SQLite 15** (`user_version = 15`, `application_id = 0x4D4E5441`) | Tables `STRICT`, montants comptables en unités mineures entières exactes (`INTEGER`), relations par UUID vérifiées (`foreign_key_check` + `integrity_check` + digests complets), `Document.backup_family_id`, `Transfers.declared_rate`, index `Attachments_Transaction(transaction_id)`. |
| Dossier protégé | **`MONETASE v1`** *(inchangé)* | `AES-256-GCM`, `PBKDF2-HMAC-SHA-256` à 1 200 000 itérations, `HKDF-SHA-256` par domaine, en-tête 120 octets authentifié (AAD), vérification cryptographique intégrale avant toute exposition SQLite. |
| Brouillons verrouillés | **`MONETADR v2`** *(inchangé)* | Brouillons binaires chiffrés en RAM uniquement, effacement des clés et tampons sensibles au verrouillage. |
| Catalogue de mise à jour | **`format = 1`** *(inchangé)* | Signé ECDSA P-256, 100 % compatible avec les versions `0.8.0` à `0.9.0 Beta`. |

### Règles de compatibilité

- **Lecture et migration ascendante :** les schémas historiques **`v1` à `v14`** (dossiers ordinaires et protégés, pièces jointes, champs Extra, investissements, virements, rapprochements, provenance BankPerfect) sont reconnus et migrables de façon transactionnelle vers le **schéma 15**, sans perte de données, d’identifiants, de relations ni de métadonnées.
- **Refus explicite des versions futures :** tout dossier de schéma **`> 15`** (ou de format inconnu) est refusé proprement sans aucune écriture ni modification d’octet. Symétriquement, les versions antérieures publiées (notamment `Moneta 0.9.0 Beta`, schéma 14) refusent proprement un dossier au schéma 15 (`UnsupportedVersion`) en laissant le fichier intact bit à bit.
- **Aucune rétrogradation silencieuse :** Moneta n’abaisse jamais un numéro de schéma et ne « répare » jamais silencieusement un fichier incohérent.

---

## 2. Limites réelles (pas de promesse irréaliste)

La durabilité logicielle a des limites physiques et système qu’il convient de garder explicites :

- **Renommage atomique ≠ garantie absolue après coupure électrique :** `Flush(flushToDisk: true)` et `File.Replace` / `File.Move` sur le même volume fournissent un basculement atomique logique sur un système de fichiers NTFS local sain. Un contrôleur disque ou SSD mentant sur son cache d’écriture, une déconnexion physique brutale d’un support amovible ou une corruption matérielle peuvent néanmoins endommager les données.
- **Supports exclus pour un dossier actif :** partages SMB/NAS, lecteurs réseau, dossiers synchronisés en continu (OneDrive, Dropbox, Google Drive) pendant l’ouverture, jonctions NTFS et liens symboliques (`ReparsePoint`, explicitement rejetés).
- **Aucune récupération de mot de passe :** la perte du mot de passe d’un dossier ou d’une sauvegarde `MONETASE v1` rend les données irrécupérables.
- **Chiffrement ≠ protection contre la suppression ou les rançongiciels :** le chiffrement protège la confidentialité au repos, pas contre l’effacement du support. Seules des copies externes/hors ligne testées protègent contre la perte matérielle ou les rançongiciels.

---

## 3. Identité durable des familles de sauvegardes (`BackupFamilyId`)

`Document.backup_family_id` (colonne `TEXT NOT NULL` UUID canonique au schéma 15) rattache de façon stable les sauvegardes à leur dossier financier d’origine, indépendamment du chemin, du nom de fichier, d’un déplacement, d’un renommage, d’une migration de schéma, d’une rotation de mot de passe ou d’une restauration.

### Sémantique explicite des 12 opérations

| Opération | `DocumentId` | `BackupFamilyId` | Justification |
|---|---|---|---|
| **Nouveau dossier** | Nouveau UUID | `= DocumentId` | Nouvelle lignée financière. |
| **Déplacement ou renommage** | Conservé | **Conservé** | Même dossier financier déplacé sur le disque. |
| **Sauvegarde manuelle / automatique** | Conservé | **Conservé** | Instantané rattaché à la même famille. |
| **Migration de schéma (`v1..v14 → v15`)** | Conservé | **Initialisé à `DocumentId`** (si `< v15`), puis **conservé** | Continuité de la lignée historique lors des évolutions de schéma. |
| **Rotation du mot de passe (`ChangePassword`)** | Conservé | **Conservé** | Même dossier protégé ; les archives de l’ancien mot de passe restent listées et préservées sans suppression automatique. |
| **Restauration** | Conservé | **Conservé** | Reprise du même dossier financier (la filiation de sauvegarde continue). |
| **Enregistrer sous (`SaveAs`)** | Conservé | **Nouveau UUID** *(isolé)* | Divergence volontaire en copie de travail distincte ; évite toute rotation/suppression croisée. |
| **Copie indépendante (`DuplicateIndependent`)** | Nouveau UUID | **Nouveau UUID** | Clône financier totalement autonome (identité + lignée distinctes). |
| **Protection d’un dossier ordinaire (`ProtectCopy`)** | Conservé | **Nouveau UUID** *(isolé)* | Frontière de confidentialité : aucune corrélation possible entre l’historique en clair et la nouvelle lignée chiffrée. |
| **Déprotection (`RemoveProtectionCopy`)** | Conservé | **Nouveau UUID** *(isolé)* | Frontière inverse : les sauvegardes protégées restent isolées et intactes. |
| **Import d’un dossier existant (BankPerfect V5)** | Nouveau UUID | `= DocumentId` | Nouveau dossier Moneta distinct du fichier source. |

### Confidentialité et stratégie conservatrice

- **Dossiers protégés (`MONETASE v1`) :** `BackupFamilyId` n’est **jamais** écrit dans l’en-tête `MONETASE v1` en clair (l’en-tête reste strictement à 120 octets inchangés). Il réside exclusivement à l’intérieur de la base SQLite authentifiée. Sur disque, la bibliothèque de sauvegardes protégées utilise le dossier `versions-moneta/secure-<SHA256("Moneta/protected-backup-family/v1:" + BackupFamilyId)>/` (dérivé par domaine, non corrélable à l’UUID document ou au fichier `.moneta` fermé sans connaître le mot de passe).
- **Anciennes familles & sauvegardes ambiguës :** les répertoires hérités basés sur le sel (`secure-<SHA256(salt)>`), les générations chiffrées sous un ancien mot de passe et les sauvegardes dont la famille est indéterminée sont **reconnus et préservés** dans l’historique ; Moneta ne les supprime jamais automatiquement lors d’une rotation.

---

## 4. Migration atomique sur place (12 étapes)

À l’ouverture d’un dossier d’un schéma antérieur pris en charge (`v1..v14`), Moneta évalue les préconditions (`InPlaceMigration.Assess`) puis propose par défaut la **migration sur place** (conservant le chemin et le nom d’origine) ou, en repli conservateur si un prérequis manque (lecture seule, disque insuffisant, verrou concurrent, chemin réseau/ReparsePoint), une **migration vers une nouvelle copie** sans modifier l’original.

Les 12 étapes garanties :
1. **Identification** du format réel (SQLite ou `MONETASE v1`) et du schéma source, rejet des schémas futurs et des `ReparsePoint`.
2. **Contrôle des droits, verrous exclusifs et absence de lecteur/écrivain concurrent** (acquisition du bail coopératif `.lock` + contrôle de partage exclusif).
3. **Vérification de l’espace disque disponible** sur le volume du dossier et sur le volume de sauvegarde (avec marge de sécurité).
4. **Création et vérification intégrale d’une sauvegarde préalable** (SQLite + manifeste SHA-256 pour un dossier ordinaire ; copie authentifiée octet pour octet pour un dossier protégé), enregistrée dans le journal d’intention `.migration.journal.json`.
5. **Préparation de l’espace temporaire** dans le même répertoire/volume (`.<nom>.<id>.migrated.tmp`) pour autoriser un renommage sur le même volume.
6. **Migration transactionnelle** (`BEGIN IMMEDIATE`, ajout du schéma cible, conservation de tous les identifiants, montants, relations, pièces jointes, champs Extra, investissements et taux ; ré-chiffrement streaming borné en RAM pour un dossier protégé).
7. **Validation structurelle et fonctionnelle** du résultat (`integrity_check`, `foreign_key_check`, schéma exact, réouverture indépendante et vérification AEAD complète en protégé).
8. **Vérification de conservation des données** (comparaison des digests canoniques, identité `DocumentId`, `BackupFamilyId`, pièces jointes, et recontrôle de la sauvegarde préalable avant bascule).
9. **Remplacement sûr du fichier d’origine** : contrôle anti-modification externe concurrente, consolidation WAL/SHM préalable en clair, puis `File.Replace(..., swapBackupPath)` avec repli sûr en deux temps `File.Move` sur même volume uniquement si `File.Replace` laisse les chemins intacts.
10. **Vérification finale du fichier en place** (empreinte SHA-256, réouverture en lecture seule, schéma cible, digest logique et présence intacte de la sauvegarde préalable) avant écriture de la phase `FinalVerified`.
11. **Nettoyage maîtrisé** de la copie temporaire `.pre-swap.bak` et du journal `.migration.journal.json` (un échec de nettoyage est non destructif et signalé).
12. **Conservation durable de la sauvegarde préalable** selon la politique de rétention ci-dessous.

---

## 5. Politique de conservation des sauvegardes avant migration

Les sauvegardes avant migration sont stockées dans un répertoire dédié `pre-migration/pm-<migrationId>/` au sein de la bibliothèque de sauvegardes, **complètement isolé de la rotation ordinaire** (`VersionsToKeep`).

Une sauvegarde avant migration est conservée **jusqu’à ce que les DEUX conditions suivantes soient simultanément satisfaites** :
1. **Au moins 30 jours calendaires complets** se sont écoulés depuis sa création (`CreatedUtc`, protégé contre un recul d’horloge ou une falsification par `max(meta.CreatedUtc, db.MigrationHistory.applied_utc)`).
2. **ET au moins une sauvegarde indépendante vérifiée au nouveau format** (`SchemaVersion >= TargetSchemaVersion`, distincte de l’archive avant migration et appartenant à la même `BackupFamilyId`) existe et est vérifiée dans la bibliothèque.

- L’expiration des 30 jours **seule** ne suffit pas.
- L’existence d’une sauvegarde au nouveau format **seule** ne suffit pas.
- Même lorsque les deux conditions sont réunies, **aucune suppression automatique n’a lieu** : la suppression reste une décision explicite et confirmée de l’utilisateur dans **Historique des sauvegardes → Sauvegardes avant migration**.
- **Confidentialité protégée :** `pre-migration.json` ne stocke ni nom de dossier, ni chemin source, ni montants, ni UUID financier en clair pour un dossier protégé (seuls `familyHash`, schémas, horodatage UTC, empreinte SHA-256, taille et rôle technique y figurent).
- **Anomalies :** une archive déplacée, corrompue, sans métadonnées ou aux métadonnées invalides est conservée intacte et signalée comme non éligible à la suppression automatique.

---

## 6. États d’interruption et procédure de récupération utilisateur

En cas d’interruption brutale (crash, disque plein, verrou, redémarrage) pendant une migration, Moneta inspecte de manière **déterministe et conservatrice** le journal `<dossier>.moneta.migration.journal.json` et les fichiers présents sur disque (`MigrationRecovery.Inspect`), **exclusivement par vérification d’empreintes SHA-256 et d’en-têtes** (jamais par date de modification).

| État détecté | Situation sur disque | Action proposée par défaut | Autres actions sûres |
|---|---|---|---|
| `CleanableBeforeSwap` | Original intact, interruption avant fin de préparation. | Conserver l’original et nettoyer le temporaire. | Tout conserver intact. |
| `InterruptedBeforeSwapWithVerifiedTemp` | Original intact + temporaire migré vérifié + sauvegarde préalable vérifiée. | **Conserver l’original** et nettoyer le temporaire *(choix conservateur)*. | Finaliser la migration / Copier un fichier / Tout conserver. |
| `InterruptedDuringSwapTargetMissing` | Interruption entre deux déplacements : chemin principal absent, `.pre-swap.bak` original vérifié présent. | **Restaurer l’original** depuis `.pre-swap.bak`. | Finaliser depuis temporaire vérifié / Copier / Tout conserver. |
| `FinalizableAfterSwap` | Fichier migré vérifié déjà en place + `.pre-swap.bak` original intact. | **Vérifier le fichier migré et finaliser** (la sauvegarde avant migration reste conservée 30 j). | Revenir à l’original (confirmation explicite) / Copier / Tout conserver. |
| `FinalizableCleanup` | Migration déjà validée (`FinalVerified`), seul le nettoyage temporaire a été interrompu. | **Vérifier et terminer le nettoyage**. | Tout conserver. |
| `NeedsRollback` | Fichier principal absent ou endommagé après bascule, `.pre-swap.bak` vérifié intact. | **Restaurer l’original** (tout fichier corrompu existant est mis de côté, jamais écrasé). | Copier / Tout conserver. |
| `CorruptJournal` / `ProtectedWithStrayCompanions` / `Ambiguous` | Journal illisible, fichiers orphelins sans journal, compagnons `-wal`/`-shm` près d’un dossier protégé, ou empreintes divergentes. | **Tout conserver tel quel sans rien modifier ni supprimer.** | Copier un fichier sélectionné vers un nouvel emplacement pour inspection manuelle. |

### Marche à suivre en cas d’incident

1. **Ne supprimez ni ne renommez manuellement aucun fichier** (`.moneta`, `-wal`, `-shm`, `.pre-swap.bak`, `.migration.journal.json`, ni le dossier `pre-migration/`).
2. Rouvrez simplement le dossier dans Moneta : la fenêtre **Récupération de dossier** s’affiche automatiquement avec la liste des fichiers préservés, leurs empreintes vérifiées et l’action sûre recommandée.
3. Si la situation est marquée **Ambiguë**, utilisez **Copier le fichier sélectionné vers un nouveau fichier** pour inspecter chaque exemplaire séparément sans toucher aux originaux, ou restaurez la sauvegarde avant migration depuis **Fichier → Sauvegardes → Historique → Sauvegardes avant migration**.

---

## 7. Responsabilités de l’utilisateur et gouvernance post-1.0.0

### Responsabilités de l’utilisateur
- Conserver des sauvegardes régulières sur un **support physique distinct** (disque externe chiffré, sauvegarde hors ligne) et tester périodiquement une restauration vers un nouveau fichier.
- Conserver son mot de passe dans un gestionnaire de mots de passe fiable pour tout dossier `MONETASE v1`.
- Ne jamais ouvrir un dossier actif directement depuis un partage réseau ou un répertoire synchronisé en temps réel.

### Exigences pour toute évolution future du format (après 1.0.0)
- Aucune évolution du schéma SQLite ne doit être introduite pour des motifs esthétiques ou des fonctionnalités hypothétiques.
- Toute évolution post-1.0.0 exige : (1) un besoin métier, d’intégrité ou de sécurité démontré, (2) une migration additive/transactionnelle unique et consolidée, (3) une matrice de tests permanente couvrant toutes les versions historiques (`v1..vN`) sur copies de fixtures authentiques, (4) la preuve du refus propre par les versions antérieures publiées, et (5) une qualification dédiée de crash-reprise (`Moneta.SecurityLab crash-migration`).
