# Moneta — Document de transmission vers la mission 41

Ce document fournit un contexte autonome et concis à l’issue de la **mission 40** (troisième des quatre missions préparant la **0.6.0 Alpha**).

---

## 1. État du projet à l’issue de la mission 40

- **Version publique actuelle :** `0.5.0 Alpha` (tag `v0.5.0`, inchangée).
- **Version en préparation sur `main` :** `0.6.0 Alpha` (non publiée, aucun tag `v0.6.0`, aucun installateur publié, aucune modification du site `moneta-site`).
- **Missions achevées pour la 0.6.0 :**
  - **Mission 38 :** 15 langues hors ligne, formats régionaux dissociés, 32 fournisseurs officiels de change (154/154 devises).
  - **Mission 39 :** tableau de bord financier, indicateurs, comparaisons temporelles, patrimoine historique multidevise en passe unique SQLite, décomposition des effets de change, 6 graphiques WPF, regroupements Tiers/Mode, garde-fous `CurrencyHistory`, duplication rapide BankPerfect.
  - **Mission 40 :** budgets mensuels/annuels/personnalisés avancés, ventilation mensuelle exacte, alertes budgétaires configurables, projections de trésorerie multi-horizons/multi-sources (protection anti-double comptage), simulateur de scénarios isolé, calculateur d’emprunts et tableaux d’amortissement (taux nul, échéances constantes, amortissement constant, remboursements anticipés, intégration échéancier), règles de catégorisation automatique locales (priorités, conflits, protection des choix manuels et BankPerfect, application en masse atomique), exports unifiés et localisation dans les **15 langues**.
- **Mission suivante (finale 0.6.0) :** **Mission 41** — qualification finale complète, benchmarks exhaustifs, essais physiques Windows, vérification des traductions et publication `0.6.0 Alpha`.

---

## 2. Nouveaux modules et invariants de la mission 40

| Module | Rôle |
|---|---|
| `src/Moneta.Core/BudgetAdvanced.cs` | `BudgetKind`, `BudgetPeriodKind`, `BudgetAlertLevel`, `BudgetAllocation`, `BudgetOverlap`, évaluation annuelle et gestion des remboursements. |
| `src/Moneta.Core/ForecastScenarios.cs` | `ForecastHorizon`, `ForecastSourceMode`, `ForecastFxMode`, `ScenarioDefinition`, `CashFlowProjectionEngine` (protection anti-double comptage et isolation totale). |
| `src/Moneta.Core/LoanCalculator.cs` | `LoanTerms`, `LoanCalculator` (3 modes, devises 0/2/3 décimales, fin de mois, solde final exactement nul), `EarlyRepaymentComparison`, `LoanIntegration`. |
| `src/Moneta.Core/CategorizationRules.cs` | `RuleConditions`, `CategoryRule`, `RuleEngine` (100 % local, `CompareInfo`, priorités déterministes, conflits, protection choix manuels / rapprochés / virements / ventilations). |
| `src/Moneta.Infrastructure/Storage/MonetaFile.Planning.cs` | Schéma SQLite **11** (`BudgetDefinitions`, `CategoryRules`, `Loans`) et migration additive `v10-to-v11`. |
| `src/Moneta.Core/Presentation/MainViewModel.Planning.cs` | Opérations brouillon `Undo`/`Redo` (`Ctrl+Z`/`Ctrl+Y`) pour règles, emprunts et copie annuelle des budgets. |
| `src/Moneta.App/LoanWindow.*` | Interface simulateur de crédit (`Ctrl+L`), amortissement, remboursement anticipé et génération confirmée d’échéances. |
| `src/Moneta.App/RulesWindow.*` | Interface de gestion des règles automatiques et prévisualisation/application en masse. |
| `src/Moneta.App/ScenarioWindow.*` | Interface isolée de simulation et comparaison de scénarios financiers. |
| `src/Moneta.App/BudgetEditorWindow.*` & `ReportsWindow.*` | Budgets mensuels/annuels/personnalisés, vue Jan–Déc, alertes, projections multi-horizons et bandeaux compacts au tableau de bord. |

**Schémas de stockage :**
- Dossier financier `.moneta` : **schéma 11** (migration additive `v10-to-v11`, condensats v8–v10 préservés à l’identique).
- Préférences locales `settings.json` : **schéma 7** (inchangé).
- Caches de taux : **schéma 1** (`NBRB`/`CBR`) et **schéma 2** (30 autres fournisseurs).

**Localisation :** **+195 clés** ajoutées immédiatement dans les **15 langues** (en Unicode NFC).

---

## 3. Points obligatoires restant à qualifier en mission 41

1. **Performances de l’autocomplétion :** comparaison reproductible entre les **106 ms** (mission 38) et **339 ms** (mission 39) sur 10 000 références.
2. **Performances historiques isolées en Release :** mesures stables sur dossiers synthétiques.
3. **Charge à grande échelle :** dossiers synthétiques de **50 000** et **100 000** opérations (ou davantage si pertinent), incluant budgets annuels, règles en masse et exports PDF.
4. **Duplication rapide BankPerfect :** qualification approfondie dans les **15 langues** et les **2 thèmes**.
5. **Nouveaux rapports et graphiques (mission 39) :** qualification visuelle approfondie dans les 15 langues et 2 thèmes.
6. **Limitation `CacheOnly` des comparaisons historiques :** lisibilité et communication utilisateur.
7. **Nouveaux modules de la mission 40 :** qualification WPF approfondie et inspection visuelle Light/Dark (15 langues) des budgets mensuels/annuels, prévisions, scénarios, emprunts/amortissement et règles de catégorisation.
8. **Migrations complètes :** vérification de toutes les migrations (`v1..v10 → v11`) sur copies, avec dossiers riches contenant des coordonnées bancaires, ventilations, budgets, échéanciers, rapports figés.
9. **Sauvegardes et restaurations :** contrôle exhaustif incluant `BudgetDefinitions`, `CategoryRules`, `Loans`.
10. **Cycle de vie Windows :** installation propre, désinstallation, mise à jour intégrée réelle depuis la version publique **0.5.0 Alpha**.
11. **Essais physiques Windows :** multi-DPI, accessibilité / lecteur d’écran, navigation clavier complète et impression réelle selon les moyens disponibles.
12. **Relecture linguistique :** vérification de cohérence des traductions dans les 13 langues ajoutées en mission 38 et des nouvelles clés des missions 39–40 (non relues par des locuteurs natifs).
13. **Publication et site :** uniquement en mission 41 après validation finale GO (`v0.6.0` tag, release GitHub, installateur, mise à jour de `moneta-site`).
