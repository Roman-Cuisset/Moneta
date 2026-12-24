# Moneta — Rapports financiers avancés, tableau de bord et patrimoine historique

Ce document décrit les règles de calcul, les formules financières exactes, la méthodologie de valorisation historique multidevise et la décomposition des effets de change introduites lors de la **mission 39** (version cible **0.6.0 Alpha**, non publiée).

> **Invariants :** Aucun calcul monétaire n’utilise de nombres flottants binaires (`double`/`float`). Toutes les opérations reposent sur des entiers d’unités mineures SQLite, des `decimal` et des fractions rationnelles exactes (`RateConverter.Fraction`), avec arrondi unique `MidpointRounding.ToEven` à la précision native de la devise cible. Le schéma SQLite financier reste inchangé (**schéma 10**).

---

## 1. Tableau de bord financier (`Reports → Tableau de bord`)

Le tableau de bord est le premier onglet de `ReportsWindow` (`ReportsWindow.DashboardView = -2`), ouvert à la demande depuis **Rapports → Tableau de bord** sans alourdir le démarrage de `MainWindow`.

Par défaut, il s’ouvre sur les **12 derniers mois** avec comparaison sur la **période précédente** :

- **Cartes de patrimoine (ligne 1) :** Patrimoine net, Avoirs (soldes positifs), Dettes (soldes négatifs), Solde consolidé.
  - Si la période sélectionnée s’étend au-delà de la date observée (`Through > ObservedThrough`, ex. mois ou année en cours), le tableau de bord affiche le **dernier instantané historique observé** (`min(Through, ObservedThrough)`, typiquement aujourd’hui) accompagné du badge **Période incomplète** et de la mention explicite « Au `<date>` ».
  - Si au moins un compte du périmètre manque d’une cotation historique admissible à cette date, le résultat consolidé est affiché **Indisponible** (jamais `0`).
- **Cartes de flux (ligne 2) :** Revenus connus, Dépenses connues, Épargne nette, Taux d’épargne.
- **Graphiques intégrés (ligne 3) :** Évolution du patrimoine net (avec courbe de comparaison en pointillés) et Principales dépenses par catégorie (anneau).
- **Analyses complémentaires (ligne 4) :** Moyennes mensuelles, Décomposition des effets de change, Répartition des avoirs par devise.

---

## 2. Formules exactes des indicateurs financiers (`FinancialIndicators`)

| Indicateur | Formule | Cas non calculable |
|---|---|---|
| Revenus (`Income`) | $\sum \text{Crédits valorisés}$ (hors virements internes) | Montant connu partiel signalé si `MissingFlowCount > 0` |
| Dépenses (`Expenses`) | $\sum \|\text{Débits et frais valorisés}\|$ (hors virements internes) | Montant connu partiel signalé si `MissingFlowCount > 0` |
| Épargne nette (`NetSavings`) | $\text{Income} - \text{Expenses}$ | Affichée **Indisponible** si `MissingFlowCount > 0` |
| Taux d’épargne (`SavingsRate`) | $\text{Round}_1\left(\frac{\text{NetSavings}}{\text{Income}} \times 100\right)$ | **`null` (Indisponible)** si `Income <= 0`, flux incomplets ou débordement |
| Moyennes mensuelles | $\frac{\text{Indicateur}}{\text{ElapsedMonths}}$ (arrondi au pair à la précision cible) | **`null`** si `ElapsedMonths <= 0` ; moyenne nette **`null`** si flux incomplets |
| Avoirs (`TotalAssets`) | $\sum_{i : V_i > 0} V_i$ | **`null`** si un compte manque de cotation |
| Dettes (`TotalLiabilities`) | $\sum_{i : V_i < 0} V_i$ (négatif) | **`null`** si un compte manque de cotation |
| Patrimoine net (`NetWorth`) | $\text{TotalAssets} + \text{TotalLiabilities} = \sum_i V_i$ | **`null`** si un compte manque de cotation |
| Écart absolu (`ComparisonDelta.Absolute`) | $\text{Current} - \text{Previous}$ | **`null`** si l’une des deux valeurs est indisponible |
| Écart relatif (`ComparisonDelta.Percent`) | $\text{Round}_1\left(\frac{\text{Current} - \text{Previous}}{\text{Previous}} \times 100\right)$ | **`null`** si `Previous <= 0`, valeur absente ou débordement |

**Périodes prises en charge (`ReportPeriodPreset`) :** Mois, Trimestre, Année, 12 derniers mois, Personnalisée.

**Comparaisons (`ReportComparisonMode`) :** Aucune, Période précédente (décalage calendaire exact lorsque aligné sur des mois complets, sinon décalage du même nombre de jours), Même période de l’année précédente.

---

## 3. Regroupements et invariants comptables

`ReportGrouping` prend désormais en charge **7 axes** :
1. `Category` (catégorie parente)
2. `Subcategory` (sous-catégorie)
3. `Account` (compte)
4. `NativeCurrency` (devise native)
5. `Month` (mois calendaire)
6. `Payee` (tiers — clé stable `"no-payee"` si absent) *(nouveau mission 39)*
7. `PaymentMethod` (mode de paiement — clé stable `"no-method"` si absent) *(nouveau mission 39)*

Les propriétés `PayeeId`, `Payee`, `PaymentMethodId`, `PaymentMethod` sont sérialisées de manière facultative (`JsonIgnoreCondition.WhenWritingNull`) dans `ReportSubject`, garantissant une **rétrocompatibilité intégrale** avec tous les rapports figés v1 et v2 déjà enregistrés.

