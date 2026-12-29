# MONETA — MISSION 50 : Rapport d’audit technique indépendant (avant passage en Beta 0.9.0)

**Date :** 27 décembre 2026  
**Version auditée :** Moneta `0.8.1 Alpha` (branche `main`, commit `a038eb0`, tag `v0.8.1` sur `4fcc375`)  
**Périmètre :** audit indépendant, critique et fondé sur des preuves (aucun fichier applicatif modifié, aucune publication, aucune VM modifiée, données exclusivement synthétiques).  
**Livrable compagnon :** [Feuille de route recommandée pour la Beta 0.9.0](BETA_0_9_0_RECOMMENDED_ROADMAP.md) (la [ROADMAP.md](ROADMAP.md) officielle n’a pas été modifiée lors de l’audit).

> **Suivi des constats après audit (29 décembre 2026 — M51/M52/M53) :** 33 constats ont été traités avant la **0.8.2 Alpha** — **16/16** corrigés et vérifiés en [M51](MISSION_51_REPORT.md) (`AUD-001`..`006`, `AUD-011`, `AUD-015`..`017`, `AUD-023`..`024`, `AUD-031`, `AUD-034`, `AUD-036`, `AUD-046`) et **17/17** traités en [M52](MISSION_52_REPORT.md) (`AUD-007`, `AUD-008`, `AUD-012`..`014`, `AUD-019`..`020`, `AUD-022`, `AUD-027`, `AUD-030`, `AUD-037`..`039`, `AUD-040` volet Beta, `AUD-041`, `AUD-042`, `AUD-049` ; compatibilité ascendante `AUD-042` 0.8.0/0.8.1 renforcée en [M53](MISSION_53_REPORT.md)). Les constats restants (`AUD-009`, `AUD-021`, `AUD-032`, `AUD-045` → M54 ; `AUD-025`, `AUD-026`, `AUD-028`, `AUD-029`, `AUD-043`, `AUD-044`, `AUD-048`, `AUD-053` → M55 ; `AUD-010`, `AUD-018`, `AUD-033`, `AUD-035`, `AUD-052`, `AUD-054` → M56 ; contrat 1.0.0 → M58–M60) restent suivis pour la **0.9.0 Beta** et la **1.0.0 Stable**.

---

## 1. Synthèse exécutive et verdict de maturité

**Verdict actuel : NO-GO immédiat pour la Beta 0.9.0 en l’état de la `0.8.1 Alpha` — mais base technique saine et rattrapable en 5 à 6 missions ciblées.**

Moneta `0.8.1 Alpha` repose sur un noyau financier remarquablement rigoureux (arithmétique entière/rationnelle `BigInteger`, moteur FIFO/CMP d’investissement propre, rapprochement bancaire auditable, 32 fournisseurs de taux officiels vérifiés sans chaînage, primitive cryptographique `MONETASE v1` solide, 0 paquet NuGet vulnérable). Cependant, **les 953 tests verts masquent des défauts graves et immédiatement reproductibles** dans la couche d’intégration stockage/UI/domaine, ainsi que des angles morts critiques de test et de localisation :

- **11 défauts critiques confirmés** (dont **15/15** scénarios ciblés reproduits empiriquement à l’exécution dans notre sonde isolée `AuditProbe`, sans aucun faux positif) :
  - **Perte silencieuse de données** : `Enregistrer sous` (`F12`) sur dossier ordinaire efface silencieusement toutes les pièces jointes en attente tout en renvoyant `SaveState.Committed` (`AUD-001`) ; la restauration de brouillons modaux après déverrouillage jette silencieusement les modifications `BudgetEditorWindow`/`ScheduleEditorWindow` et duplique les conversions en virement (`AUD-002`).
  - **Crash immédiat & blocage permanent** : crash cross-thread WPF sur `Ctrl+S`/verrouillage lorsque `ReportsWindow` (`AccountTotalsView`) est ouverte (`AUD-003`) ; deadlock AB-BA documenté mais violé entre `DocumentWorkspace._stateSync` et `ProtectedSession.sync` (`AUD-004`).
  - **Casses d’enregistrement (`Ctrl+S` impossible)** : suppression de tout compte vide intermédiaire (`N ≥ 3`, `UNIQUE constraint failed: Accounts.ordinal`, `AUD-005`) ; application groupée des règles de catégorisation (`ApplyRuleBatch`, `AUD-006`) ; enregistrement de tout budget personnalisé ne démarrant pas le 1er du mois (`AUD-007`) ; suppression de virement ou déplacement d’écriture avec pièce jointe (`AUD-011`).
  - **Erreurs financières/prévisionnelles graves** : les projections de trésorerie avec remboursement anticipé d’emprunt bénéficient de la baisse des mensualités sans jamais déduire le capital remboursé ni la pénalité (`AUD-008`) ; `EvaluateAnnual` multiplie par 12 les budgets mensuels/personnalisés (`AUD-012`) ; `BudgetAllocation.Evaluate` mélange silencieusement les devises et échelles décimales (`AUD-013`) ; le taux FX prévisionnel dans `ReportsWindow` est recalculé à partir d’un montant déjà arrondi (`AUD-014`).
  - **Boucle CPU / gel UI sur sauvegardes protégées** : le minuteur de 60 s vérifie et déchiffre intégralement les *N* archives protégées à chaque tic sous `ProtectedSession.sync` — **2,33 s** de blocage mesurés pour un simple contrôle sans écriture sur 17,5 Mio / 10 versions (`AUD-009`).
  - **Faux test de migration dans la suite verte** : `MigrationV10ToV11PreservesAllDataAndCreatesPlanningTables` crée un fichier v14 et ne teste aucune migration v10/v11 (`AUD-010`).
- **23 défauts de gravité élevée**, notamment : contournement du verrouillage par fenêtres enfants occupées/modifiées (`AUD-015`), fuites en clair dans `settings.json` pour les dossiers protégés (`AUD-016`), avertissement de divulgation contourné sur 7 parcours d’export/PDF (`AUD-017`), client de mise à jour codé en dur sur `prerelease: true` qui ignorera la `1.0.0 Stable` (`AUD-018`), bug fuseau horaire UTC sur les taux historiques (`AUD-019`), saisie impossible de montants standards à 3 décimales (`1.235 KWD`, `AUD-020`), `F10` cassé en WPF (`AUD-025`), `ListBox` illisibles en thème sombre (`AUD-026`), et **74+ traductions anglaises cassées** directement visibles à l’écran (`"Sour-category"`, `"Debity"`, `"Fair amount"`, `"Sense"`, `"close-up transaction"`, `AUD-028`).
- **Incompatibilité de l’architecture de stockage actuelle avec le contrat 1.0.0** : les migrations restent sur copie, les sauvegardes protégées sont rendues orphelines lors d’une rotation de sel, la sauvegarde d’une seule ligne sur un fichier ordinaire de 50 000 lignes + 16 Mio prend **18,52 s** (double validation intégrale + `ValidateTransaction` non indexé), et `SaveProtected` provoque un pic mémoire mesuré à **6,34× la taille du fichier** (risque OOM à 256 Mio sur poste 8 Gio RAM).

Moneta `0.8.1` est donc **fonctionnellement très riche**, mais **pas encore prête à être confiée à des testeurs externes quotidiens sans une phase résolue de durcissement** (détail dans [BETA_0_9_0_RECOMMENDED_ROADMAP.md](BETA_0_9_0_RECOMMENDED_ROADMAP.md)).

---

## 2. État initial vérifié et confrontation documentation / réalité

### 2.1 État réel du dépôt

| Élément | Valeur observée |
|---|---|
| Dépôt / branche | `Roman-Cuisset/Moneta`, `main...origin/main` (arbre de travail propre) |
| Dernier commit `HEAD` | `a038eb0` (`docs(m49b): record v0.8.1 publication...`) |
| Tag `v0.8.1` | `4fcc375` (tags historiques `v0.1.0`..`v0.8.0` intacts) |
| Solution `Moneta.slnx` | 11 projets : 7 `src/` (`Moneta.App`, `Moneta.Core`, `Moneta.Infrastructure`, `Moneta.BankPerfect`, `Moneta.Localization`, `Moneta.Updates`, `Moneta.UpdateHost`), 2 `tests/` (`Moneta.Tests`, `Moneta.DropDownTests`), 2 `tools/` (`Moneta.BankPerfect.Diagnose`, `Moneta.SecurityLab`) |
| SDK / Compilation | SDK local `10.0.401` (`global.json` : `10.0.100`, CI : `10.0.405`), `Nullable=enable`, `TreatWarningsAsErrors=true`, `Deterministic=true` |
| Vulnérabilités NuGet | **0 paquet vulnérable** (vérifié en direct via `dotnet list Moneta.slnx package --vulnerable --include-transitive` contre `api.nuget.org`) |
| Ressources `.resx` | **15 langues × 3 158 clés = 47 370 entrées** (`dup=0`, `miss=0`, `extra=0`, `nonNfc=0`, `empty=0`, `fmtMismatch=0`) |

### 2.2 Confrontation systématique des affirmations 0.8.1 et de la documentation

| Affirmation / Document | Statut | Constat factuel |
|---|---|---|
| `README.md` / `README.fr.md` : 15 langues, 3 158 clés, 154 devises, 32 sources, schéma 14 | **Confirmé (structurel)** / **Nuancé (qualité)** | Les chiffres structurels sont exacts. En revanche, la qualité linguistique de `en-US` est sévèrement dégradée (`AUD-028`) et `README` vante `F10` qui ne fonctionne pas (`AUD-025`). |
| `MISSION_49B_REPORT.md` : 953 tests Debug & Release réussis | **Confirmé (volume)** / **Critique (couverture)** | Inventaire : 572 `[TestMethod]` + 381 `[DataRow]` dans `Moneta.Tests`. Aucun test WPF dans `dotnet test`, 0 test sur `Moneta.UpdateHost`, 1 faux test de migration v10→v11 (`AUD-010`). |
| `MISSION_49B_REPORT.md` : provenance de l’installateur `v0.8.1` | **Confirmé (écart assumé)** | L’installateur publié embarque le commit `66fc52d5` (antérieur à M49B) + arbre de travail sale ; `Build-MonetaCandidate.ps1` n’exige ni arbre propre ni commit tagué (`AUD-035`). |
| `src/Moneta.App/Moneta.App.csproj` | **Écart** | `<VersionPrefix>0.8.0</VersionPrefix>` non aligné avec `0.8.1` (seul `-p:Version` de `Build-MonetaCandidate.ps1` surcharge à la publication). |
| `docs/VERSION_0_9_0_HANDOFF.md` | **Écart mineur** | Annonce encore `0.8.0 Alpha` et `3 156 clés` (passé à `0.8.1` / `3 158` en M49B). |
| `docs/FUNCTIONAL_PARITY.md` | **Plusieurs écarts obsolètes** | Indique le contrôle/impression RIB « à développer » (livré via `BankCoordinates.cs` / `BankCoordinatesWindow.cs`), « FR/EN » pour Options (15 langues), « client 0.2.0 » pour les mises à jour, et « historique des périodes monétaires non réalisé » (`CurrencyHistory.cs` livré). À l’inverse, revendique les budgets personnalisés (cassés si jour ≠ 1, `AUD-007`) et `F10` (cassé, `AUD-025`). |
| `docs/THREAT_MODEL.md` & `docs/SECURE_BACKUPS.md` | **Contredit par le code** | Promettent qu’aucune métadonnée financière d’un dossier protégé n’est écrite en clair ; or `BankImportWindow` écrit profils/règles marchands et `MainWindow.Columns` écrit l’UUID de dossier dans `settings.json` (`AUD-016`), et 7 parcours d’export contournent l’avertissement de divulgation (`AUD-017`). |
| `docs/ARCHITECTURE.md` & `docs/FILE_FORMATS.md` | **Partiellement datés** | Plusieurs chapitres décrivent encore les schémas 5 à 9 et `settings.json` v2 (alors que le code est au schéma 14 et préférences v8). |
| `docs/PERFORMANCE_AUDIT.md` | **Valide sur son périmètre, incomplet sur la 0.8.1** | Les mesures M9/M30/M48 restent méthodologiquement propres, mais ne couvraient ni le coût de sauvegarde sur 50k lignes + pièces jointes (`18,52 s`), ni le polling de sauvegardes protégées (`2,33 s / 60 s`), ni le multiplicateur RAM `6,34×` (`AUD-009`, `AUD-021`, `AUD-032`). |

---

## 3. Méthodologie et périmètre réellement examiné

1. **Revue directe de la documentation et du build** : lecture de `README.md`, `README.fr.md`, `CHANGELOG.md`, `ROADMAP.md`, `FUNCTIONAL_PARITY.md`, `ARCHITECTURE.md`, `FILE_FORMATS.md`, `THREAT_MODEL.md`, `PERFORMANCE_AUDIT.md`, `ENCRYPTED_STORAGE.md`, `SECURE_BACKUPS.md`, `VERSION_0_9_0_HANDOFF.md`, `MISSION_48_REPORT.md`, `MISSION_49_REPORT.md`, `MISSION_49B_REPORT.md`, plus tous les `.csproj`, `Directory.Build.props`, `global.json`, `packaging/Moneta.iss`, `tools/*.ps1`, `.github/workflows/prepare-candidate.yml`.
2. **Audit de code multi-axes avec contre-vérification directe des sources** :
   - **Financier & fonctionnel** : intégralité de `src/Moneta.Core/` (hors `Presentation/` vérifié aux points d’appel), `src/Moneta.Infrastructure/{Imports,Exports,ExchangeRates,BankPerfect,Storage}/`, `src/Moneta.BankPerfect/`.
   - **Architecture & stockage** : `DocumentWorkspace.cs`, `ProtectedSession.cs`, `MonetaFile*.cs`, `MonetaBackup.cs`, `ProtectedEnvelope.cs`, `ProtectedBackups.cs`, `BackupLibrary.cs`, `StorageCompanions.cs`, `MainViewModel*.cs`.
   - **Sécurité, mises à jour & packaging** : `Moneta.Updates`, `Moneta.UpdateHost`, `MainWindow.Security.cs`, `MainWindow.Updates.cs`, `AttachmentDrafts.cs`, `SettingsStore.cs`, `PasswordStrength.cs`, scripts de build/signature/installateur.
   - **UI/UX WPF, localisation & tests** : `src/Moneta.App/` (XAML + code-behind), `src/Moneta.Localization/` (47 370 entrées), `tests/Moneta.Tests/` (64 fichiers) et `tests/Moneta.DropDownTests/` (15 fichiers).
3. **Vérifications empiriques isolées (`AuditProbe`, hors dépôt)** :
   - Projet temporaire autonome compilé en Release hors du dépôt (`scratch/AuditProbe`), utilisant **exclusivement des données synthétiques** et n’appelant jamais `App.OnStartup`, `SettingsStore`, `MainWindow`, `AttachmentTempManager.SweepStale()` ni `App.RateCache` (**zéro octet touché dans `%LOCALAPPDATA%\Moneta`**, **zéro accès à `private/` ou aux fichiers personnels**).
   - **15 reproductions de bugs** exécutées en Release (`BUG-1` à `BUG-15`).
   - **5 benchmarks ciblés** sur des points non couverts par M48/M49 (`BENCH-1` à `BENCH-5`).
   - **18 captures WPF 0.8.1 réelles** (`6 fenêtres × 3 combinaisons FR-Clair / EN-Sombre / DE-Clair`) inspectées visuellement pixel par pixel.

---

## 4. Preuves empiriques (`AuditProbe` — Release, Windows 11 x64, Core i5-1235U)

### 4.1 Reproductions de défauts (15 / 15 confirmés)

| Probe | ID Audit | Résultat observé à l’exécution |
|---|---|---|
| `BUG-1` | `AUD-001` | `SaveAs` sur dossier ordinaire avec 1 pièce jointe stagée : retourne `State=Committed, IsNewCopy=True, HasUnsavedChanges=False, PendingCount=0`, mais **0 pièce jointe** dans le workspace et **0 sur disque** après réouverture. |
| `BUG-2` | `AUD-011` | Virement avec pièce jointe sur la jambe crédit (`Debit att=0, Credit att=1`) → `Model.DeleteTransfer` réussit en mémoire → `Ctrl+S` échoue avec `DocumentError.InvalidAttachment`. |
| `BUG-3` | `AUD-011` | Écriture avec pièce jointe → `Model.MoveBatch` réussit en mémoire → `Ctrl+S` échoue avec `DocumentError.InvalidAttachment`. |
| `BUG-4` | `AUD-023` | Compte vide `BrokerCash` référencé par `InvestmentPortfolio.CashAccountId` → `DescribeAccount.DeletionBlocker = <null>` → `DeleteEmptyAccount` réussit en mémoire → `Ctrl+S` échoue (`DocumentError.InvalidData`). |
| `BUG-5` | `AUD-023` | Compte vide `MortgageDebt` référencé par `LoanTerms.DebtAccountId` → `DescribeAccount.DeletionBlocker = <null>` → `DeleteEmptyAccount` réussit en mémoire → `Ctrl+S` échoue (`DocumentError.InvalidData: Compte d’emprunt introuvable.`). |
| `BUG-6` | `AUD-013` | Budget `500,00 EUR` évalué par `BudgetAllocation.Evaluate` avec un rapport `JPY` → `Planned = 50000 JPY` ; avec un rapport `KWD` → `Planned = 50 KWD` (corruption devise + facteur 100×/10×). |
| `BUG-7` | `AUD-022` | `LoanCalculator.CompareEarlyRepayment` : sur `ConstantPrincipal`, `ReduceTerm` et `ReducePayment` produisent un échéancier strictement identique (`120` lignes). À `AfterInstallment = 0` (`Fees=500, Penalty=100`) : `TotalFees=600,00`, `TotalCost=20 766,74`, `TotalPaid=140 266,74`, écart exact `500,00` (`InitialPrincipal + TotalCost != TotalPaid`). |
| `BUG-8` | `AUD-018` | `UpdateClient.CheckAsync(0.9.0)` face à une release GitHub stable `v1.0.0` (`prerelease: false`) signée avec la bonne clé ECDSA : retourne **`null`** (ignorée). |
| `BUG-9` | `AUD-005` | 3 comptes vides (`Acc0`, `Acc1`, `Acc2`), suppression de `Acc1` (milieu) → `Ctrl+S` échoue avec `DocumentError.WriteFailed` (message trompeur « vérifiez l’espace disque » ; exception interne : `SQLite Error 19: 'UNIQUE constraint failed: Accounts.ordinal'`). |
| `BUG-10` | `AUD-006` | `RuleEngine.PreviewBatch` + `Model.ApplyRuleBatch` : `OriginalRev=1, ProposedRev=1, Category='Alimentation', CategoryId=<null>` → `Ctrl+S` échoue (`DocumentError.InvalidData: Lot de révisions invalide`). |
| `BUG-11` | `AUD-024` | Dossier protégé avec chèque `n° 1001` enregistré et rouvert → `NextCheckNumber(start=1001) = 1001`, `IsCheckNumberUsed(1001) = False` (proposition de doublon). |
| `BUG-12` | `AUD-007` | Budget personnalisé `2026-04-15..2026-05-14` → `MonetaFile.Save` échoue avec `DocumentError.WriteFailed` (message trompeur « vérifiez l’espace disque »). |
| `BUG-13` | `AUD-008` | Projection 6 mois (`start=100 000 EUR`) : prêt seul `194 937,75 EUR` ; prêt + remboursement anticipé `50 000 EUR + 1 500 EUR pénalité` → solde final **`196 477,38 EUR`** (supérieur de `+1 539,63 EUR` au lieu d’être inférieur d’environ `-50 000 EUR`). |
| `BUG-14` | `AUD-012` / `AUD-027` | Budget mensuel `500 EUR` dans `EvaluateAnnual` → `TotalPlanned = 6 000,00 EUR` (12×) ; budget `IncomeTarget` `3 000 EUR` au jour 1 (`2026-03-01`) → `AlertLevel = IncomeShortfall`. |
| `BUG-15` | `AUD-020` | `MoneyInput.ParseLocalized("1.235", KWD, en-US)` et `MoneyInput.ParseFrench("250,375", KWD)` → rejetés tous deux par `ArgumentException` (`Money.AmbiguousInput`). |

