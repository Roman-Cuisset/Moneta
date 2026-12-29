# MONETA — RAPPORT FINAL DE MISSION 52
## Exactitude financière, comptable et multidevise

**Date de qualification :** 29 décembre 2026  
**Dépôt :** `Roman-Cuisset/Moneta` (branche `main`, base M51 `e0d6ec0`, commit documentaire M50 `f8332b2`)  
**Cible de préparation :** Consolidation de l’exactitude financière avant qualification et publication de `0.8.2 Alpha` en M53 (**aucune publication, aucun tag, aucun push, aucun installateur généré**).  
**Socle préservé :** C# / .NET 10 LTS, WPF, MVVM, Schéma SQLite **14**, format `.moneta`, chiffrement **MONETASE v1** (AES-256-GCM / PBKDF2-HMAC-SHA-256 1,2M), 15 langues (`3 158` clés), 154 devises, 32 fournisseurs officiels de taux, et l’ensemble des garanties de concurrence/confidentialité M51.

---

## 1. Résumé exécutif

La Mission 52 a consolidé l’exactitude financière, comptable, budgétaire, prévisionnelle, crédit, multidevise, investissement et import/export sur l’ensemble des **17 constats AUD** de son périmètre (`AUD-007`, `AUD-008`, `AUD-012`, `AUD-013`, `AUD-014`, `AUD-019`, `AUD-020`, `AUD-022`, `AUD-027`, `AUD-030`, `AUD-037`, `AUD-038`, `AUD-039`, `AUD-040` volet Beta, `AUD-041`, `AUD-042`, `AUD-049`), ainsi que l’intégration documentaire préalable des deux rapports M50 (`f8332b2`) et le complément administratif d’actualisation des copyrights propres à Moneta (`Copyright (c) 2026–2027 Roman Cuisset`).

Chaque constat a suivi le protocole strict : identification de la cause racine → reproduction rouge empirique avant correction (28/30 échecs ciblés sur la baseline initiale) → calcul de référence indépendant → correction structurelle sans flottant binaire (`double`/`float`) → non-régression automatisée verte en **Debug** et **Release**.

Résultats clés de qualification :
- **17 / 17 constats du périmètre M52** traités et vérifiés (**16 / 16** intégralement corrigés ; **`AUD-040`** corrigé sur tout son périmètre Beta `CostMethod` + `LatestCurrencyBreakdown` + `UsesPriorQuote`, la division inverse inter-lots restant délibérément reportée à la phase 1.0.0 selon la feuille de route M50).
- **Compilation complète (12 projets, `TreatWarningsAsErrors=true`)** : `0 erreur`, `0 avertissement` en **Debug** et **Release**.
- **Tests automatisés** : **`1 053 / 1 053` réussis en Debug** et **`1 053 / 1 053` réussis en Release** (`1 036` dans `Moneta.Tests` dont `52` nouveaux tests M52 + `17` dans `Moneta.WpfTests` dont `4` nouveaux tests WPF STA M52).
- **Sécurité des dépendances & localisation** : `0` paquet NuGet vulnérable (direct ou transitif) sur les 12 projets ; parité exacte des **15 langues** (`3 158` clés dans chaque `.resx`).
- **Format & Schéma** : Schéma SQLite **14**, format `.moneta` et enveloppe **MONETASE v1** strictement préservés sans migration requise.
- **Complément copyrights** : mention exacte `Copyright (c) 2026–2027 Roman Cuisset` appliquée sur les fichiers propres à Moneta (`LICENSE`, `README.md`, `README.fr.md`, `packaging/Moneta.iss`, `docs/LEGAL_AND_LICENSE_AUDIT.md`, `src/Moneta.App/Moneta.App.csproj`, `Directory.Build.props`) en préservant intégralement la licence MIT, la notice de Fabio Chelly, toutes les notices tierces et les archives historiques.

---

## 2. Tableau de suivi des constats AUD du périmètre

