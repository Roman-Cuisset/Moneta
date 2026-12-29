# MONETA — RAPPORT FINAL DE MISSION 51
## Intégrité critique des données, concurrence et confidentialité

**Date de qualification :** 29 décembre 2026  
**Dépôt :** `Roman-Cuisset/Moneta` (branche `main`, base `a038eb0`)  
**Cible de préparation :** Version corrective `0.8.2 Alpha` (préalable à la `0.9.0 Beta`) — **aucune publication, aucun tag, aucun installateur généré**  
**Socle préservé :** C# / .NET 10 LTS, WPF, MVVM, SQLite Schéma 14, format `.moneta`, MONETASE v1 AES-256-GCM, 15 langues, 154 devises, 32 fournisseurs officiels de taux.

---

## 1. Résumé exécutif

La Mission 51 a résolu de façon structurelle, reproductible et vérifiée l’ensemble des **16 constats critiques et élevés** du périmètre obligatoire issu de l’audit indépendant M50 (`AUD-001`, `AUD-002`, `AUD-003`, `AUD-004`, `AUD-005`, `AUD-006`, `AUD-011`, `AUD-015`, `AUD-016`, `AUD-017`, `AUD-023`, `AUD-024`, `AUD-031`, `AUD-034`, `AUD-036`, `AUD-046`), ainsi qu’un défaut connexe critique de concurrence découvert lors de la reproduction empirique d’`AUD-031` (accès SQLite non sérialisé entre `SaveWithOutcome` et `WithFile` sur les dossiers clairs).

Chaque constat a suivi un cycle strict : identification de la cause racine → reproduction empirique avant correction (échecs rouges enregistrés, y compris deadlock AB-BA réel et crash WPF inter-threads) → correction structurelle → non-régression automatisée verte en **Debug** et **Release**.

Résultats clés de qualification :
- **16 / 16 constats** au statut **`corrigé et vérifié`** (aucun constat laissé partiel ou non démontré).
- **Compilation complète (12 projets)** : `0 erreur`, `0 avertissement` en **Debug** et **Release** (`TreatWarningsAsErrors=true`).
- **Tests automatisés** : **`997 / 997` réussis en Debug** et **`997 / 997` réussis en Release** (`984` dans `Moneta.Tests` dont `31` nouveaux tests M51 + `13` dans le nouveau projet WPF STA isolé `tests/Moneta.WpfTests`).
- **Sécurité des dépendances et localisation** : `0` paquet NuGet vulnérable (direct ou transitif) sur les 12 projets ; parité exacte des **15 langues** (`3 158` clés dans chaque `.resx`).
- **Format & Schéma** : Schéma SQLite **14**, format `.moneta` et enveloppe cryptographique **MONETASE v1 (AES-256-GCM)** intégralement préservés et compatibles ascendant/descendant.
- **Isolement strict** : 100 % des tests et contrôles visuels ont utilisé exclusivement des données synthétiques et des répertoires temporaires isolés (aucun accès aux données financières personnelles ni à `%LOCALAPPDATA%\Moneta`).

---

## 2. Tableau de suivi des constats AUD du périmètre

