# Budgets avancés, prévisions, scénarios, emprunts et règles automatiques

Ce document décrit les formules financières, conventions d’arrondi, politiques de priorité et limites introduites lors de la **mission 40** (version cible **0.6.0 Alpha**, non publiée).

> **Invariants :** Aucun calcul monétaire n’emploie de flottants binaires (`double`/`float`). Toutes les valeurs persistées utilisent des entiers d’unités mineures (`INTEGER`) ou des chaînes décimales canoniques (`TEXT`). Les montants natifs et les rapports figés ne sont jamais modifiés rétroactivement.

---

## 1. Budgets avancés (`BudgetPlan`, `BudgetAllocation`, `BudgetOverlap`)

- **Types pris en charge :**
  - `BudgetKind.Expense` (budget de dépenses).
  - `BudgetKind.IncomeTarget` (objectif de revenus).
- **Périodes prises en charge :**
  - `BudgetPeriodKind.Monthly` (mois calendaire, ancré au 1er du mois).
  - `BudgetPeriodKind.Annual` (année civile du 1er janvier au 31 décembre).
  - `BudgetPeriodKind.Custom` (plage inclusive bornée à `ReportCriteria.MaximumMonths`).
- **Répartition mensuelle exacte (`SplitAnnualExact` & `MonthPlannedMinor`) :**
  - Pour une enveloppe annuelle de $A$ unités mineures : quotient entier $q = \lfloor A / 12 \rfloor$, reste $r = A \bmod 12$. Les $r$ premiers mois reçoivent $q + 1$, les $12 - r$ suivants reçoivent $q$ ($\sum_{m=1}^{12} a_m = A$).
  - Un budget `Monthly` porte uniquement sur son mois civil (`Month..End`) et vaut `0` sur les autres mois dans `EvaluateAnnual`.
  - Un budget `Custom` répartit $A$ entre ses mois civils touchés proportionnellement au nombre exact de jours selon la méthode des plus forts restes en unités mineures (`BigInteger`, conservation exacte $\sum a_m = A$).
  - `Evaluate` et `EvaluateAnnual` vérifient systématiquement la correspondance de devise (`Target.Code == Plan.CurrencyCode`), la couverture de période, la couverture complète des comptes et l’absence de filtre de catégorie.
- **Seuils d’alerte configurables :** valeurs par défaut `75 %`, `90 %`, `100 %` (modifiables et désactivables par budget ; séparateur `;` privilégié en locales décimales à virgule via `FormatAlertThresholds`/`ParseAlertThresholds`). Pour `IncomeTarget`, `IncomeShortfall` est levé à l’échéance (`asOf >= End`) et jamais prématurément au premier jour de la période. Niveaux : `Future`, `OnTrack`, `Approaching`, `Reached`, `Exceeded`, `IncomeShortfall`, `InsufficientData`, `ZeroTarget`.
- **Mensuel constant (`ConstantMonthly`) :** enveloppe annuelle $A = 12 \times M$ (`checked`).
- **Copie d’une année vers une autre (`CopyToYear`) :** crée de nouveaux UUID indépendants sans altérer les données historiques.
- **Remboursements et pourcentages :**
  - Par défaut (`BudgetCreditMode.GrossExpenseOnly`, aligné sur `ReportContent.Budget`), les crédits enregistrés dans une catégorie associée à un budget de dépenses sont exposés séparément dans `SameCategoryCredits` et **ne sont jamais déduits silencieusement** comme des remboursements (`RefundAmount = 0`).
  - L’option explicite `BudgetCreditMode.TreatSameCategoryCreditsAsRefunds` permet de déduire ces crédits uniquement lorsque l’utilisateur sait que le périmètre ne contient que des remboursements (`NetActual = GrossExpense − RefundAmount`).
  - Le pourcentage de consommation (`RateConverter.Percentage`) **n’est jamais plafonné à 100 %** en affichage numérique (seule la barre visuelle WPF est bornée à `[0, 100]`).
  - Un budget de montant nul retourne un pourcentage `null` et le statut `ZeroTarget`.