| ID AUD | Domaine | Gravité M50 | Statut M52 | Preuve automatisée principale |
|---|---|---|---|---|
| `AUD-007` | Budgets personnalisés démarrant un jour 2..31 impossibles à enregistrer/rouvrir | Critique | **corrigé et vérifié** | `Aud007_CustomBudgetStartingMidMonth_PersistsReopensAndBacksUp` (clair & protégé), `Aud007_Aud037_BudgetEditorWindow_CustomMidMonthAndFrenchDecimalThresholdsRoundTrip` |
| `AUD-008` | Projections de trésorerie omettant le remboursement anticipé et la pénalité | Critique | **corrigé et vérifié** | `Aud008_CashFlowProjectionWithEarlyRepayment_DeductsPrincipalAndPenaltyAndDetectsDeficit` |
| `AUD-012` | `EvaluateAnnual` multipliant par 12 les budgets mensuels/personnalisés ; `.First().End` et cache d’export dans `ReportsWindow` | Élevée | **corrigé et vérifié** | `Aud012_EvaluateAnnual_DistinguishesMonthlyAnnualAndCustomBudgets`, `Aud012_Aud007_ReportsWindow_DisplaysOverlappingMonthlyAnnualAndCustomBudgetsInMonthView` |
| `AUD-013` | `BudgetAllocation.Evaluate` / `EvaluateAnnual` mélangeant devises et périmètres | Élevée | **corrigé et vérifié** | `Aud013_BudgetEvaluateAndEvaluateAnnual_RejectCurrencyPeriodAccountAndCategoryMismatches` |
| `AUD-014` | Taux FX prévisionnel recalculé depuis un montant arrondi & comptes étrangers sans échéance | Élevée | **corrigé et vérifié** | `Aud014_ReportForecastResolveLatestRates_UsesExactOfficialQuoteEvenWithTinyScheduleOrNoSchedule` |
| `AUD-019` | Date financière locale comparée à la date UTC dans `HistoricalValuation.ValidateDate` | Élevée | **corrigé et vérifié** | `Aud019_PositiveTimezoneMidnight_AllowsPriorEffectiveRateWhenUtcIsPreviousDay` (UTC+2, UTC+9, UTC+14), `TimezoneAndDstInvariants_NegativeAndDstTransitionsDoNotCorruptLocalFinancialDates` (UTC-5) |
| `AUD-020` | Saisie impossible des montants courants pour les 7 devises à 3 décimales (`KWD`, `BHD`, `TND`, …) | Élevée | **corrigé et vérifié** | `Aud020_ThreeDecimalCurrencies_AcceptStandardAmountsInMatchingCulture` (5 matrices), `Aud020_ThreeDecimalCurrencies_StillRejectWrongSeparatorAmbiguityAndPreserveTwoZeroDecimalRules` |
| `AUD-022` | Simulateur d’emprunt (`ConstantPrincipal` + `ReduceTerm`, frais à `idx=0`, retrait `Math.Pow`, dérive fins de mois) | Élevée | **corrigé et vérifié** | `Aud022_ConstantPrincipalEarlyRepayment_ReduceTermDistinctFromReducePaymentAndConservesTotals`, `Aud022_EarlyRepaymentBeforeFirstInstallment_PreservesFeesInTotalPaidAndTotalCost`, `Aud022_LoanIntegrationSchedules_DoNotDriftOnMonthEndAnchorDates`, `MulticurrencyInvariants_LoanAmortizationAndEarlyRepaymentConserveExactPrincipalAndCost` (7 devises) |
| `AUD-027` | Budgets hors horizon / mois partiels, virements franchissant le périmètre, déficits `NativeOnly`, `MissingCurrencies`, `IncomeTarget` à J+1 | Élevée | **corrigé et vérifié** | `Aud027_ForecastProjection_ExcludesOutOfHorizonBudgetsProratesPartialMonthsAndDetectsNativeDeficit`, `Aud027_ReportForecast_BoundaryCrossingTransferCountsAsCashFlow`, `Aud027_IncomeTarget_IsOnTrackBeforePeriodEndAndShortfallAtOrAfterEnd` |
| `AUD-030` | Une cotation pré-introduction rejette tout le lot `Inforeuro` / `Fed H.10` | Élevée | **corrigé et vérifié** | `Aud030_InforeuroAndFedParsers_SkipPreIntroductionQuotesInsteadOfRejectingEntireBatch` |
| `AUD-037` | Corruption des seuils budgétaires à virgule décimale (`85,5; 100` → `5, 85, 100`) | Moyenne | **corrigé et vérifié** | `Aud037_BudgetAlertThresholds_ParseAndRoundTripWithoutLocaleCorruption` (9 matrices FR/DE/RU/EN), `Aud007_Aud037_BudgetEditorWindow_CustomMidMonthAndFrenchDecimalThresholdsRoundTrip` |
| `AUD-038` | Rejets de relevés réels OFX 1.x SGML (balises vides), CSV (débits négatifs, milliers, en-tête), QIF (milliers, `c`/`r`) | Moyenne | **corrigé et vérifié** | `Aud038_BankStatementReader_HandlesEmptyOfxLeafTagsCsvNegativeDebitThousandsAndQifCase` |
| `AUD-039` | Exports rapports CSV/XLSX perdant les sous-catégories (`TypedRows`) | Moyenne | **corrigé et vérifié** | `Aud039_PrintableReportTypedRows_PreservesSubcategoryLikePdfRows` |
| `AUD-040` | Investissements (volet Beta) : verrouillage `CostMethod`, `LatestCurrencyBreakdown` et `UsesPriorQuote` | Moyenne | **corrigé et vérifié (volet Beta)** | `Aud040_Investments_LockCostMethodWhenUsedAndIncludeInNetWorthBreakdownAndPriorQuoteFlag`, `Aud040_InvestmentEditor_DisablesCurrencyAndCostMethodOnlyWhenPortfolioHasTrades` *(reverse split inter-lots reporté pré-1.0.0)* |
| `AUD-041` | Comparaison `PreviousYear` sans 29 février, underflow an 0001, `ExpenseDistribution` `"others"`, règle à sous-catégorie orpheline | Moyenne | **corrigé et vérifié** | `Aud041_AnalyticsLeapYearUnderflowOthersMissingAndOrphanRuleSubcategory` |
| `AUD-042` | Formules Extra : `{amount}/0` et `{amount}/3` acceptés à la définition, modification de formule en usage | Moyenne | **corrigé et vérifié** | `Aud042_ExtraFields_RejectDivByZeroAndNonTerminatingDivisorAtDefinitionAndBlockFormulaChangeInUse` |
| `AUD-049` | `ScheduleTerms.Method` (120 vs 80), `ReportCalendarCell.Average(0)`, `InvestmentQuoteCsv` (BOM UTF-8 + `'Z'`) | Faible | **corrigé et vérifié** | `Aud049_ScheduleMethodLengthCalendarAverageZeroAndQuoteCsvBomAndZulu` |
| *Complément* | Actualisation copyrights Moneta (`Copyright (c) 2026–2027 Roman Cuisset`) | Administratif | **appliqué et vérifié** | Inspection directe + `git diff` sur 7 fichiers (MIT, Fabio Chelly, tiers et archives intacts) |

---

## 3. Causes confirmées ou infirmées

Toutes les **17 causes racines** identifiées par l’audit M50 sur le périmètre ont été **confirmées empiriquement**, avec deux constats connexes supplémentaires traités simultanément :