### 4.2 Mesures ciblées de performance et mémoire

| Benchmark | Jeu synthétique | Mesure réelle (Release) | Enseignement |
|---|---|---|---|
| `BENCH-1` (`AUD-009`) | Protégé `17,48 Mio` (2k lignes + 16 Mio PJ), 10 versions de sauvegarde | Seed 10 versions : `14,19 s` · **1 vérification `Daily` no-op (`Published=False`) : `2 327 ms` mur / `2 297 ms` CPU** | Exécuté toutes les **60 s** sous `ProtectedSession.sync`. Extrapolation 50–100 Mio / 30–100 versions : gel UI quasi continu. |
| `BENCH-2` (`AUD-032`) | Protégé `21,93 Mio` (10k lignes + 16 Mio PJ) | 3 appels `SearchOperations` : **`[576, 664, 538] ms`**, **`48,9 Mio` alloués / requête** | `OpenCommitted` relit, hache, déchiffre et désérialise tout le fichier à chaque recherche/rapport/export. |
| `BENCH-3` (`AUD-032`) | Ordinaire `44,17 Mio` (50k lignes + 16 Mio PJ) | `Inspect` (1×) : **`9 726 ms`** · `Open` (2×) : **`13 377 ms`** · **`Save` 1 seule ligne (2×) : `18 517 ms`** | `Open` fait 2× `ReadValidated`, `SaveCore` fait 2× `ReadWithinTransaction`, et `ReadLedgerMetadata` appelle `ValidateTransaction` **sans index** (`O(N × Catalogue)`). |
| `BENCH-4` (`AUD-021`) | Protégé `48,96 Mio` (1k lignes + 3×16 Mio PJ) | `Save` 1 petite ligne : `1 327 ms` · `PrivateMemorySize64` : `98,5 → 409,0 Mio` (**`+310,4 Mio` = `6,34×` taille fichier**), `201,5 Mio` alloc managées | À 256 Mio, pic delta estimé **~1,62 Gio** (total ~1,8–2,0 Gio) : risque OOM concret sur poste Windows 11 à 8 Gio RAM. |
| `BENCH-5` (Point fort) | Portefeuille : 50 actifs, 2 000 transactions, 5 000 cotations, 365 dates | `ValidateHistory` : **`114,4 ms`** · `History(365)` : **`149,8 ms`** | Moteur d’investissement très performant, complexité bien maîtrisée. |

### 4.3 Observations visuelles directes (captures WPF 0.8.1 isolées)

L’inspection visuelle de 11 captures réelles (`Investments`, `Transaction`, `Transfer`, `SecurityCenter`, `Loan`, `Search` en FR/Clair, EN/Sombre, DE/Clair) confirme :
- **Qualités réelles** : `InvestmentsWindow` (EN/Sombre et DE/Clair), `SecurityCenterWindow` et `LoanWindow` (EN/Sombre) offrent un rendu moderne, compact, contrasté, lisible, avec des graphiques nets et une hiérarchie visuelle professionnelle.
- **Défauts visibles à l’écran** :
  - `TransactionWindow` (EN/Sombre) : libellés cassés `"Sour-category"`, `"Sense"`, `"Wording (mandatory)"`, `"National currency (fixed)"`, `"Validate draft"`, et **surlignage vert de sélection bloqué simultanément sur les 3 ComboBox éditables** (`Payment Method`, `Payee`, `Category`) à l’ouverture.
  - `TransferWindow` (EN/Sombre) : `"Debity"`, `"Receivable Account (credit)"`, `"Fair amount"`, `"Cost Account"`, `"Pending Review: ..."`, et abréviation française `"NP/P/R"` codée en dur dans une phrase anglaise.
  - `LedgerSearchWindow` (EN/Sombre et DE/Clair) : libellé **`"Maximum signed amoun"` tronqué au pixel** en anglais, `"subcategory"` sans majuscule, en-tête de colonne `"NP/P/R"` codé en dur en français dans toutes les langues, alignement décalé du chevron de `CheckListPicker`.
  - `SecurityCenterWindow` (EN/Sombre) : **virgules décimales françaises (`360,0 KiB / 256,0 MiB`, `0 B / 128,0 MiB`) dans l’interface anglaise `en-US`** (`AttachmentDrafts.FormatBytes` utilise `CultureInfo.CurrentCulture` au lieu de `L.FormatCulture`!).
  - `LoanWindow` (DE/Clair) : le bouton `"Löschen..."` passe à la ligne sous `"Neu..."` / `"Speichern"` dans la colonne gauche.

---

## 5. Points forts vérifiés

1. **Rigueur arithmétique financière (`RateConverter.cs`, `ExactMoney`, `MonetaFile.HistoricalValuation.cs`, `MonetaFile.NetWorth.cs`)** : calculs exacts en unités mineures entières et rationnels `BigInteger` (`Fraction` réduite par PGCD) avec arrondi unique final `MidpointRounding.ToEven` ; rejet de `long.MinValue` et des dépassements d’échelle ; accumulateurs `BigInteger` sur les soldes historiques.
2. **Moteur d’investissement propre et rapide (`InvestmentEngine.cs`, `Investments.cs`)** : conservation exacte du prix de revient sur ventes partielles FIFO et CMP (zéro résidu d’arrondi), absence de double comptage des frais et des liquidités entre portefeuille et compte bancaire lié, coupure de cotation `LastSplit` après division d’actions, performances excellentes (`149,8 ms` pour 50 actifs × 2 000 opérations × 365 dates).
3. **Intégrité d’audit du rapprochement et des virements (`ReconciliationRules.cs`, `TransferRules.cs`)** : instantanés V1 immuables, chaînage strict des relevés, écart nul exigé, verrouillage global du virement dès qu’une jambe (frais compris) est rapprochée, exclusion propre des transferts internes des flux P&L.
4. **Fondations cryptographiques `MONETASE v1` solides (`ProtectedEnvelope.cs`, `ProtectedSession.cs`)** : `AES-256-GCM` authentifiant l’en-tête complet (120 octets AAD), `PBKDF2-HMAC-SHA-256` à 1 200 000 itérations, `HKDF-SHA-256` avec sel 32 o + nonce 12 o renouvelés par CSPRNG à chaque écriture, SQLite exclusivement en mémoire pour les dossiers protégés, zéro écriture WAL/SHM sur disque.
5. **Défenses contre les entrées hostiles et confidentialité réseau (`OfficialRateClient`, `ExportFiles.cs`, `ExcelExport.cs`, `BankPerfect`)** : XML sans DTD/XXE, `AllowAutoRedirect = false`, 32 sources officielles vérifiées (conventions de cotation et nominaux contrôlés sans chaînage), neutralisation des formules CSV (`=`, `+`, `-`, `@`), `InlineString` OpenXML, `0` vulnérabilité NuGet, aucune télémétrie.
6. **Qualité de la discipline de qualification M49B** : la reproduction VM réelle de l’incident `0.7.1`, l’ajout du garde-fou `Build-MonetaCandidate.ps1` et du nettoyage `[InstallDelete]` montrent une excellente capacité d’analyse post-incident.

---

## 6. Registre classifié des défauts, risques, dettes et améliorations

> **Légende des classifications :** `BUG CONFIRMÉ` · `RISQUE NON CONFIRMÉ` · `DETTE TECHNIQUE` · `AMÉLIORATION FONCTIONNELLE` · `AMÉLIORATION ERGONOMIQUE`.  
> **Complexité relative :** `XS` (< ½ j), `S` (½–1 j), `M` (2–3 j), `L` (4–7 j), `XL` (> 7 j).

---

### 6.1 Défauts CRITIQUES (11 entrées)

#### `AUD-001` — Perte silencieuse des pièces jointes en attente lors d’un `Enregistrer sous` (`F12`) ordinaire
- **Classification :** `BUG CONFIRMÉ` | **Gravité :** Critique | **Confiance :** Élevée (prouvé à l’exécution — `BUG-1`)
- **Emplacement :** `src/Moneta.Infrastructure/Storage/MonetaBackup.cs:167-196`, `src/Moneta.App/DocumentWorkspace.cs:690-738`
- **Description :** `MonetaBackup.SaveAs` n’accepte aucun paramètre `attachments`. Lors d’un `Enregistrer sous` sur dossier ordinaire (`plainFile != null && newPath != null`), `DocumentWorkspace.SaveWithOutcome` n’applique `attachmentEdits` que dans le cas `plainFile is null`, puis appelle `ClearPendingAttachmentsLocked()`, met à zéro les buffers en mémoire et renvoie `SaveState.Committed` (`HasUnsavedChanges = false`). De plus, quand `plainFile is null` avec pièces jointes, un échec du second `candidate.Save(...)` laisse un handle `candidate` et son `.lock` non libérés.
- **Cause confirmée :** Oubli de propagation du paramètre `IReadOnlyCollection<AttachmentEdit>? attachments` à `MonetaBackup.SaveAs` lors de l’ajout du stockage des pièces jointes (M42/M43).
- **Preuve / reproduction :** `AuditProbe BUG-1` : avant `SaveAs`, `PendingCount=1` ; après `SaveWithOutcome(dst)`, `State=Committed, PendingCount=0`, mais `reopened.ListAttachments(tx.Id).Count == 0`.
- **Impact utilisateur :** L’utilisateur ajoute des justificatifs/factures, fait `Enregistrer sous`, voit le statut « enregistré », puis découvre plus tard que ses pièces jointes ont disparu sans aucun avertissement.
- **Correction recommandée :** Ajouter `IReadOnlyCollection<AttachmentEdit>? attachments = null` à `MonetaBackup.SaveAs` (et le passer à `candidate.Save(...)`) ; pour `plainFile is null`, passer `attachments` dans le même flux ou protéger `candidate` dans un `try/catch { candidate.Dispose(); throw; }`.
- **Risques de la correction :** Faibles ; vérifier la non-régression de la vérification d’empreinte `Digest(candidate.Snapshot)` qui inclut `AttachmentDigest`.
- **Complexité :** `S`
- **Tests nécessaires :** Test d’intégration `SaveAs` ordinaire et `Create` + `Save` avec ajouts/suppressions/renommages de pièces jointes, vérification disque après réouverture, et injection d’échec sur pièce jointe.
- **Priorité :** **Bloquant Beta 0.9.0**

#### `AUD-002` — Perte silencieuse de brouillons et duplication de virement lors du verrouillage/déverrouillage protégé (`RestoreModalDrafts`)
- **Classification :** `BUG CONFIRMÉ` | **Gravité :** Critique | **Confiance :** Élevée (vérifié dans le code)
- **Emplacement :** `src/Moneta.App/MainWindow.Security.cs:151-251`, `src/Moneta.App/BudgetEditorWindow.xaml.cs:212`, `src/Moneta.App/ScheduleEditorWindow.xaml.cs:139-145,180`, `src/Moneta.App/TransferWindow.xaml.cs:499-534`, `src/Moneta.App/QuickEntry.xaml.cs:347`
- **Description :** Cinq défauts cumulés sur la reprise de brouillons après verrouillage : (1) `RestoreModalDrafts` rouvre `BudgetEditorWindow` et `ScheduleEditorWindow` via `ShowDialog()` et **jette leur valeur de retour** (`Result`/`Terms`/`Rule`) sans jamais committer dans `MainViewModel` ; (2) `CaptureOpenModalDrafts` n’inspecte que `this.OwnedWindows` (enfants directs), ignorant les fenêtres petites-filles (`BudgetEditorWindow` possédée par `ReportsWindow`, `ScheduleEditorWindow` par `ScheduleWindow`) ; (3) `TransferWindow.RestoreDraftState` ne rétablit jamais `_conversion` (`ConvertFrom`), transformant une conversion d’opération en nouveau virement (doublon comptable) ; (4) `ScheduleEditorWindow.CaptureDraftState` passe `TargetId = null` et ignore `"posting"` ; (5) `QuickEntry.CaptureDraftState` perd les tampons en cours des autres comptes (`_buffers`).
- **Cause confirmée :** Couplage incomplet entre `IRecoverableModal` et les dialogues dont l’appelant porte la responsabilité du commit.
- **Preuve / reproduction :** Lecture directe de `MainWindow.Security.cs:155,204-213,246` : `capturedWindow.ShowDialog();` sans lecture du résultat ni branche `if (capturedWindow is BudgetEditorWindow ...)`.
- **Impact utilisateur :** Après une veille ou un verrouillage par inactivité, l’utilisateur confirme son budget ou son échéance et perd silencieusement son travail, ou duplique une opération lors d’une conversion en virement.
- **Correction recommandée :** Parcourir récursivement l’arbre `OwnedWindows` ; traiter explicitement le résultat `ShowDialog() == true` pour `BudgetEditorWindow` et `ScheduleEditorWindow` dans `RestoreModalDrafts` ; restaurer `_conversion` dans `TransferWindow` ; conserver `TargetId`/`posting` et tous les `_buffers` de `QuickEntry`.
- **Risques de la correction :** Moyens (ordre d’ouverture si plusieurs modales empilées ; éviter toute validation automatique non confirmée).
- **Complexité :** `M`
- **Tests nécessaires :** Tests WPF STA de cycle complet `Capture -> Lock -> Unlock -> RestoreModalDrafts -> OK` pour chaque type `IRecoverableModal`, y compris fenêtres petites-filles et conversion en virement.
- **Priorité :** **Bloquant Beta 0.9.0**

#### `AUD-003` — Crash WPF cross-thread immédiat dans `AccountTotalsView.WorkspaceChanged`
- **Classification :** `BUG CONFIRMÉ` | **Gravité :** Critique | **Confiance :** Élevée (vérifié dans le code)
- **Emplacement :** `src/Moneta.App/AccountTotalsView.xaml.cs:70,85-92`, `src/Moneta.App/DocumentWorkspace.cs:204,225,674,718`
- **Description :** `DocumentWorkspace.Changed` est déclenché depuis des threads ThreadPool (`Task.Run` dans `MainWindow.RunIo`). `AccountTotalsView.WorkspaceChanged` appelle directement `async void Reload()`, qui écrit `Net.Text = L.Get("Fx.Loading")` sur le thread worker sans passer par `Dispatcher.BeginInvoke` (contrairement à `RatesChanged` ligne 71).
- **Cause confirmée :** Absence de marshaling UI dans `WorkspaceChanged`.
- **Preuve / reproduction :** Ouvrir `Rapports` (qui héberge `AccountTotalsView`), puis déclencher `Ctrl+S` ou un verrouillage par inactivité -> `InvalidOperationException` non gérée dans `async void` -> arrêt brutal du processus.
- **Impact utilisateur :** Crash immédiat de l’application dès qu’un enregistrement ou un verrouillage survient avec la fenêtre Rapports ouverte (avec perte des brouillons non enregistrés).
- **Correction recommandée :** Marshaler `WorkspaceChanged` via `if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(() => { if (IsLoaded) Reload(); }); return; }` et sécuriser `Reload()` contre les exceptions inattendues.
- **Risques de la correction :** Nuls.
- **Complexité :** `XS`
- **Tests nécessaires :** Test WPF STA vérifiant l’invocation de `DocumentWorkspace.Changed` depuis un thread worker avec `AccountTotalsView` chargée.
- **Priorité :** **Bloquant Beta 0.9.0**

#### `AUD-004` — Deadlock AB-BA entre `DocumentWorkspace._stateSync` et `ProtectedSession.sync`
- **Classification :** `BUG CONFIRMÉ` | **Gravité :** Critique | **Confiance :** Élevée (vérifié dans le code)
- **Emplacement :** `src/Moneta.App/DocumentWorkspace.cs:18,48,51,346-349,545-547,651-670,1011-1013,1030-1032`, `src/Moneta.Infrastructure/Storage/ProtectedSession.cs:45,86,89,132`
- **Description :** Le commentaire ligne 18 énonce l’invariant : `ALWAYS acquire ProtectedSession.sync BEFORE DocumentWorkspace._stateSync`. `UseCommit` (`DocumentWorkspace.cs:651-670`) respecte cet ordre (`session.sync` → `_stateSync`), mais `SavedSnapshot` (`:48`), `HasUnsavedChanges` (`:51`), `Unlock`, `SaveWithOutcome`, `ReplacePlain` et `ReplaceProtected` prennent `_stateSync` puis appellent `IsLocked` / `HasDraft`, qui prennent `ProtectedSession.sync`.
- **Cause confirmée :** Appels imbriqués aux propriétés verrouillées de `ProtectedSession` à l’intérieur de `lock (_stateSync)`.
- **Preuve / reproduction :** Inspection directe : Thread A dans `UseCommit` détient `session.sync` et attend `_stateSync` ; Thread B (UI ou timer) dans `HasUnsavedChanges` ou `SavedSnapshot` détient `_stateSync` et appelle `IsLocked` (`_session.Locked` qui fait `lock (sync)`).
- **Impact utilisateur :** Gel définitif de Moneta pendant un enregistrement protégé ou un verrouillage concurrent, obligeant à tuer le processus.
- **Correction recommandée :** Exposer `Locked` et `HasDraft` en lecture lock-free (`Volatile.Read` / `Interlocked`) dans `ProtectedSession` ou toujours lire l’état session hors `lock (_stateSync)` ; vérifier systématiquement qu’aucune méthode de `ProtectedSession` n’est appelée sous `_stateSync`.
- **Risques de la correction :** Faibles (attention à la visibilité mémoire des transitions `Locked` ↔ `HasDraft` via barrières mémoire).
- **Complexité :** `S`
- **Tests nécessaires :** Test de stress multithread concurrent (`UseCommit` + `HasUnsavedChanges`/`SavedSnapshot`/`Lock`/`Unlock` sur 1 000 itérations avec timeout strict).
- **Priorité :** **Bloquant Beta 0.9.0**