| ID AUD | Domaine | Gravité M50 | Statut M51 | Preuve automatisée principale |
|---|---|---|---|---|
| `AUD-001` | Enregistrer sous / perte silencieuse des PJ & fuite de verrou | Critique | **corrigé et vérifié** | `Aud001_PlainSaveAs_PreservesStagedAttachmentAddRenameRemove`, `Aud001_NewDocumentSaveWithInvalidAttachment_DoesNotPublishOrLeakLock`, `Aud001_PlainSaveAs_WriteFailureLeavesSourceAndAttachmentsIntact` |
| `AUD-002` | Capture & restauration des brouillons modaux et saisie rapide | Critique | **corrigé et vérifié** | `Aud002_QuickEntry_PreservesOtherAccountBuffersAcrossCaptureAndRestore`, `Aud002_CaptureOpenModalDrafts_CapturesGrandchildBudgetEditorWindow`, `Aud002_TransferConversion_RestorePreservesConversionWithoutDuplicatingTransaction`, `Aud002_CreateRestoredModal_CommitsBudgetAndScheduleOnlyOnConfirmAndRestoresNotes` |
| `AUD-003` | Crash WPF inter-threads dans `AccountTotalsView` | Critique | **corrigé et vérifié** | `Aud003_AccountTotalsView_WorkspaceChangedFromBackgroundThread_DoesNotThrow` |
| `AUD-004` | Deadlock AB-BA `_stateSync` ↔ `ProtectedSession.sync` | Critique | **corrigé et vérifié** | `Aud004_ConcurrentUseCommitAndStateReads_NeverDeadlocks`, `Aud004_Aud031_Stress_ConcurrentSavesLockUnlockAndStateReads_CompletesWithinDeadline` |
| `AUD-005` | Collision `UNIQUE(Accounts.ordinal)` à la suppression de comptes | Critique | **corrigé et vérifié** | `Aud005_DeleteEmptyAccountAtAnyIndex_SavesAndReopens` (6 matrices clair + protégé) |
| `AUD-006` | `ApplyRuleBatch` sans IDs catalogue ni incrément de révision | Critique | **corrigé et vérifié** | `Aud006_ApplyRuleBatch_SetsCatalogIdsIncrementsRevisionAndSaves` |
| `AUD-011` | Suppression de virements & déplacement/conversion avec PJ | Élevée | **corrigé et vérifié** | `Aud011_DeleteTransferWithAttachmentOnCreditOrFeeLeg_BlockedBeforeMutation`, `Aud011_MoveBatchWithCommittedAndStagedAttachments_MovesAttachmentsAndSupportsUndoSave`, `Aud011_ConvertToTransferWithAttachment_TransfersAttachmentAndSaves`, `Aud011_UndoTransactionCreationWithStagedAttachment_BlockedCleanly` |
| `AUD-015` | Contournement du verrouillage par fenêtres occupées/modifiées ou imbriquées | Critique | **corrigé et vérifié** | `Aud015_LockNowAsync_ClosesDirtyNotesWindowAndGrandchildrenAndRevokesKey`, `Aud015_LockNowAsync_ForceClosesBusySecondaryWindowsAndClearsSearchCache` |
| `AUD-016` | Fuites de métadonnées protégées dans `settings.json` & nettoyage ciblé | Élevée | **corrigé et vérifié** | `Aud016_ProtectedDocument_DoesNotLeakLayoutOrBankProfileToSettingsJson`, `Aud016_OpeningProtectedDocument_ScrubsLegacyMetadataWithoutDeletingUnrelatedPreferences`, `Aud016_ScrubProtectedDocumentMetadata_RemovesOnlyTargetedEntriesAndPreservesUserPrefs` |
| `AUD-017` | Avertissements de divulgation manquants (PDF, aperçu, impression, `.fxproof.json`) | Élevée | **corrigé et vérifié** | `Aud017_ExportPreviewAndHistoricalValuation_GateProtectedDisclosures` |
| `AUD-023` | Suppression/changement de devise de comptes référencés (portefeuilles, emprunts, règles) | Élevée | **corrigé et vérifié** | `Aud023_AccountsReferencedByPortfolioLoanOrRule_CannotBeDeletedOrChangeCurrency` |
| `AUD-024` | Numérotation des chèques inopérante en dossier protégé, préfiltre SQL & exports | Élevée | **corrigé et vérifié** | `Aud024_ProtectedCheckNumbering_SqlPrefilter_AndExportLabelFallback` |
| `AUD-031` | Courses verrouillage/inactivité/sauvegarde/PJ + émission `PropertyChanged` en arrière-plan | Élevée | **corrigé et vérifié** | `Aud031_CheckInactivityRaceWithActivityAndUnlock_DoesNotRelockFreshSession`, `Aud031_ClearViewStateAfterLock_DoesNotRaiseModelPropertyChanged`, `Aud031_PendingAttachments_ConcurrentCapacityAndCopyDuringSave_NeverThrows` |
| `AUD-034` | Effacement mémoire native SQLite, `ZeroChars` et historique Undo des mots de passe révélés | Moyenne | **corrigé et vérifié** | `Aud034_PasswordPolicyZeroChars_ClearsAllCharacters`, `Aud034_ZeroNativeMemory_ClearsNativeBufferCompletely`, `Aud034_PasswordRevealTextBoxes_DisableUndoHistory` |
| `AUD-036` | Durcissement `AttachmentTempManager`, reparse points et limites SQL JSON/rapports figés | Élevée | **corrigé et vérifié** | `Aud036_AttachmentTempManager_SetsHardeningAttributesAndRetriesLockedFiles`, `Aud036_MaliciousPlainMoneta_OversizedBudgetJsonRejectedCleanly`, `Aud036_MaliciousPlainMoneta_ExcessiveFrozenReportsRejectedCleanly`, `Aud036_PlainMonetaOpen_RejectsReparsePointDirectoryOrFile` |
| `AUD-046` | Fermeture session sur erreur de mot de passe, rotation futures dates, staging & file manuelle | Élevée | **corrigé et vérifié** | `Aud046_WrongPasswordOnChangeOrRemoveProtection_KeepsActiveWorkspaceOpen`, `Aud046_BackupLibraryRotate_IgnoresFutureTimestamps`, `Aud046_BackupLibraryRun_CleansStagingDirectoryOnCancellation`, `Aud046_ManualBackup_QueuedAndExecutedWhenAnotherBackupIsRunning` |

---

## 3. Causes exactes confirmées ou infirmées

Toutes les causes principales signalées par l’audit M50 sur le périmètre ont été **confirmées empiriquement**, avec deux précisions structurelles supplémentaires mises en évidence pendant les tests :

