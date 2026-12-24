# Moneta 0.6.0 Alpha · Rapport final de qualification (Mission 41)

## 1. Résumé général et verdict

**Verdict final : GO** pour la publication de **Moneta 0.6.0 Alpha** (préversion Windows 11 x64).

- **Périmètre qualifié :** missions 38, 39, 40 et corrections finales de la mission 41 (15 langues, formats régionaux dissociés, 154 devises, 32 sources officielles de change, garde-fous historiques `CurrencyHistory`, tableau de bord, 6 graphiques, patrimoine historique multidevise, décomposition FX, duplication rapide BankPerfect, budgets avancés, prévisions combinées, scénarios isolés, calculateur d’emprunts, catégorisation automatique locale, exports/impression).
- **Compilations et tests :** `Moneta.Tests` **873/873** réussis en **Debug** (2 m 15 s) et **Release** (2 m 29 s), **0 erreur, 0 avertissement, 0 ignoré**.
- **Installateur :** `Moneta-0.6.0-win-x64.exe`, **69 221 563 octets**.
- **SHA-256 :** `93b8e58b48bc0b46f2b92ea109b3a56806bcf83873e072c0fdf91a6f92cecb72`.
- **Signature catalogue :** ECDSA P-256 (`Moneta.Release.Alpha.P256`), vérifiée (`ECDSA_VALID=True`), altération rejetée (`TAMPERED_REJECTED=True`).
- **Authenticode Windows :** `NotSigned` (non signé, documenté dans les notes et le guide).
- **Schémas :** financier SQLite **11** (`v10-to-v11`), préférences locales **7**, caches FX **1** (`NBRB`/`CBR`) et **2** (30 autres sources).
- **Localisation :** **15 langues**, **2 877 clés / langue**, **43 155 chaînes** en Unicode NFC (+7 clés ajoutées en mission 41).

## 2. Corrections fonctionnelles et de fiabilité réalisées

1. **Catégorisation automatique en saisie détaillée (`TransactionWindow.xaml.cs`)** : intégration du moteur `RuleEngine` existant pour suggérer catégorie, sous-catégorie, tiers et mode de paiement uniquement sur les champs vides non modifiés manuellement, avec garde anti-réentrance (`_applyingRule`) et sans écraser les choix manuels, la duplication rapide BankPerfect, les opérations rapprochées, les virements ou les ventilations.
2. **Correction de l’application des règles à l’import bancaire (`BankImportPlanner.cs`)** : `RuleEngine.ApplyToDraft` était calculé mais non conservé dans `working` (`row` non mis à jour) ; corrigé et vérifié par test (`Alimentation` renseigné si vide, `Tech` explicite préservé).
3. **Prévisions combinées sans double comptage ni correspondance inventée (`ForecastScenarios.cs`, `ReportForecast.cs`)** : ajout de `PlanId`, `Category` et `Subcategory` sur `ForecastRow`. En mode `Combined`, une échéance n’est déduite d’un budget que si année, mois, devise, sens, compte **et** catégorie/sous-catégorie correspondent de manière fiable. Les échéances sans catégorie conservent les deux flux séparément avec avertissement explicite (`Forecast.CombinedOverlapUncertain`). Les budgets recouvrants ne peuvent plus revendiquer deux fois la même échéance. Les périodes partielles `Custom` sont proratisées au nombre exact de jours.
4. **Remboursements et crédits de même catégorie (`BudgetAdvanced.cs`)** : ajout de `BudgetCreditMode` avec **`GrossExpenseOnly`** par défaut (aligné sur `ReportContent.Budget`) afin que les revenus ordinaires ne soient jamais assimilés silencieusement à des remboursements ; `SameCategoryCredits` reste exposé séparément, et `TreatSameCategoryCreditsAsRefunds` est opt-in explicite.
5. **Emprunts et génération anti-doublon (`LoanCalculator.cs`, `LoanWindow.xaml.cs`, `MainViewModel.Planning.cs`)** : ajout du marqueur `LoanId:`, de `FindExistingSchedules`, `SchedulesMatch` et `ReplaceLoanSchedulePlans`. Une régénération identique ne crée aucun doublon ; une modification propose le remplacement explicite des seules échéances futures actives (l’historique déjà comptabilisé reste intact), avec avertissement sur le montant fixe récurrent basé sur la première échéance. Correction des totaux de `CompareEarlyRepayment` via `RateConverter.SumRounded`.
6. **Stabilité des règles entre langues (`CategorizationRules.cs`, `MainViewModel.Planning.cs`, `RulesWindow.xaml.cs`)** : comparaison par défaut basculée sur `CultureInfo.InvariantCulture.CompareInfo` afin qu’un changement de langue d’interface (`fr-FR` ↔ `tr`…) ne modifie jamais silencieusement une règle enregistrée.
7. **Bogue critique de parsing décimal en locales à point de milliers (`LoanWindow.xaml.cs`, `ScenarioWindow.xaml.cs`, `BudgetEditorWindow.xaml.cs`)** : découvert par inspection visuelle de `loan-de-Light.png` — `"3.5"` en `de-DE` était lu comme **35 %** (901 188,46 EUR d’intérêts au lieu de 58 785,57 EUR). Corrigé par retrait de `AllowThousands` sur les champs de taux/seuils et initialisation localisée de `LoanRate.Text`.
8. **Défauts visuels corrigés (`LoanWindow.xaml`)** : largeurs ajustées en `MinWidth` pour supprimer les troncatures constatées en `fr-FR` (`Compte de paiement (optionn`) et `ru` (`Годовая ставка (%`, `Начальные комиссии`).
9. **Comparaisons historiques `CacheOnly` et `FlowEffect` (`ReportsWindow.xaml/.cs`, `PrintableContent.cs`)** : ajout de `Reports.FlowEffectNote` explicitant que `FlowEffect` reflète la variation nette des soldes valorisés au taux de fin de période, affichage des devises et dates manquantes en comparaison `CacheOnly`, et bouton explicite **Compléter les cours manquants** (`DashFetchComparisonBtn`).