#### `AUD-005` — Suppression d’un compte vide intermédiaire (`N ≥ 3`) casse `Ctrl+S` sur contrainte `UNIQUE(Accounts.ordinal)`
- **Classification :** `BUG CONFIRMÉ` | **Gravité :** Critique | **Confiance :** Élevée (prouvé à l’exécution — `BUG-9`)
- **Emplacement :** `src/Moneta.Infrastructure/Storage/MonetaFile.Accounts.cs:122-127`, `src/Moneta.Infrastructure/Storage/MonetaFile.Schema.cs:536-542`, `src/Moneta.Infrastructure/Storage/MonetaFile.cs:212-216`
- **Description :** `ValidateAccountChanges` supprime le compte en base **avant** que `WriteSnapshot` n’exécute `UPDATE Accounts SET ordinal = ordinal + $accounts` où `$accounts = snapshot.Accounts.Count = N - 1`. Pour `N = 3` (ordinals `0, 1, 2`) si l’on supprime le compte d’ordinal `1`, le décalage transforme `0 → 0 + 2 = 2`, qui entre immédiatement en collision avec la ligne survivante d’ordinal `2` (`UNIQUE constraint failed: Accounts.ordinal`). L’erreur est en outre traduite en `WriteFailed` (« Vérifiez l’espace disque »).
- **Cause confirmée :** Décalage insuffisant (`+ $accounts`) au lieu de `+ $accounts + (SELECT COUNT(*) FROM Accounts)` (comme déjà fait dans `WriteCatalog`, `MonetaFile.Ledger.cs:58`), ou absence de décalage négatif/offset sûr. Le test `AccountManagementTests.cs:256-278` n’avait supprimé que l’index `0`.
- **Preuve / reproduction :** `AuditProbe BUG-9` : 3 comptes vides, `DeleteEmptyAccount(Acc1)` → `Save()` échoue avec `DocumentError.WriteFailed` (`Inner=SQLite Error 19: 'UNIQUE constraint failed: Accounts.ordinal'`).
- **Impact utilisateur :** Impossible d’enregistrer le dossier après suppression d’un compte vide non situé aux extrémités, avec un message d’erreur trompeur sur l’espace disque.
- **Correction recommandée :** Utiliser `UPDATE Accounts SET ordinal = ordinal + $accounts + (SELECT COUNT(*) FROM Accounts) + 1` (ou `ordinal = -(ordinal + 1)` en deux passes) dans `WriteSnapshot`.
- **Risques de la correction :** Nuls.
- **Complexité :** `XS`
- **Tests nécessaires :** Tests de suppression d’un compte vide en position première, intermédiaire et dernière pour `N = 2, 3, 5`, ordinaire et protégé.
- **Priorité :** **Bloquant Beta 0.9.0**

#### `AUD-006` — L’application groupée des règles de catégorisation (`ApplyRuleBatch`) corrompt le brouillon et rend `Ctrl+S` impossible
- **Classification :** `BUG CONFIRMÉ` | **Gravité :** Critique | **Confiance :** Élevée (prouvé à l’exécution — `BUG-10`)
- **Emplacement :** `src/Moneta.Core/CategorizationRules.cs:318-323`, `src/Moneta.Core/Presentation/MainViewModel.Planning.cs:76-114`, `src/Moneta.App/RulesWindow.xaml.cs:206-210`
- **Description :** (1) `RuleEngine.PreviewBatch` modifie uniquement les chaînes d’affichage `Category`/`Payee`/`PaymentMode` sans mettre à jour `CategoryId`/`SubcategoryId`/`PayeeId`/`PaymentMethodId` ; (2) `MainViewModel.ApplyRuleBatch` injecte `item.Proposed` dans `_pending` sans incrémenter `Revision` (`Proposed.Revision == ExpectedRevision`) et sans borner `ModifiedUtc >= original.ModifiedUtc`. `Ctrl+S` échoue systématiquement sur `ApplyChanges` (`Lot de révisions invalide`) et `FinancialRules.ValidateTransaction`.
- **Cause confirmée :** Double omission dans la fonctionnalité M40 ; le test `Mission40RulesTests.cs:124-135` appelait `PreviewBatch` sans jamais appeler `ApplyRuleBatch` + `Save`.
- **Preuve / reproduction :** `AuditProbe BUG-10` : `Applied=1, OriginalRev=1, ProposedRev=1, Category='Alimentation', CategoryId=<null>` → `ws.Save()` échoue (`DocumentError.InvalidData: Lot de révisions invalide`).
- **Impact utilisateur :** Fonctionnalité d’auto-catégorisation par lot totalement inopérante en sauvegarde ; bloque l’enregistrement de tout le dossier tant que l’utilisateur n’annule pas.
- **Correction recommandée :** Renseigner `CategoryId`, `SubcategoryId` (remis à `null` si la catégorie racine change sans sous-catégorie), `PayeeId` et `PaymentMethodId` dans `RuleEngine.PreviewBatch` ; dans `ApplyRuleBatch`, incrémenter `Revision = checked(expectedRevision + 1)` et assurer `ModifiedUtc >= original.ModifiedUtc`, idéalement en validant via `FinancialRules.ValidateTransaction`.
- **Risques de la correction :** Faibles (vérifier la compatibilité avec les opérations ventilées et rapprochées, déjà filtrées par `PreviewBatch`).
- **Complexité :** `S`
- **Tests nécessaires :** Test bout-en-bout `PreviewBatch` → `ApplyRuleBatch` → `Save` → réouverture (avec catégorie, sous-catégorie, tiers, mode de paiement, écrasement de catégorie existante et Undo/Redo).
- **Priorité :** **Bloquant Beta 0.9.0**

#### `AUD-007` — Tout budget personnalisé ne démarrant pas le 1er du mois est impossible à enregistrer ou rouvrir
- **Classification :** `BUG CONFIRMÉ` | **Gravité :** Critique | **Confiance :** Élevée (prouvé à l’exécution — `BUG-12`)
- **Emplacement :** `src/Moneta.Infrastructure/Storage/MonetaFile.Schema.cs:164-166`, `src/Moneta.Infrastructure/Storage/MonetaFile.Analysis.cs:84-90`, `src/Moneta.Core/FinancialReports.cs:36-41`
- **Description :** Dans `ReadWithinTransaction`, `ReadAnalysis` s’exécute avant `ReadPlanning`. `ReadAnalysis` construit chaque `BudgetPlan` avec `PeriodKind = Monthly` par défaut (car la table `BudgetDefinitions` n’est lue qu’ensuite dans `ReadPlanning`) et appelle immédiatement `value.Validate(snapshot)`, qui refuse `Month.Day != 1` pour un budget mensuel. Même si l’écriture réussit, la relecture finale de `SaveCore` échoue et annule toute la transaction (en affichant à tort un message d’espace disque `WriteFailed`).
- **Cause confirmée :** Dépendance d’ordre non résolue entre le schéma v6 (`Budgets`) et son extension v11 (`BudgetDefinitions`).
- **Preuve / reproduction :** `AuditProbe BUG-12` : création d’un budget `BudgetPeriodKind.Custom` (`2026-04-15..2026-05-14`) → `file.Save(...)` échoue (`DocumentError.WriteFailed`).
- **Impact utilisateur :** Tout budget sur période personnalisée démarrant un jour 2..31 est impossible à enregistrer et fait échouer `Ctrl+S` avec une fausse alerte d’espace disque.
- **Correction recommandée :** Différer `budget.Validate(snapshot)` après `ReadPlanning` lorsque `schemaVersion >= 11` (ou charger les métadonnées `BudgetDefinitions` dans `ReadAnalysis` avant validation).
- **Risques de la correction :** Faibles (préserver strictement la validation des schémas v6..v10).
- **Complexité :** `S`
- **Tests nécessaires :** Test de persistance et réouverture de budgets `Custom` démarrant le 15 du mois (ordinaire, protégé, sauvegarde et restauration).
- **Priorité :** **Bloquant Beta 0.9.0**

#### `AUD-008` — Les projections de trésorerie avec remboursement anticipé d’emprunt omettent la sortie du capital remboursé et de la pénalité
- **Classification :** `BUG CONFIRMÉ` | **Gravité :** Critique | **Confiance :** Élevée (prouvé à l’exécution — `BUG-13`)
- **Emplacement :** `src/Moneta.Core/ForecastScenarios.cs:269-277`, `src/Moneta.Core/LoanCalculator.cs:237-285`
- **Description :** `LoanCalculator.CompareEarlyRepayment` intègre le remboursement anticipé (`applied`) et la pénalité (`penalty`) dans les totaux scalaires (`TotalPaid`, `TotalFees`) mais ne les ajoute pas dans `after.Rows`. `CashFlowProjectionEngine.Project` ne parcourt que `comparison.After.Rows` (`-row.TotalPayment`). En outre, `after.Rows.Sum(r => r.TotalPayment) != after.TotalPaid`.
- **Cause confirmée :** Omission de l’événement de flux ponctuel dans `After.Rows` et dans le moteur de projection.
- **Preuve / reproduction :** `AuditProbe BUG-13` : prêt `100 000 EUR`, remboursement anticipé `50 000 EUR + 1 500 EUR pénalité` à l’échéance 2 → solde final projeté à 6 mois = `196 477,38 EUR`, **supérieur** au scénario prêt sans remboursement anticipé (`194 937,75 EUR`) !
- **Impact utilisateur :** Tromperie financière grave : un scénario de remboursement anticipé affiche une trésorerie artificielle surévaluée de dizaines de milliers d’euros et masque un découvert réel.
- **Correction recommandée :** Injecter explicitement la sortie de trésorerie `-(applied + penalty)` à la date du remboursement anticipé dans `CashFlowProjectionEngine.Project` et harmoniser `LoanSchedule.Rows` / `EarlyRepaymentComparison` (ou documenter un champ dédié `EarlyRepaymentEvent` vérifié par invariant `Rows.Sum + LumpSum == TotalPaid`).
- **Risques de la correction :** Moyens (vérifier les tableaux d’amortissement et exports CSV/PDF de `LoanWindow`).
- **Complexité :** `S`
- **Tests nécessaires :** Tests de conservation des flux sur `CashFlowProjectionEngine.Compare` avec remboursement anticipé partiel et total (avec et sans pénalité) et vérification de détection de découvert.
- **Priorité :** **Bloquant Beta 0.9.0**

#### `AUD-009` — Le minuteur de sauvegarde protégée (60 s) déchiffre et contrôle intégralement toutes les *N* archives sous verrou exclusif
- **Classification :** `BUG CONFIRMÉ` | **Gravité :** Critique | **Confiance :** Élevée (prouvé à l’exécution — `BENCH-1`)
- **Emplacement :** `src/Moneta.App/MainWindow.Backups.cs:29-31,86`, `src/Moneta.Infrastructure/Storage/ProtectedBackups.cs:48-55,95-110,121-146`, `src/Moneta.Infrastructure/Storage/ProtectedSession.cs:86,112`
- **Description :** Toutes les 60 secondes, `_backupTimer` déclenche `RequestBackup(BackupKind.Daily)` qui acquiert `ProtectedSession.sync` et appelle `BackupLibrary.RunProtected`. Avant même de vérifier `IsDue`, `VerifiedHistory` lit, déchiffre (AES-GCM), désérialise en SQLite, exécute `PRAGMA integrity_check` + `foreign_key_check` + SHA-256 de toutes les écritures et pièces jointes sur **toutes** les *N* sauvegardes (jusqu’à 100). Pendant toute cette durée, l’UI WPF qui appelle `IsLocked`, `ReadPage` ou `Save` reste gelée sur `ProtectedSession.sync`.
- **Cause confirmée :** Vérification complète *O(N × taille)* exécutée avant le contrôle de périodicité `IsDue` et sous verrou de session.
- **Preuve / reproduction :** `AuditProbe BENCH-1` : sur un dossier protégé de seulement `17,48 Mio` avec 10 versions, un contrôle `Daily` qui ne crée aucune sauvegarde consomme **`2 327 ms` mur / `2 297 ms` CPU** toutes les 60 s. À 50–100 Mio et 30–100 versions, la vérification dépasse 60 s et boucle en continu à 100 % CPU.
- **Impact utilisateur :** Micro-gels puis gel quasi permanent de l’interface, chauffe CPU et autonomie batterie dégradée pour tout utilisateur de dossier protégé avec sauvegardes automatiques activées.
- **Correction recommandée :** (1) Contrôler d’abord la date de dernière sauvegarde réussie en mémoire/en-tête authentifié léger avant de lancer un scan complet ; (2) n’acquérir `ProtectedSession.sync` que le temps de cloner la clé / vérifier l’état engagé, jamais pendant la lecture disque des *N* archives ; (3) vérifier intégralement uniquement lors d’une écriture effective, d’une rotation (candidat supprimé + nouvelle archive) ou à la demande dans l’historique, et espacer le polling `Daily` (ex. 15 min ou calcul de prochaine échéance).
- **Risques de la correction :** Faibles si la vérification stricte avant suppression lors de la rotation et avant restauration reste intégralement préservée.
- **Complexité :** `M`
- **Tests nécessaires :** Benchmark de régression `RunProtected(Daily)` no-op (< 50 ms sur 10 versions × 20 Mio) + tests d’intégrité de rotation avec archive corrompue ou datée dans le futur.
- **Priorité :** **Bloquant Beta 0.9.0**

#### `AUD-010` — Faux test de migration `v10 → v11` et absence totale de tests WPF / `UpdateHost` / `BackupLibrary` protégé
- **Classification :** `BUG CONFIRMÉ` (faux test) / `DETTE TECHNIQUE` (couverture) | **Gravité :** Critique | **Confiance :** Élevée (vérifié dans le code)
- **Emplacement :** `tests/Moneta.Tests/Mission40RulesTests.cs:182-203`, `tests/Moneta.Tests/Moneta.Tests.csproj`, `src/Moneta.UpdateHost/Program.cs`
- **Description :** (1) `MigrationV10ToV11PreservesAllDataAndCreatesPlanningTables` comporte le commentaire `// Create a genuine v10 SQLite document via raw SQLite` mais appelle `MonetaFile.Create(v10Path, doc)` qui crée un fichier **v14**, puis fait un simple backup/restore : `UpgradeV10` et `UpgradeV11` ne sont testés par aucune fixture v10/v11 dédiée peuplée ; (2) `dotnet test` n’exécute **0 test WPF** (`Moneta.DropDownTests` est un `.exe` manuel hors VSTest) ; (3) `Moneta.UpdateHost` a **0 test automatisé** ; (4) `AutomaticBackupTests` a **0 test sur `BackupLibrary.RunProtected`**.
- **Cause confirmée :** Raccourci lors de M40 non détecté par revue, et séparation de `Moneta.DropDownTests` hors de `dotnet test`.
- **Preuve / reproduction :** Lecture directe de `Mission40RulesTests.cs:186-200` et inventaire complet des 64 fichiers de `Moneta.Tests`.
- **Impact utilisateur :** Des régressions critiques de migration, d’UI (crashs/pertes de données) et de mise à jour passent silencieusement avec un tableau de bord « 953/953 verts ».
- **Correction recommandée :** Remplacer `MigrationV10ToV11...` par de vraies fixtures SQLite v10 et v11 peuplées ; ajouter des tests `UpdateHost` (codes 0/2/3/4/5/6/3010/1223), des tests `BackupLibrary.RunProtected`, et un projet de tests WPF STA intégré à `dotnet test`.
- **Risques de la correction :** Faibles (allongement maîtrisé du temps de CI de 30–60 s).
- **Complexité :** `L`
- **Tests nécessaires :** Les tests décrits ci-dessus deviennent la nouvelle base de non-régression Beta.
- **Priorité :** **Bloquant Beta 0.9.0**

#### `AUD-011` — Pièces jointes incompatibles avec la suppression de virement, le déplacement (`MoveBatch`/Couper-Coller), la conversion en virement et `Undo`
- **Classification :** `BUG CONFIRMÉ` | **Gravité :** Critique | **Confiance :** Élevée (prouvé à l’exécution — `BUG-2` et `BUG-3`)
- **Emplacement :** `src/Moneta.App/MainWindow.Deletion.cs:31-36`, `src/Moneta.App/MainWindow.Transfers.cs:81-103`, `src/Moneta.App/MainWindow.Advanced.cs:87-109`, `src/Moneta.Infrastructure/Storage/MonetaFile.Attachments.cs:74,100`
- **Description :** Seule la sélection courante de `DeleteTransaction` contrôle `GetAttachmentCount`. `DeleteWholeTransfer`, la jambe opposée/frais lors de `DeleteTransaction`, `MoveBatch` / Couper-Coller et `ConvertToTransfer` suppriment logiquement la ligne d’origine sans contrôler ni transférer ses pièces jointes (alors même que `AttachmentEdit.Move` existe mais n’est jamais câblé). En outre, `Undo` dans `MainViewModel` ne synchronise pas `DocumentWorkspace._pendingAttachments`. Au `Ctrl+S`, `VerifyAttachments` rejette l’enregistrement avec `DocumentError.InvalidAttachment` (« Pièce jointe invalide ou encore liée à une opération supprimée »), et la ligne ayant disparu du registre en mémoire, l’utilisateur ne peut plus détacher la pièce sans connaître `Ctrl+Z`.
- **Cause confirmée :** Vérifications UI incomplètes et découplage entre l’historique Undo de `MainViewModel` et `_pendingAttachments` de `DocumentWorkspace`.
- **Preuve / reproduction :** `AuditProbe BUG-2` (`DeleteTransfer` avec PJ sur jambe crédit) et `BUG-3` (`MoveBatch` avec PJ) → `Ctrl+S` échoue dans les deux cas avec `DocumentError.InvalidAttachment`.
- **Impact utilisateur :** Blocage complet de l’enregistrement avec un message laissant croire à une corruption de fichier dès qu’une opération possède une pièce jointe.
- **Correction recommandée :** Contrôler `GetAttachmentCount` sur **toutes** les jambes impactées (`Debit`, `Credit`, `Fee`) avant suppression ; câbler `AttachmentEdit.Move` (ou bloquer explicitement avec message clair) pour `MoveBatch`, Couper-Coller et `ConvertToTransfer` ; synchroniser ou bloquer proprement `Undo/Redo` vis-à-vis des pièces jointes stagées.
- **Risques de la correction :** Moyens (cohérence transactionnelle lors d’un déplacement combiné à des ajouts/suppressions de PJ stagées).
- **Complexité :** `M`
- **Tests nécessaires :** Tests de suppression de virement (PJ sur débit/crédit/frais), déplacement, couper-coller, conversion en virement et `Undo` avec PJ persistées et stagées.
- **Priorité :** **Bloquant Beta 0.9.0**

---

### 6.2 Défauts ÉLEVÉS (17 entrées)