1. **`AUD-001` (Confirmé)** : `MonetaBackup.SaveAs` et `MonetaFile.Create`/`CreateProtected` n’acceptaient pas de lot d’éditions de pièces jointes (`AttachmentEdit`). Lors d’un « Enregistrer sous » d’un dossier clair, `DocumentWorkspace` copiait le fichier sans appliquer `_pendingAttachments` puis vidait la file en mémoire, perdant silencieusement ajouts/renommages/suppressions tout en annonçant un enregistrement réussi. Par ailleurs, un échec après création du fichier cible dans `SaveWithOutcome` ne libérait pas `candidate` ni le fichier partiel.
2. **`AUD-002` (Confirmé)** : (a) `CaptureOpenModalDrafts` n’itérait que le premier niveau de `OwnedWindows`, manquant les fenêtres petites-filles (`ReportsWindow → BudgetEditorWindow`, `ScheduleWindow → ScheduleEditorWindow`) ; (b) `QuickEntry.CaptureDraftState` ignorait `_buffers` (brouillons saisis sur d’autres comptes) ; (c) `RestoreModalDrafts` ouvrait `BudgetEditorWindow` et `ScheduleEditorWindow` sans callback de commit après `ShowDialog() == true`, perdait le mode édition/comptabilisation d’échéance et la source de taux, et ne restaurait pas `TransferWindow._conversion` (risquant une duplication comptable) ; (d) `ResolveLiveTransactionForRestore` ne consultait pas `PendingChanges` ni ne gérait `DocumentException` sur transaction disparue.
3. **`AUD-003` (Confirmé)** : `AccountTotalsView.WorkspaceChanged` appelait `Reload()` directement sur le thread de l’événement `DocumentWorkspace.Changed` (ThreadPool lors d’un `Save`/`Lock`), déclenchant une `InvalidOperationException` non gérée fatale sur `ItemsSource`/éléments WPF.
4. **`AUD-004` (Confirmé)** : Inversion d’ordre d’acquisition AB-BA réelle : `UseCommit` détenait `ProtectedSession.sync` puis acquérait `_stateSync`, tandis que `IsLocked`, `HasDraft` et d’autres lectures détenaient `_stateSync` puis appelaient `ProtectedSession.Locked`/`HasDraft` qui acquéraient `ProtectedSession.sync`.
5. **`AUD-005` (Confirmé)** : `WriteSnapshot` dans `MonetaFile.Schema.cs` décalait les ordinaux existants de `+count`, ce qui entrait en collision sur la contrainte `UNIQUE(Accounts.ordinal)` dès qu’un compte intermédiaire était supprimé (ex. `ordinal=2` déplacé avant un ancien `ordinal` encore présent).
6. **`AUD-006` (Confirmé)** : `RuleEngine.PreviewBatch` ne renseignait pas `CategoryId`, `SubcategoryId`, `PayeeId`, `PaymentMethodId`, et `MainViewModel.ApplyRuleBatch` n’appelait ni `NextRevision` ni `PublishLedgerChanges`, provoquant un rejet `DocumentError.InvalidData` au `Ctrl+S`.
7. **`AUD-011` (Confirmé)** : `DeleteWholeTransfer` et `MainViewModel.DeleteTransfer`/`DeleteTransactions` ne vérifiaient pas les pièces jointes sur toutes les jambes (débit, crédit, frais). `MoveBatch`, `PasteBatch` et `ConvertToTransfer` réassignaient de nouveaux UUID d’opérations sans migrer les pièces jointes associées ni supporter l’Undo/Redo.
8. **`AUD-015` (Confirmé)** : `ApplyLockedVisualState` n’appelait `ForceCloseForLock()` que sur `BackupHistoryWindow` et uniquement sur les enfants directs : une `NotesWindow` modifiée ouvrait un `MonetaDialog` bloquant indéfiniment `LockNowAsync` ; `BankImportWindow`, `BankPerfectImportWindow`, `ExportWindow`, `ExportPreviewWindow`, `ScheduleWindow` et `UpdateWindow` annulaient `Closing` lorsqu’occupées ; `_searchSnapshot` conservait le `FinancialDocument` en clair ; une exception visuelle court-circuitait `ProtectedSession.Lock`.
9. **`AUD-016` (Confirmé + complété)** : `MainWindow.Columns.cs` lisait/écrivait `RegisterLayouts` avec le `DocumentId` protégé ; `BankImportWindow.SaveProfile`/`DeleteProfile` écrivait les profils et règles de référence dans `settings.json` ; `LedgerSearchWindow.SaveFilter_Click`/`RenameFilter_Click`/`DeleteFilter_Click` écrasait l’avertissement protégé par « Filtre enregistré » ; `ReportsWindow.PopulateCategories`, `TransactionWindow` et `QuickEntry` lisaient encore des entrées par `DocumentId` sur dossier protégé.
10. **`AUD-017` (Confirmé)** : La branche PDF de `ExportWindow.Prepare_Click` court-circuitait la boîte de confirmation avant d’ouvrir `ExportPreviewWindow` ; `ExportPreviewWindow` (`SavePdf`, `SaveCsv`, `SaveExcel`, `Print`) et `HistoricalValuationWindow` (`.fxproof.json`) n’avaient aucune porte de confirmation centralisée, laissant 10 points d’entrée d’export/impression sans avertissement en dossier protégé.
11. **`AUD-023` (Confirmé)** : `AccountUsage`, `DescribeAccount`, `ValidateAccountChanges`, `CategorizationRules` et `LoanTerms` ne contrôlaient pas les références depuis `Investments.Portfolios`, `Loans` (`PaymentAccountId`/`DebtAccountId` + cohérence devise) et `CategoryRules.Conditions.AccountIds`. De plus, `SaveCore` n’exécutait pas `RemoveObsoleteLoans` avant `ValidateAccountChanges`.
12. **`AUD-024` (Confirmé)** : `SessionLedgerProxy` n’implémentait pas `ICheckNumberSource` ; le préfiltre SQL `MonetaFile.CheckTexts` manquait `"no1002"` et `" n° 1003"` (espaces en tête) ; les exports CSV/QIF/OFX n’inspectaient que `Details` et non `Label`.
13. **`AUD-031` (Confirmé + défaut connexe découvert)** : (a) `CheckInactivity` pouvait re-verrouiller une session fraîchement déverrouillée faute de compteur de génération ; (b) `CaptureAndStageDraftOnDispatcher` acquérait `ProtectedSession.sync` sur le thread UI ; (c) `ClearViewStateAfterLock` appelait `ClearDraftHistory()` sous `_stateSync`, déclenchant `PropertyChanged` depuis un thread d’arrière-plan ; (d) `_pendingAttachments` n’était pas protégé contre les accès concurrents ; **(e) découverte connexe** : les dossiers clairs n’avaient aucun verrou sérialisant la `SqliteConnection` unique entre `SaveWithOutcome` et `WithFile` (`InvalidOperationException` reproductible sous charge).
14. **`AUD-034` (Confirmé)** : `MonetaFile.Memory.cs` libérait les tampons natifs `sqlite3_serialize` sans effacement préalable ; `PasswordPolicy.ZeroChars` utilisait `Array.Clear` au lieu de `CryptographicOperations.ZeroMemory` ; les `TextBox` de révélation de mot de passe (`PasswordDialog.xaml`, `NewDocumentWindow.xaml`) conservaient `IsUndoEnabled="True"` et `New_Executed` ne garantissait pas le nettoyage du dialogue.
15. **`AUD-036` (Confirmé)** : `AttachmentTempManager` ne positionnait ni `FileAttributes.NotContentIndexed` ni `:Zone.Identifier` (`ZoneId=3`) et oubliait les fichiers verrouillés par un lecteur externe ; `MonetaFile.ValidatePath` acceptait les jonctions/reparse points ; `ReadWithinTransaction`, `ReadAnalysis` et `ReadPlanning` lisaient `bank_coordinates`, les JSON de budgets/règles et `FrozenReports` sans bornes SQL préalables ni `MaxDepth` JSON.
16. **`AUD-046` (Confirmé)** : `ChangePassword` et `RemoveProtectionCopy` fermaient la session active avant de valider le mot de passe actuel et la destination ; `BackupLibrary.Run` ne nettoyait pas toujours `.staging-*` si annulé/échoué ; `BackupLibrary.Rotate` laissait des sauvegardes horodatées dans le futur évincer les copies courantes ; `MainWindow.RequestBackup(BackupKind.Manual)` retournait `null` lorsqu’une sauvegarde automatique tournait.