1. **`AUD-007` (Confirmé + connexe UI)** : `MonetaFile.Schema.cs` appelait `ReadAnalysis` (qui validait immédiatement chaque `BudgetPlan` en `PeriodKind.Monthly` par défaut, exigeant `Month.Day == 1`) avant `ReadPlanning` (qui lit `BudgetDefinitions`). De plus, `ReportsWindow.UpdateBudgetRows` et `CalculateBudgets` filtraient par égalité stricte `plan.Month == month`, rendant invisible dans la grille mensuelle tout budget `Custom` démarrant un jour 2..31 ou `Annual` consulté hors janvier.
2. **`AUD-008` (Confirmé)** : `LoanCalculator.CompareEarlyRepayment` comptabilisait le capital anticipé et la pénalité dans `TotalPaid` mais ne les exposait pas comme événement daté ; `CashFlowProjectionEngine.Project` ne parcourait que `After.Rows`, produisant un solde final artificiellement supérieur au prêt sans remboursement anticipé.
3. **`AUD-012` (Confirmé — sémantique clarifiée)** : dans le modèle métier Moneta, `BudgetPeriodKind.Monthly` représente un budget pour **un mois civil unique** (`Month..End`), tandis que l’objectif périodique annuel 12 × 500 = 6 000 EUR est modélisé par `BudgetPeriodKind.Annual` (`ConstantMonthly`). `MonthPlannedMinor` renvoyait `plan.PlannedMinor` pour les 12 mois dès que `PeriodKind != Annual`, multipliant par 12 les budgets mensuels uniques et personnalisés dans `EvaluateAnnual`. Par ailleurs, `ReportsWindow.CalculateBudgets` utilisait `currencyGroup.First().End` au lieu de `[Min(Month), Max(End)]`, `ReportContent.Budget` n’additionnait que les dépenses même pour `IncomeTarget`, et `ExportBudget_Click` pouvait réutiliser un cache d’une autre année ou des réels à 0.
4. **`AUD-013` (Confirmé)** : `BudgetAllocation.Evaluate` et `EvaluateAnnual` ne validaient ni `report.Criteria.Target.Code == plan.CurrencyCode`, ni `!HasCategoryFilter`, ni la couverture de période, ni la couverture complète des comptes.
5. **`AUD-014` (Confirmé)** : `ReportsWindow.Project_Click` reconstituait le taux FX par `Math.Abs(r.Value / r.Native)` depuis un montant déjà arrondi (une ligne de `0,01 USD → 0,01 EUR` donnait un taux `1,00`), omettait les devises de comptes sans échéance future, et `OpenScenarios_Click` passait `null` à `ScenarioWindow`.
6. **`AUD-019` (Confirmé + raffiné)** : `HistoricalValuation.ValidateDate` comparait la date financière locale `date` avec `DateOnly.FromDateTime(retrieved.UtcDateTime)` au lieu de convertir `retrieved` dans le fuseau local actif (`TimeProvider.LocalTimeZone`), rejetant les valorisations entre 00h00 et l’offset UTC en Europe/Asie/Océanie tout en devant continuer à rejeter un chargement réellement antérieur au jour local (prouvé par `HistoricalValuationTests`).
7. **`AUD-020` (Confirmé)** : `MoneyInput.ReadParts` appliquait l’heuristique anti-ambiguïté `1..3 chiffres + sep + 3 chiffres` sans consulter `currency.DecimalPlaces` ni `numberCulture.NumberFormat.NumberDecimalSeparator`.
8. **`AUD-022` (Confirmé)** : dans `CompareEarlyRepayment`, `ConstantPrincipal` + `ReduceTerm` recalculait `newBalance / remainingPeriods` (identique à `ReducePayment`), `AfterInstallment == 0` omettait `FeesMinor` dans `TotalPaid` et ligne 1, un reste résiduel utilisait `Math.Pow` (`double`), et `LoanIntegration.BuildSchedulePlans` ancrait sur `rows[0].Date` (`28/02`) sans `EndOfMonth` ni ancrage préalable pour les jours 29/30/31.
9. **`AUD-027` (Confirmé)** : `CashFlowProjectionEngine.Project` ne bornait pas les budgets à `[startDate, endDate]`, ne proratisait pas les mois partiels, interrompait la collecte `MissingCurrencies` au premier manquant, ne détectait aucun déficit en `NativeOnly` multidevise, et comptait à 100 % les budgets multicomptes partiellement hors périmètre ; `ReportForecast` marquait `Transfer` les virements dont une seule jambe était dans le périmètre ; `ClassifyAlert` déclenchait `IncomeShortfall` dès le jour 1 (`percent < 100m` tautologique).
10. **`AUD-030` (Confirmé)** : `ParseInforeuro` (effective = 1er du mois) et `ParseFed` (`VEB`/`RXI_N.B.VES` avant le 20/08/2018) incluaient des cotations antérieures à `CurrencyHistory.GetIntroductionDate`, faisant échouer `RateRules.Validate` pour tout le lot.
11. **`AUD-037` (Confirmé)** : `BudgetEditorWindow` découpait `ThresholdsInput` sur `','` même en locale décimale à virgule (`"85,5; 100"` → `[5, 85, 100]`).
12. **`AUD-038` (Confirmé)** : `ReadSgml` ne refermait pas les balises feuilles vides OFX 1.x ; `DebitCredit` rejetait les débits négatifs en colonne Débit ; `Amount` refusait les séparateurs de milliers ; `ParseQif` ignorait `c`/`r` minuscules ; l’en-tête CSV malformé échappait au `catch` en `MalformedLineException`.
13. **`AUD-039` (Confirmé)** : `PrintableContent.Report` omettait `line.Subject.Subcategory` dans `TypedRows`.
14. **`AUD-040` (Confirmé)** : `InvestmentRules.ValidateIdentityEdits` et `InvestmentEditor` ne verrouillaient pas `CostMethod` lorsque le portefeuille avait des opérations ; `IncludeInNetWorthAsync` ne mettait à jour ni `LatestCurrencyBreakdown` ni `UsesPriorQuote` pour les cotations boursières antérieures.
15. **`AUD-041` (Confirmé)** : `PeriodRange.ForComparison(PreviousYear)` tronquait le 29 février ; `PreviousPeriod` pouvait déborder avant l’an 0001 ; `ExpenseDistribution` mettait `Eligible=0, Missing=0` sur `"others"` ; `CategoryRule.Validate` acceptait une `SubcategoryId` sans `CategoryId`.
16. **`AUD-042` (Confirmé)** : `FinancialCalculator.Parser.Operation` retournait `0m` en mode `validateOnly` sans vérifier les diviseurs constants nuls ni non décimaux finis ; `MainViewModel.SetExtraFieldDefinitions` et `MonetaFile.WriteExtraDefinitions` laissaient modifier une formule sur un champ déjà utilisé.
17. **`AUD-049` (Confirmé)** : `ScheduleTerms.Validate` autorisait 120 caractères pour `Method` (contre 80 dans `FinancialRules`) ; `ReportCalendarCell.Average(0, ...)` levait une `RateException` ; `InvestmentQuoteCsv` rejetait le BOM UTF-8 et le suffixe `'Z'`.

---

## 4. Corrections apportées