#### `AUD-012` — `BudgetAllocation.EvaluateAnnual` multiplie par 12 les budgets mensuels/personnalisés et agrège l’année entière
- **Classification :** `BUG CONFIRMÉ` | **Gravité :** Élevée | **Confiance :** Élevée (prouvé à l’exécution — `BUG-14`)
- **Emplacement :** `src/Moneta.Core/BudgetAdvanced.cs:109-116,252-316`, `src/Moneta.App/ReportsWindow.xaml.cs:873`
- **Description :** `EvaluateAnnual` boucle sur les 12 mois pour tout `BudgetPlan` sans vérifier `PeriodKind` ; `MonthPlannedMinor` retourne `plan.PlannedMinor` pour chacun des 12 mois et somme les flux de toute l’année. De plus, `ReportsWindow.CalculateBudgets` (`:892`) utilise `currencyGroup.First().End` au lieu de `Max(p => p.End)` lorsque des budgets mensuels et annuels partagent la même date de début (`01/01`), tronquant les flux annuels au mois de janvier. Et `ExportBudget_Click` (`:813-826`) peut exporter des réels à 0 ou une mauvaise année si « Calculer » n’a pas été recliqué.
- **Cause confirmée :** Hypothèse implicite que tous les budgets d’une vue annuelle sont annuels, et agrégation de bornes par `.First()` au lieu de `.Max()`.
- **Preuve / reproduction :** `AuditProbe BUG-14` : budget mensuel `500 EUR` → `EvaluateAnnual` renvoie `TotalPlanned = 6 000,00 EUR`.
- **Impact utilisateur :** Tableaux budgétaires annuels et exports radicalement faux (enveloppes 12× trop élevées ou réalisations tronquées à janvier).
- **Correction recommandée :** Restreindre `EvaluateAnnual` au périmètre réel du budget (0 sur les mois hors période, allocation proratisée ou exacte pour `Custom`) ; utiliser `Max(p => p.End)` dans `CalculateBudgets` ; invalider le cache budgétaire affiché quand l’année/le mode change avant export.
- **Risques de la correction :** Faibles.
- **Complexité :** `S`
- **Tests nécessaires :** Tests unitaires `EvaluateAnnual` sur `Monthly`, `Annual` et `Custom` + test de coexistence mensuel/annuel au `01/01`.
- **Priorité :** **Bloquant Beta 0.9.0**

#### `AUD-013` — `BudgetAllocation.Evaluate` / `EvaluateAnnual` ne vérifient ni la devise ni le périmètre du rapport
- **Classification :** `BUG CONFIRMÉ` | **Gravité :** Élevée | **Confiance :** Élevée (prouvé à l’exécution — `BUG-6`)
- **Emplacement :** `src/Moneta.Core/BudgetAdvanced.cs:171-185,252-275`
- **Description :** Contrairement à `ReportContent.Budget`, `BudgetAllocation.Evaluate` et `EvaluateAnnual` décodent `plan.PlannedMinor` avec `report.Criteria.Target.DecimalPlaces` sans vérifier que `plan.CurrencyCode == report.Criteria.Target.Code`, ni que la période/les comptes/l’absence de filtre de catégorie correspondent.
- **Cause confirmée :** Omission des garde-fous de cohérence lors de la création de `BudgetAllocation` en M40.
- **Preuve / reproduction :** `AuditProbe BUG-6` : budget `500,00 EUR` évalué contre un rapport `JPY` → `50 000 JPY`, contre un rapport `KWD` → `50 KWD`.
- **Impact utilisateur :** Risque de comparaison directe de devises incompatibles avec erreur d’échelle 10× à 1 000×.
- **Correction recommandée :** Valider `Target.Code == plan.CurrencyCode`, `!HasCategoryFilter`, couverture de période et couverture des comptes au début de `Evaluate` et `EvaluateAnnual`.
- **Risques de la correction :** Faibles (s’assurer que tous les appelants `ReportsWindow` groupent déjà correctement par devise et portée).
- **Complexité :** `XS`
- **Tests nécessaires :** Tests négatifs de rejet sur devise différente, période partielle, compte manquant et filtre catégorie actif.
- **Priorité :** **Bloquant Beta 0.9.0**

#### `AUD-014` — Taux de change prévisionnel extrait d’un montant déjà arrondi dans `ReportsWindow`
- **Classification :** `BUG CONFIRMÉ` | **Gravité :** Élevée | **Confiance :** Élevée (vérifié dans le code)
- **Emplacement :** `src/Moneta.App/ReportsWindow.xaml.cs:685-695`
- **Description :** `ReportsWindow` calcule `quoteRates[r.Currency] = Math.Abs(r.Value!.Value / r.Native)` à partir d’une ligne d’échéance déjà arrondie (ex. `0,01 USD → 0,01 EUR` produit un taux `1,00`, introduisant ~10 % d’erreur sur tout le solde de départ multidevise !), et n’obtient aucun taux pour les comptes en devise étrangère sans échéance dans l’horizon.
- **Cause confirmée :** Recalcul approximatif inverse depuis un résultat arrondi au lieu d’utiliser le taux exact du `Quote` / `HistoricalValuation`.
- **Preuve / reproduction :** Lecture directe de `ReportsWindow.xaml.cs:689`.
- **Impact utilisateur :** Erreurs de plusieurs pourcents (voire devises non consolidées) dans les projections de trésorerie multidevises.
- **Correction recommandée :** Calculer le taux exact depuis `OfficialRateSet` / `RateConverter` pour chaque devise présente dans `startBalances`.
- **Risques de la correction :** Faibles.
- **Complexité :** `S`
- **Tests nécessaires :** Test de projection multidevise avec petite échéance (`0,01`) et compte étranger sans échéance.
- **Priorité :** **Bloquant Beta 0.9.0**

#### `AUD-015` — Contournement du verrouillage protégé par fenêtres enfants occupées/modifiées et clé non effacée en RAM
- **Classification :** `BUG CONFIRMÉ` | **Gravité :** Élevée | **Confiance :** Élevée (vérifié dans le code)
- **Emplacement :** `src/Moneta.App/MainWindow.Security.cs:327-409`, `NotesWindow.xaml.cs:67-76`, `BankImportWindow.xaml.cs:56-62`, `ExportWindow.cs:238-241`, `ExportPreviewWindow.cs:190-193`, `ScheduleWindow.xaml.cs:274-277`, `BankPerfectImportWindow.xaml.cs:99`, `UpdateWindow.xaml.cs:101-109`, `MainWindow.xaml.cs:136-157`
- **Description :** (1) `ApplyLockedVisualState` appelle `child.Close()` avant d’effacer `MainWindow` et avant `_workspace.Lock(reason)` : si `NotesWindow` est modifiée, son dialogue modal `MonetaDialog.Show` bloque le verrouillage indéfiniment (y compris sur `Win+L` / mise en veille), laissant la clé AES active en RAM ; (2) 6 fenêtres secondaires posent `e.Cancel = true` si une tâche tourne et restent ouvertes à l’écran avec des données déchiffrées ; (3) `BackupHistoryWindow` ouverte depuis `SettingsWindow` (petite-fille) n’est pas atteinte par `OwnedWindows` ; (4) `_searchSnapshot` et `_searchPath` survivent au verrouillage en RAM ; (5) `UpdateDocumentState()` après verrouillage écrase le titre de fenêtre et réaffiche `StartPanel` derrière `LockedOverlay`.
- **Cause confirmée :** Fermeture coopérative (`Close()`) utilisée pour un verrouillage de sécurité au lieu d’une fermeture forcée récursive après invalidation des clés.
- **Preuve / reproduction :** Inspection directe de `MainWindow.Security.cs:365-409` et des gestionnaires `Closing` des 7 fenêtres citées.
- **Impact utilisateur :** Un poste verrouillé (`Win+L`) ou en veille peut conserver la clé en mémoire et des fenêtres financières lisibles à l’écran.
- **Correction recommandée :** Introduire `ILockClosable.ForceCloseForLock()` sur toutes les fenêtres enfants (annulation CTS, suppression de confirmation, fermeture forcée), parcourir récursivement l’arbre `OwnedWindows` de bas en haut, vider `_searchSnapshot`/`_searchPath`, et lancer la révocation cryptographique (`session.Lock`) sans pouvoir être bloqué par une modale UI.
- **Risques de la correction :** Faibles (bien gérer la sauvegarde de brouillon de `NotesWindow` hors dossier financier sans bloquer le lock).
- **Complexité :** `M`
- **Tests nécessaires :** Test WPF STA : verrouillage avec `NotesWindow` dirty, `ExportPreviewWindow` ouverte, `BackupHistoryWindow` petite-fille et `_searchSnapshot` peuplé.
- **Priorité :** **Bloquant Beta 0.9.0**

#### `AUD-016` — Fuites de métadonnées en clair de dossiers protégés vers `%LOCALAPPDATA%\Moneta\settings.json`
- **Classification :** `BUG CONFIRMÉ` | **Gravité :** Élevée | **Confiance :** Élevée (vérifié dans le code)
- **Emplacement :** `src/Moneta.App/BankImportWindow.xaml.cs:357-371`, `src/Moneta.App/MainWindow.Columns.cs:84,92,129-138`, `src/Moneta.App/LedgerSearchWindow.xaml.cs:646-660`
- **Description :** (1) `BankImportWindow.SaveProfile` écrit noms de profils bancaires, libellés marchands bruts et GUID internes de tiers/catégories/modes de paiement dans `settings.json` en clair sans vérifier `_workspace.IsProtected` ; (2) `MainWindow.Columns.SaveRegisterColumnLayout` écrit le `DocumentId` UUID d’un dossier protégé dans `settings.json` en clair (contredisant `THREAT_MODEL.md` et le comportement de `ExtraColumns`/`ChartTemplates`/`SavedLedgerFilters`) ; (3) `LedgerSearchWindow.SaveFilter_Click` refuse d’écrire pour un dossier protégé mais écrase immédiatement l’avertissement par « Filtre enregistré » (`:658`).
- **Cause confirmée :** Vérification `IsProtected` manquante sur deux chemins de persistance des préférences.
- **Preuve / reproduction :** Inspection directe de `BankImportWindow.xaml.cs:357` et `MainWindow.Columns.cs:92`.
- **Impact utilisateur :** Divulgation en clair sur disque de noms de banques/commerçants et d’identifiants de dossiers chiffrés.
- **Correction recommandée :** Bloquer l’écriture dans `settings.json` des profils d’import et mises en page indexées par `DocumentId` sur dossier protégé (avec avertissement clair, ou stockage futur dans le dossier chiffré) ; vérifier le booléen de retour de `PersistSavedFilters` avant d’afficher « Filtre enregistré ».
- **Risques de la correction :** Faibles (informer l’utilisateur que les profils d’import ne sont pas mémorisés hors chiffrement pour un dossier protégé).
- **Complexité :** `S`
- **Tests nécessaires :** Tests vérifiant l’absence totale d’écriture de `DocumentId` / profils marchands dans `settings.json` lors de l’utilisation d’un dossier protégé.
- **Priorité :** **Bloquant Beta 0.9.0**

#### `AUD-017` — Contournement de l’avertissement de divulgation en clair sur 7 parcours d’export et d’impression (dossiers protégés)
- **Classification :** `BUG CONFIRMÉ` | **Gravité :** Élevée | **Confiance :** Élevée (vérifié dans le code)
- **Emplacement :** `src/Moneta.App/ExportWindow.cs:204-217`, `ExportPreviewWindow.cs:111-179`, `ReportsWindow.xaml.cs:37,707,781`, `LoanWindow.xaml.cs:270`, `AccountTotalsView.xaml.cs:186`, `BankCoordinatesWindow.cs:54`, `HistoricalValuationWindow.xaml.cs:126`
- **Description :** Dans `ExportWindow.cs:204-215`, la branche `ExportFormat.Pdf` ajoute bien `disclosure` à `notices`, ouvre `ExportPreviewWindow`, puis fait **`return;` avant le `MonetaDialog.Show` de la ligne 217** ! Par ailleurs, `ExportPreviewWindow` n’a aucun garde-fou `isProtected`, si bien que tous les exports/impressions de Rapports, Prévisions, Budgets, Prêts, Totaux, RIB et preuves `.fxproof.json` écrivent ou impriment des données en clair depuis un dossier protégé sans aucun avertissement.
- **Cause confirmée :** Retour anticipé dans `ExportWindow` et absence de portail centralisé de divulgation sur `ExportPreviewWindow`.
- **Preuve / reproduction :** Lecture directe de `ExportWindow.cs:204-217`.
- **Impact utilisateur :** Rupture de la promesse UX/sécurité des dossiers chiffrés sur la majorité des parcours d’export et d’impression.
- **Correction recommandée :** Centraliser la confirmation de divulgation dans `ExportPreviewWindow` (avant écriture disque ou impression) et dans `HistoricalValuationWindow.Export_Click`.
- **Risques de la correction :** Nuls.
- **Complexité :** `S`
- **Tests nécessaires :** Tests WPF STA vérifiant qu’aucun fichier en clair n’est créé sans confirmation préalable sur un dossier protégé (PDF, CSV, XLSX, impression, `.fxproof.json`).
- **Priorité :** **Bloquant Beta 0.9.0**

#### `AUD-018` — Le client de mise à jour filtre en dur `prerelease: true` et ignorera définitivement `1.0.0 Stable`
- **Classification :** `BUG CONFIRMÉ` | **Gravité :** Élevée | **Confiance :** Élevée (prouvé à l’exécution — `BUG-8`)
- **Emplacement :** `src/Moneta.Updates/UpdateClient.cs:63`, `tests/Moneta.Tests/UpdateTests.cs:99`
- **Description :** `FindAlphaVersionAsync` filtre strictement `release.Prerelease == true` et ignore toute release GitHub marquée `prerelease: false`. Un utilisateur installé en `0.9.0 Beta` ne recevra jamais la notification ni le téléchargement de `1.0.0 Stable`. De plus, `moneta-update.json` ne comporte ni champ `channel`, ni date d’expiration (`expiresUtc`), ni mécanisme de révocation/version minimale contre les attaques par gel/rejeu de manifestes anciens.
- **Cause confirmée :** Choix initial Alpha non encore généralisé pour la transition Beta → Stable.
- **Preuve / reproduction :** `AuditProbe BUG-8` : `CheckAsync(0.9.0)` devant `v1.0.0` (`prerelease=false`) retourne `null`.
- **Impact utilisateur :** Tous les utilisateurs de la Beta 0.9.0 resteront bloqués sur la Beta lors de la sortie de la 1.0.0 Stable (obligation d’une mise à jour manuelle comme pour 0.7.1).
- **Correction recommandée :** Avant la sortie de `0.9.0 Beta`, accepter les releases stables (`prerelease: false`) en plus des préversions (ou introduire un canal explicite `stable` / `beta` dans le client et le manifeste v2 avec `channel` + `publishedUtc`/`minVersion`).
- **Risques de la correction :** Faibles ; conserver la compatibilité de lecture du manifeste `format: 1` pour les clients existants.
- **Complexité :** `S`
- **Tests nécessaires :** Tests `UpdateClient` pour `0.8.1 → 0.9.0` (préversion), `0.9.0 → 1.0.0` (stable `prerelease: false`), et préférence de la version la plus récente sans régression.
- **Priorité :** **Bloquant Beta 0.9.0**

#### `AUD-019` — Bug fuseau horaire UTC dans `HistoricalValuation.ValidateDate` (échecs quotidiens en Europe/Asie)
- **Classification :** `BUG CONFIRMÉ` | **Gravité :** Élevée | **Confiance :** Élevée (vérifié dans le code)
- **Emplacement :** `src/Moneta.Core/HistoricalRateResolver.cs:73,217-225`
- **Description :** Ligne 73 autorise les demandes de valorisation pour `today` en **heure locale**, mais `ValidateDate` (`:223`) rejette toute publication où `effective < date && DateOnly.FromDateTime(retrieved.UtcDateTime) < date` en **date UTC**. Entre 00h00 et 02h00 à Paris (UTC+2), 00h00–03h00 à Minsk/Moscou (UTC+3) ou 00h00–09h00 à Tokyo (UTC+9), toutes les valorisations du jour via `Inforeuro`/`CNBM` (29 j/mois) ou `CBR`/`CNB`/`CBA`/`CBAR` (week-ends/jours fériés) échouent avec `RateFailure.InvalidResponse`.
- **Cause confirmée :** Mélange date locale (entrée) vs date UTC (validation).
- **Preuve / reproduction :** Lecture directe de `HistoricalRateResolver.cs:73` et `:223`.
- **Impact utilisateur :** Valorisations historiques, rapports et patrimoine en échec systématique tôt le matin pour tous les utilisateurs en UTC+1..UTC+14.
- **Correction recommandée :** Tolérer le décalage UTC±14 (`DateOnly.FromDateTime(retrieved.UtcDateTime) < date.AddDays(-1)`), comme déjà fait dans `MonetaFile.ReconciliationWrites.cs:104`, tout en interdisant `effective > date`.
- **Risques de la correction :** Faibles (ne permet pas d’accepter une date d’effet future).
- **Complexité :** `XS`
- **Tests nécessaires :** Test avec `FakeTimeProvider` simulant `2026-04-11 00:30 UTC+2` (`2026-04-10T22:30Z`) sur fournisseur `CBR` (week-end) et `Inforeuro`.
- **Priorité :** **Bloquant Beta 0.9.0**

#### `AUD-020` — Saisie impossible des montants courants `1.000`–`999.999` pour les 7 devises ISO à 3 décimales (`KWD`, `TND`, `BHD`, etc.)
- **Classification :** `BUG CONFIRMÉ` | **Gravité :** Élevée | **Confiance :** Élevée (prouvé à l’exécution — `BUG-15`)
- **Emplacement :** `src/Moneta.Core/MoneyInput.cs:21-22,95-97`
- **Description :** `ReadParts` rejette systématiquement tout montant composé de 1–3 chiffres + `.` ou `,` + 3 chiffres (`Money.AmbiguousInput`) sans tenir compte de `currency.DecimalPlaces`. Même `FormatForEdit` a dû ajouter un faux 4e zéro (`1.2350`) pour contourner son propre parseur.
- **Cause confirmée :** Heuristique anti-ambiguïté de séparateur de milliers appliquée aveuglément aux devises à 3 décimales.
- **Preuve / reproduction :** `AuditProbe BUG-15` : `1.235` KWD (`en-US`) et `250,375` KWD (`fr-FR`) tous deux rejetés.
- **Impact utilisateur :** Les utilisateurs de `BHD`, `IQD`, `JOD`, `KWD`, `LYD`, `OMR`, `TND` ne peuvent pas saisir des montants ordinaires sans ajouter un quatrième chiffre zéro contre-intuitif.
- **Correction recommandée :** Lorsque `currency.DecimalPlaces == 3` et que le séparateur utilisé correspond au `NumberDecimalSeparator` de la culture active (sans ambiguïté de groupement), interpréter les 3 chiffres comme partie décimale.
- **Risques de la correction :** Faibles (conserver le rejet d’ambiguïté pour les devises à 0 ou 2 décimales).
- **Complexité :** `XS`
- **Tests nécessaires :** Tests de saisie et d’édition `MoneyInput` sur `KWD`/`TND` (`1.235`, `250,375`, `0.500`, `1 250,375`) et non-régression sur `EUR`/`JPY`.
- **Priorité :** **Bloquant Beta 0.9.0**