---

## 4. Corrections apportées

### Groupe A — Intégrité des données, persistance et référentiels
- **Enregistrer sous & création atomique avec PJ (`AUD-001`)** : `MonetaFile.Create`, `MonetaFile.CreateProtected`, `MonetaBackup.SaveAs` et `DocumentWorkspace.SaveWithOutcome` acceptent et appliquent les `AttachmentEdit` dans la transaction cible unique, avec libération systématique de `candidate` et des fichiers temporaires en cas d’échec.
- **Ordinaux de comptes sans collision (`AUD-005`)** : dans `MonetaFile.Schema.cs`, `WriteSnapshot` calcule un décalage `Math.Max(count, maxOrdinal + 1)` avant réattribution des ordinaux `0..N-1`.
- **Application groupée de règles (`AUD-006`)** : `RuleEngine.PreviewBatch` renseigne les 4 IDs de catalogue (`CategoryId`, `SubcategoryId`, `PayeeId`, `PaymentMethodId`) ; `MainViewModel.ApplyRuleBatch` valide le lot, incrémente chaque révision via `NextRevision` et publie atomiquement via `PublishLedgerChanges`.
- **Pièces jointes sur suppressions, déplacements, conversions et Undo/Redo (`AUD-011`)** : création de `IAttachmentLedgerCoordinator` implémentée par `DocumentWorkspace` ; blocage préalable sur suppression d’opération/lot/virement (jambes débit, crédit, frais) avec PJ ; support de `AttachmentEdit.Move(..., Name)` ; suivi des réassignations `oldId → newId` dans `DraftHistoryEntry.ReassignedIds` pour Undo/Redo et blocage propre de l’Undo/Redo si une suppression d’opération possède des PJ actives.
- **Intégrité référentielle des comptes (`AUD-023`)** : extension de `AccountUsage`, `DescribeAccount`, `ValidateAccountChanges`, `CategorizationRules` et `LoanTerms.Validate`/`BuildSchedulePlans` pour protéger les comptes utilisés par les portefeuilles, emprunts (avec contrôle de devise) et règles de catégorisation ; exécution de `RemoveObsoleteLoans` avant `ValidateAccountChanges`.
- **Numérotation des chèques (`AUD-024`)** : `SessionLedgerProxy` implémente `ICheckNumberSource` ; ajout de `CheckNumbering.TryParse(details, label, out number)` ; préfiltre SQL élargi (`ltrim` + `LIKE 'no%'`) dans `MonetaFile.References.cs` ; prise en charge de `Label` et `Details` dans `LedgerExport` et `BankExchangeExport`.

### Groupe B — Concurrence, stabilité, mémoire et sauvegardes
- **Élimination du deadlock AB-BA et courses (`AUD-004`, `AUD-031`)** : hiérarchie stricte à 3 niveaux (`ProtectedSession.sync` / `_plainFileSync` → `_stateSync` → hors verrous) ; `ProtectedSession.Locked` (`Volatile`) et `HasDraft` (`Interlocked`) 100 % sans verrou ; compteur monotone `sessionOpenGeneration` dans `ProtectedSession` empêchant toute course `CheckInactivity` ↔ déverrouillage/activité ; séparation de `CaptureAndStageDraftOnDispatcher` en capture UI puis scellement hors UI ; `DiscardDraftHistoryQuietly()` dans `ClearViewStateAfterLock` ; protection de `_pendingAttachments` et sérialisation des accès `SqliteConnection` clairs via `_plainFileSync`.
- **Sécurité thread WPF (`AUD-003`)** : marshaling `Dispatcher` et garde de verrouillage dans `AccountTotalsView.WorkspaceChanged` / `Reload`.
- **Hygiène des secrets (`AUD-034`)** : `MonetaFile.ZeroNativeMemory` efface les tampons `sqlite3_serialize` et `MemoryDatabase` avant libération ; `PasswordPolicy.ZeroChars` utilise `CryptographicOperations.ZeroMemory` ; `IsUndoEnabled="False"` ajouté aux 5 champs de révélation (`PasswordDialog.xaml`, `NewDocumentWindow.xaml`) ; `NewDocumentWindow.ClearSensitiveState()` appelé en `finally` dans `MainWindow.New_Executed`.
- **Durcissement E/S et parseurs (`AUD-036`)** : `AttachmentTempManager` applique `NotContentIndexed` et `:Zone.Identifier` (`ZoneId=3`) et conserve les fichiers verrouillés dans `_owned` pour réessai ; `MonetaFile.ValidatePath` rejette tout reparse point/jonction ; bornes SQL et JSON strictes (`bank_coordinates <= 8 Kio`, budgets `<= 4 Kio`, règles `<= 16 Kio` avec `MaxDepth = 8`, `MaxFrozenReports = 256` / `64 Mio`).
- **Robustesse sauvegardes & changement de mot de passe (`AUD-046`)** : pré-vérification du mot de passe (`MonetaFile.VerifyPassword`), de sa robustesse et de la destination avant fermeture de session dans `ChangePassword` et `RemoveProtectionCopy` ; nettoyage garanti de `.staging-*` dans `BackupLibrary.Run` ; exclusion des timestamps futurs dans `BackupLibrary.Rotate` ; mise en file prioritaire avec `TaskCompletionSource` des sauvegardes manuelles dans `MainWindow.Backups.cs`.