- **Stockage & budgets (`MonetaFile.{Schema,Analysis,Planning}.cs`, `FinancialReports.cs`, `BudgetAdvanced.cs`, `BudgetEditorWindow.xaml.cs`, `ReportsWindow.xaml.cs`)** :
  - Validation budgétaire différée après `ReadPlanning` pour les schémas `>= 11` tout en validant intégralement les budgets avec ou sans `BudgetDefinitions` (schéma 14 intact).
  - Réécriture de `MonthPlannedMinor(plan, year, month)` (enveloppe annuelle, mois unique pour `Monthly`, répartition exacte au plus fort reste en `BigInteger` pour `Custom` y compris inter-années) et restriction d’`EvaluateAnnual` aux dates actives de chaque budget.
  - Validation stricte du périmètre dans `BudgetAllocation.Evaluate` et `EvaluateAnnual` (`ValidateReportScope`).
  - Support de `BudgetKind.IncomeTarget` dans `ReportContent.Budget`, correction de `BudgetUsage.Overrun` (`Plan.Kind == Expense && Known > Planned`), et déclenchement `IncomeShortfall` à `asOf >= plan.End`.
  - Extraction de `BudgetAllocation.FormatAlertThresholds` et `ParseAlertThresholds` (séparateur `; ` en locale `,`, préservation des décimales européennes et rétrocompatibilité `", "`).
  - Affichage et calcul des budgets recouvrants dans `ReportsWindow` (`[Min(Month), Max(End)]`), invalidation du cache annuel et calcul asynchrone avant export.
- **Emprunts, échéances & prévisions (`LoanCalculator.cs`, `ForecastScenarios.cs`, `ReportForecast.cs`, `Scheduling.cs`)** :
  - Exposition de `EventDate`, `PrincipalApplied`, `UpfrontFeesInLumpSum` et `LumpSumTotal` sur `EarlyRepaymentComparison` ; déduction exacte de `-LumpSumTotal` à `EventDate` dans `CashFlowProjectionEngine.Project`.
  - Distinction réelle `ReduceTerm` vs `ReducePayment` en `ConstantPrincipal` ; inclusion exacte de `FeesMinor` à `AfterInstallment == 0` (ligne 1 si partiel, lump sum si total) ; suppression de `Math.Pow` (`double`) ; borne finale exacte à `k == remainingPeriods`.
  - Construction d’échéanciers `LoanIntegration.BuildSchedulePlans` sans dérive de fin de mois (`EndOfMonth = true` pour jour 31, ancrage 1 période avant + `Cursor = 1` pour jours 29/30 tombant en février, borne `AmountSchedule.Count <= 601`).
  - Bornage `[startDate, endDate]` et prorata des mois partiels dans `CashFlowProjectionEngine.Project`, filtrage strict des budgets multicomptes partiels avec avertissement, prise en compte des virements sortants/entrants franchissant le périmètre dans `ReportForecast`, virements internes inter-devises confirmés, détection des déficits natifs en `NativeOnly`, et collecte exhaustive de `MissingCurrencies`.
  - Alignement `ScheduleTerms.Method <= 80`.
- **Devises, taux & dates locales (`MoneyInput.cs`, `HistoricalRateResolver.cs`, `OfficialRateParsers.International.cs`, `ReportForecast.cs`)** :
  - Autorisation dans `MoneyInput.ReadParts` des saisies `1..999` à 3 décimales lorsque `currency.DecimalPlaces >= 3` et que le séparateur correspond exactement à `numberCulture.NumberFormat.NumberDecimalSeparator`, tout en conservant intact le rejet d’ambiguïté pour 0/2 décimales et séparateur croisé.
  - Ajout de `ReportForecast.ResolveLatestRatesAsync` calculant le taux unitaire haute précision (`DecimalPlaces = 16`) directement depuis la fraction officielle, utilisé par `ReportsWindow.Project_Click` et transmis à `ScenarioWindow`.
  - Conversion de `retrieved` dans `_clock.LocalTimeZone` dans `HistoricalRateResolver` / `HistoricalValuation.ValidateDate`.
  - Filtrage individuel des cotations antérieures à `CurrencyHistory.GetIntroductionDate` dans `ParseInforeuro` et `ParseFed` (avec garde `requested >= 2018-08-20` sur `VEB`/`RXI_N.B.VES`), sans affaiblir `RateRules.Validate`.
- **Investissements, analytique, formules & imports/exports (`Investments.cs`, `InvestmentValuation.cs`, `InvestmentEditor.cs`, `FinancialAnalytics.cs`, `CategorizationRules.cs`, `FinancialCalculator.cs`, `MainViewModel.ExtraFields.cs`, `MonetaFile.ExtraFields.cs`, `BankStatementReader*.cs`, `PrintableContent.cs`, `ReportCalendar.cs`, `InvestmentQuoteCsv.cs`)** :
  - Verrouillage de `CostMethod` dans `InvestmentRules.ValidateIdentityEdits` et `InvestmentEditor` lorsque le portefeuille possède des transactions ; intégration des investissements dans `LatestCurrencyBreakdown` et drapeau `UsesPriorQuote` pour les cotations boursières antérieures à la date d’évaluation.
  - Inclusion du 29 février en comparaison `PreviousYear`, garde an 0001 en `PreviousPeriod`, somme `Eligible`/`Missing` dans `ExpenseDistribution` (`"others"`), rejet des `SubcategoryId` sans `CategoryId`.
  - Pliage des constantes et test exact de primalité `(2, 5)` sur les diviseurs constants dans `FinancialCalculator` en mode `validateOnly` ; verrouillage de `Formula` sur champ Extra en usage dans `MainViewModel` et `MonetaFile`.
  - Dépilement propre des balises feuilles vides SGML OFX 1.x ; débits négatifs en colonne Débit CSV ; séparateurs de milliers stricts (groupes de 3 chiffres) en CSV/QIF ; capture `MalformedLineException` sur en-tête CSV ; statuts QIF `c`/`r` insensibles à la casse ; conservation `Category / Subcategory` dans `PrintableContent.Report.TypedRows` ; `ArgumentOutOfRangeException` sur `ReportCalendarCell.Average(0, ...)` ; BOM UTF-8 et suffixe `'Z'` dans `InvestmentQuoteCsv`.
- **Actualisation des copyrights Moneta** : mise à jour de `LICENSE`, `README.md`, `README.fr.md`, `packaging/Moneta.iss`, `docs/LEGAL_AND_LICENSE_AUDIT.md`, `src/Moneta.App/Moneta.App.csproj` et `Directory.Build.props` vers `Copyright (c) 2026–2027 Roman Cuisset`.

---

## 5. Reproductions avant et après

Tous les défauts ont été reproduits empiriquement **avant correction** par `Mission52FinancialAccuracyTests` (`28/30` échecs rouges sur la baseline initiale, les 2 réussites étant les témoins négatifs volontaires) puis vérifiés verts **après correction** :