## 3. Qualification des devises et des 32 sources officielles

Vérification HTTPS en direct via `OfficialRateClient`, `OfficialRateParsers` et `RateRules.Validate` (date cible `2026-12-23`, sans redirection ni cookies, délai 12 s / fournisseur) :

- **27/32 vérifiés en direct (`LIVE_OK`)** : `NBRB`, `CBR`, `ECB`, `BOC`, `NBP`, `CNB`, `BCB`, `NB`, `SR`, `BNR`, `NBU`, `TCMB`, `CFETS`, `NBK`, `CBA`, `NBG`, `RBA`, `BOI`, `NBPB`, `CBU`, `BNM`, `CBAR`, `BCRA`, `NBRM`, `NRB`, `CBBH`, `INFOREURO`.
- **5/32 non retournés lors de cet essai unique (vérifiés sur fixtures officielles)** : `FED` (publication hebdomadaire H.10 publiée le lundi), `CNBM` (mensuelle, dernier jour ouvré), `BOJ` (réponse vide pour `2026-12-23`, jour férié / non publié), `DN` et `NBT` (délai dépassé à 12 s).
- **Garde-fous historiques (`CurrencyHistory`)** : 38 devises modernes/redénominées (`ZWG`, `XCG`, `SLE`, `VES`, `MRU`, `STN`, `BYN`…) protégées ; aucune cotation antérieure à la date officielle d’introduction acceptée.

## 4. Duplication rapide BankPerfect et listes déroulantes

- **300/300** cas historiques de listes déroulantes réussis (`Failed 0/300`).
- **Duplication rapide (`--mission39-entry`)** : **PASS** en `fr-FR`, `en-US`, `de/de-DE` (7 champs repris, doublon strictement identique, modification unitaire/multiple, protection d’un brouillon modifié, `Vider`/`Échap`, refus sur virements et ventilations, changement de compte, devise 0 décimale `JPY`, conservation intégrale de l’original après sauvegarde/réouverture).
- **Saisie répétée (`--mission36-entry`)** : **PASS** Clair/Sombre × `fr-FR`/`en-US` (10 rapides + 10 détaillées par combinaison, **98 ms** sur 10 000 références filtrées vers 1 résultat).

## 5. Autocomplétion (mesure reproductible Release)

