# Moneta 0.7.0 Alpha — Rapport consolidé de la mission 43

26 décembre 2026 · Windows x64 · Dossiers synthétiques uniquement

**GO pour démarrer M44** (audit indépendant, qualification destructive/système, installation/mise à jour réelle et décision de publication). M43 ne constitue pas une publication publique ni une qualification finale de release.

## 1. État initial du dépôt

- Branche `main`, HEAD `3690118`, arbre de travail propre, synchronisé avec `origin/main`.
- Fondations M42 intactes : commits `861afbd` (stockage protégé, session, pièces schéma 12), `3e36069` (architecture et transmission M43), `3690118` (rapport consolidé M42).
- Qualification de référence M42 : 894/894 Debug et Release, 0 erreur / 0 avertissement.

## 2. Préservation des fondations M42

Aucune modification du profil cryptographique (`AES-256-GCM`, `PBKDF2-HMAC-SHA-256` 1 200 000 itérations, sel 32 octets, `HKDF-SHA-256`), du format `MONETASE v1`, de la gestion des nonces, de la vérification d’intégrité, ni des invariants de migration ou du schéma SQLite 12.

Seuls deux ajouts non destructifs ont été apportés à la couche stockage :
- `AttachmentEdit.Rename` dans `MonetaFile.Attachments.cs` (conserve UUID et BLOB intact, valide le nom strictement).
- `ListAllAttachments()`, `CountAttachmentsByTransaction()`, `GetStorageUsage()` et `MonetaFile.MaxProtectedFileBytes` (plafond public 256 Mio sans exposer l’interne `ProtectedEnvelope`).

## 3. Intégration fonctionnelle et architecture livrée

| Domaine | Implémentation livrée |
|---|---|
| `DocumentWorkspace` | Possède soit un `MonetaFile` clair, soit une `ProtectedSession` (jamais de seconde référence autonome). `SessionLedgerProxy` route les 5 interfaces de lecture (`ILedgerSource`, `IReconciliationSource`, `ITransferSource`, `IAccountHistorySource`, `IDraftHistoryBaseline`) strictement dans `ProtectedSession.Use`. Compteur `SessionGeneration` pour invalider les résultats asynchrones tardifs. |
| Brouillons scellés en RAM | `DraftSnapshot` v1 sérialisant `FinancialDocument`, `PendingChanges`, `PendingReconciliations`, `PendingTransfers`, `PendingAttachments`, `QuickEntryDraftState`, `DraftSelectionState` et l’historique complet **Undo/Redo** (`CaptureDraftHistoryJson` / `RestoreDraftHistoryJson`). Plafond strict 64 Mio via `ProtectedSession.StageDraft`. Zéro-effacement mémoire (`CryptographicOperations.ZeroMemory`) dans les blocs `finally`. |
| Événements Windows & activité | `WindowsSessionWatcher` (`SystemEvents.SessionSwitch` → `SessionLocked`, `PowerModeChanged` → `Suspending` / `Resuming`). Activité réelle uniquement (`PreviewMouseDown`, `PreviewKeyDown`, `PreviewMouseWheel`). Les tâches de fond ne réinitialisent jamais le délai d’inactivité. |
| Création & ouverture | `NewDocumentWindow` propose un choix explicite Non protégé / Protégé avec mot de passe, confirmation, bouton œil vectoriel, indicateur de robustesse (15–256 scalaires Unicode, sans règles arbitraires), rappel d’absence de récupération et explication des sauvegardes. `MonetaFile.Identify` branché dans tous les parcours d’ouverture (menu Fichier, activation Windows, double-clic, restauration). |
| Centre de sécurité | `SecurityCenterWindow` : état, protection sur copie (`ProtectCopy`), changement de mot de passe (`ChangePassword`), retrait volontaire (`RemoveProtectionCopy`), verrouillage immédiat (`Ctrl+Shift+L`), délai d’inactivité configurable (`1/5/10/15/30 min`, `Désactivé`), jauges de capacité (256 Mio / 128 Mio / 4 096 / 64 Mio), rappel d’absence de récupération et section technique repliable. Rollback de réouverture automatique si `ProtectCurrentCopy`, `ChangePassword` ou `RemoveProtectionCopy` échoue. |
| Nettoyage réel au verrouillage | `ApplyLockedVisualState` ferme toutes les fenêtres secondaires possédées, annule sauvegardes et cours en cours, nettoie les temporaires de pièces jointes, vide `DataContext`, `TransactionsGrid.ItemsSource`, `QuickTransaction`, `QuickSearch`, `DetailsText`, `DocumentCaption`, `StatusText`, `BackupStatus`, `DevelopmentNotice` et affiche un écran verrouillé sobre sans aucune donnée financière. `ConfirmUiCleared()` appelé uniquement après nettoyage réussi. |
| Lecteurs financiers | `LedgerSearchWindow`, `ExportWindow`, `ReportsWindow` (`ReadReport`, `ReadNetWorthHistory`, `ReadFrozenReport`), `MainWindow.HistoricalValuation` et `DocumentWorkspace` passent désormais exclusivement par `DocumentWorkspace.WithReader`. |
| Sauvegardes & restauration | Intégration de `BackupProtected`, `BackupLibrary.RunProtected`, `ProtectedHistory`, `InspectProtectedBackup` et `RestoreProtected` dans `MainWindow.Backups.cs` et `BackupHistoryWindow`. Affichage explicite des alertes `Unverified` et `RotationIncomplete`. |
| Pièces jointes | `AttachmentsWindow` + bouton dans `TransactionWindow` et barre d’outils du registre. Ajout simple/multiple, renommage, retrait, annulation de brouillon, export explicite averti (`Disclosure.Attachment`), ouverture externe volontaire via `AttachmentTempManager` (répertoire privé, nom GUID aléatoire, nettoyage au verrouillage/fermeture/démarrage suivant). Garde de suppression sur les opérations ayant des pièces jointes (`ON DELETE RESTRICT`). |
| Confidentialité des préférences | `SettingsStore` schéma 8 (ajout `AutoLockMinutes`, défaut `10 min`, rétrocompatible 1..7). En mode protégé : refus d’enregistrer `SavedLedgerFilters`, `ReportCategoryFilters` et `CheckNumbering` hors du dossier ; avertissement sur `NotesWindow` (`notes.txt` en clair). |
| Sorties et `DisclosureWarning` | Confirmation `DisclosureWarning` sur exports CSV/Excel/QIF/OFX/PDF/aperçu, coordonnées bancaires, presse-papiers (`BankCoordinatesWindow`), pièces jointes et copie en clair. |