| Constat | Résultat AVANT correction (baseline rouge) | Résultat APRÈS correction (Debug & Release) |
|---|---|---|
| `AUD-007` | Échec clair & protégé : `DocumentError.WriteFailed` (`BudgetPlan.Validate` ligne 39 : `Month.Day != 1`) | **Réussi** (clair & protégé : création, fermeture, réouverture, édition, Undo/Redo, sauvegarde) |
| `AUD-008` | Échec : solde final avec remboursement anticipé supérieur de `+1 539,63 EUR` au prêt seul ; aucun découvert détecté | **Réussi** : sortie `-51 500,00 EUR` appliquée à la date exacte, découvert détecté |
| `AUD-012` | Échec : budget mensuel `500 EUR` évalué à `6 000 EUR` (`12×`) ; budget custom `300 EUR` évalué à `3 600 EUR` | **Réussi** : Mensuel `500 EUR`, Annuel `12 × 500 = 6 000 EUR`, Custom `160 + 140 = 300 EUR` |
| `AUD-013` | Échec : budget `500,00 EUR` évalué contre rapport `JPY` (`50 000 JPY`) et `KWD` (`50 KWD`) sans exception | **Réussi** : rejet systématique (`ArgumentException`) sur devise, période, compte et filtre catégorie |
| `AUD-014` | Reproduit par analyse/test : ratio naïf `0,01 / 0,01 = 1,00` (+12,34 % d’erreur) et compte JPY sans échéance ignoré | **Réussi** : `ResolveLatestRatesAsync` produit `9 901,55 EUR` exact (`0` devise manquante) |
| `AUD-019` | Échec en UTC+2, UTC+9 et UTC+14 : `HistoricalFailure.InvalidRate` sur taux prioritaire à minuit local | **Réussi** sur UTC+2, UTC+9, UTC+14 et UTC-5 ; chargement antérieur réel toujours rejeté (`HistoricalValuationTests` vert) |
| `AUD-020` | Échec sur `1.235` KWD (`en-US`), `250,375` KWD (`fr-FR`), `999.999` BHD, `12,500` TND (`Money.AmbiguousInput`) | **Réussi** (5/5 cas valides acceptés ; ambiguïtés croisées et règles EUR/JPY toujours rejetées) |
| `AUD-022` | Échec : `ConstantPrincipal ReduceTerm` = `120` lignes (identique à `ReducePayment`) ; `idx=0` écart exact `500,00 EUR` ; dérive au `28` | **Réussi** : `72` vs `120` lignes, conservation exacte à `idx=0`, zéro dérive sur 31/01, 30/01 et bissextile 2024 |
| `AUD-027` | Échec : budget expiré débité, `NativeOnly` sans déficit, transfert sortant ignoré, `IncomeTarget` en `IncomeShortfall` dès J+1 | **Réussi** : `850,00 EUR` exact, déficit natif détecté, transfert sortant comptabilisé (`4 200 EUR`), `OnTrack` à J+1 / `IncomeShortfall` à J+31 |
| `AUD-030` | Échec : `RateException(InvalidResponse)` sur tout le lot Inforeuro 2025-03 (`XCG`) et Fed 2017-06 (`VES`) | **Réussi** : `USD`/`GBP`/`EUR` conservés, `XCG`/`VES` pré-introduction filtrés |
| `AUD-037` | Reproduit : `.Split([',', ';'])` produisait `[5, 85, 100]` sur `"85,5; 100"` | **Réussi** : 9/9 matrices FR/DE/RU/EN + test WPF STA `BudgetEditorWindow` |
| `AUD-038` | Échec : `FormatException` OFX sur `<CHECKNUM>` vide, rejet débit négatif CSV, rejet milliers CSV/QIF, `MalformedLineException` brute | **Réussi** : OFX, CSV et QIF réels parsés exactement |
| `AUD-039` | Échec : `TypedRows[0][2].Value == "Alimentation"` au lieu de `"Alimentation / Restaurant"` | **Réussi** : `"Alimentation / Restaurant"` exact |
| `AUD-040` | Échec : changement de `CostMethod` accepté sur portefeuille actif, `USD` absent de `LatestCurrencyBreakdown`, `UsesPriorQuote == false` | **Réussi** : `CostMethod` verrouillé (Core + UI), `USD` (`1 100 USD` / `1 000 EUR`) présent, `UsesPriorQuote == true` |
| `AUD-041` | Échec : comparaison fév. 2025 → `28/02/2024`, underflow an 0001, `others.Missing == 0`, règle orpheline acceptée | **Réussi** : `29/02/2024`, `null` sans exception, `Eligible=3, Missing=1`, règle orpheline rejetée |
| `AUD-042` | Échec : `{amount} / 0` et `{amount} / 3` acceptés par `ValidateDefinitions` ; changement de formule accepté en usage | **Réussi** : rejetés à la définition et changement de formule bloqué en usage |
| `AUD-049` | Échec : `Method` 81 car. accepté, `Average(0)` levait `RateException`, CSV BOM/Z rejeté | **Réussi** : limite 80, `ArgumentOutOfRangeException`, BOM + `'Z'` acceptés |

---

## 6. Formules et conventions financières retenues

1. **Arithmétique exacte (zéro `double`/`float`)** :
   - Tous les montants comptables persistés sont des entiers 64 bits signés/non signés en unités mineures (`long`), associés explicitement à la précision $d \in \{0, 2, 3, \dots\}$ de la devise (`JPY` $d=0$, `EUR`/`BYN`/`RUB` $d=2$, `KWD`/`BHD`/`TND` $d=3$).
   - Tous les arrondis monétaires emploient `MidpointRounding.ToEven` (arrondi bancaire au pair) uniquement à la frontière finale de la devise cible.
2. **Répartition exacte des budgets personnalisés (`ApportionCustomMonths`)** :
   - Soit $P \in \mathbb{N}$ le budget en unités mineures sur $[D_{\text{début}}, D_{\text{fin}}]$ de durée totale $D = D_{\text{fin}} - D_{\text{début}} + 1$ jours, et $d_k$ le nombre de jours dans le mois civil $k$.
   - Quotient et reste exacts en `BigInteger` : $P \cdot d_k = q_k \cdot D + r_k$ ($0 \le r_k < D$).
   - Les $L = P - \sum_k q_k$ unités mineures résiduelles sont attribuées $+1$ aux $L$ mois de plus grand reste $r_k$ (départage déterministe par ordre chronologique), garantissant $\sum_k a_k = P$ exactement sans perte ni création d’unité mineure.