### Groupe C — Verrouillage non blocable et restauration des brouillons
- **Verrouillage récursif garanti (`AUD-015`)** : interface `ILockClosable` implémentée par les 10 fenêtres secondaires susceptibles d’annuler `Closing` ou de détenir des données sensibles ; fermeture récursive bas-en-haut de `OwnedWindows` et `Application.Current.Windows` ; effacement de `_searchWindow`/`_searchSnapshot`/`_searchPath` et détachement des handlers `MainViewModel` ; garde `try/catch` garantissant l’exécution de `_workspace.Lock(reason)` même en cas d’exception UI ; maintien de l’état verrouillé dans `UpdateDocumentState`/`RefreshDocumentLabels` et gardes `_workspace.IsLocked` sur les handlers de menu.
- **Restauration complète et sûre des brouillons (`AUD-002`)** : parcours récursif de `OwnedWindows` ; préservation de `_buffers` multi-comptes dans `QuickEntry` ; ajout de `ModalDraftState.NotesKind` et `IRecoverableModal` sur `NotesWindow` (sans écriture disque) ; préservation complète de `ScheduleEditorWindow` (mode, occurrence, source de taux) et de `TransferWindow` (`conversionId`, compte, révision — avec annulation si l’opération source a disparu/changé pour éviter toute duplication) ; extraction de `MainWindow.CreateRestoredModal` reliant les callbacks de confirmation explicite pour budgets et échéances sans jamais valider automatiquement.

### Groupe D — Confidentialité des dossiers protégés et divulgations
- **Exclusion de `settings.json` et nettoyage ciblé (`AUD-016`)** : blocage des écritures et lectures par `DocumentId` dans `MainWindow.Columns.cs`, `BankImportWindow`, `LedgerSearchWindow` (statut préservé), `ReportsWindow`, `TransactionWindow` et `QuickEntry`. Ajout de `SettingsStore.ScrubProtectedDocumentMetadata` invoqué automatiquement à l’ouverture/déverrouillage d’un dossier protégé pour purger uniquement les entrées liées à ce `DocumentId` exact et les règles d’import pointant vers ses UUID de catalogue, sans altérer aucun autre dossier ni les préférences globales.
- **Porte de divulgation centralisée (`AUD-017`)** : création de `DisclosureGuard.Confirm` et câblage de `disclosureWarning: _workspace.DisclosureWarning` sur l’ensemble des parcours d’export, d’aperçu, d’impression, de PDF, de coordonnées bancaires et de preuves `.fxproof.json` (`ExportWindow`, `ExportPreviewWindow`, `HistoricalValuationWindow`, `ReportsWindow`, `ScenarioWindow`, `LoanWindow`, `InvestmentsWindow`, `AccountTotalsView`, `BankCoordinatesWindow`, `MainWindow.Export`).

---

## 5. Preuves de reproduction avant et après

Tous les constats du périmètre ont été reproduits **avant correction** par des tests automatisés dédiés (intégrant les scénarios synthétiques d’`AuditProbe` M50) puis vérifiés **après correction** :

| Constat | Résultat AVANT correction (baseline rouge) | Résultat APRÈS correction (Release) |
|---|---|---|
| `AUD-001` | Échec : PJ stagées/renommées absentes après `SaveAs` ; fichier invalide publié et verrou non libéré | **Réussi** (3 tests : `1 s`, `445 ms`, `194 ms`) — SHA-256 vérifiés après réouverture |
| `AUD-002` | Échec : `_buffers` perdus, petit-enfant manqué, `_conversion == null` à la restauration | **Réussi** (4 tests WPF STA : `1 s`, `3 s`, `1 s`, `1 s`) |
| `AUD-003` | **Crash fatal du processus `testhost`** (`InvalidOperationException` inter-threads ligne 92) | **Réussi** (`3 s`, aucune exception) |
| `AUD-004` | **Deadlock AB-BA vivant** (timeout 10 s déclenché) | **Réussi** en `1 s` (et stress multi-cycles en `3 s`) |
| `AUD-005` | Échec sur 4/4 cas milieu : `SQLite Error 19: 'UNIQUE constraint failed: Accounts.ordinal'` | **Réussi** sur 6/6 cas clair + protégé (`469 ms`–`1 s`) |
| `AUD-006` | Échec : `Expected Revision: <2>, Actual: <1>` (`CategoryId == null`) | **Réussi** (`939 ms`, enregistrement SQLite + réouverture validés) |
| `AUD-011` | Échec sur 4/4 tests (virement supprimé malgré PJ, PJ perdues sur Move/Convert/Undo) | **Réussi** sur 4/4 tests (`160 ms`–`645 ms`) |
| `AUD-015` | Échec : `MonetaDialog` bloquant détecté par watchdog sur `NotesWindow`, fenêtres occupées restées ouvertes | **Réussi** (2 tests WPF STA : `3 s`, `3 s`, clé révoquée, `_searchSnapshot == null`) |
| `AUD-016` | Échec : `DocumentId` protégé écrit dans `RegisterLayouts` de `settings.json` | **Réussi** (3 tests : `18 ms`, `3 s`, `2 s`, zéro fuite + scrub ciblé vérifié) |
| `AUD-017` | Échec : `ExportPreviewWindow` sans paramètre `disclosureWarning` | **Réussi** (`1 s` : PDF, CSV, Excel, Printing, `.fxproof.json` bloqués si refus) |
| `AUD-023` | Échec : `DeletionBlocker == null` pour comptes référencés par portefeuille/prêt/règle | **Réussi** (`410 ms`, suppression & changement de devise refusés) |
| `AUD-024` | Échec : chèque `n° 1001` non détecté après réouverture protégée (`NextCheckNumber = 1001`) | **Réussi** (`1 s` : `1001`, `no1002`, ` n° 1003` détectés + exports CSV/QIF/OFX) |
| `AUD-031` | Échec : re-verrouillage de session fraîche, 5 `PropertyChanged` en arrière-plan, 30+ `InvalidOperationException` SQLite concurrentes | **Réussi** (3 tests : `850 ms`, `664 ms`, `1 s`) |
| `AUD-034` | Échec : `CurrentRevealBox.IsUndoEnabled == true` | **Réussi** (3 tests : `11 ms`, `15 ms`, `75 ms`) |
| `AUD-036` | Échec : absence `NotContentIndexed`/`:Zone.Identifier`, jonction acceptée, JSON non borné | **Réussi** (4 tests : `54 ms`, `279 ms`, `127 ms`, `316 ms`) |
| `AUD-046` | Échec : session active fermée sur faute de mot de passe ; `cur1` évincé par dates futures | **Réussi** (4 tests : `1 s`, `885 ms`, `87 ms`, `1 s`) |