## 4. Correction des échéanciers d’emprunt

- Ajout de `ScheduleAmountSeries` (liste compacte JSON à égalité de valeur, sous la contrainte SQLite 32 Kio, **aucune migration de schéma requise**) et `SchedulePlan.TermsAt(int index)` dans `Scheduling.cs`.
- Mise à jour de `ScheduleCalendar.Between`, `MainViewModel.CheckOccurrence`, `ScheduleWindow` et `LoanIntegration.BuildSchedulePlans` : chaque échéance générée porte désormais ses montants exacts (**capital**, **intérêts**, **assurance**, **frais**).
- Vérification indépendante du cas de référence M41 (100 000 EUR, 3,5 %, 120 mois, 500 EUR frais, 25 EUR assurance/mois) :
  - Capital total : **100 000,00 EUR**
  - Intérêts : **18 662,99 EUR**
  - Frais : **500,00 EUR**
  - Assurance : **3 000,00 EUR**
  - Coût total (hors capital) : **22 162,99 EUR**
  - Total remboursé : **122 162,99 EUR**
  - Capital restant dû final : **0,00 EUR**
  - 120/120 échéances générées concordent exactement ligne par ligne avec le tableau d’amortissement.
- Prise en charge : échéances constantes, amortissement constant, taux zéro, remboursement anticipé, années bissextiles, fins de mois, JPY (0 déc.), EUR (2 déc.), KWD (3 déc.), régénération non destructive via `excludeOnOrBefore` (préservation des décisions historiques comptabilisées, aucun doublon), dossiers clairs et protégés.

## 5. Correction graphique des notes de mise à jour

- Cause racine identifiée : `FlowDocument` dans `ReleaseNotesDocument.cs` utilisait la police serif par défaut de WPF (`Georgia`).
- Correction : stack sans-serif explicite `Segoe UI Variable Text, Segoe UI, Microsoft YaHei UI, Yu Gothic UI, Meiryo UI` (secours CJK inclus), `Cascadia Mono, Consolas, Courier New` pour le code, liaisons dynamiques `TextBrush`, `DividerBrush`, `SubtleBrush`, `AccentBrush` (clair/sombre), hiérarchie des titres, citations, séparateurs et marges harmonisées. Liens sûrs `http`/`https` uniquement (`javascript:`/`file:` rejetés).

## 6. Localisation (15 langues)