Corpus identique de 10 000 références synthétiques (avec accents et `İstanbul`), configuration Release, `Controls.xaml` + `Light.xaml` chargés (virtualisation réelle `VirtualizingStackPanel`), démarrage à froid + 15 répétitions à chaud alternant 5 requêtes (`cafe`, `mar`, `ref`, `ist`, `999`) :

| Langue | Froid (ms) | Médiane chaud (ms) | Min–Max (ms) | IQR (ms) | Allocations médiane (KiB) |
| --- | ---: | ---: | ---: | ---: | ---: |
| `fr-FR` | 630,03 | 197,94 | 177,19–319,62 | 34,26 | 18 124,4 |
| `en-US` | 224,95 | 179,32 | 145,38–207,65 | 27,00 | 17 913,8 |
| `tr` | 312,69 | 202,55 | 155,05–291,27 | 59,70 | 17 911,0 |

Un essai d’index pré-normalisé dans `ReferenceComboBox.cs` (testé puis **annulé**) a montré que le coût principal (~17,5–17,7 Mio / frappe sur les requêtes très larges comme `ref`) provient du rafraîchissement WPF de `ItemsSource`, non de `CompareInfo`. Pour un filtrage étroit (`09999` → 1 résultat dans `Mission36`), le temps reste de **98 ms**.

## 6. Campagne de performances Release (50 000 et 100 000 opérations)

Corpus synthétiques isolés (génération exclue du chronométrage, 3 comptes `EUR`/`EUR`/`USD`, budget annuel, règle active, coordonnées bancaires OFX sur `acc1`) :

| Étape | 50 000 (ms) | CPU (ms) | Alloc (MiB) | WS (MiB) | 100 000 (ms) | CPU (ms) | Alloc (MiB) | WS (MiB) |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Open | 11 981 | 11 843,8 | 245,97 | 71,1 | 26 842 | 26 140,6 | 491,50 | 92,6 |
| RegisterPage1 | 245 | 281,2 | 4,54 | 77,2 | 370 | 375,0 | 8,74 | 90,4 |
| RegisterPage200 | 183 | 156,2 | 4,59 | 77,2 | 373 | 375,0 | 8,79 | 90,0 |
| SearchText | 1 476 | 1 500,0 | 30,63 | 78,1 | 2 981 | 2 921,9 | 58,94 | 90,7 |
| FilterCategory | 332 | 343,8 | 0,09 | 78,1 | 871 | 843,8 | 0,09 | 92,0 |
| FilterMultiAccount | 335 | 359,4 | 0,09 | 78,2 | 852 | 875,0 | 0,09 | 92,2 |
| NetWorthHistorySinglePass | 359 | 359,4 | 8,43 | 77,8 | 1 368 | 1 343,8 | 16,82 | 92,5 |
| ReadReportFullYear | 366 | 375,0 | 12,81 | 81,1 | 1 016 | 1 000,0 | 25,70 | 105,2 |
| AnnualBudgetEval | 72 | 78,1 | 3,08 | 80,8 | 118 | 109,4 | 6,18 | 105,8 |
| ForecastProjection12M | 40 | 46,9 | 0,04 | 81,4 | 1 | 0,0 | 0,04 | 105,7 |
| BulkRulesPreview100 | 145 | 156,2 | 4,60 | 81,8 | 326 | 359,4 | 8,80 | 105,8 |
| BackupCreate | 12 498 | 13 125,0 | 246,93 | 80,5 | 29 190 | 28 703,1 | 491,60 | 100,3 |
| BackupRestore | 29 869 | 27 125,0 | 615,03 | 79,6 | 68 932 | 65 343,8 | 1 228,87 | 93,5 |
| ExportCsv | 112 | 109,4 | 13,61 | 95,9 | 109 | 109,4 | 26,83 | 109,1 |
| ExportXlsx | 1 779 | 1 359,4 | 71,10 | 111,7 | 490 | 640,6 | 146,34 | 131,4 |
| ExportOfx | 351 | 296,9 | 4,90 | 116,1 | 108 | 93,8 | 9,72 | 131,5 |

## 7. Qualification visuelle (15 langues × 2 thèmes)