#### `AUD-021` — Amplification mémoire `6,34×` lors d’un `SaveProtected` et incompatibilité de l’architecture de stockage avec le contrat 1.0.0
- **Classification :** `DETTE TECHNIQUE` / `BUG CONFIRMÉ` (scalabilité & continuité sauvegardes) | **Gravité :** Élevée | **Confiance :** Élevée (prouvé à l’exécution — `BENCH-4`)
- **Emplacement :** `src/Moneta.Infrastructure/Storage/MonetaFile.Protection.cs:190-275`, `src/Moneta.Infrastructure/Storage/ProtectedBackups.cs:19,79,89`, `src/Moneta.Infrastructure/Storage/MonetaBackup.cs:135-166`, `src/Moneta.Infrastructure/Storage/ProtectedEnvelope.cs:76,88`
- **Description :** Quatre faiblesses structurelles bloquant le contrat de durabilité 1.0.0 :
  1. **Pic RAM `6,34×`** : `SaveProtected` conserve simultanément jusqu’à 7–8 images (base active + clone `next` + buffer natif `sqlite3_serialize` + `image[]` + `envelope.Bytes` + `disk.Bytes` + `plain[]` + base `verified`) et appelle `ReadValidated` 3 fois. Mesuré sur `48,96 Mio` : **`+310,4 Mio` (`6,34×`)**. Extrapolation à 256 Mio : ~1,62–2,0 Gio → risque OOM sur Windows 11 8 Gio RAM.
  2. **Rupture d’historique des sauvegardes protégées** : `BackupGroup = SHA256(Key.Salt)` change à chaque `ChangePassword`, `MigrateProtectedCopy` ou `RestoreProtected`, rendant toutes les sauvegardes antérieures invisibles et non gérées (incompatible avec la rétention 30 jours avant migration de la 1.0.0).
  3. **Migrations uniquement sur copie** : aucune machine à états ni journal de reprise pour la migration transparente au chemin d’origine (avec préservation du nom/emplacement, bascule atomique et reprise déterministe après coupure).
  4. **Rigidité du format** : `ProtectedEnvelope.Inspect` renvoie `Invalid` (et non `FutureProtected`) si un futur profil Argon2id utilise `version=1, profile=2` ; `MonetaFile.Schema` impose une liste blanche DDL stricte empêchant toute extension additive rétro-lisible.
- **Cause confirmée :** Conception initiale « tout-en-mémoire / migration sur copie » de la phase Alpha.
- **Preuve / reproduction :** `AuditProbe BENCH-4` (`48,96 Mio → +310,4 Mio = 6,34×`) + lecture directe de `ProtectedBackups.cs:19`, `MonetaFile.Protection.cs:190-275`, `ProtectedEnvelope.cs:88`.
- **Impact utilisateur :** Lenteurs et risque de crash mémoire sur gros dossiers protégés ; multiplication manuelle de fichiers migrés ; perte de visibilité des sauvegardes après changement de mot de passe ou migration.
- **Correction recommandée :** Voir l’analyse détaillée en **Section 7** (réduction du pic RAM à ≤ 2,5× via chiffrement/vérification en flux et libération anticipée des buffers, découplage de l’identifiant logique de famille de sauvegarde du sel PBKDF2 ou registre authentifié, et conception dédiée de la migration atomique sur place + rétention 30 jours avant 1.0.0).
- **Risques de la correction :** Élevés (touche le cœur de persistance et de reprise sur panne — à isoler dans une mission dédiée avec `SecurityLab crash`).
- **Complexité :** `XL` (divisée en 2 jalons : réduction RAM/validation en Beta 0.9.0, migration sur place + rétention 30 j en 0.9.x pré-1.0.0)
- **Tests nécessaires :** Qualification `SecurityLab crash`, tests 256 Mio sous contrainte mémoire 8 Gio, migration interrompue à chaque étape, continuité d’historique après rotation/migration.
- **Priorité :** Réduction RAM & validation : **Bloquant Beta 0.9.0** · Migration atomique sur place & rétention 30 j : **Bloquant 1.0.0**

#### `AUD-022` — Défauts multiples dans le simulateur de crédit (`ConstantPrincipal` + `ReduceTerm`, frais initiaux à `idx=0`, dérive des fins de mois)
- **Classification :** `BUG CONFIRMÉ` | **Gravité :** Élevée | **Confiance :** Élevée (prouvé à l’exécution — `BUG-7` & vérifié dans le code)
- **Emplacement :** `src/Moneta.Core/LoanCalculator.cs:183-195,238-285,306-313,421-443,465,487,505`
- **Description :** (1) `CompareEarlyRepayment` en mode `ConstantPrincipal` + `ReduceTerm` recalcule `newConstantPrincipal = newBalance / remainingPeriods`, réduisant la mensualité au lieu de la durée (`120` lignes au lieu de raccourcir) ; (2) à `AfterInstallment == 0`, `FeesMinor` est inclus dans `TotalFees`/`TotalCost` mais omis de `TotalPaid` et de la ligne 1 ; (3) boucle plafonnée silencieusement à 600 périodes sans ajustement final (capital restant perdu) ; (4) `BuildSchedulePlans` ancre la `ScheduleRule` sur `rows[startIdx].Date` avec `EndOfMonth: false` : un prêt démarrant un 31 janvier dérive définitivement au 28 de chaque mois pour toute la durée du crédit.
- **Cause confirmée :** Erreurs de formules dans `CompareEarlyRepayment` et de construction de `ScheduleRule` dans `LoanIntegration`.
- **Preuve / reproduction :** `AuditProbe BUG-7` (`ConstantPrincipal ReduceTerm vs ReducePayment identical? True`, `idx=0 Diff=500,00`) + lecture de `LoanCalculator.cs:421-443`.
- **Impact utilisateur :** Simulations de rachat/remboursement anticipé fausses et échéances bancaires générées décalées de 2–3 jours chaque mois.
- **Correction recommandée :** Conserver `before.Rows[idx].Principal` pour `ConstantPrincipal` + `ReduceTerm` ; inclure `fees` dans `TotalPaid`/ligne 1 à `idx=0` ; ajouter un solde final si `rem > 0` après 600 périodes ; activer `EndOfMonth` ou ancrer `SchedulePlan` sur `terms.StartDate` avec `Cursor = startIdx + 1`.
- **Risques de la correction :** Faibles.
- **Complexité :** `S`
- **Tests nécessaires :** Tests de conservation (`InitialPrincipal + TotalCost == TotalPaid`, `Sum(Principal) == InitialPrincipal`), test `ConstantPrincipal` + `ReduceTerm`, et test `StartDate = 2026-01-31`.
- **Priorité :** **Bloquant Beta 0.9.0**

#### `AUD-023` — Suppression de compte vide lié à un portefeuille d’investissement ou à un prêt casse `Ctrl+S` (et devise de prêt non validée)
- **Classification :** `BUG CONFIRMÉ` | **Gravité :** Élevée | **Confiance :** Élevée (prouvé à l’exécution — `BUG-4` & `BUG-5`)
- **Emplacement :** `src/Moneta.Core/AccountHistory.cs:11-29`, `src/Moneta.Core/Presentation/MainViewModel.Accounts.cs:74-88`, `src/Moneta.Infrastructure/Storage/MonetaFile.Accounts.cs:90-128`, `src/Moneta.Core/LoanCalculator.cs:60-67,405-409`, `src/Moneta.Core/CategorizationRules.cs:67-80`
- **Description :** `AccountUsage` (`DescribeAccount`) et `ValidateAccountChanges` (changement de devise) n’inspectent ni `Investments.Portfolios`, ni `Loans`, ni `CategoryRules`. L’UI autorise la suppression en mémoire d’un compte espèces de portefeuille ou d’un compte d’emprunt vide, puis `Ctrl+S` échoue. En outre, `LoanTerms.Validate` et `BuildSchedulePlans` ne vérifient pas que la devise des comptes liés égale `LoanTerms.CurrencyCode` (risque de 100× sur prêt USD relié à des comptes JPY).
- **Cause confirmée :** Nouvelles entités M40/M47 non ajoutées aux garde-fous d’intégrité des comptes.
- **Preuve / reproduction :** `AuditProbe BUG-4` et `BUG-5` (`DeletionBlocker = <null>` puis échec `Ctrl+S` en `DocumentError.InvalidData`).
- **Impact utilisateur :** Blocage de sauvegarde après suppression d’un compte pourtant autorisée par l’UI, et incohérence possible de devise sur les échéances de crédit.
- **Correction recommandée :** Étendre `AccountUsage` et `ValidateAccountChanges` à `Investments.Portfolios`, `Loans` et `CategoryRules` ; valider `account.Currency.Code == terms.CurrencyCode` dans `LoanTerms.Validate` et `BuildSchedulePlans`.
- **Risques de la correction :** Faibles.
- **Complexité :** `S`
- **Tests nécessaires :** Tests de blocage de suppression et de changement de devise pour comptes liés à portefeuille/prêt/règle, et rejet d’un prêt relié à un compte d’une autre devise.
- **Priorité :** **Bloquant Beta 0.9.0**

#### `AUD-024` — Numérotation automatique des chèques inopérante sur les dossiers protégés (`SessionLedgerProxy` sans `ICheckNumberSource`)
- **Classification :** `BUG CONFIRMÉ` | **Gravité :** Élevée | **Confiance :** Élevée (prouvé à l’exécution — `BUG-11`)
- **Emplacement :** `src/Moneta.App/DocumentWorkspace.cs:1094-1097`, `src/Moneta.Infrastructure/Storage/MonetaFile.References.cs:7,36-45`
- **Description :** `SessionLedgerProxy` n’implémente pas `ICheckNumberSource`. Sur un dossier protégé rouvert, `NextCheckNumber` et `IsCheckNumberUsed` ignorent tous les chèques déjà enregistrés en base et reproposent des numéros déjà utilisés. Par ailleurs, le préfiltre SQL `LIKE 'no %'` rate `"no123"` et `" n° 123"`, et les exports CSV/XLSX/QIF/OFX n’inspectent que `Details` et non `Label`.
- **Cause confirmée :** Omission d’implémentation d’interface sur le proxy protégé.
- **Preuve / reproduction :** `AuditProbe BUG-11` : après enregistrement et réouverture d’un dossier protégé contenant le chèque `1001`, `NextCheckNumber(1001)` propose `1001` et `IsCheckNumberUsed(1001)` renvoie `False`.
- **Impact utilisateur :** Proposition de numéros de chèques en double sur tous les dossiers protégés.
- **Correction recommandée :** Implémenter `ICheckNumberSource` sur `SessionLedgerProxy`, élargir le préfiltre SQL et inspecter `Label` + `Details` dans les exports.
- **Risques de la correction :** Nuls.
- **Complexité :** `XS`
- **Tests nécessaires :** Test de numérotation de chèques sur dossier protégé après fermeture/réouverture + tests `no123` et exports QIF/OFX.
- **Priorité :** **Bloquant Beta 0.9.0**

#### `AUD-025` — Raccourci clavier `F10` (« Charger un tiers ») totalement inopérant en WPF
- **Classification :** `BUG CONFIRMÉ` | **Gravité :** Élevée | **Confiance :** Élevée (vérifié dans le code)
- **Emplacement :** `src/Moneta.App/MainWindow.History.cs:15`
- **Description :** `DraftHistory_PreviewKeyDown` teste `e.Key switch { Key.F10 => "LoadPayee", ... }`. Or sous WPF, `F10` est une touche système reçue dans `e.Key == Key.System` avec `e.SystemKey == Key.F10` (comme géré correctement ailleurs dans `ReferenceComboBox.cs:138`).
- **Cause confirmée :** Oubli de `e.Key == Key.System ? e.SystemKey : e.Key`.
- **Preuve / reproduction :** Lecture directe de `MainWindow.History.cs:15`.
- **Impact utilisateur :** Fonctionnalité pourtant mise en avant dans `README` et les menus totalement inaccessible au clavier (`F10` active la barre de menus Windows).
- **Correction recommandée :** Extraire `var key = e.Key == Key.System ? e.SystemKey : e.Key;` avant le `switch`.
- **Risques de la correction :** Faibles (l’accès menu reste disponible via `Alt`).
- **Complexité :** `XS`
- **Tests nécessaires :** Test WPF STA envoyant un `KeyEventArgs` avec `Key.System`/`Key.F10`.
- **Priorité :** **Bloquant Beta 0.9.0**

#### `AUD-026` — Contrôles `ListBox` illisibles en mode sombre (blanc sur blanc et noir sur fond sombre)
- **Classification :** `BUG CONFIRMÉ` | **Gravité :** Élevée | **Confiance :** Élevée (vérifié dans le code)
- **Emplacement :** `src/Moneta.App/Themes/Controls.xaml`, `src/Moneta.App/BankImportWindow.xaml:85,105`, `src/Moneta.App/PromptWindow.cs:12`, `src/Moneta.App/AdvancedWindow.cs:54-60`
- **Description :** `Controls.xaml` ne définit aucun `<Style TargetType="ListBox">` implicite : les `ListBox` de `BankImportWindow` (`ReferenceRules`, `SourceAccounts`) et `PromptWindow` affichent un fond blanc Windows Aero avec le texte `#F0F7FA` du thème sombre (**blanc sur blanc**). De plus, `AdvancedWindow.StyleList` force `Brushes.Black` au survol/sélection (**noir sur sarcelle foncé**).
- **Cause confirmée :** Style `FinancialScopeList` keyed au lieu d’implicite et `Brushes.Black` codé en dur.
- **Preuve / reproduction :** Lecture directe de `BankImportWindow.xaml:85,105` et `AdvancedWindow.cs:59`.
- **Impact utilisateur :** L’import bancaire multicomptes, les règles de correspondance et plusieurs boîtes de sélection sont illisibles en thème sombre.
- **Correction recommandée :** Définir un style implicite `TargetType="ListBox"` dans `Controls.xaml` utilisant les brosses du thème et remplacer `Brushes.Black` par `DynamicResource TextPrimaryBrush` dans `AdvancedWindow.cs`.
- **Risques de la correction :** Nuls.
- **Complexité :** `XS`
- **Tests nécessaires :** Contrôle de contraste automatique Light/Dark dans le banc WPF sur `BankImportWindow`, `PromptWindow` et `AdvancedWindow`.
- **Priorité :** **Bloquant Beta 0.9.0**

#### `AUD-027` — Défauts majeurs de prévisions de trésorerie (`ForecastScenarios` / `ReportForecast`) et d’objectifs de revenus (`IncomeTarget`)
- **Classification :** `BUG CONFIRMÉ` | **Gravité :** Élevée | **Confiance :** Élevée (prouvé à l’exécution — `BUG-14` & vérifié dans le code)
- **Emplacement :** `src/Moneta.Core/ForecastScenarios.cs:110-121,171-205,306-336`, `src/Moneta.Core/ReportForecast.cs:48-65`, `src/Moneta.Core/BudgetAdvanced.cs:336-341`
- **Description :** Quatre défauts financiers convergents :
  1. `CashFlowProjectionEngine.Project` inclut des budgets personnalisés **déjà expirés** (rabattus sur `startDate`) ou **futurs hors horizon** (rabattus sur `endDate`) et facture 100 % des budgets mensuels sur des mois de début/fin partiels.
  2. `ReportForecast` marque `Transfer` (puis `CashFlowProjectionEngine` ignore) tout virement programmé **même lorsque seule une jambe appartient aux comptes sélectionnés** (ex. remboursements de capital d’emprunt générés en virement vers un compte dette exclu !) ou entre deux devises différentes.
  3. En mode `NativeOnly` multidevise, `IsDeficit` et `FirstDeficitDate` restent toujours faux/nuls même en cas de découvert massif sur une devise ; un budget multicomptes `{A,B}` est compté à 100 % sur `{A}` ; `MissingCurrencies` s’arrête à la première devise manquante.
  4. `IncomeTarget` renvoie `IncomeShortfall` dès le jour 1 du mois tant que `netActual < planned` (prouvé par `BUG-14`).
- **Cause confirmée :** Bornage sur le mois civil au lieu de `[startDate, endDate]`, absence de distinction entre virement intra-périmètre et virement sortant/entrant, et condition `percent < 100m` toujours vraie dans `IncomeTarget`.
- **Preuve / reproduction :** `AuditProbe BUG-14` + lecture de `ForecastScenarios.cs:176-205`, `ReportForecast.cs:48-65`.
- **Impact utilisateur :** Prévisions de trésorerie fausses (déficits fantômes ou manqués) et fausses alertes d’objectif de revenus dès le début du mois.
- **Correction recommandée :** Borner `overlapStart`/`overlapEnd` à `[startDate, endDate]` avec prorata ; traiter les virements franchissant la frontière de portée comme flux sortants/entrants réels ; évaluer les déficits par devise en `NativeOnly` ; déclencher `IncomeShortfall` uniquement après `plan.End` ou en retard par rapport à l’avancement calendaire.
- **Risques de la correction :** Moyens (bien ajuster les tests de prévision existants).
- **Complexité :** `M`
- **Tests nécessaires :** Suite complète sur budgets hors horizon, mois partiels, virements sortants/prêts sur périmètre mono-compte, `NativeOnly` négatif et `IncomeTarget` à J+1 / mi-mois / fin de période.
- **Priorité :** **Bloquant Beta 0.9.0**

#### `AUD-028` — Dégradation linguistique sévère en anglais (`Strings.en-US.resx`), fuites de français (`L.Diagnostic`) et erreur `SystemRegionalFormat` (`L.cs`)
- **Classification :** `BUG CONFIRMÉ` | **Gravité :** Élevée | **Confiance :** Élevée (vérifié dans le code et visible sur captures 0.8.1)
- **Emplacement :** `src/Moneta.Localization/L.cs:96-103,152,243,350-357`, `src/Moneta.Localization/Resources/Strings.en-US.resx`, `Strings.{ja,zh-Hans,ru,it,tr}.resx`, `src/Moneta.App/AttachmentDrafts.cs:104`, `src/Moneta.App/MainWindow.xaml:836,916`
- **Description :**
  1. `L.cs:152,243` utilise `CultureInfo.InstalledUICulture` au lieu de `CurrentCulture`/`CurrentUICulture` capturés au démarrage : un utilisateur en France sur Windows anglais obtient le format US (`MM/dd/yyyy`) lorsqu’il choisit « Système ».
  2. **74+ contresens graves dans `Strings.en-US.resx`**, directement visibles sur les écrans principaux (confirmés sur nos captures 0.8.1) : `"Sour-category"`, `"Debity"`, `"Fair amount"`, `"Sense"`, `"Mount"`/`"Descending"` (monter/descendre un compte), `"The guy"`, `"The source of the lessons is unknown"`, `"close-up transaction"`, `"Toggle the score"`, `"Depoint"`, `"not registered"` (non enregistré), `"Readings"` (relevés).
  3. `L.Diagnostic` échoue sur toutes les exceptions formatées via `L.FormatCanonical(...)` (fuites de français brut dans les 14 autres langues) ; chaînes françaises codées en dur (`MainWindow.xaml:836,916`, `"NP/P/R"`, `Controls.xaml:470,740`, `MainWindow.Transfers.cs:40`, `MainViewModel.Reports.cs:40`) ; `AttachmentDrafts.FormatBytes` utilise `CultureInfo.CurrentCulture` (virgules françaises dans l’UI anglaise sur `SecurityCenterWindow`) ; indices `(jj/mm/aaaa)` codés en dur contredisant le format régional ; défauts ciblés en `ja`/`zh-Hans`/`ru`/`it`/`tr`.
