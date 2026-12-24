# Moneta — Document de transmission vers la mission 40

Ce document fournit un contexte autonome et concis à l’issue de la **mission 39** (deuxième des quatre missions préparant la **0.6.0 Alpha**).

---

## 1. État exact du projet

- **Version publique actuelle :** `0.5.0 Alpha` (tag `v0.5.0`, inchangée).
- **Version en préparation sur `main` :** `0.6.0 Alpha` (non publiée, aucun tag `v0.6.0`, aucune modification du site `moneta-site`).
- **Missions achevées pour la 0.6.0 :**
  - **Mission 38 :** 15 langues hors ligne, formats régionaux dissociés, 32 fournisseurs officiels de change (154/154 devises couvertes).
  - **Mission 39 :** tableau de bord financier, indicateurs, comparaisons temporelles, patrimoine historique multidevise en passe unique SQLite, décomposition des effets de change, 6 graphiques WPF, regroupements **Tiers** et **Mode de paiement**, garde-fous d’introduction officielle des devises (`ZWG`, `XCG`, etc.) avec matrices corrigées, et duplication rapide BankPerfect dans la barre de saisie.
- **Mission suivante (non démarrée) :** **Mission 40** — budgets annuels multi-catégories, prévisions avancées, amortissement des emprunts et catégorisation automatique.
- **Mission finale 0.6.0 :** **Mission 41** — optimisation, campagne exhaustive de performances, qualification Windows physique (multi-DPI, lecteur d’écran, installateur, mise à jour) et publication `0.6.0 Alpha`.

---

## 2. Nouveaux modules et invariants à préserver

| Module | Rôle |
|---|---|
| `src/Moneta.Core/CurrencyHistory.cs` | Dates officielles d’introduction ISO 4217 pour 38 devises modernes/redénominées (`ZWG` = `2024-06-25`, `XCG` = `2025-03-31`, `SLE`, `VES`, `MRU`, `STN`, `BYN`, etc.). Vérifiées dans `RateRules.Validate` et `HistoricalValuation.ValueBatchAsync`. |
| `src/Moneta.Core/FinancialAnalytics.cs` | `ReportPeriodPreset` (dont `Last12Months`), `ReportComparisonMode`, `ComparisonDelta`, `FinancialIndicators`, `NetWorthSeries`, `FxDecomposition` et `NetWorthEngine`. |
| `src/Moneta.Infrastructure/Storage/MonetaFile.NetWorth.cs` | Lecture chronologique en passe unique `O(N + P × A)` en `BigInteger` pour le patrimoine historique multidevise. |
| `src/Moneta.App/ReportPlots.cs` | 6 modes graphiques WPF natifs (`DrawingContext`, clair/sombre, 15 langues, infobulles au survol, 0 dépendance tierce). |
| `src/Moneta.App/ReportsWindow.*` | Onglet `Tableau de bord` (`DashboardView = -2`), comparaisons, regroupements `Payee`/`PaymentMethod`, exports unifiés via `PrintableContent.Report`. |
| `src/Moneta.App/QuickEntry.*` | Duplication rapide style BankPerfect sur simple clic (7 champs), protection des brouillons en cours, refus des virements/ventilations, bouton compact **Vider** (`×`), duplication volontaire à l’identique autorisée. |

**Schémas de stockage :**
- Dossier financier `.moneta` : **schéma 10** (inchangé, 0 migration).
- Préférences locales `settings.json` : **schéma 7** (inchangé).
- Caches de taux : **schéma 1** (`NBRB`/`CBR`) et **schéma 2** (30 autres fournisseurs).

**Localisation :** **2 675 clés** par langue × **15 langues** (40 125 chaînes NFC). Toute nouvelle chaîne ajoutée en mission 40 **doit être ajoutée immédiatement dans les 15 `.resx`** en suivant le glossaire de [LOCALIZATION.md](LOCALIZATION.md).

---

## 3. Références et documentation clé

- [FINANCIAL_ANALYTICS.md](FINANCIAL_ANALYTICS.md) — formules financières, patrimoine historique et décomposition des effets de change.
- [OFFICIAL_RATE_PROVIDERS.md](OFFICIAL_RATE_PROVIDERS.md) — 32 fournisseurs et sémantique corrigée des dates des matrices `currency-coverage-matrix.csv` / `.json`.
- [CURRENCIES_AND_SETTINGS.md](CURRENCIES_AND_SETTINGS.md) — catalogue ISO 4217 et garde-fous `CurrencyHistory`.
- [LOCALIZATION.md](LOCALIZATION.md) — 15 langues, glossaire financier et validation.
- [UI_MENU_MAP.md](UI_MENU_MAP.md) — tableau de bord, duplication rapide et menus actifs.

---

## 4. Résultats de qualification de référence (Mission 39)

- **Debug :** **0 erreur**, **0 avertissement**, **849 / 849** tests réussis (0 échec, 0 ignoré).
- **Release :** **0 erreur**, **0 avertissement**, **849 / 849** tests réussis (0 échec, 0 ignoré).
- **WPF Release :**
  - Listes déroulantes historiques : **0 / 300** échec.
  - Saisie répétée (Mission 36) : **4 / 4 PASS** + recherche 10 000 références (**339 ms**).
  - Duplication rapide (Mission 39) : **3 / 3 PASS** (`fr-FR`, `en-US`, `de`).
  - Tableau de bord / Graphiques / Rapports (Mission 39) : **14 / 14 PASS** (7 langues × 2 thèmes, `NetWorth = 3 550,00 EUR`, `SavingsRate = 57,8 %`).
  - Matrice langues × thèmes (Mission 38) : **30 / 30 PASS**, **0 défaut de disposition**.
- **Sécurité / dépendances :** **0 vulnérabilité NuGet**, **0 nouvelle dépendance**.
- **Performance :** `ReadNetWorthHistory` sur 50 000 opérations synthétiques exécuté en passe unique (`< 5 s` en Debug, validé contre `ReadHistoricalBalance`).

---

## 5. Commandes de qualification utiles

```powershell
# Compilation et tests complets Debug / Release
dotnet build Moneta.slnx -c Debug --no-restore -m:1 --disable-build-servers
dotnet test tests\Moneta.Tests -c Debug --no-build
dotnet build Moneta.slnx -c Release --no-restore -m:1 --disable-build-servers
dotnet test tests\Moneta.Tests -c Release --no-build

# Régénération déterministe des matrices de couverture des devises
$exe = "tests\Moneta.DropDownTests\bin\Release\net10.0-windows\Moneta.DropDownTests.exe"
& $exe --generate-coverage-matrix "."

# Campagnes WPF Release
& $exe
& $exe --mission36-entry
& $exe --mission39-entry
& $exe --mission39-reports private\mission-39\captures
& $exe --mission38 private\mission-39\m38-captures

# Audit NuGet
dotnet list Moneta.slnx package --vulnerable --include-transitive
```

---

## 6. Limites connues à reporter vers les missions 40 et 41

1. Les 13 langues ajoutées en mission 38 et les 48 clés de mission 39 n’ont pas encore été relues par des locuteurs natifs humains.
2. Les comparaisons automatiques utilisent uniquement le cache local (`CacheOnly`) pour éviter de doubler les requêtes réseau.
3. Les dates d’ouverture/fermeture bancaires historiques ne figurent pas dans le schéma SQLite 10 et ne sont donc pas inventées.
4. La campagne exhaustive de performances (100 000+ écritures, PDF géants) et les essais physiques Windows multi-DPI / lecteur d’écran / installateur restent réservés à la **mission 41**.