- **240/240** ouvertures/rendus validés (`LoanWindow`, `RulesWindow`, `ScenarioWindow`, `BudgetEditorWindow`, `TransactionWindow`, `SettingsWindow`, `ActiveCurrenciesWindow`, `RateSourcesWindow` × 15 langues × Clair/Sombre).
- Captures inspectées visuellement (dont `loan-fr-FR-Light`, `loan-de-Light`, `loan-ru-Light`, `loan-ja-Light`, `loan-zh-Hans-Light`, `rules-tr-Light`, `scenario-fr-FR-Dark`, `budget-en-US-Dark`, `tx-fr-FR-Light`, `settings-zh-Hans-Light`, `providers-fr-FR-Light`), corrections appliquées et re-vérifiées sur `loan-fr-FR-Light`, `loan-de-Light` et `loan-ru-Light`.

## 8. Migration réelle SQLite 10 → 11 (binaires publics `0.5.0`)

Dossier synthétique créé avec les vraies bibliothèques `0.5.0` (3 comptes `EUR`/`USD`/`JPY`, 7 opérations, 1 virement multidevise avec frais séparés, 2 ventilations, 1 budget, 1 échéance, 1 rapport figé, IBAN/BIC) :

- SHA-256 original avant migration : `7F959E7DDF3401186CAF82759D8A3FC29B26D568C72FFE8788D23499CB6C22B7`.
- `MonetaFile.Inspect(v10Path)` refuse correctement l’ouverture directe (`MigrationRequired`).
- Manifeste de sauvegarde `0.5.0` inspecté et restauré avec succès.
- Migration sur copie `v10 → v11` réussie avec sauvegarde préalable vérifiée : comptes, opérations, virements, budgets, échéances, ventilations, rapport figé et coordonnées IBAN/BIC intacts.
- Sauvegarde `v11` (`79CD6DCE4D4BE9FF9DB29FDAD047426A8B5F9AC220CBD77D7B18ACEE7448C84E`), réouverture et restauration `v11` validées.
- SHA-256 original après migration : `7F959E7DDF3401186CAF82759D8A3FC29B26D568C72FFE8788D23499CB6C22B7` (**identique bit à bit**).

## 9. Sécurité et dépendances

- `dotnet list Moneta.slnx package --vulnerable --include-transitive` : **0 paquet vulnérable** sur l’ensemble des 10 projets (directs et transitifs).
- Aucune nouvelle dépendance NuGet ni police embarquée introduite.
- Runtime autonome `.NET` / `Windows Desktop 10.0.16`, Inno Setup `6.7.4`.
- Catalogue `moneta-update.json` signé ECDSA P-256 et vérifié ; installateur `NotSigned` (Authenticode).

## 10. Limitations restantes et tests non exécutés

- Les 13 langues ajoutées en mission 38 et les nouvelles chaînes des missions 39–41 n’ont pas été relues par des locuteurs natifs.
- Essais physiques **non exécutés** pendant cette mission : Windows 10, multi-DPI matériel (100/125/150/175/200 %), multi-écrans physiques, Windows Snap, lecteur d’écran Windows, imprimante physique, et mise à jour graphique interactive dans Windows Sandbox (vérification cryptographique du catalogue et test réel `0.5.0 → 0.6.0` documentés séparément).
- L’échéancier d’emprunts stocke des montants récurrents fixes basés sur la première échéance.
- Aucun drapeau dédié aux remboursements sur `Transactions` (convention sûre `GrossExpenseOnly` par défaut).
- Pas de signature Authenticode sur l’installateur Alpha.
- La fiche Moneta sur `roman-cuisset.pages.dev` est laissée intacte en l’absence de confirmation explicite d’inclusion dans ce déploiement (détail transmis dans le compte rendu final).

## 11. Liens et transmission