- **Cause confirmée :** Traduction automatique non relue pour `en-US` et incohérences d’usage entre `L.Culture`, `L.FormatCulture` et `CurrentCulture`.
- **Preuve / reproduction :** Captures réelles `02-Transaction-en-US-Dark.png`, `03-Transfer-en-US-Dark.png`, `04-SecurityCenter-en-US-Dark.png`, `06-Search-en-US-Dark.png` + lecture de `L.cs`.
- **Impact utilisateur :** Crédibilité fortement atteinte auprès des utilisateurs anglophones et internationaux (une app financière affichant « Sour-category / Debity / Fair amount » n’inspire pas confiance).
- **Correction recommandée :** Corriger `L.cs` (`OriginalCurrentCulture`/`OriginalCurrentUICulture`) et `AttachmentDrafts.FormatBytes` (`L.FormatCulture`) ; supprimer les chaînes françaises en dur ; mener une relecture native complète de `Strings.en-US.resx` (priorité Beta) et corriger les défauts identifiés en `de`/`ja`/`zh-Hans`/`ru`/`it`/`tr` ; remplacer `L.Diagnostic` reverse-lookup par des exceptions porteuses de clé/arguments.
- **Risques de la correction :** Faibles (vérifier la longueur des libellés et la parité des placeholders dans `L.ValidateAllResources`).
- **Complexité :** `M`
- **Tests nécessaires :** Tests de détection culture système, test `FormatBytes` en `en-US` sur machine `fr-FR`, renforcement de `L.ValidateAllResources` (ensemble exact des indices `{0}..{k}` et spécificateurs de format), revue visuelle FR/EN/DE.
- **Priorité :** **Bloquant Beta 0.9.0** (`L.cs`, `en-US`, chaînes codées en dur, `FormatBytes`) · **Bloquant 1.0.0** (relecture native des 13 autres langues)

#### `AUD-029` — Crashs `ObjectDisposedException`, `ArgumentException`, `NullReferenceException` et `async void` non gardés dans l’UI
- **Classification :** `BUG CONFIRMÉ` | **Gravité :** Élevée | **Confiance :** Élevée (vérifié dans le code)
- **Emplacement :** `RatesWindow.xaml.cs:35-40,112,169`, `RateSourcesWindow.xaml.cs:41-47,256`, `ReportsWindow.xaml.cs:136,148,316,687,742,769,837,859,957`, et 15+ gestionnaires `async void` (`MainWindow*.cs`, `LedgerSearchWindow.xaml.cs:729`, `InvestmentsWindow.xaml.cs:352`, `SettingsWindow.xaml.cs:162`, etc.)
- **Description :** (1) `RatesWindow` et `RateSourcesWindow` disposent `_lifetime` immédiatement dans `Closed`, provoquant `ObjectDisposedException` dans les callbacks `Dispatcher.BeginInvoke` ou continuations `async void` en cours ; (2) `ReportsWindow` appelle `ReadMonth`/`ReadCriteria` sans `try/catch` (crash sur saisie invalide), `.Single(c => c.Code == group.Key)` sur `Saved.Currencies` (crash sur devise de brouillon non encore enregistrée), et `Saved!` dans `_categoryRefreshTimer.Tick` (NRE sur fermeture/verrouillage) ; (3) plus de 20 `async void` laissent remonter des erreurs I/O/SQLite/réseau vers le crash global.
- **Cause confirmée :** Gestion incomplète du cycle de vie asynchrone et des entrées utilisateur dans le code-behind WPF.
- **Preuve / reproduction :** Inspection directe de chaque fichier et ligne cités.
- **Impact utilisateur :** Crashs évitables sur fermeture rapide de fenêtres, saisie de date invalide ou erreur réseau/disque transitoire.
- **Correction recommandée :** Utiliser un booléen `_closed` avant accès à `_lifetime` ; encapsuler la lecture d’entrées de `ReportsWindow`, utiliser `_model.ResolveCurrency` et arrêter `_categoryRefreshTimer` au close/lock ; introduire un helper commun `RunSafeAsync`.
- **Risques de la correction :** Nuls.
- **Complexité :** `M`
- **Tests nécessaires :** Tests WPF STA de fermeture pendant tâche en cours, saisie date malformée dans `ReportsWindow`, devise non persistée dans un budget brouillon.
- **Priorité :** **Bloquant Beta 0.9.0**

#### `AUD-030` — Une seule cotation exotique pré-introduction rejette tout le lot multidevise officiel (`Inforeuro` / `Fed H.10`)
- **Classification :** `BUG CONFIRMÉ` | **Gravité :** Élevée | **Confiance :** Élevée (vérifié dans le code)
- **Emplacement :** `src/Moneta.Core/RateRules.cs:59-64`, `src/Moneta.Infrastructure/ExchangeRates/OfficialRateParsers.International.cs:87,664`
- **Description :** `RateRules.Validate` rejette l’ensemble du `OfficialRateSet` (20 à 150 devises) si une seule cotation a `effective < CurrencyHistory.GetIntroductionDate(code)`. `ParseInforeuro` fixe `effective` au 1er du mois : tout mois d’introduction en cours de mois (`XCG` 2025-03-31, `ZWG` 2024-06-25, `VES` 2018-08-20…) invalide les ~150 devises du mois entier ! De même, `ParseFed` mappe inconditionnellement `RXI_N.B.VES` vers `VES` avant le 20/08/2018, rejetant les 23 devises Fed H.10.
- **Cause confirmée :** Politique fail-whole-batch appliquée sur la date d’introduction au lieu d’un filtrage par devise au parsing (alors que `HistoricalRateResolver` contrôle déjà la date d’introduction par paire demandée).
- **Preuve / reproduction :** Lecture directe de `RateRules.cs:59-64` et `OfficialRateParsers.International.cs:87,664`.
- **Impact utilisateur :** Perte totale des taux historiques officiels sur toutes les devises majeures (EUR, USD, GBP, JPY…) pour les périodes concernées.
- **Correction recommandée :** Ignorer les cotations individuelles antérieures à `CurrencyHistory.GetIntroductionDate` dans les parseurs multi-devises (et conditionner le mapping `VES` de `ParseFed` à `requested >= 2018-08-20`).
- **Risques de la correction :** Nuls (`HistoricalRateResolver` continue de refuser toute valorisation d’une devise avant sa date d’introduction).
- **Complexité :** `XS`
- **Tests nécessaires :** Tests de parsing Inforeuro 2025-03 (`XCG`) / 2024-06 (`ZWG`) et Fed H.10 pré-2018-08-20.
- **Priorité :** **Bloquant Beta 0.9.0**

#### `AUD-031` — Races de concurrence dans `ProtectedSession.CheckInactivity`, `DocumentWorkspace._pendingAttachments` et mutation non-UI de `Model`
- **Classification :** `BUG CONFIRMÉ` | **Gravité :** Élevée | **Confiance :** Élevée (vérifié dans le code)
- **Emplacement :** `src/Moneta.Infrastructure/Storage/ProtectedSession.cs:106,206-255`, `src/Moneta.App/DocumentWorkspace.cs:217-224,756,798,851-857,889,976`
- **Description :** (1) `CheckInactivity` mesure le délai hors verrou, puis acquiert `sync` sans revérifier le temps écoulé : un `Unlock()` concurrent peut être immédiatement re-verrouillé ; (2) `HandleSessionInvalidated` → `ClearViewStateAfterLock` mute `Model` (`DiscardDraftHistory`, `PropertyChanged -=`) depuis un thread ThreadPool ; (3) `GetAttachmentCapacity` et `CopyAttachmentTo` parcourent `_pendingAttachments` hors `lock (_stateSync)` pendant qu’une sauvegarde asynchrone le vide ; (4) `CaptureAndStageDraftOnDispatcher` prend `ProtectedSession.sync` sur le thread UI (gel pendant un `SaveProtected` de 17 s).
- **Cause confirmée :** Frontières de thread/verrou incomplètement isolées entre `ProtectedSession`, `DocumentWorkspace` et WPF.
- **Preuve / reproduction :** Lecture directe des lignes citées.
- **Impact utilisateur :** Re-verrouillage intempestif après saisie du mot de passe, exceptions `InvalidOperationException` (« Collection was modified ») et gels UI.
- **Correction recommandée :** Revérifier `elapsed >= timeout` sous `lock (sync)` dans `CheckInactivity` ; protéger tout accès à `_pendingAttachments` sous `_stateSync` ; détacher/vider les objets liés au Dispatcher sur le Dispatcher ; ne jamais acquérir `ProtectedSession.sync` sur le thread UI.
- **Risques de la correction :** Moyens (tester avec `AUD-004` dans la même mission de concurrence).
- **Complexité :** `M`
- **Tests nécessaires :** Tests de concurrence `CheckInactivity` vs `Unlock`, `GetAttachmentCapacity` vs `SaveWithOutcome`, et vérification d’affinité thread UI.
- **Priorité :** **Bloquant Beta 0.9.0**

#### `AUD-032` — Goulots d’étranglement de stockage : `Save` ordinaire à 18,5 s (50k lignes), `ValidateTransaction` O(N×Catalogue), N+1 réconciliation, `OpenCommitted`
- **Classification :** `BUG CONFIRMÉ` (performance mesurée) / `DETTE TECHNIQUE` | **Gravité :** Élevée | **Confiance :** Élevée (prouvé à l’exécution — `BENCH-2` & `BENCH-3`)
- **Emplacement :** `MonetaFile.cs:141-143,206,232`, `MonetaFile.Ledger.cs:122`, `MonetaFile.ReconciliationValidation.cs:33-53`, `MonetaFile.Attachments.cs:54-75`, `MonetaFile.Protection.cs:40-46`, `ProtectedEnvelope.cs:76`
- **Description :**
  1. `MonetaFile.Open` exécute `ReadValidated` **2 fois** d’affilée (1× RO jeté + 1× RW) ; `SaveCore` exécute `ReadWithinTransaction` **2 fois** (avant et après écriture) ; `SaveProtected` **3 fois**. Mesuré sur 50k lignes + 16 Mio PJ (`BENCH-3`) : `Open = 13,38 s`, **`Save` d’une seule ligne = `18,52 s`** !
  2. `ReadLedgerMetadata` (`MonetaFile.Ledger.cs:122`) appelle `FinancialRules.ValidateTransaction(value, metadata)` **sans `TransactionCatalog`** (scans linéaires des comptes/devises/tiers/catégories/modes + allocation d’un `Dictionary` Extra par ligne !).
  3. `ValidateAndHashReconciliations` (`:33-53`) fait un `FindTransaction` SQL + désérialisation JSON **par écriture rapprochée** (100k–150k requêtes sur 50k lignes rapprochées).
  4. `OpenCommitted` (`file.Reader` protégé) recharge, hache, déchiffre et désérialise l’intégralité du fichier à chaque recherche/rapport/export (`BENCH-2` : `576 ms` et `48,9 Mio` alloués par recherche sur 22 Mio).
  5. `ProtectedEnvelope.Fingerprint` recalcule `SHA256.HashData(Bytes)` à chaque accès ; index SQLite absent sur `Attachments(transaction_id)` ; `ReadPage` fait 100 `FindTransaction` N+1 + double scan ; `SqliteRateCache` exécute `PRAGMA integrity_check` complet à chaque lecture FX.
- **Cause confirmée :** Sur-validation défensive redondante et absence d’index/mise en cache en mémoire sur des chemins critiques.
- **Preuve / reproduction :** `AuditProbe BENCH-2` et `BENCH-3`.
- **Impact utilisateur :** Expérience lente dès 10k–50k opérations avec pièces jointes (`Ctrl+S` de 18,5 s en ordinaire ; recherches lentes en protégé).
- **Correction recommandée :** Passer `TransactionCatalog` dans `ReadLedgerMetadata` ; supprimer la double validation RO/RW de `MonetaFile.Open` (un seul `ReadValidated` sur connexion RW) et la relecture pré-écriture de `SaveCore` lorsque `PRAGMA data_version` est inchangé (vérifié à l’intérieur de la transaction `BEGIN IMMEDIATE`) ; cacher `ProtectedEnvelope.Fingerprint` ; ajouter un index `Attachments(transaction_id)` ; réutiliser un instantané en lecture seule partagé en RAM pour `file.Reader` protégé ; remplacer le N+1 de `ValidateAndHashReconciliations` par un `JOIN`.
- **Risques de la correction :** Moyens (ne jamais affaiblir la détection d’altération externe : `PRAGMA data_version` doit être vérifié à l’intérieur de la transaction `IMMEDIATE`).
- **Complexité :** `L`
- **Tests nécessaires :** Benchmarks avant/après sur 50k lignes + 16 Mio PJ (objectif : `Open` < 3 s, `Save` ordinaire < 2 s, `Search` protégé < 100 ms) + non-régression complète des tests d’intégrité et d’écriture concurrente.
- **Priorité :** Gains rapides (`TransactionCatalog`, `Open` 1×, `Fingerprint` cache, index PJ, `OpenCommitted`) : **Recommandé Beta 0.9.0** · Optimisation complète `ReadWithinTransaction` & N+1 : **Bloquant 1.0.0**

---

### 6.3 Défauts MOYENS (15 entrées)