3. **Emprunts et remboursements anticipés (`LoanCalculator`)** :
   - Taux périodique $r = R / m$ ($m \in \{1, 2, 4, 12\}$) ; annuité constante $A = \text{round}_d\left(P \cdot \frac{r}{1 - (1+r)^{-n}}\right)$ ; amortissement constant $C = \text{round}_d(P / n)$.
   - En `ConstantPrincipal` + `ReduceTerm`, la part de capital périodique reste $C$ (ce qui réduit le nombre d’échéances restantes), tandis qu’en `ReducePayment`, le capital résiduel est réparti sur les $n - \text{idx}$ échéances restantes.
   - **Invariant comptable universel** (pour tout $\text{idx} \ge 0$, partiel ou total, toutes devises) :
     $$\text{InitialPrincipal} + \text{TotalCost} = \text{TotalPaid} = \sum_{i} \text{Row}_i.\text{TotalPayment} + \text{LumpSumTotal}$$
     où $\text{LumpSumTotal} = \text{PrincipalApplied} + \text{PenaltyIncluded} + \text{UpfrontFeesInLumpSum}$.
4. **Taux prévisionnel non arrondi (`ReportForecast.ResolveLatestRatesAsync`)** :
   - Le taux unitaire hypothétique est évalué par `RateConverter.ConvertQuoted(1m, target with { DecimalPlaces = 16 }, quote.Source, quote.Target)` directement depuis les coefficients entiers officiels, sans jamais diviser un montant déjà arrondi.
5. **Validité décimale exacte des formules Extra (`HasTerminatingBase10Reciprocal`)** :
   - Une division par une constante non nulle $c = p / 10^k$ ($p \in \mathbb{Z}^*$) produit un décimal fini pour tout opérande décimal si et seulement si $|p| = 2^a \cdot 5^b$ ($a, b \in \mathbb{N}$). Tout autre facteur premier (3, 7, 11, …) est rejeté dès la validation de la définition.
6. **Distinction dates financières civiles / horodatages techniques UTC** :
   - Les dates financières (`DateOnly`) représentent des dates civiles locales ; les horodatages techniques (`DateTimeOffset` UTC) sont convertis via `TimeZoneInfo.ConvertTime(retrieved, clock.LocalTimeZone)` avant toute comparaison avec une date financière locale.

---

## 7. Exemples chiffrés de référence (indépendants de l’implémentation)

| Scénario | Entrées de référence | Calcul indépendant attendu | Résultat obtenu |
|---|---|---|---|
| **Budget custom inter-mois (`AUD-012`)** | `300,00 EUR`, `2026-04-15..2026-05-14` (30 j : 16 j en avril, 14 j en mai) | Avril : $300 \times 16/30 = 160,00$ EUR ; Mai : $300 \times 14/30 = 140,00$ EUR ; autres mois : `0,00 EUR` ; flux `[15/04..14/05]` = `120 + 80 = 200,00 EUR` | `160,00` / `140,00` / `300,00 EUR` ; réel `200,00 EUR` (exact) |
| **Budget custom inter-années (`JPY`/`KWD`/`EUR`/`TND`)** | `100 001` unités mineures sur `2026-11-15..2027-02-14` (4 mois) | Somme exacte des 4 mois = `100 001` unités mineures | `100 001` (écart `0`) |
| **Prêt `ConstantPrincipal` + `ReduceTerm` vs `ReducePayment` (`AUD-022`)** | `120 000 EUR`, `4 %`, `120` mois ($C = 1 000$ EUR/m), RA `48 000 EUR` après éch. 12 (solde `108 000 → 60 000 EUR`) | `ReduceTerm` : $60 000 / 1 000 = 60$ éch. restantes → **`72` lignes** ; `ReducePayment` : $60 000 / 108 = 555,56$ EUR/m → **`120` lignes** | `72` vs `120` lignes, `RemainingPrincipal = 0`, conservation exacte |
| **Prêt RA avant 1re échéance (`AUD-022`)** | `120 000 EUR`, frais `500 EUR`, pénalité `100 EUR`, RA total `120 000 EUR` à `idx = 0` | `TotalFees = 600 EUR`, `TotalCost = 600 EUR`, `TotalPaid = 120 600 EUR`, `0` ligne restante | `TotalFees = 600`, `TotalPaid = 120 600` (écart `0`) |
| **Taux FX prévisionnel haute précision (`AUD-014`)** | BCE `1 EUR = 1,1234 USD`, `1 EUR = 162,50 JPY` ; soldes `10 000 USD` + `162 500 JPY` | $10 000 / 1,1234 = 8 901,54887\ldots \to 8 901,55$ EUR + $162 500 / 162,50 = 1 000,00$ EUR = **`9 901,55 EUR`** | **`9 901,55 EUR`** (exact) |
| **Budget proratisé horizon partiel (`AUD-027`)** | Solde `1 000 EUR`, horizon `2026-04-16..2026-04-30` (15/30 j), budget avril `300 EUR` + 1 expiré + 1 futur | $1 000 - (300 \times 15 / 30) = 1 000 - 150 = \mathbf{850,00\text{ EUR}}$ | **`850,00 EUR`** (exact) |
| **Exposition investissement patrimoine (`AUD-040`)** | Espèces `1 000 EUR` + `10 × 110 USD` (`1 100 USD`), BCE `1 EUR = 1,10 USD` | `USD` natif `1 100,00 USD`, converti $1 100 / 1,10 = \mathbf{1 000,00\text{ EUR}}$, total patrimoine `2 000,00 EUR` | `1 100 USD` / `1 000,00 EUR`, `UsesPriorQuote = true` (exact) |

---

## 8. Résultats attendus et obtenus

Sur l’ensemble des **56 nouveaux tests automatisés M52** (`52` dans `Moneta.Tests` + `4` dans `Moneta.WpfTests`) et des **997 tests historiques** (incluant les 31 + 13 tests M51), **100 % des valeurs obtenues correspondent exactement aux valeurs attendues indépendantes**, sans aucune tolérance approximative ni ajustement artificiel de valeur attendue.

---

## 9. Tests ajoutés