- Correction de la coquille `en-US` : `L的original is retained.` → `The original is retained.` (`Strings.en-US.resx` l. 3628).
- Contrôle automatisé sur les 13 catalogues non-CJK : **0 caractère CJK résiduel**.
- Ajout de **+131 nouvelles clés** (`Security.*` et `Attachments.*`) en Unicode NFC dans chacun des **15 catalogues `.resx`** (`fr-FR`, `en-US`, `ru`, `de`, `es`, `it`, `pt`, `pl`, `be`, `uk`, `nl`, `cs`, `zh-Hans`, `ja`, `tr`).
- Contrôle automatisé sur les 15 langues dans `SecurityCenterWindow` : **0 clé brute affichée**.
- Réserve : pas de relecture humaine native des nouvelles traductions (revue technique automatisée uniquement).

## 7. Qualification visuelle et finitions

Matrice visuelle automatisée (`Mission43Matrix` dans `tests/Moneta.DropDownTests`) : **58 captures PNG réelles**, **0 échec**, thèmes clair et sombre, 7 langues représentatives (`fr-FR`, `en-US`, `de`, `ru`, `tr`, `zh-Hans`, `ja`) et simulation DPI **100 %, 125 %, 150 %, 200 %**.

Anomalies réelles détectées lors de l’inspection directe des captures et **corrigées avant clôture** :
1. `newdoc-Dark-de.png` : `RadioButton` noir sur fond sombre et `PasswordBox` blanc en mode sombre → styles globaux `PasswordBox`, `RadioButton` et `RevealToggleButton` (icône œil vectorielle) ajoutés dans `Themes/Controls.xaml`.
2. `locked-main-Light.png` : barre d’état affichant encore le message d’accueil par défaut → mise à jour propre en `Security.LockedTitle`.

Réserves visuelles : les tests DPI sont des simulations logicielles (`RenderTargetBitmap`), non des essais physiques multi-écrans.

## 8. Résultats de qualification mesurés

| Vérification | Résultat mesuré |
|---|---|
| Restauration (`NuGetAuditMode=all`) | 11 projets, SDK 10.0.401 |
| Build Debug (`Moneta.slnx`) | **0 erreur, 0 avertissement** |
| Tests Debug (`Moneta.Tests`) | **904/904 réussis** (0 échec, 0 ignoré, 2 min 48 s) — +10 nouveaux tests M43 |
| Build Release (`Moneta.slnx`) | **0 erreur, 0 avertissement** |
| Tests Release (`Moneta.Tests`) | **904/904 réussis** (0 échec, 0 ignoré, 2 min 31 s) |
| `Moneta.DropDownTests` Release | **300/300** (0 échec) + duplication rapide `fr-FR`, `en-US`, `de` (3/3) |
| Matrice visuelle M43 | **58/58 captures PNG**, 0 échec, 0 clé brute (15 langues) |
| `Moneta.SecurityLab crash` Release | **7/7** interruptions réelles du processus enfant réussies |
| Audit NuGet transitif | **0 paquet vulnérable** sur les 11 projets |
| Publication locale win-x64 | Vérifiée dans `private/m43-local/app` (hors Git) |

## 9. Anomalies corrigées et limites résiduelles

- **Anomalies corrigées en cours de mission** :
  - `DocumentWorkspace.RemoveProtectionCopy` fermait mal le verrou actif si la source était déjà ouverte dans l’espace de travail.
  - Rollback de réouverture automatique ajouté sur échec de `ProtectCurrentCopy`, `ChangePassword` et `RemoveProtectionCopy`.
  - Styles WPF sombres manquants pour `PasswordBox`, `RadioButton` et bouton de visibilité du mot de passe.
  - Police serif `Georgia` dans `ReleaseNotesDocument`.
  - Coquille `en-US` `L的original is retained.`.
- **Limites résiduelles / non réalisé dans M43** :
  - Les brouillons scellés en RAM sont volatils en cas de coupure brutale du processus ou d’électricité.
  - Plafonds v1 inchangés (256 Mio dossier, 128 Mio pièces, 4 096 pièces, 16 Mio/pièce, 64 Mio brouillons).
  - Pas d’effacement physique garanti des fichiers temporaires d’ouverture externe sur NTFS/SSD.
  - Pas de relecture linguistique humaine ni d’audit cryptographique tiers indépendant.
  - Benchmarks à saturation 256 Mio, essais VM 8 Gio, coupure électrique VM, installation/mise à jour réelle depuis 0.6.0 et publication publique réservés à **M44**.

## 10. Verdict

**GO pour commencer M44.** Aucun tag `v0.7.0`, aucune release GitHub, aucun installateur public ni site web modifié.