| ID | Classif. | Confiance | Emplacement | Résumé & Cause | Impact & Correction recommandée | Complexité / Priorité |
|---|---|---|---|---|---|---|
| `AUD-033` | `BUG CONFIRMÉ` | Élevée (code) | `src/Moneta.UpdateHost/Program.cs:27-38,96-100`, `MainWindow.Updates.cs:22,120-160`, `UpdateStage.cs` | **Résiduels M49B du mécanisme de mise à jour** : (1) `catch` lignes 34-38 peut lancer `setup.exe` si `stage.Ready` existe déjà alors que `Moneta.App` tient encore `AppMutex` ; (2) absence de `/SUPPRESSMSGBOXES` + `process.WaitForExit()` sans timeout peut bloquer `UpdateHost` indéfiniment ; (3) échec de `_workspace.Dispose` laisse `UpdateHost` orphelin jusqu’à 120 s ; (4) absence de contrôle `ReparsePoint` sur `StagingRoot` et de nettoyage des stages obsolètes. | Risque d’échec ou de blocage silencieux d’une mise à niveau. Ajouter `/SUPPRESSMSGBOXES`, un timeout borné (ex. 10 min), attendre la libération réelle du PID/mutex même en `catch`, vérifier `ReparsePoint` sur `StagingRoot`, et balayer les dossiers `Updates` > 7 jours au démarrage. | `S` · **Recommandé Beta 0.9.0** |
| `AUD-034` | `BUG CONFIRMÉ` | Élevée (code) | `src/Moneta.Infrastructure/Storage/MonetaFile.Memory.cs:84-95`, `PasswordStrength.cs:50-54`, `MainWindow.xaml.cs:306-315`, `PasswordDialog.xaml` | **Hygiène mémoire des secrets** : (1) buffer natif `sqlite3_serialize` libéré sans mise à zéro (jusqu’à 256 Mio en clair dans le tas natif) ; (2) `PasswordStrength` utilise `Array.Clear` au lieu de `CryptographicOperations.ZeroMemory` ; (3) champs révélation mot de passe sans `IsUndoEnabled="False"` ; (4) `New_Executed` laisse la chaîne mot de passe en mémoire si l’utilisateur annule le choix de chemin. | Exposition résiduelle en RAM/dump après verrouillage. Zéroter le pointeur natif `NativeMemory.Clear` avant `sqlite3_free`, utiliser `ZeroMemory`, ajouter `IsUndoEnabled="False"`, éviter de retenir le mot de passe avant le dialogue de chemin. | `S` · **Recommandé Beta 0.9.0** |
| `AUD-035` | `DETTE TECHNIQUE` / `BUG CONFIRMÉ` | Élevée (code) | `tools/Build-MonetaCandidate.ps1`, `tools/Get-MonetaBuildTools.ps1`, `packaging/Moneta.iss`, `.github/workflows/prepare-candidate.yml`, `src/Moneta.App/Moneta.App.csproj:5` | **Provenance, reproductibilité & installateur** : (1) `Build-MonetaCandidate.ps1` autorise un arbre Git sale (`v0.8.1` compile `66fc52d5` au lieu de `4fcc375`) et n’émet pas `PROVENANCE.json` ; (2) `Get-MonetaBuildTools.ps1` ne vérifie pas le SHA-256 d’`innosetup-6.7.4.exe` ; (3) `$requiredLicenseFiles` omet 9 notices (`Markdig`, `Open-XML-SDK`, `PDFsharp`, etc.) ; (4) `packaging/Moneta.iss` est uniquement en français (pour une app 15 langues) ; (5) dérive SDK (`10.0.100`/`401`/`405`), pas de `packages.lock.json`, pas de CI sur `push`/`pull_request`. | Traçabilité release fragile et installateur francophone imposé aux utilisateurs internationaux. Imposer un arbre Git propre (sauf flag `-AllowDirty` labo), enregistrer le commit dans `PROVENANCE.json`, épingler le SHA-256 d’Inno Setup, ajouter les langues Inno Setup, activer une CI `push`/`PR` et compléter `$requiredLicenseFiles`. | `M` · **Bloquant Beta 0.9.0** (arbre propre + SHA-256 + `VersionPrefix` + CI) / **Bloquant 1.0.0** (installateur multilingue + lockfiles) |
| `AUD-036` | `BUG CONFIRMÉ` | Élevée (code) | `src/Moneta.App/AttachmentDrafts.cs:166-226`, `src/Moneta.Infrastructure/Storage/MonetaFile.Schema.cs`, `MonetaFile.cs:135` | **Durcissement fichiers temporaires et fichiers `.moneta` malveillants** : (1) pièces jointes extraites temporairement sans `:Zone.Identifier` (`ZoneId=3`) ni attribut `NotContentIndexed`, et supprimées de `_owned` si un lecteur externe verrouille le fichier (fuite définitive sur disque) ; (2) un `.moneta` ordinaire malveillant peut provoquer des allocations JSON non bornées (`monthly_allocations`, `alert_thresholds`, `bank_coordinates`, nombre illimité de `FrozenReports` × 32 Mio) ; (3) `MonetaFile.Open` ordinaire ne rejette pas `FileAttributes.ReparsePoint` contrairement au mode protégé. | Risque DoS mémoire à l’ouverture d’un `.moneta` externe, indexation Windows Search des PJ extraites et résidus temporaires. Borner la taille des colonnes JSON et le nombre de `FrozenReports`, poser `NotContentIndexed` + `ZoneId=3`, conserver dans `_owned` en cas d’échec de suppression pour retry à la fermeture/démarrage. | `S` · **Recommandé Beta 0.9.0** |
| `AUD-037` | `BUG CONFIRMÉ` | Élevée (code) | `src/Moneta.App/BudgetEditorWindow.xaml.cs:209` | **Corruption des seuils d’alerte budgétaire en locales européennes** : `.Split([',', ';'])` découpe `85,5; 100` en `85`, `5`, `100` (5 %, 85 %, 100 %) dès que la virgule est le séparateur décimal. | Seuils d’alerte corrompus silencieusement en français/allemand/russe/etc. Séparer uniquement sur `;` (ou espaces) quand `NumberDecimalSeparator == ","`. | `XS` · **Bloquant Beta 0.9.0** |
| `AUD-038` | `BUG CONFIRMÉ` | Élevée (code) | `src/Moneta.Infrastructure/Imports/BankStatementReader.Ofx.cs:130-154`, `BankStatementReader.cs:74,166,173`, `BankStatementReader.Qif.cs:54,127` | **Rejets injustifiés de relevés bancaires réels (OFX/CSV/QIF)** : (1) OFX 1.x SGML plante sur toute balise feuille vide non fermée (`<CHECKNUM>\r\n<NAME>...`) ; (2) CSV rejette les nombres négatifs dans une colonne `Débit` séparée et les séparateurs de milliers (`1 234,56` / `1,234.56`) ; (3) QIF rejette les séparateurs de milliers et ignore `c`/`r` minuscules ; (4) ligne d’en-tête CSV malformée lève `MalformedLineException` non traduite. | Échecs d’import sur des exports bancaires français et internationaux très courants. Corriger le dépilement SGML OFX, autoriser `AllowThousands` + débits négatifs en colonne Débit dédiée, gérer `c`/`r` insensibles à la casse. | `M` · **Bloquant Beta 0.9.0** |
| `AUD-039` | `BUG CONFIRMÉ` | Élevée (code) | `src/Moneta.Infrastructure/Exports/PrintableContent.cs:190` | **Exports CSV et Excel des rapports perdent silencieusement les sous-catégories** : `Rows` (PDF) joint `Category / Subcategory` (`:181`), mais `TypedRows` (CSV/XLSX) n’émet que `line.Subject.Category`. | Perte de granularité comptable dans les exports analytiques tableur. Émettre `Category / Subcategory` (ou colonne dédiée) dans `TypedRows`. | `XS` · **Bloquant Beta 0.9.0** |
| `AUD-040` | `BUG CONFIRMÉ` | Élevée (code) | `src/Moneta.Core/InvestmentEngine.cs:293-305`, `src/Moneta.Core/Investments.cs:97-110`, `src/Moneta.Core/InvestmentValuation.cs:91,94-99` | **Investissements : divisions inverses FIFO, changement rétroactif de `CostMethod`, ventilation devises patrimoine** : (1) un reverse-split 1:2 sur 2 lots de 1 titre (`QuantityDecimals=0`) échoue en FIFO alors qu’il réussit en CMP ; (2) `CostMethod` n’est pas verrouillé sur un portefeuille ayant déjà des transactions (réécriture rétroactive silencieuse des plus-values réalisées) ; (3) `IncludeInNetWorthAsync` laisse `LatestCurrencyBreakdown` limité aux comptes bancaires et ne signale pas les cotations boursières périmées dans `UsesPriorQuote`. | Réécriture rétroactive involontaire des plus-values et exposition devises incomplète dans le patrimoine. Verrouiller `CostMethod` dès la première transaction (ou parcours explicite de recalcul), intégrer les investissements à `LatestCurrencyBreakdown` et signaler les cotations anciennes. | `M` · **Recommandé Beta 0.9.0** (`CostMethod` + breakdown) / **Bloquant 1.0.0** (reverse split inter-lots) |
| `AUD-041` | `BUG CONFIRMÉ` | Élevée (code) | `src/Moneta.Core/FinancialAnalytics.cs:21-39,53`, `src/Moneta.Core/FinancialReports.cs:274-283`, `src/Moneta.Core/CategorizationRules.cs:74-75` | **Défauts analytiques et règles ciblés** : (1) `PeriodRange.ForComparison(PreviousYear)` omet le **29 février** en comparant fév. 2025 vs fév. 2024 (et underflow près de l’an 0001) ; (2) `ExpenseDistribution` met `Eligible=0, Missing=0` dans le groupe `"others"`, masquant les conversions FX manquantes ; (3) `CategoryRule.Validate` accepte une `SubcategoryId` orpheline sans `CategoryId` qui bloque les règles suivantes sans rien appliquer. | Biais sur les comparaisons annuelles de février, indicateur `Complete` trompeur sur « Autres », et règles silencieusement inopérantes. Corriger les trois méthodes et ajouter des tests unitaires dédiés. | `S` · **Recommandé Beta 0.9.0** |
| `AUD-042` | `BUG CONFIRMÉ` | Élevée (code) | `src/Moneta.Core/ExtraFields.cs:32-50`, `FinancialCalculator.cs:180`, `MonetaFile.ExtraFields.cs:71-101` | **Formules de champs supplémentaires : valeurs historiques obsolètes et formules inexactes validées** : (1) modifier la formule d’un champ en usage laisse les anciennes écritures avec des valeurs périmées ; (2) `ValidateFormulas` court-circuite tout à `0m`, acceptant `{amount} / 3` ou `{amount} / 0` qui bloquent ensuite l’enregistrement de toute opération. | Incohérence silencieuse des champs calculés et blocage de saisie après création d’une formule non terminante. Détecter les diviseurs constants nuls/non terminants à la définition et bloquer/proposer un recalcul explicite lors d’un changement de formule. | `S` · **Recommandé Beta 0.9.0** |
| `AUD-043` | `BUG CONFIRMÉ` | Élevée (code) | `src/Moneta.App/WindowCaption.xaml.cs:111`, `WindowCommands.cs:8-73`, `CalculatorWindow.xaml:93`, `AdvancedWindow.cs:113,232`, `DocumentWorkspace.cs:71-77`, `SecurityCenterWindow.xaml.cs:105-109`, `ReportPlots.cs:49-61,270-274`, `NewDocumentWindow.xaml.cs:135,142` | **Défauts UI/DPI/clavier dans les fenêtres secondaires** : (1) menu système décalé en DPI 125–200 % (`PointToScreen` en pixels physiques vs DIPs) ; (2) `WindowCommands.Text` figé dans la langue de démarrage après changement de langue ; (3) touche décimale de `CalculatorWindow` insère `.` même en locale `,` (`Tag="."`) ; (4) `AdvancedWindow.Pick` lève `IndexOutOfRangeException` après Ctrl+Clic de désélection ; (5) `AutoLockMinutes` « Désactivé » = 24 h silencieusement et sa modification dans `SecurityCenterWindow` ne s’applique pas à la session ouverte ; (6) infobulle des graphiques figée au survol et chevauchement de légende à `origin + 120` ; (7) focus perdu en mode révélation de mot de passe ; (8) `MainWindow.xaml:261-280` commandes `Click=` actives quand verrouillé/vide ; (9) `BankImportWindow` supprime un profil sans confirmation ; (10) `ShowMarkingDates`/`PublishStatusChanges` effacent `LedgerRow.IsSplit`. | Friction quotidienne notable en DPI 125 %+ et comportements surprenants. Regrouper ces 10 corrections chirurgicales dans une mission de finition UI. | `M` · **Bloquant Beta 0.9.0** (1, 3, 4, 5, 8, 9, 10) / **Recommandé Beta 0.9.0** (2, 6, 7) |
| `AUD-044` | `BUG CONFIRMÉ` | Élevée (code) | `src/Moneta.App/MainWindow.xaml:360,370,425,427,438-446`, `LedgerSearchWindow.xaml` (capture `06-Search-en-US-Dark.png`), `TransactionWindow.xaml` (capture `02-Transaction-en-US-Dark.png`) | **Encombrement de menus morts, libellés tronqués et incohérences visuelles** : (1) 11 entrées `UnavailableMenuItem` dont **2 menus de premier niveau totalement vides** (`Plugins`, `Internet`) et 2 stubs obsolètes alors que les fonctions existent (`Calcul automatique des champs`, `Conversions de devises`) ; (2) commande dupliquée dans `Comptes` (`Registre de tous les comptes` / `Relevé multicomptes`) ; (3) `"Maximum signed amoun"` tronqué en anglais dans `LedgerSearchWindow` ; (4) 3 ComboBox surlignées simultanément dans `TransactionWindow` ; (5) `AutoLockMinutes` absent de `SettingsWindow` ; (6) sélecteur hérité `"Source RUB ↔ BYN"` permanent dans `ReportsWindow`. | Impression d’application inachevée pour des utilisateurs Beta externes. Masquer les menus vides `Plugins`/`Internet`, relier `Calcul automatique des champs` à `ExtraFieldsWindow`, dédupliquer `Comptes`, élargir les conteneurs de `LedgerSearchWindow` et retirer le surlignage multiple à l’ouverture. | `S` · **Recommandé Beta 0.9.0** |
| `AUD-045` | `BUG CONFIRMÉ` | Élevée (code) | `src/Moneta.App/DocumentWorkspace.cs:756,798`, `ReconciliationWindow.xaml.cs:81,122,313`, `AttachmentsWindow.xaml.cs:96,167,190`, `BankImportWindow.xaml.cs:294`, `InvestmentsWindow.xaml.cs:433`, `MainWindow.Columns.cs:40-41` | **E/S SQLite/fichiers synchrones sur le thread UI & fuites mineures** : lectures de pièces jointes (16 Mio + `Flush(true)`), rapprochement, staging d’import bancaire et `CashMatches` exécutés de façon synchrone sur le thread UI ; `DependencyPropertyDescriptor.AddValueChanged` (`MainWindow.Columns.cs:40`) jamais désabonné ; `CurrentRates._refresh` `SemaphoreSlim` jamais disposé. | Micro-gels « Ne répond pas » sur gros dossiers/PJ et fuite de descripteurs de colonnes. Passer les lectures lourdes en `Task.Run` et désabonner proprement dans `Closed`/`Dispose`. | `M` · **Recommandé Beta 0.9.0** |
| `AUD-046` | `BUG CONFIRMÉ` | Élevée (code) | `src/Moneta.Infrastructure/Storage/BackupLibrary.cs`, `MainWindow.Security.cs:530-610` | **Fiabilité sauvegardes & ergonomie changement de mot de passe** : (1) `ChangePassword` et `RemoveProtectionCopy` ferment le dossier actif avant même de vérifier l’ancien mot de passe ; (2) `BackupLibrary.Run` laisse un fichier temporaire orphelin en cas d’échec partiel ; `Rotate` n’ignore pas les horodatages futurs ; `RequestBackup(Manual)` est silencieusement ignoré si une sauvegarde auto est en cours. | Perte de contexte utilisateur sur simple faute de frappe du mot de passe et sauvegarde manuelle ignorée sans retour. Vérifier le mot de passe avant de fermer, nettoyer le staging en `finally`, mettre en file ou avertir si une sauvegarde est en cours. | `S` · **Recommandé Beta 0.9.0** |
| `AUD-047` | `RISQUE NON CONFIRMÉ` (Confidentialité) | Élevée (architecture) | `src/Moneta.App/MainWindow.Rates.cs`, `src/Moneta.Infrastructure/ExchangeRates/ProviderRateCache.cs` | **Fuite de métadonnées de devises via les requêtes FX automatiques au déverrouillage protégé** : l’actualisation automatique des cours interroge des banques centrales ciblées selon les devises du dossier protégé et crée des caches `exchange-rates-<id>.sqlite` en clair dans `%LOCALAPPDATA%\Moneta`. | Observabilité réseau/locale des devises détenues par un dossier protégé. Documenter clairement dans `THREAT_MODEL.md` et désactiver/demander confirmation avant tout appel réseau automatique sur dossier protégé si l’utilisateur active le mode confidentialité stricte. | `S` · **Bloquant 1.0.0** |

---

### 6.4 Défauts FAIBLES, risques non confirmés et dettes ciblées (8 entrées synthétisées)

| ID | Classif. | Gravité | Emplacement | Constat & Recommandation | Priorité |
|---|---|---|---|---|---|
| `AUD-048` | `BUG CONFIRMÉ` | Faible | `src/Moneta.App/TransactionEntry.cs:13` | `QuickEntry` génère le libellé par défaut avec `L.FormatCulture` (format régional) au lieu de `L.Culture` (langue UI). Passer `L.Culture`. | **Recommandé Beta 0.9.0** |
| `AUD-049` | `BUG CONFIRMÉ` | Faible | `src/Moneta.Core/Scheduling.cs:121`, `ReportCalendar.cs:23`, `InvestmentQuoteCsv.cs:12,42` | `ScheduleTerms.Method` autorise 120 car. contre 80 dans `FinancialRules` ; `ReportCalendarCell.Average` lève une erreur FX trompeuse si `MonthlyPeriods == 0` ; `InvestmentQuoteCsv` rejette le BOM UTF-8 (Excel) et le suffixe `'Z'` ISO-8601. | **Recommandé Beta 0.9.0** |
| `AUD-050` | `RISQUE NON CONFIRMÉ` | Moyenne | `src/Moneta.Core/Imports/BankImportPlanner.cs:84-88`, `BankImportReferenceMapping.cs:8`, `BankPerfectPlan.cs:116-117,260-273` | (1) Une opération bancaire importée puis supprimée par erreur ne peut jamais être réimportée (tombstone bloque l’UUID déterministe en `Certain`) ; (2) règles de correspondance dupliquées lèvent `ArgumentException` dans `.ToDictionary` ; (3) import BankPerfect V5 échoue sur collision de casse/espaces de tiers (`"Carrefour"` vs `"CARREFOUR"`). | **Bloquant 1.0.0** |
| `AUD-051` | `RISQUE NON CONFIRMÉ` | Moyenne | `src/Moneta.Core/ForecastScenarios.cs:93-95,255,325`, `CategorizationRules.cs:171-173`, `Scheduling.cs:167-174` | `ScenarioDefinition.ManualRatesToTarget` remplace au lieu de fusionner ; `ScenarioOneOff` ne valide pas `Amount >= 0` ; règle montant sans devise compare des unités mineures brutes (`10,00 EUR` == `1 000 JPY`) ; `AmountSchedule.Count` non vérifié face au nombre d’occurrences. | **Bloquant 1.0.0** |
| `AUD-052` | `AMÉLIORATION FONCTIONNELLE` | Moyenne | `src/Moneta.App/App.xaml.cs`, `SettingsStore.cs:74`, `NotesStore.cs:17`, `AttachmentDrafts.cs:164`, `ProviderRateCache.cs:14` | **Absence totale d’override de profil (`--profile-dir` / `MONETA_DATA_DIR`)** : tous les chemins utilisent `SHGetKnownFolderPath(LocalApplicationData)` (ignorant `$env:LOCALAPPDATA`) et `MainWindow` appelle `SweepStale()` au démarrage. Impossible d’exécuter des tests QA ou des profils isolés sans risquer de toucher le profil personnel. Ajouter `--profile-dir` (et mutex dédié par répertoire de profil). | **Bloquant Beta 0.9.0** |
| `AUD-053` | `AMÉLIORATION ERGONOMIQUE` | Faible | `src/Moneta.App/RulesWindow.xaml:49-57`, `BankImportWindow.xaml:85`, `ExtraFieldsWindow.cs` | 7 contrôles sans `AutomationProperties.Name` ; boutons `Modifier`/`Formule`/`Supprimer` actifs quand la liste d’Extra est vide (`Modifier` agit silencieusement comme `Nouveau`). | **Recommandé Beta 0.9.0** |
| `AUD-054` | `DETTE TECHNIQUE` | Faible | `tests/Moneta.Tests/{UpdateTests,LedgerBackupTests,PortfolioTests,Mission38RateProviderTests,Mission44AuditTests}.cs` | Tests fragiles couplés à `DateTime.Today` (risque minuit), `cmd.exe /c ping` avec timeout `200 ms`, `Task.Delay(40)` au lieu de barrières de synchronisation, et assertions françaises codées en dur (`"8,75 EUR"` dans `PortfolioTests`). | **Recommandé Beta 0.9.0** |
| `AUD-055` | `DETTE TECHNIQUE` | Faible | `src/Moneta.Core/LoanCalculator.cs:183-195`, `MonetaFile.ExtraFields.cs:63-64`, `docs/{FUNCTIONAL_PARITY,ARCHITECTURE,FILE_FORMATS,VERSION_0_9_0_HANDOFF}.md` | Code mort (bloc ballon inatteignable dans `LoanCalculator.Compute`, `json_extract($.ExtraValues)` toujours nul sur `OperationSnapshotV1`) et sections documentaires obsolètes (RIB, schémas 5–9, `3 156` clés). | **Bloquant 1.0.0** |

---

## 7. Architecture de stockage, contrat de durabilité 1.0.0 et évaluation objective de SQLCipher / Argon2id

### 7.1 L’architecture actuelle permet-elle de respecter le contrat 1.0.0 ?

**Réponse : Non, pas encore.** Pour tenir la promesse 1.0.0 (aucune recréation de dossier, migration transparente sur place, récupération déterministe après coupure, sauvegarde préalable vérifiée conservée ≥ 30 jours et jusqu’à disponibilité d’une sauvegarde indépendante au nouveau format, garanties identiques ordinaire/protégé), quatre briques manquent aujourd’hui :

1. **Machine à états de migration atomique sur place (journal de migration local)** :
   - Préparer la sauvegarde préalable vérifiée (`<nom>.avant-migration-v<N>.moneta` + certificat) **sur un emplacement protégé contre la rotation**, enregistrée dans un journal de rétention.
   - Migrer sur un fichier temporaire `.mig.tmp` sur le **même volume** (avec `Flush(true)` + relecture complète + vérification d’empreintes/comptes/soldes/relations).
   - Effectuer une bascule atomique en 2 temps sûre sur NTFS (avec fichier journal d’intention `.mig.state` écrit/flushé avant renommage, permettant une reprise déterministe au redémarrage en cas de coupure électrique entre le backup et la bascule).
2. **Politique de rétention 30 jours + double condition** : aujourd’hui inexistante ; en mode protégé, le changement de sel PBKDF2 à chaque migration (`AUD-021`) coupe même l’historique de la bibliothèque `versions-moneta/secure-<SHA256(salt)>`. Il faut un **identifiant de famille de sauvegarde stable** (ex. `HMAC(rootKey, "Moneta/backup-family/v1")` ou `BackupFamilyId` dérivé / migré sans exposer `DocumentId` en clair) afin de relier les sauvegardes pré- et post-migration, et ne permettre l’archivage/suppression que sur consentement explicite une fois les 30 jours écoulés **et** une sauvegarde indépendante au nouveau format vérifiée.
3. **Maîtrise du pic mémoire et de la latence** : réduire le pic `SaveProtected` de **6,34×** à **≤ 2,5×** (chiffrer/vérifier par flux sans conserver simultanément `previous` + `next` + `image` + `envelope` + `disk` + `plain` + `verified`, et libérer `previous` ou utiliser un clonage incrémental) et éliminer les doubles/triples `ReadWithinTransaction` (`18,5 s` en ordinaire).
4. **Compatibilité ascendante stricte et évolutive** : conserver le refus propre (`UnsupportedVersion`) des versions futures inconnues, et corriger `ProtectedEnvelope.Inspect` (`AUD-021`) pour que tout nouveau profil cryptographique incrémente le numéro de version du conteneur (`version = 2`) plutôt que d’échouer en `AuthenticationFailed`.