1. **`tests/Moneta.Tests/Mission52FinancialAccuracyTests.cs`** (**52 cas de test**, `52/52` réussis en Debug & Release) :
   - Persistance & réouverture de budgets `Custom` mi-mois (clair + protégé + édition + Undo/Redo).
   - Projections de trésorerie avec remboursement anticipé (déduction capital + pénalité + détection découvert).
   - Sémantique `EvaluateAnnual` (`Monthly` vs `Annual` vs `Custom`), contrôle strict de périmètre/devise `Evaluate`/`EvaluateAnnual`, alertes `IncomeTarget` (J+1, mi-mois, fin de période).
   - Résolution exacte des taux prévisionnels (`ResolveLatestRatesAsync`) sans biais d’arrondi et avec comptes étrangers sans échéance.
   - Tests paramétrés de fuseaux horaires (`UTC+2`, `UTC+9`, `UTC+14`, `UTC-5`) et rejets de caches périmés / dates futures.
   - Tests paramétrés 3 décimales (`KWD`, `BHD`, `TND`) et non-régression d’ambiguïté (`EUR`, `JPY`).
   - Tests paramétrés multidevises sur 7 devises (`JPY`, `EUR`, `BYN`, `RUB`, `KWD`, `BHD`, `TND`) pour emprunts (`ConstantPayment`, `ConstantPrincipal`) et remboursements anticipés (`ReduceTerm` vs `ReducePayment`, `idx=0`, conservation exacte), ancrages fins de mois (31/01, 30/01, bissextile 2024).
   - Tests de conservation de répartition custom inter-années (`JPY`, `EUR`, `KWD`, `TND`).
   - Filtrage pré-introduction `Inforeuro` (`XCG`) et `Fed H.10` (`VES`).
   - Tests paramétrés de seuils budgétaires sur 4 locales (`fr-FR`, `de-DE`, `ru-RU`, `en-US`, 9 combinaisons).
   - Relevés bancaires réels OFX 1.x SGML, CSV (débits négatifs, milliers, en-tête malformé), QIF (`c`/`r`, milliers), sous-catégories `PrintableContent.Report.TypedRows`, verrouillage `CostMethod` + `LatestCurrencyBreakdown` + `UsesPriorQuote`, 29 février / an 0001 / `"others"` / règle orpheline, formules Extra (`/0`, `/3`, verrouillage en usage), `ScheduleTerms.Method`, `ReportCalendarCell.Average(0)` et `InvestmentQuoteCsv` (BOM + `'Z'`).
2. **`tests/Moneta.WpfTests/Mission52WpfTests.cs`** (**4 tests WPF STA**, `4/4` réussis en Debug & Release) :
   - `BudgetEditorWindow` (période `Custom` + seuils européens `"85,5; 100"` aller-retour).
   - `ReportsWindow` (affichage simultané des budgets `Monthly`, `Custom` et `Annual` recouvrant `04/2026`).
   - `InvestmentEditor` (désactivation effective de `currency` et `method` uniquement sur portefeuille contenant des opérations).
   - Audit visuel automatisé Light (`fr-FR`) / Dark (`en-US`) avec génération de captures PNG isolées.

---

## 10. Qualification Debug et Release

> *Note méthodologique : les durées ci-dessous sont des temps d’exécution de suites de tests (et non des benchmarks de performance applicative).*

| Vérification | Debug | Release | Statut |
|---|---|---|---|
| Compilation complète `Moneta.slnx` (12 projets, `TreatWarningsAsErrors=true`) | `0` erreur, `0` avertissement (`55,61 s`) | `0` erreur, `0` avertissement (`43,12 s`) | **RÉUSSI** |
| Suite complète `Moneta.Tests` (incluant M51, M52, `LocalizationTests`, compatibilité) | **`1 036 / 1 036`** (`0` échec, `0` ignoré, `4 m 33 s`) | **`1 036 / 1 036`** (`0` échec, `0` ignoré, `4 m 03 s`) | **RÉUSSI** |
| Suite complète `Moneta.WpfTests` (WPF STA isolé : M51 + M52) | **`17 / 17`** (`0` échec, `0` ignoré, `37 s`) | **`17 / 17`** (`0` échec, `0` ignoré, `41 s`) | **RÉUSSI** |
| **Total tests automatisés** | **`1 053 / 1 053`** | **`1 053 / 1 053`** | **RÉUSSI** |
| Vulnérabilités NuGet (`--vulnerable --include-transitive`, 12 projets) | — | **`0` paquet vulnérable** | **RÉUSSI** |
| Parité des ressources des 15 langues (`.resx`) | — | **`3 158` clés exactes dans chacun des 15 fichiers** | **RÉUSSI** |

---

## 11. Compatibilité du schéma et du format

- **Schéma SQLite** : **Schéma 14 strictement inchangé** (aucune table, colonne ou contrainte DDL ajoutée ou modifiée ; `AUD-007` résolu proprement par l’ordre de validation sans modification du schéma).
- **Format `.moneta` & chiffrement** : conteneur `.moneta` et enveloppe **MONETASE v1** strictement inchangés.
- **Compatibilité ascendante & non-régression M51** : 100 % des 997 tests historiques et M51 (verrous, sérialisation SQLite, pièces jointes, dossiers protégés, brouillons, confidentialité, migrations) réussissent en Debug et Release.

---

## 12. Contrôles visuels

Six captures WPF réelles (96 DPI, données 100 % synthétiques, profil isolé) ont été produites et inspectées visuellement en **Clair (`fr-FR`)** et **Sombre (`en-US`)** pour les interfaces modifiées :

| Interface inspectée | Thèmes & langues | Constat visuel |
|---|---|---|
| `BudgetEditorWindow` (période `Custom` + seuils décimaux) | Clair (`fr-FR`) & Sombre (`en-US`) | Alignements nets, champs `Date de début`/`Date de fin` équilibrés, affichage exact **`85,5; 100`** en `fr-FR` et **`85.5, 100`** en `en-US`, contraste lisible, boutons compacts. |
| `ReportsWindow` (onglet Budgets, vue `04/2026`) | Clair (`fr-FR`) & Sombre (`en-US`) | Les 3 budgets recouvrants (`Budget Mensuel`, `Enveloppe Annuelle`, `Séjour Printemps`) s’affichent simultanément avec montants formatés par locale (`500,00 EUR` / `500.00 EUR`). *(Les libellés anglais préexistants `Target Visit`/`Stay` relèvent d’`AUD-028`, hors périmètre M52.)* |
| `InvestmentsWindow` (éditeur de portefeuille avec transactions) | Clair (`fr-FR`) & Sombre (`en-US`) | Les listes `Devise` (`EUR · Euro`) et `Méthode de coût` (`FIFO`) apparaissent proprement désactivées et lisibles dans les deux thèmes ; les autres champs restent actifs. |