- **Chevauchement (`BudgetOverlap.Detect`) :** deux budgets sont signalés en recouvrement lorsqu’ils partagent le même type, des périodes qui se coupent, au moins un compte commun et une intersection d’arbres catégorie/sous-catégorie. Leurs consommations ne sont jamais additionnées comme indépendantes.

---

## 2. Prévisions financières, trésorerie et scénarios (`CashFlowProjectionEngine`)

- **Horizons :** `30 jours`, `90 jours`, `6 mois`, `12 mois`, `Personnalisé`.
- **Sources de projection :**
  - `ScheduledOnly` : échéances enregistrées uniquement (hors virements internes et brouillons non enregistrés).
  - `BudgetAssumptions` : enveloppes budgétaires uniquement.
  - `Combined` : échéances + résidu budgétaire calculé **uniquement** lorsqu’une échéance peut être associée de manière fiable (même année, mois, devise, sens, compte **et** catégorie/sous-catégorie). Une échéance sans catégorie n’est jamais déduite artificiellement : les deux flux restent affichés séparément avec avertissement explicite (`Forecast.CombinedOverlapUncertain`). Une échéance d’une autre catégorie (ex. loyer vs budget alimentaire) ne réduit jamais un budget indépendant. Les budgets recouvrants ne peuvent pas revendiquer deux fois la même échéance. Les périodes partielles `Custom` sont proratisées au nombre exact de jours chevauchants.
- **Prévisions multidevises (aucune cotation officielle future inventée) :**
  - `NativeOnly` : devises natives uniquement ; le solde consolidé vaut `null` si une devise diffère de la devise cible.
  - `LatestOfficialHypothesis` : dernier taux officiel disponible appliqué comme **hypothèse constante** (avec date et mention explicite non officielle).
  - `ManualRateHypothesis` : taux hypothétiques saisis par l’utilisateur.
- **Simulation de scénarios (`ScenarioWindow`) :**
  - Strictement isolée du registre réel (`FinancialDocument`), des soldes et des rapports figés.
  - Prend en charge variation des revenus (%), variation des dépenses (%), événements ponctuels, taux de change hypothétiques, emprunt additionnel simulé et remboursement anticipé.

---

## 3. Calculateur d’emprunts et amortissement (`LoanCalculator`, `LoanIntegration`)

- **Modes d’amortissement :**
  - `ConstantPayment` (échéances constantes / annuité classique $P \cdot \frac{r}{1 - (1+r)^{-n}}$).
  - `ConstantPrincipal` (amortissement constant du capital).
  - `ZeroInterest` (taux nominal nul `0 %`).
- **Taux affichés :**
  - Taux nominal annuel $R$.
  - Taux périodique $r = R / m$ ($m \in \{1, 2, 4, 12\}$).
  - Taux effectif annuel théorique $\text{EAR} = (1 + r)^m - 1$ (hors frais et assurance).
  - **Limitation réglementaire :** ce calcul est strictement indicatif et ne constitue ni une offre bancaire contractuelle ni un calcul réglementaire du TAEG/APR.
- **Arrondis et dates :**
  - Arrondi `MidpointRounding.ToEven` à la précision native de la devise (`0`, `2`, `3` décimales testées : `JPY`, `EUR`, `KWD`).
  - Aucun remboursement négatif de capital.
  - La dernière échéance absorbe exactement le capital résiduel afin de garantir `RemainingPrincipal == 0` et $\sum \text{Principal} = \text{InitialPrincipal}$.
  - Dates avancées en préservant le jour d’ancrage, borné à la fin du mois cible (`31/01 → 28/02` ou `29/02`).
- **Remboursement anticipé :**
  - Modes `ReduceTerm` et `ReducePayment` distincts tant en `ConstantPayment` qu’en `ConstantPrincipal`.
  - Conservation exacte garantie pour tout `AfterInstallment >= 0` (y compris avant la première échéance et en remboursement total) : $\text{InitialPrincipal} + \text{TotalCost} = \text{TotalPaid} = \sum \text{Rows.TotalPayment} + \text{LumpSumTotal}$.
  - Les projections de trésorerie (`CashFlowProjectionEngine`) déduisent explicitement `LumpSumTotal` (capital remboursé + pénalité + frais initiaux éventuels) à `EventDate`.
  - Si la pénalité n’est pas renseignée (`null`), **elle n’est jamais supposée nulle** et un avertissement explicite est affiché.