### 7.2 Évaluation objective de **SQLCipher** (vs `MONETASE v1` optimisé)

| Critère | `MONETASE v1` actuel (optimisé) | **SQLCipher Community** |
|---|---|---|
| **Problème résolu** | Zéro fuite WAL/SHM sur disque ; 100 % .NET/SQLitePCLRaw déjà maîtrisé | Chiffrement page par page O(pages modifiées) ; lève le plafond de 256 Mio et élimine le pic RAM 6× |
| **Performance `Ctrl+S`** | Optimisable de ~17 s à ~2–4 s (100k lignes) en supprimant 2 validations redondantes + streaming | Quasi instantané (< 100 ms) même sur bases > 1 Gio |
| **Fuites de métadonnées** | En-tête minimal 120 o ; aucune fuite WAL/page-count de transactions | WAL chiffré sur disque : expose taille des commits récents, nombre de pages modifiées, existence d’écritures actives |
| **Sécurité / Authenticité** | **AES-256-GCM authentifié globalement** sur tout le fichier + en-tête AAD | **AES-256-CBC + HMAC-SHA512 par page** : ne protège pas nativement contre la substitution de pages cohérentes entre versions sans contrôle applicatif de digest global |
| **Coût d’ingénierie & supply chain** | Faible à moyen (optimisation ciblée du code existant) | **Très élevé (XL)** : remplacement du binaire natif SQLite (`e_sqlcipher` vs `e_sqlite3`), perte possible d’alignement avec SQLite 3.55.0 officiel, maintenance native Windows x64, licence/notices BSD + OpenSSL/BoringSSL, nouvelle qualification complète `SecurityLab` + migration de tous les dossiers protégés existants |
| **Pertinence réelle pour le public Moneta** | **99 % des utilisateurs** de finances personnelles ont une base < 50 Mio (100k écritures ≈ 35 Mio sans PJ). Le vrai facteur de taille sont les **pièces jointes** (plafonnées à 128 Mio). | Utile uniquement si l’on souhaite stocker plusieurs centaines de Mio / plusieurs Gio de pièces jointes dans le même fichier chiffré |

**Recommandation ferme :** **Ne PAS adopter SQLCipher pour la 0.9.0 Beta ni la 1.0.0.** Le coût de migration, la dépendance à un build natif tiers et la complexité du WAL chiffré sont disproportionnés au regard des besoins mesurés. En revanche :
1. **Optimiser `MONETASE v1` dès la 0.9.0** (réduire le pic RAM de `6,34×` à `≤ 2,5×`, supprimer les triples validations, cacher `Fingerprint`, réutiliser un lecteur mémoire en lecture seule) — cela règle 90 % des lenteurs et le risque OOM sur 8 Gio sans toucher au format cryptographique ni aux binaires natifs !
2. **Pour la 1.0.0+**, si les pièces jointes dépassent 256 Mio chez les gros utilisateurs, un **stockage paginé ou par blocs AES-256-GCM authentifiés maison** (ou coffre d’attachements chiffrés par bloc/chunk référencé par son empreinte dans la base) offrirait une meilleure authenticité globale que SQLCipher sans changer SQLite officiel.

### 7.3 Évaluation objective d’**Argon2id (RFC 9106)** (vs PBKDF2-HMAC-SHA-256 1,2M)

| Critère | `PBKDF2-HMAC-SHA-256` (1 200 000 it., actuel) | **Argon2id (RFC 9106)** |
|---|---|---|
| **Résistance attaque hors ligne** | Bonne face aux CPU, **plus faible face aux GPU/ASIC** (non memory-hard) | **Nettement supérieure** (memory-hard, recommandation OWASP/ANSSI/RFC 9106) |
| **Dépendance .NET 10** | 100 % natif BCL (`Rfc2898DeriveBytes.Pbkdf2`), zéro dépendance externe | **Absent de la BCL .NET 10** : nécessite une bibliothèque tierce (ex. `Konscious.Security.Cryptography` non maintenue, ou `libsodium`/`NSec` native) ou une implémentation auditable |
| **Impact RAM / UX** | Négligeable (~200–400 ms à l’ouverture) | 64–128 Mio RAM dédiés durant ~300–500 ms (acceptable même sur 8 Gio) |
| **Compatibilité** | Déjà en production (`MONETASE v1`, profil 1) | Exige **`MONETASE v2`** (`header[8] = 2`, car `v1` renvoie `Invalid` sur `profile != 1`), tout en maintenant la lecture permanente de `v1` |

**Recommandation ferme :** **Ne PAS précipiter Argon2id en 0.9.0 Beta.** `PBKDF2-HMAC-SHA-256` à 1,2M itérations (supérieur au minimum OWASP 600k) avec phrase de passe ≥ 15 caractères reste un profil sérieux pour une Beta. L’introduction d’Argon2id en `MONETASE v2` est pertinente **uniquement si une dépendance native/managée activement maintenue et auditée** (ex. `libsodium` épinglé) est retenue avant ou après la 1.0.0, et impérativement avec `version = 2` dans l’en-tête pour que les lecteurs `0.8.x` renvoient `UnsupportedVersion`.

---

## 8. Sécurité, provenance des binaires et impact de l’absence d’Authenticode (sans certificat commercial)

### 8.1 État M49B et risques résiduels
Les correctifs M49B (`started`, détection d’arrêt prématuré, `[InstallDelete]`, contrôle autonome de `Moneta.UpdateHost.exe`) ont corrigé la cause racine de `0.7.1 → 0.8.0`. Il subsiste toutefois les risques concrets documentés en `AUD-018` (rejet de `1.0.0 Stable`), `AUD-033` (race `catch`/`AppMutex`, absence de `/SUPPRESSMSGBOXES`, `WaitForExit()` infini, `ReparsePoint` sur `StagingRoot`), et l’absence de tests automatisés de `Moneta.UpdateHost` (`AUD-010`).

### 8.2 Provenance et reproductibilité des publications
Actuellement (`AUD-035`), une release peut être compilée sur un poste développeur depuis un arbre Git sale (`v0.8.1` embarque `66fc52d5` au lieu de `4fcc375`), `Get-MonetaBuildTools.ps1` télécharge Inno Setup sans empreinte SHA-256 épinglée, et le workflow GitHub Actions n’est déclenché que manuellement sans publier d’attestation.

**Mesures concrètes avant la Beta 0.9.0 :**
1. **Exiger un arbre Git propre** dans `Build-MonetaCandidate.ps1` (`git status --porcelain` vide, sauf mode `-LabPublicKey`), compiler depuis le commit exact tagué (ou un commit dédié de release) et générer `PROVENANCE.json` (commit SHA, version SDK, empreintes des entrées/sorties).
2. **Épingler le SHA-256** d’`innosetup-6.7.4.exe` dans `Get-MonetaBuildTools.ps1`, unifier le SDK (`global.json` + CI), et activer `RestorePackagesWithLockFile` (`packages.lock.json`) sur `src/`.
3. **Ajouter un workflow CI `push`/`pull_request`** (build Release + `dotnet test` + audit NuGet vulnérable) pour ne plus dépendre d’exécutions manuelles.

### 8.3 Impact réel de l’absence de signature Authenticode et mesures réalistes (sans achat de certificat commercial)
- **Impact réel en Beta publique :** Windows SmartScreen affichera un avertissement « Windows a protégé votre ordinateur / Éditeur inconnu » lors du téléchargement manuel de l’installateur `.exe`, ce qui rebute une partie des testeurs non techniques et empêche une confiance « 1 clic » par l’OS. En revanche, une fois Moneta installée, **le canal de mise à jour interne vérifie déjà la signature cryptographique ECDSA P-256 du catalogue et le SHA-256 de l’installateur** (protégeant contre une compromission de transport ou d’hébergement, hors compromission de la clé CNG locale).
- **Mesures réalistes sans acheter de certificat commercial :**
  1. **Attestations de provenance GitHub (gratuites, Sigstore/SLSA)** : compiler l’installateur candidat dans `.github/workflows/prepare-candidate.yml` et émettre une attestation `actions/attest-build-provenance` liée au commit Git et vérifiable via `gh attestation verify`. Cela prouve publiquement qu’un binaire provient bien du code source public de `Roman-Cuisset/Moneta` sans manipulation locale.
  2. **Signature ECDSA P-256 + `SHA256SUMS.txt` vérifiable** : conserver la signature hors-ligne du catalogue `moneta-update.json` (et publier la clé publique `release-key.spki` sur le site + dépôt pour vérification indépendante).
  3. **Transparence utilisateur claire** : conserver l’avertissement honnête (sans jamais demander de désactiver SmartScreen/Defender) avec une commande PowerShell en 1 ligne pour vérifier le SHA-256.
  4. **Option non commerciale à explorer ultérieurement (sans présupposition)** : la fondation gratuite **SignPath Foundation** propose des certificats Authenticode gratuits pour des projets open-source répondant à ses critères d’éligibilité (licence MIT, builds reproductibles CI GitHub Actions). La mise en place préalable du build CI propre + attestations (point 1) est de toute façon un prérequis technique indispensable.

---

## 9. Parité BankPerfect et évaluation critique de la feuille de route

### 9.1 Évaluation de chaque proposition envisagée

| Proposition envisagée | Verdict | Justification pragmatique |
|---|---|---|
| **Revue des traductions (priorité `en-US` + chaînes en dur)** | **Indispensable en 0.9.0 Beta** (EN/FR/DE) · **1.0.0** (12 autres langues) | `en-US` contient 74+ contresens graves visibles dès le 1er écran (`Sour-category`, `Debity`, `Fair amount`) ; inutilisable en Beta publique anglophone sans correction. |
| **Optimisation ciblée du stockage protégé & ordinaire** | **Indispensable en 0.9.0 Beta** (RAM, polling 60 s, `Open`/`Save`) | Le polling backup protégé bloque l’UI 2,3 s/min dès 17 Mio, `Save` ordinaire 50k prend 18,5 s, et le pic RAM 6,34× menace les PC 8 Gio. Vital pour l’usage quotidien. |
| **Amélioration des migrations et de la récupération (sur place + 30 j)** | **Faux test v10/v11 en 0.9.0 Beta** · **Migration sur place + 30 j en 0.9.x (bloquant 1.0.0)** | En 0.9.0 Beta, corriger le faux test v10/v11 et la continuité d’historique de sauvegardes protégées ; livrer et qualifier la migration atomique sur place + rétention 30 j durant le cycle 0.9.x avant le gel 1.0.0. |
| **Récupération des brouillons non enregistrés (fiabilisation `MONETADR v2`)** | **Indispensable en 0.9.0 Beta** (correction `AUD-002`) · **Post-1.0.0** (journal disque sur coupure électrique) | Corriger immédiatement les pertes silencieuses et duplications de `RestoreModalDrafts` (`AUD-002`). Persister des brouillons chiffrés sur disque pour survivre à une coupure secteur reste complexe et non bloquant en 0.9.0 si `Ctrl+S` est rapide et fiable. |
| **Amélioration des rapports et graphiques d’investissement** | **Reporté à 1.0.0** (après correction bugs critiques) | Les 2 graphiques d’investissement (valeur/coût + anneau) et leur export PDF 2 pages fonctionnent déjà très bien (vérifié sur capture 0.8.1). Corriger d’abord `CostMethod`, `LatestCurrencyBreakdown` (`AUD-040`) et les bugs de budgets/prévisions (`AUD-007`/`008`/`012`/`013`/`014`/`027`). |
| **Indicateurs TWR et XIRR** | **Reporté à 1.0.0 ou Post-1.0.0** | Utile pour les investisseurs avancés, mais non bloquant pour une Beta de finances personnelles ; forte sensibilité aux cas limites de flux (apports/retraits/convergence Newton-Raphson). |
| **Filtres avancés `OR`/`NOT` et filtres d’en-tête** | **Reporté à 1.0.0** (ou simplifié) | La recherche avancée actuelle (fenêtre dédiée + filtres enregistrés + Extra + multi-comptes) couvre 95 % des besoins quotidiens. Mieux vaut corriger la troncature `"Maximum signed amoun"` et l’accélérer en mode protégé (`AUD-032`). |
| **Catalogue autonome de taux manuels & conservation du taux exact déclaré avant arrondi** | **Reporté à 1.0.0** (à repenser légèrement) | Le taux manuel par virement existe déjà (M48) et conserve le rapport rationnel exact `crédit / débit`. Ajouter un catalogue autonome + colonne `declared_rate` impose un changement de schéma (v15) : à grouper proprement dans l’unique consolidation de schéma pré-1.0.0 plutôt que de multiplier les versions de schéma. |
| **Comptes virtuels BankPerfect** | **À repenser / Reporté à 1.0.0** (sans attendre BP) | Bloqué depuis des mois faute de fixtures BP natives. Ne pas copier aveuglément une sémantique floue : si utile, définir une règle Moneta simple et explicite (« exclure du solde net et du patrimoine » via un booléen `ExcludeFromNetWorth`), sans promesse d’équivalence BankPerfect. |
| **Masquage historique des opérations** | **Reporté à 1.0.0 (ou abandonné au profit d’un filtre rapide « Masquer les rapprochées »)** | Même constat : la frontière BankPerfect est contradictoire dans sa propre doc. Un simple bouton bascule « Masquer les opérations rapprochées (R) » dans le registre répond au besoin réel de 99 % des utilisateurs sans complexité métier opaque. |
| **Import BankPerfect V5 : `Extra` et modèles `whoN`** | **Reporté à 1.0.0 / opportuniste** (dépendant de fixtures) | Ne pas bloquer la Beta 0.9.0 faute de fixtures natives attestées. En revanche, corriger dès 0.9.x le blocage sur collision de casse/espaces de tiers (`AUD-050`) qui casse des imports V5 valides. |

### 9.2 Fonctionnalités ou améliorations oubliées à fort impact concret

1. **Tolérance réelle aux exports bancaires CSV/QIF/OFX (`AUD-038`)** : débits négatifs en colonne Débit, séparateurs de milliers (`1 234,56`), balises OFX 1.x vides non fermées — c’est le **premier point de contact** d’un nouvel utilisateur externe qui importe son relevé de banque !
2. **Isolation de profil par CLI (`--profile-dir`, `AUD-052`)** : indispensable pour des tests automatisés WPF propres, la QA reproductible et le support utilisateur multi-profils sans jamais risquer d’altérer `%LOCALAPPDATA%\Moneta`.
3. **Nettoyage des menus morts (`AUD-044`)** : retirer les 2 menus de premier niveau vides (`Plugins`, `Internet`) et relier les commandes implémentées (`Calcul automatique des champs`). Un testeur Beta qui clique sur des menus entièrement grisés perçoit le produit comme inachevé.
4. **Installateur Inno Setup multilingue (`AUD-035`)** : Moneta est traduite en 15 langues, mais l’installateur Windows parle uniquement français ! Ajouter au moins EN/DE/ES/IT/PT/RU/PL/NL/CS/TR/JA/UK (fichiers `.isl` natifs d’Inno Setup) a un impact immédiat pour un coût minime (`S`).
5. **Rétablissement d’une opération bancaire importée puis supprimée par erreur (`AUD-050`)** : aujourd’hui impossible à réimporter à cause de la collision sur l’UUID tombstone.

---

## 10. Limites de l’audit

Conformément aux contraintes impératives de la Mission 50, les points suivants n’ont **pas** été exécutés et constituent des limites explicites de cet audit :
- **Aucune exécution en VM** (`RFW-Windows-Test` et `MCW-Win11-x64-Lab` strictement non touchées) : pas de test d’installation interactive, de coupure électrique matérielle simulée, ni d’essai réel sur une machine physique limitée à 8 Gio de RAM.
- **Aucun lancement direct de `Moneta.App.exe` sur le profil hôte** : volontairement évité après vérification que `App.xaml.cs`/`MainWindow` ignorent `$env:LOCALAPPDATA` et nettoient `%LOCALAPPDATA%\Moneta\temp-attachments` au démarrage. L’audit visuel live s’est donc appuyé sur les 6 fenêtres secondaires instanciées isolément dans `AuditProbe` + les captures de référence existantes du dépôt.
- **Aucune qualification matérielle** : pas de test physique multi-écrans/multi-DPI, pas d’imprimante physique, pas d’essai réel avec lecteur d’écran (Narrateur/NVDA), ni de tests `Win+L`/veille physique.
- **Aucun accès aux données financières personnelles** ni aux dossiers `private/` / `screenshots-private/`.
- **Relecture linguistique** : audit structurel exhaustif sur 15 langues et audit sémantique approfondi sur `en-US`, `fr-FR`, `de`, plus sondages sur `ja`, `zh-Hans`, `ru`, `it`, `tr` — pas de relecture humaine native intégrale des 47 370 chaînes.

---

## 11. Verdict final de maturité

| Dimension | Note actuelle (`0.8.1 Alpha`) | Commentaire synthétique |
|---|---|---|
| **Noyau comptable, FX exact & investissements** | **8,5 / 10** | Architecture mathématique solide ; défauts localisés dans les extensions récentes (budgets custom/annuels, prêts/projections, règles par lot, 3 décimales). |
| **Intégrité stockage & récupération** | **6,0 / 10** | Fondations SQLite/WAL rigoureuses, mais perte silencieuse `SaveAs`+PJ, casse `Accounts.ordinal`, deadlock AB-BA, pic RAM 6,34×, `Save` 18,5 s, pas encore de migration sur place. |
| **Sécurité & confidentialité** | **7,0 / 10** | Crypto `MONETASE v1` propre et 0 CVE NuGet, mais contournements de verrouillage/divulgation UI et fuites `settings.json` à refermer d’urgence. |
| **Mises à jour & provenance** | **6,5 / 10** | Durcissement M49B sérieux, mais bloque `1.0.0 Stable`, sans tests `UpdateHost`, build local autorisant arbre sale, installateur FR uniquement. |
| **Interface, ergonomie & i18n** | **6,0 / 10** | Identité visuelle moderne et lisible, mais crash cross-thread, pertes modales au lock, `ListBox` sombres illisibles, `F10` cassé, `en-US` très abîmé. |
| **Tests & qualification** | **5,5 / 10** | 953 tests unitaires solides en Core, mais 0 test WPF dans `dotnet test`, 0 test `UpdateHost`, 0 test `BackupLibrary` protégé, et 1 faux test de migration v10→v11. |

**Conclusion :** Moneta `0.8.1 Alpha` possède les fondations d’un excellent logiciel libre de finances personnelles, mais **ne doit pas être renommée en `0.9.0 Beta` avant correction des défauts bloquants identifiés (`AUD-001` à `AUD-032`, `AUD-035`, `AUD-037` à `AUD-039`, `AUD-043`, `AUD-052`)**. Le plan séquencé et réaliste pour atteindre une Beta 0.9.0 véritablement fiable, puis préparer la 1.0.0 Stable, est détaillé dans [BETA_0_9_0_RECOMMENDED_ROADMAP.md](BETA_0_9_0_RECOMMENDED_ROADMAP.md).