---

## 6. Tests ajoutés et résultats

Deux suites pérennes entièrement automatisées et isolées ont été intégrées à la solution `Moneta.slnx` :

1. **`tests/Moneta.Tests/Mission51IntegrityAndConcurrencyTests.cs`** (**31 tests**, `31/31` réussis) :
   - Sauvegarde, `Enregistrer sous`, injection d’échec d’écriture, réouverture réelle et comparaison SHA-256 des pièces jointes (clair et protégé).
   - Suppressions de comptes à tous les indices, application groupée de règles, virements/déplacements/conversions/Undo-Redo avec pièces jointes, protections référentielles portefeuilles/emprunts/règles, numérotation des chèques protégée et exports CSV/QIF/OFX.
   - Concurrence déterministe et stress-tests avec délais explicites (`15 s`), détection anti-deadlock AB-BA, course d’inactivité avec `FakeTimeProvider`, nettoyage mémoire native/managée, durcissement `AttachmentTempManager`, rejet des jonctions NTFS, fichiers SQLite malveillants (JSON surdimensionné, excès de rapports figés), assainissement ciblé `ScrubProtectedDocumentMetadata`, et rotation/annulation `BackupLibrary`.
2. **`tests/Moneta.WpfTests/`** (**13 tests**, `13/13` réussis — nouveau socle WPF STA pérenne) :
   - `WpfTestHarness.cs` : thread STA unique persistant, `SettingsStore` et répertoires temporaires isolés par test avec assertion explicite interdisant tout chemin sous `%LOCALAPPDATA%\Moneta`.
   - `Mission51WpfTests.cs` : accès inter-threads `AccountTotalsView`, `QuickEntry` multi-comptes, capture récursive de petits-enfants modaux, restauration `Budget`/`Schedule`/`Transfer` (conversion sans duplication)/`Notes`, verrouillage forcé de fenêtres sales/occupées et vidage des caches, confidentialité `settings.json` et nettoyage hérité, portes de divulgation `ExportPreviewWindow` et `HistoricalValuationWindow`, file d’attente des sauvegardes manuelles, `IsUndoEnabled="False"`, et audit de rendu Clair/Sombre.

---

## 7. Résultats de qualification Debug et Release

| Vérification | Debug | Release | Statut |
|---|---|---|---|
| Compilation complète `Moneta.slnx` (12 projets, `TreatWarningsAsErrors=true`) | `0` erreur, `0` avertissement (`33,78 s`) | `0` erreur, `0` avertissement (`1 m 09 s`) | **RÉUSSI** |
| Suite complète `Moneta.Tests` (incluant `LocalizationTests` et compatibilité) | **`984 / 984`** (`0` échec, `0` ignoré, `3 m 41 s`) | **`984 / 984`** (`0` échec, `0` ignoré, `3 m 56 s`) | **RÉUSSI** |
| Suite complète `Moneta.WpfTests` (WPF STA isolé) | **`13 / 13`** (`0` échec, `0` ignoré, `30 s`) | **`13 / 13`** (`0` échec, `0` ignoré, `41 s`) | **RÉUSSI** |
| **Total tests automatisés** | **`997 / 997`** | **`997 / 997`** | **RÉUSSI** |
| Vulnérabilités NuGet (`--vulnerable --include-transitive`, 12 projets) | — | **`0` paquet vulnérable** | **RÉUSSI** |
| Parité des ressources des 15 langues (`.resx`) | — | **`3 158` clés exactes dans chacun des 15 fichiers** | **RÉUSSI** |

---

## 8. Résultats des stress-tests et tests de sécurité

- **Deadlock AB-BA (`Aud004_ConcurrentUseCommitAndStateReads_NeverDeadlocks`)** : accès concurrents continus `SaveWithOutcome` + lectures `IsLocked`/`HasDraft`/`HasUnsavedChanges`/`SavedSnapshot` — **réussi en `1 s`** (timeout maximal explicite `15 s`).
- **Stress multi-cycles (`Aud004_Aud031_Stress_ConcurrentSavesLockUnlockAndStateReads_CompletesWithinDeadline`)** : 8 cycles complets `SaveWithOutcome → Lock → Unlock` en parallèle de 400 lectures d’état + vérification finale par réouverture disque — **réussi en `3 s`** (0 erreur, 0 corruption).
- **Concurrence PJ & SQLite clair (`Aud031_PendingAttachments_ConcurrentCapacityAndCopyDuringSave_NeverThrows`)** : accès parallèles `GetAttachmentCapacity`/`CopyAttachmentTo` pendant `SaveWithOutcome` — **réussi en `1 s`** (0 exception).
- **Attaques fichiers malveillants & système de fichiers (`AUD-036`)** : JSON de budget surdimensionné par espaces (`279 ms`), 257 rapports figés (`127 ms`, rejet `DocumentError.SizeLimit`), jonction NTFS (`316 ms`, rejetée), attributs `NotContentIndexed` + `:Zone.Identifier` (`ZoneId=3`) + réessai sur verrou lecteur (`54 ms`).
- **Confidentialité & hygiène mémoire (`AUD-016`, `AUD-017`, `AUD-034`)** : zéro fuite vers `settings.json`, zéro fichier temporaire de brouillon déchiffré, zéro écriture automatique de `notes.txt` au verrouillage, effacement natif `sqlite3_serialize` et `CryptographicOperations.ZeroMemory` vérifiés.
- **Absence de régression de performance** : les temps mesurés en Release sur les parcours modifiés (`SaveAs` avec PJ en `1 s`, suppression de compte en `469–609 ms`, vérifications de verrouillage et restauration en `1–3 s`) confirment l’absence de contention ou de ralentissement induit.