- **Intégration à l’échéancier (`LoanIntegration.BuildSchedulePlans`) :**
  - Toujours explicite, prévisualisée et confirmée par l’utilisateur (compatible `Ctrl+Z`, `Ctrl+Y`, `Ctrl+S`).
  - Détection anti-doublon (`FindExistingSchedules`, `SchedulesMatch`) via marqueur `LoanId:` et correspondance de compte/libellé/type : une régénération sans modification ne crée aucun doublon ; une modification des paramètres propose explicitement le remplacement des seules échéances futures actives (l’historique déjà comptabilisé reste intact).
  - Les montants variables par échéance sont conservés dans `ScheduleAmountSeries`, et les ancrages de fin de mois (29/30/31 et années bissextiles) reproduisent exactement les dates de `LoanCalculator.AdvanceDate` sans dérive au 28.
  - Le remboursement du **capital** est modélisé en **virement interne** (`ScheduleKind.Transfer`) entre compte de paiement et compte de dette (neutre lorsque les deux comptes sont dans le périmètre, et traité en sortie réelle de trésorerie lorsque seul le compte de paiement est sélectionné).
  - Les **intérêts**, **frais** et **assurances** sont modélisés en **dépenses** (`ScheduleKind.Expense`).

---

## 4. Catégorisation automatique (`RuleEngine`)

- **100 % local et déterministe :** aucune IA distante, aucune transmission de données, aucune expression régulière non bornée (protection contre le ReDoS).
- **Conditions :** tiers, libellé, mode de paiement (`Contains`, `Equals`, `StartsWith`, `EndsWith`), comptes, devises, sens (`Any`/`Debit`/`Credit`), montant exact ou intervalle min/max, casse et accents configurables. Par défaut, la comparaison emploie **`CultureInfo.InvariantCulture.CompareInfo`** afin qu’un changement de langue d’interface (ex. `fr-FR` ↔ `tr`) ne modifie jamais silencieusement le résultat d’une règle enregistrée. Une surcharge explicite accepte une culture spécifique lorsque cela est volontairement demandé.
- **Politique de priorité et conflits :**
  - Les règles actives sont triées par `Priority` croissante puis `Id`.
  - **La première règle correspondante l’emporte**. Les autres règles correspondantes en conflit sont signalées dans `ConflictingRuleIds`.
- **Invariants de sécurité :**
  - Une règle ne modifie **jamais** le montant, la devise native, la date, les identifiants, les liens de virement, les ventilations ni l’état de rapprochement.
  - **Priorité aux choix manuels :** une suggestion ne remplace jamais une catégorie déjà renseignée ni une catégorie reprise volontairement via la duplication rapide BankPerfect.
  - **Application en masse :** prévisualisation explicite, exclusion stricte des opérations supprimées, rapprochées (`R`), virements et ventilations, exécution atomique compatible `Ctrl+Z`, `Ctrl+Y` et `Ctrl+S`.

---

## 5. Schéma SQLite 11 (migration additive `v10-to-v11`)

- Trois nouvelles tables `STRICT` (toutes les tables v1–v10 conservées à l’identique) :
  - `BudgetDefinitions` (`budget_id` FK `ON DELETE CASCADE`, `kind`, `period_kind`, `end_date`, `monthly_allocations`, `alert_thresholds`, `alerts_enabled`).
  - `CategoryRules` (`rule_id`, `name`, `priority`, `enabled`, `conditions_json`, FKs stables vers `Categories`, `Payees`, `PaymentMethods`, horodatages UTC).
  - `Loans` (`loan_id`, `name`, `currency`, `principal_minor`, `annual_rate_text`, `term_months`, `start_date`, `frequency`, `amortization_kind`, `fixed_payment_minor`, `fees_minor`, `insurance_per_period_minor`, FKs optionnelles vers `Accounts`, `notes`, horodatages UTC).
- Les budgets historiques de schéma 8–10 restent lisibles sans réécriture (défauts `Expense`, `Monthly`).
- Les manifestes de sauvegarde v8–v10 conservent exactement leur condensat historique.