Aucun défaut visuel n’a été introduit sur les interfaces modifiées.

---

## 13. Risques résiduels

1. **Modification d’une formule Extra en usage (`AUD-042`)** : le verrouillage empêche toute incohérence silencieuse sur les écritures historiques. Un éventuel parcours explicite de recalcul en masse avec prévisualisation/confirmation pourra être proposé ultérieurement si les utilisateurs le demandent.
2. **Budgets multicomptes partiellement couverts en projection (`AUD-027`)** : un budget portant sur `{A, B}` n’est plus imputé à 100 % sur `{A}` seul (il est exclu avec avertissement) ; il reste recommandé d’inclure l’ensemble des comptes du budget lors d’une projection combinée.
3. **Limites hors périmètre M52** : les performances sur très gros fichiers (`AUD-009`, `AUD-021`, `AUD-032`), la relecture linguistique anglaise (`AUD-028`), les finitions UI/DPI/menus (`AUD-025`, `AUD-026`, `AUD-029`, `AUD-043`, `AUD-044`), le canal `1.0.0 Stable` (`AUD-018`, `AUD-033`, `AUD-035`) et le faux test v10→v11 (`AUD-010`) restent ouverts pour leurs missions dédiées.

---

## 14. Constats reportés et justification

- **`AUD-040` (sous-volet division inverse inter-lots FIFO)** : volontairement reporté à la phase pré-1.0.0 (`M58`) conformément à `docs/BETA_0_9_0_RECOMMENDED_ROADMAP.md` (Section 5), car le regroupement de fractions entre lots distincts modifie les règles d’identification de lots FIFO et requiert un contrat dédié.
- **`AUD-009`, `AUD-021`, `AUD-032`, `AUD-045`** (performances stockage, polling 60 s, pic RAM protégé `6,34×`) : hors périmètre M52 (Section 13), relèvent de la mission dédiée performances/stockage.
- **`AUD-010`, `AUD-018`, `AUD-025`, `AUD-026`, `AUD-028`, `AUD-029`, `AUD-033`, `AUD-035`, `AUD-043`, `AUD-044`, `AUD-047`, `AUD-048`, `AUD-050`–`AUD-055`** : hors périmètre M52 (UI/i18n, mises à jour/provenance, tests historiques/migrations, contrat 1.0.0).

---

## 15. Fichiers modifiés et état Git

- **Branche** : `main` (aucun push, aucun tag, aucun installateur).
- **Commit documentaire M50 préalable** : `f8332b2` (`docs/MISSION_50_AUDIT_REPORT.md`, `docs/BETA_0_9_0_RECOMMENDED_ROADMAP.md`).
- **Fichiers créés (M52)** :
  - `tests/Moneta.Tests/Mission52FinancialAccuracyTests.cs`
  - `tests/Moneta.WpfTests/Mission52WpfTests.cs`
  - `docs/MISSION_52_REPORT.md`
- **Fichiers modifiés (37 fichiers)** :
  - `Moneta.Core` (15) : `BudgetAdvanced.cs`, `CategorizationRules.cs`, `FinancialAnalytics.cs`, `FinancialCalculator.cs`, `FinancialReports.cs`, `ForecastScenarios.cs`, `HistoricalRateResolver.cs`, `Investments.cs`, `InvestmentValuation.cs`, `LoanCalculator.cs`, `MoneyInput.cs`, `ReportCalendar.cs`, `ReportForecast.cs`, `Scheduling.cs`, `Presentation/MainViewModel.ExtraFields.cs`
  - `Moneta.Infrastructure` (10) : `ExchangeRates/OfficialRateParsers.International.cs`, `Exports/PrintableContent.cs`, `Imports/{BankStatementReader,BankStatementReader.Ofx,BankStatementReader.Qif,InvestmentQuoteCsv}.cs`, `Storage/{MonetaFile.Analysis,MonetaFile.ExtraFields,MonetaFile.Planning,MonetaFile.Schema}.cs`
  - `Moneta.App` (4) : `BudgetEditorWindow.xaml.cs`, `InvestmentEditor.cs`, `ReportsWindow.xaml.cs`, `Moneta.App.csproj`
  - Copyrights & configuration (6) : `Directory.Build.props`, `LICENSE`, `README.md`, `README.fr.md`, `packaging/Moneta.iss`, `docs/LEGAL_AND_LICENSE_AUDIT.md`
  - Documentation technique (2) : `docs/ARCHITECTURE.md`, `docs/PLANNING_LOANS_RULES.md`
- **Intégrité du dépôt** : aucun fichier temporaire MSBuild, aucune donnée personnelle, aucun fichier de profil local.

---

## 16. Recommandations pour la M53 (Qualification & publication `0.8.2 Alpha`)

1. **Vérifier l’alignement de version et de provenance** avant la génération de l’installateur `0.8.2 Alpha` (`<VersionPrefix>`, notes de version `0.8.2.md`, arbre Git propre).
2. **Exécuter la qualification VM dédiée** (installation propre, mise à niveau `0.8.1 → 0.8.2`, vérification `LICENSE` et `VersionInfoCopyright` `Copyright (c) 2026–2027 Roman Cuisset` dans les propriétés binaires et de l’installateur).
3. **Conserver le périmètre `0.8.2 Alpha`** sans commencer les chantiers Beta 0.9.0 (`AUD-009`/`AUD-032`/`AUD-028`/`AUD-018`) avant validation explicite de la publication `0.8.2 Alpha`.

---

## 17. Verdict GO / NO-GO pour la qualification de Moneta 0.8.2 Alpha

### **VERDICT : GO**

Tous les critères de sortie de la Mission 52 sont remplis :
- **17 / 17** constats AUD du périmètre traités et démontrés par preuves avant/après indépendantes.
- **`1 053 / 1 053`** tests automatisés réussis en **Debug** et **Release** (`1 036` `Moneta.Tests` + `17` `Moneta.WpfTests`), `0` erreur, `0` avertissement.
- **`0`** vulnérabilité NuGet, **`15 / 15`** langues à **`3 158`** clés, Schéma SQLite **14** et **MONETASE v1** préservés.
- Captures visuelles Clair/Sombre inspectées sans défaut, copyrights actualisés proprement (`Copyright (c) 2026–2027 Roman Cuisset`) avec respect strict de la licence MIT et des notices tierces.

Moneta est prête pour la **Mission 53** (qualification et publication de **Moneta 0.8.2 Alpha**), en attente d’autorisation explicite.