---

## 9. Compatibilité du format et du schéma

- **Schéma SQLite** : **Schéma 14 strictement inchangé** (aucune table, colonne ou contrainte DDL ajoutée ou modifiée ; aucune migration requise).
- **Format `.moneta` & chiffrement** : format conteneur `.moneta` et enveloppe **MONETASE v1** (PBKDF2-HMAC-SHA-256 1 200 000 itérations + AES-256-GCM) strictement préservés ; aucune migration SQLCipher ni modification de primitive cryptographique.
- **Compatibilité ascendante et descendante** : tous les tests existants d’ouverture, de migration sur copie (schémas antérieurs → 14), de sauvegardes claires et protégées et de restauration de `Moneta.Tests` (`953` tests historiques) réussissent intégralement sans régression.

---

## 10. Contrôles visuels effectués

Des captures WPF réelles (96 DPI, données 100 % synthétiques, stockage isolé) ont été générées et inspectées visuellement dans les deux thèmes (**Clair / `fr-FR`** et **Sombre / `en-US`**) pour toutes les interfaces significativement touchées :

| Interface contrôlée | Thèmes & langues inspectés | Constat visuel |
|---|---|---|
| `MainWindow` (état verrouillé) | Clair (`fr-FR`) & Sombre (`en-US`) | Aucune donnée financière résiduelle, titre `Moneta — Dossier verrouillé` / `Moneta — Document locked`, barre d’outils désactivée hors *Ouvrir*, panneau de déverrouillage centré et équilibré. |
| `PasswordDialog` (changement de mot de passe, révélation active) | Clair (`fr-FR`) & Sombre (`en-US`) | Champs alignés, indicateur de robustesse lisible, carte d’avertissement cohérente, `IsUndoEnabled="False"` actif sans impact visuel. |
| `NewDocumentWindow` (mode protégé déployé) | Clair (`fr-FR`) & Sombre (`en-US`) | Hiérarchie claire des boutons radio, panneau protégé aéré, aucune troncature ni chevauchement. |
| `ExportPreviewWindow` (aperçu protégé) | Clair (`fr-FR`) & Sombre (`en-US`) | Rendu de page A4 net, barre de progression propre pendant la pagination, boutons `CSV` / `Excel` / `PDF` / `Imprimer` / `Fermer` alignés et thématisés. |
| `BankImportWindow` (message de confidentialité protégée) | Clair (`fr-FR`) & Sombre (`en-US`) | Bandeau d’état localisé parfaitement lisible sans troncature en français et en anglais. |

Aucun défaut visuel n’a été relevé sur les interfaces modifiées. Aucune refonte graphique n’a été introduite.

---

## 11. Risques résiduels et limitations

1. **Mémoire managée .NET / WPF** : comme documenté dans `docs/THREAT_MODEL.md`, le ramasse-miettes .NET (`string`) et la mémoire d’affichage WPF ne garantissent pas l’effacement physique instantané de chaque copie transitoire d’un secret saisi ; l’effacement déterministe couvre désormais les tampons `char[]`, les octets de brouillon, les clés AES et la mémoire native `sqlite3_serialize`.
2. **Durabilité du disque / coupure électrique** : les garanties atomiques reposent sur le respect de `Flush(flushToDisk: true)` et du renommage atomique par le système de fichiers local NTFS.
3. **Fichiers temporaires ouverts par un lecteur PDF externe** : tant qu’une visionneuse externe détient un verrou exclusif sur une pièce jointe extraite, Windows empêche sa suppression immédiate ; `AttachmentTempManager` conserve désormais l’entrée pour réessai à chaque nettoyage et au verrouillage/fermeture, et balaye les reliquats au redémarrage (`SweepStale`).
4. **Constats hors périmètre M51** : les défauts métier, de performance à grande échelle et d’ergonomie UI classés pour la M52 et la Beta 0.9.0 restent délibérément ouverts (voir section 13).

---

## 12. Fichiers modifiés et état Git

- **Branche** : `main` (commit local unique à l’issue de la qualification, sans push ni tag).
- **Fichiers créés (M51)** :
  - `src/Moneta.Core/Presentation/IAttachmentLedgerCoordinator.cs`
  - `src/Moneta.App/DisclosureGuard.cs`
  - `src/Moneta.App/ILockClosable.cs`
  - `tests/Moneta.Tests/Mission51IntegrityAndConcurrencyTests.cs`
  - `tests/Moneta.WpfTests/Moneta.WpfTests.csproj`
  - `tests/Moneta.WpfTests/WpfTestHarness.cs`
  - `tests/Moneta.WpfTests/Mission51WpfTests.cs`
  - `docs/MISSION_51_REPORT.md`