- **Pas de double comptage :** chaque opération non ventilée et chaque part de ventilation constitue exactement une `ReportLine`. Une catégorie parente et ses sous-catégories ne sont jamais additionnées deux fois.
- **Virements et frais :** dans les rapports de flux, les deux jambes principales d’un virement sont exclues ; les frais séparés restent comptabilisés. Dans le patrimoine historique, les virements **internes** au périmètre s’annulent naturellement ; les virements traversant les limites du périmètre apparaissent comme des variations nettes de flux.

---

## 4. Patrimoine historique multidevise (`MonetaFile.ReadNetWorthHistory` + `NetWorthEngine`)

### Algorithme en passe chronologique unique

Pour éviter de recalculer l’intégralité du registre à chaque point temporel :

1. `NetWorthSeries.BuildSnapshotDates` sélectionne jusqu’à **120 dates de contrôle** :
   - ≤ 31 jours : pas quotidien ;
   - 32–120 jours : pas hebdomadaire ;
   - > 120 jours : fins de mois + bornes exactes (échantillonnage déterministe si > 120 points).
2. `MonetaFile.ReadNetWorthHistory` lit les soldes initiaux puis parcourt **une seule fois** la table `Transactions` (`ORDER BY date, transaction_id`) en accumulant les soldes natifs en `BigInteger` (complexité **O(N + P × A)**).
3. `NetWorthEngine.ComputeAsync` soumet les besoins de valorisation à `HistoricalValuation.ValueBatchAsync` en **un seul lot**, qui déduplique automatiquement toutes les publications par `(Fournisseur, Date)`.

### Règles de sécurité historique

- **Jamais de taux actuel sur une date passée :** chaque point `d` utilise uniquement une publication d’effet `<= d` admissible pour le fournisseur concerné.
- **Jamais de cotation antérieure à l’existence d’une devise :** `CurrencyHistory` + `RateRules.Validate` + `HistoricalValuation.ValueBatchAsync` bloquent les requêtes avant la date officielle d’introduction (`ZWG` : `2024-06-25`, `XCG` : `2025-03-31`, `SLE` : `2022-07-01`, `VES` : `2018-08-20`, etc.).
- **Cotation manquante :** le point est marqué `NetWorth = null` (jamais `0`), les devises absentes sont recensées et le graphique **interrompt la ligne** en affichant un marqueur creux d’alerte.
- **Dates d’ouverture/fermeture :** le schéma SQLite 10 ne stocke pas de date bancaire d’ouverture ni de date historique de clôture ; Moneta n’en invente aucune. Les soldes initiaux et écritures enregistrées jusqu’à la date `d` servent de base exacte.

---

## 5. Décomposition des variations de change (`FxDecomposition`)

Entre deux dates complètes $t_0 < t_1$ couvrant les mêmes comptes $i$ :

- **Variation globale :** $\Delta V = V(t_1) - V(t_0)$
- **Effet des variations de soldes valorisées (`FlowEffect`)** (valorisé au taux de fin de période — distinct du flux net comptable revenus − dépenses lorsque des virements traversent les limites du périmètre) :
  $$\text{FlowEffect} = \sum_i \bigl(B_i(t_1) - B_i(t_0)\bigr) \cdot R_i(t_1)$$
- **Effet des taux de change** (appliqué au solde d’ouverture $B_i(t_0)$) :
  $$\text{FxEffect} = \sum_i B_i(t_0) \cdot \bigl(R_i(t_1) - R_i(t_0)\bigr)$$
- **Écart d’arrondi explicite :**
  $$\text{RoundingResidual} = \Delta V - (\text{FlowEffect}_{\text{arrondi}} + \text{FxEffect}_{\text{arrondi}})$$

Tous les calculs intermédiaires sont effectués en fractions rationnelles exactes (`RateConverter.DecomposeNetWorthChange`), avec arrondi final unique `ToEven`. Si l’une des deux extrémités est incomplète (cotation manquante), `Decomposition` vaut **`null`** et l’interface affiche explicitement qu’elle est indisponible.

---

## 6. Graphiques et exports

- **6 modes dans `ReportPlots` (WPF natif `DrawingContext`, thèmes clair/sombre, 15 langues, infobulles au survol, 0 dépendance graphique tierce) :**
  0. Répartition des dépenses (anneau)
  1. Dépenses par mois (histogramme)
  2. Recettes et dépenses par mois (histogramme comparatif)
  3. Évolution du patrimoine net (courbe + courbe comparée + marqueurs de points manquants)
  4. Flux net cumulé (courbe)
  5. Avoirs et dettes par compte (barres horizontales divergentes)
- **Exports unifiés (`PrintableContent.Report`) :** CSV, Excel `.xlsx`, PDF, Aperçu avant impression et impression Windows reprennent les mêmes indicateurs du tableau de bord, séries de patrimoine et décomposition des effets de change que ceux affichés à l’écran, avec provenance des taux.

---

## 7. Limites connues

- Les budgets avancés, prévisions multi-horizons, scénarios isolés, amortissements d’emprunts et règles de catégorisation automatique ont été livrés en **mission 40** et sont documentés dans [PLANNING_LOANS_RULES.md](PLANNING_LOANS_RULES.md). Le tableau de bord intègre des bandeaux compacts de synthèse budgétaire et des emprunts.
- Les comparaisons automatiques utilisent uniquement les cours déjà présents en cache (`CacheOnly`) par défaut afin d’éviter de doubler les requêtes réseau ; lorsqu’une cotation manque, l’interface affiche les devises et dates concernées ainsi qu’un bouton explicite **Compléter les cours manquants**.
- Le tableau de bord ne dispose pas encore d’enregistrement de vues/graphiques personnalisés.