- [Release v0.6.0](https://github.com/Roman-Cuisset/Moneta/releases/tag/v0.6.0)
- [Notes de version 0.6.0](releases/0.6.0.md)
- [Site officiel](https://moneta-site.pages.dev/)
- [Transmission 0.7.0](VERSION_0_7_0_HANDOFF.md)

## 12. Complément de mission 41 (clôture définitive — 24 décembre 2026)

L’historique des sections 1 à 11 ci-dessus est conservé intégralement. Ce complément documente les vérifications complémentaires exécutées **sans modifier le code applicatif, sans reconstruire les binaires et sans modifier la release publique `v0.6.0`**.

### 12.1. Qualification réelle Windows Sandbox (`0.5.0 → 0.6.0` en ligne)

- **Exécutée dans Windows Sandbox (`10.0.26100.0`)** avec les vrais installateurs publics vérifiés :
  - `0.5.0` : `080678443badb219ff8984273e8ec829c6452464496a9e27aa4e58d4f5f6f5c4`.
  - `0.6.0` (téléchargé anonymement depuis GitHub) : `93b8e58b48bc0b46f2b92ea109b3a56806bcf83873e072c0fdf91a6f92cecb72`.
- **Résultats observés :**
  - Installation réelle de `0.5.0`, configuration de préférences reconnaissables (`SchemaVersion: 6`, `Theme: Light`, `Language: en-US`, `RefreshRatesAtStartup: false`, `RateSource: NBRB`), ouverture/fermeture du dossier synthétique schéma 10 : **PASS**.
  - Client `0.5.0` (`UpdateClient`) face à l’index public GitHub `v0.6.0` : détection de `0.6.0`, vérification du catalogue signé ECDSA P-256, téléchargement HTTPS réel de `69 221 563` octets (101 étapes de progression), contrôle SHA-256 et rejet des versions identiques, brouillons et catalogues tronqués : **PASS** *(une tentative initiale `CheckAsync` a expiré à 15 s pendant la chauffe NAT de Sandbox puis a réussi à la reprise)*.
  - Assistant embarqué `0.5.0` (`Moneta.UpdateHost.exe`) : installation de `0.6.0` et redémarrage automatique : **PASS**.
  - Préférences migrées `SchemaVersion: 6 → 7` et conservées intégralement (`Light`, `en-US`, `RefreshRatesAtStartup: false`, `RateSource: NBRB`) : **PASS**.
  - SHA-256 du dossier `v10` original après mise à niveau : `7f959e7ddf3401186caf82759d8a3fc29b26d568c72ffe8788d23499cb6c22b7` (**identique bit à bit**).

### 12.2. Qualification réelle Windows Sandbox (installation propre, migration UI, désinstallation)

- **Installation propre depuis l’installateur public `0.6.0`** : `FileVersion=0.6.0.0`, `ProductVersion=0.6.0+2c7a15d36473e4b371249be1f50c0d680cfea74a`, raccourci Démarrer `Moneta.lnk`, association `.moneta`, clé de désinstallation : **PASS**.
- **Premier lancement et version affichée** : `Moneta — Aucun dossier ouvert`, boîte À propos `Alpha 0.6.0` : **PASS**.
- **Migration UI `v10 → v11` sur copie** : dialogue `Moneta — migration sur copie` puis boîte native `Copie migrée — choisissez un nouveau fichier`, ouverture de `Dossier migré.moneta` avec lignes visibles, manifeste `.avant-migration.moneta.manifest.json` présent : **PASS**.
- **SHA-256 du dossier `v10` original avant/après** : `7f959e7ddf3401186caf82759d8a3fc29b26d568c72ffe8788d23499cb6c22b7` (**identique bit à bit**).
- **Réouverture/fermeture du dossier migré `v11`** : **PASS**.
- **Désinstallation propre `0.6.0`** : suppression de `Moneta.App.exe`, conservation intacte de `v10` (SHA-256 identique) et de `v11` : **PASS**.

### 12.3. Vérification quantitative des échéances d’emprunt

Comparaison sur un emprunt synthétique de `100 000 EUR`, taux annuel `3,5 %`, `120` mois, frais `500 EUR`, assurance `25 EUR/mois` :

- **Tableau d’amortissement (`LoanCalculator.Compute`) — EXACT :**
  - Échéances constantes : `ΣCap = 100 000,00 EUR`, `ΣInt = 18 662,99 EUR`, `Total = 122 162,99 EUR`, solde final `0,00 EUR` (capital `697,19 → 985,77`, intérêts `291,67 → 2,88`).
  - Amortissement constant : `ΣCap = 100 000,00 EUR`, `ΣInt = 17 645,90 EUR`, `Total = 121 145,90 EUR`, solde final `0,00 EUR`.
  - Remboursement anticipé (`20 000 EUR` après #24, pénalité `300 EUR`) :
    - `ReduceTerm` : 95 échéances, intérêts économisés `5 507,51 EUR`, ΔCoût `-5 832,51 EUR`, solde final `0,00 EUR`.
    - `ReducePayment` : 120 échéances, intérêts économisés `2 959,47 EUR`, ΔCoût `-2 659,47 EUR`, solde final `0,00 EUR`.
- **Échéances récurrentes fixes générées (`LoanIntegration.BuildSchedulePlans`) :**
  - Reprennent les montants de la **première échéance** répétés `n` fois. En cas de validation aveugle sans ajustement :
    - Échéances constantes : `ΣCap = 83 662,80 EUR` (`-16 337,20 EUR`), `ΣInt = 35 000,40 EUR` (`+16 337,41 EUR`).
    - Amortissement constant : `ΣCap = 99 999,60 EUR` (`-0,40 EUR`), `ΣInt = 35 000,40 EUR` (`+17 354,50 EUR`).
  - **Protection existante :** `Loan.FirstInstallmentEstimateNote` est affiché avant confirmation ; aucune écriture n’est créée sans accord explicite.
  - **Limitation mineure identifiée (pour `0.6.1`/`0.7.0`) :** la formulation « pour un amortissement variable » devrait préciser que la ventilation capital/intérêts varie **aussi** sur un prêt à échéances constantes (`ConstantPayment`).

### 12.4. Anomalie mineure de traduction relevée (non bloquante)

- Dans `src/Moneta.Localization/Resources/Strings.en-US.resx` (`MainWindow.MonetaCanOpenAMigratedAndVerifiedCopy`, ligne 3628), coquille préexistante : `L的original is retained.` au lieu de `The original is retained.` (à corriger lors d’une prochaine révision, sans republier `0.6.0`).

### 12.5. Sites web (`moneta-site` et `roman-cuisset`)

- **`moneta-site`** ([commit `3be31a6`](https://github.com/Roman-Cuisset/moneta-site/commit/3be31a6), après `92aa0f9`) :
  - Galerie actualisée avec 5 captures authentiques `0.6.0` (données synthétiques, aucune donnée personnelle) : `providers` (32/32 sources), `loan` (clair), `budget` (sombre), `scenario` (clair), `rules` (clair), en plus du registre clair/sombre, rapports et import de relevé.
  - `astro check` (0 erreur), `astro build` (13 pages), `node --test` (4/4 pass).
  - **Playwright (`private/mission-37/browser-check.py`) :** **60/60 contrôles PASS en local ET 60/60 PASS en ligne** sur `https://moneta-site.pages.dev` (`320`, `390`, `768`, `1366`, `1920` px, FR/EN, contrastes, clavier, menu mobile, persistance thème/langue, zéro erreur runtime). Toutes les nouvelles images répondent en HTTP 200.
- **`roman-cuisset`** ([commit `f16d834`](https://github.com/Roman-Cuisset/roman-cuisset/commit/f16d834)) :
  - Fiche **Moneta uniquement** mise à jour dans les **9 langues** (`fr`, `en`, `ru`, `de`, `es`, `it`, `pt`, `zh`, `ja`) et `catalog.ts` (`0.6.0`, 24 décembre 2026, 15 langues, 154 devises, 32 sources officielles, couverture théorique 11 714/11 781, tableau de bord, rapports, budgets, prévisions, emprunts, règles, migration schéma 10→11). `MicCamWatch` et `OctetLedger` inchangés.
  - `astro check` (0 erreur), `astro build` (74 pages).
  - `check-nine-live.mjs` : **63 pages, 9 erreurs 404 localisées, `robots.txt`, `sitemap.xml` vérifiés en direct** sur `https://roman-cuisset.pages.dev/` ; les 9 fiches Moneta affichent `0.6.0`, `32`, `15`, `11` et le lien `v0.6.0`.

### 12.6. Invariance des artefacts publics et limitations restantes

- **Release publique `v0.6.0`, tag, installateur, catalogue signé et SHA-256 : strictement inchangés.** Aucune republication ni version `0.6.1` créée.
- **Restent non exécutés :** Windows 10 physique, multi-DPI matériel (100–200 %), multi-écrans physiques, Windows Snap, lecteur d’écran Windows, imprimante physique, relecture par locuteurs natifs des 13 langues ajoutées, signature Authenticode Windows.