- **Fichiers modifiés (71 fichiers)** :
  - Solution & projets : `Moneta.slnx`, `src/Moneta.App/Moneta.App.csproj`, `src/Moneta.Infrastructure/Moneta.Infrastructure.csproj`
  - `Moneta.Core` (10 fichiers) : `AccountHistory.cs`, `CategorizationRules.cs`, `CheckNumbering.cs`, `LoanCalculator.cs`, `Presentation/MainViewModel.{Accounts,Advanced,Deletion,History,Planning,Transfers}.cs`
  - `Moneta.Infrastructure` (15 fichiers) : `Exports/{BankExchangeExport,LedgerExport}.cs`, `Storage/{BackupLibrary,MonetaBackup,MonetaFile,MonetaFile.Accounts,MonetaFile.Analysis,MonetaFile.Attachments,MonetaFile.Memory,MonetaFile.Planning,MonetaFile.Protection,MonetaFile.References,MonetaFile.Schema,ProtectedEnvelope,ProtectedSession}.cs`
  - `Moneta.App` (39 fichiers) : `AccountTotalsView.xaml.cs`, `App.xaml.cs`, `AttachmentDrafts.cs`, `BackupHistoryWindow.xaml.cs`, `BankCoordinatesWindow.cs`, `BankImportWindow.xaml.cs`, `BankPerfectImportWindow.xaml.cs`, `DocumentWorkspace.cs`, `DraftSnapshot.cs`, `ExportPreviewWindow.cs`, `ExportWindow.cs`, `HistoricalValuationWindow.xaml.cs`, `InvestmentsWindow.xaml.cs`, `LedgerSearchWindow.xaml.cs`, `LoanWindow.xaml.cs`, `MainWindow.{Advanced,Backups,BankImport,Columns,Export,HistoricalValuation,Planning,Security,Transfers,xaml}.cs`, `NewDocumentWindow.xaml`, `NewDocumentWindow.xaml.cs`, `NotesWindow.xaml.cs`, `PasswordDialog.xaml`, `PasswordStrength.cs`, `QuickEntry.xaml.cs`, `ReportsWindow.xaml.cs`, `ScenarioWindow.xaml.cs`, `ScheduleEditorWindow.xaml.cs`, `ScheduleWindow.xaml.cs`, `SettingsStore.cs`, `TransactionWindow.xaml.cs`, `TransferWindow.xaml.cs`, `UpdateWindow.xaml.cs`
  - Documentation (4 fichiers) : `docs/ARCHITECTURE.md`, `docs/SECURITY_ARCHITECTURE.md`, `docs/THREAT_MODEL.md`, `docs/SECURE_BACKUPS.md`
- **Intégrité du dépôt** : aucun fichier temporaire MSBuild (`*_wpftmp.csproj`), aucun binaire ni profil personnel présent dans le dépôt ; les deux documents d’audit M50 non suivis préexistants (`docs/MISSION_50_AUDIT_REPORT.md`, `docs/BETA_0_9_0_RECOMMENDED_ROADMAP.md`) ont été laissés intacts hors commit M51.

---

## 13. Constats restant à traiter pour la 0.8.2 et la 0.9.0

Conformément à la feuille de route `docs/BETA_0_9_0_RECOMMENDED_ROADMAP.md`, les constats suivants (volontairement hors périmètre M51) restent ouverts :

- **Pour la M52 (préparation finale `0.8.2 Alpha` — justesse financière, performance & UI/i18n)** :
  - Finances & calculs : `AUD-007` (budgets personnalisés), `AUD-008` (projection remboursement anticipé), `AUD-012` / `AUD-027` (évaluation annuelle & alertes budgets revenus), `AUD-013`, `AUD-014`, `AUD-020` (devises à 3 décimales `KWD`/etc.), `AUD-021`, `AUD-022`.
  - Performance dossiers protégés : `AUD-009` (vérification `Daily` toutes les 60 s sous `ProtectedSession.sync`), `AUD-032` (`OpenCommitted` complet à chaque recherche).
  - UI, accessibilité & localisation : `AUD-010`, `AUD-018`, `AUD-019`, `AUD-025` (raccourci `F10`), `AUD-026`, `AUD-028`, `AUD-029`, `AUD-030`, `AUD-033`, `AUD-035`, `AUD-037`–`AUD-045`, `AUD-047`–`AUD-052`.
- **Pour le cycle `0.9.0 Beta`** :
  - Durcissement supplémentaire, qualification multi-versions/migrations sur copie, installateur public `0.8.2 Alpha` puis `0.9.0 Beta` (après clôture M52).

---

## 14. Recommandations pour la M52

1. **Prioriser la justesse comptable et budgétaire** (`AUD-007`, `AUD-008`, `AUD-012`, `AUD-020`, `AUD-027`) en réutilisant la même discipline reproduction rouge → correction structurelle → test vert que la M51.
2. **Traiter `AUD-009` et `AUD-032` sans briser la hiérarchie de verrous établie en M51** : toute mise en cache ou lecture indexée de la base SQLite protégée devra strictement respecter l’ordre `ProtectedSession.sync` → `_stateSync` → hors verrous, et invalider/effacer tout état dérivé lors de `Lock`.
3. **Capitaliser sur `tests/Moneta.WpfTests`** : y ajouter les tests STA pour `F10` (`AUD-025`), le formatage `AttachmentDrafts.FormatBytes` (`L.FormatCulture`), et les inspections visuelles des fenêtres retouchées (`LedgerSearchWindow`, `SecurityCenterWindow`, `LoanWindow`) dans les langues longues (EN/DE/FR).
4. **Ne pas toucher au Schéma 14 sauf démonstration stricte** : vérifier si `AUD-007` peut être résolu proprement dans les contraintes du schéma 14 ou s’il nécessite une décision explicite.

---

## 15. Verdict GO / NO-GO pour poursuivre vers la M52

### **VERDICT : GO**

Tous les critères d’achèvement de la Mission 51 sont remplis sans réserve :
- **16 / 16** constats obligatoires **corrigés et vérifiés** avec preuves avant/après.
- **997 / 997** tests automatisés réussis en **Debug** et **Release** (dont le nouveau socle WPF STA `Moneta.WpfTests`).
- **0** erreur, **0** avertissement, **0** vulnérabilité NuGet, **15 / 15** langues alignées (`3 158` clés).
- Schéma 14, format `.moneta`, chiffrement MONETASE v1 et isolement des données personnelles intégralement respectés.

La base de code est saine, stable et prête pour engager la **Mission 52**.
