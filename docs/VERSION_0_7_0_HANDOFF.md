# Moneta — Document de transmission vers la version 0.7.0

Contexte autonome et concis à l’issue de la **mission 41** (publication de **Moneta 0.6.0 Alpha**).

## 1. Version publiée et état du dépôt

- **Version publique :** `0.6.0 Alpha` (préversion Windows 11 x64, tag `v0.6.0`).
- **Release GitHub :** https://github.com/Roman-Cuisset/Moneta/releases/tag/v0.6.0
- **Site officiel :** https://moneta-site.pages.dev/
- **Schémas de stockage :**
  - Dossier financier `.moneta` : **schéma SQLite 11** (`v10-to-v11`, tables additives `BudgetDefinitions`, `CategoryRules`, `Loans`).
  - Préférences locales `settings.json` : **schéma 7** (`RegionalFormat`, `DisabledRateProviders`).
  - Caches de taux : **schéma 1** (`NBRB`/`CBR`) et **schéma 2** (30 autres fournisseurs).
- **Localisation :** **15 langues** hors ligne (`fr-FR`, `en-US`, `ru`, `de`, `es`, `it`, `pt`, `pl`, `be`, `uk`, `nl`, `cs`, `zh-Hans`, `ja`, `tr`), **2 877 clés / langue**, **43 155 chaînes** en Unicode NFC.
- **Devises et change :** **154 devises ISO 4217**, **32 sources officielles** publiques HTTPS (banques centrales et Commission européenne InforEuro), **11 714/11 781** paires théoriquement convertibles intra-fournisseur, **38 devises modernes/redénominées** protégées par `CurrencyHistory`.
- **Tests et builds :** `Moneta.Tests` **873/873** en Debug et Release (0 erreur, 0 avertissement), `Moneta.DropDownTests` 300/300, matrice visuelle 15 langues × 2 thèmes × 8 fenêtres = 240/240, duplication rapide BankPerfect validée.
- **Complément Windows Sandbox (24 décembre 2026) :** mise à jour intégrée réelle `0.5.0 → 0.6.0` depuis GitHub, conservation des préférences (`SchemaVersion: 6 → 7`), installation propre `0.6.0`, migration UI `v10 → v11` sur copie avec SHA-256 original intact (`7f959e7d...b7`), réouverture et désinstallation propre avec conservation des dossiers **PASS**.
- **Sites publics synchronisés :** `moneta-site` (`3be31a6`, 60/60 Playwright local et en ligne, galerie `0.6.0` actualisée) et `roman-cuisset` (`f16d834`, 9/9 langues vérifiées en ligne).

## 2. Architecture et fonctionnalités disponibles

- `src/Moneta.Localization` : 15 catalogues satellites `.NET` hors ligne, pluriels CLDR, `L.FormatCulture` dissocié de `L.Culture`.
- `src/Moneta.Core` : moteurs exacts en décimal/entiers mineurs (`ExactMoney`, `RateConverter`, `FinancialIndicators`, `NetWorthEngine`, `BudgetAllocation`, `CashFlowProjectionEngine`, `LoanCalculator`, `LoanIntegration`, `RuleEngine`, `CurrencyHistory`, `OfficialRatePolicy`).
- `src/Moneta.Infrastructure` : SQLite strict schéma 11, sauvegardes/restaurations avec manifeste SHA-256, migration sur copie (`MonetaBackup.Migrate`), 32 parseurs officiels HTTPS sans redirection/cookies, exports CSV/XLSX/QIF/OFX/PDF (`MonetaPdfFontResolver` polices système Windows).
- `src/Moneta.Updates` & `src/Moneta.UpdateHost` : mises à jour signées **ECDSA P-256** (`Moneta.Release.Alpha.P256`), vérification taille + SHA-256, installateur autonome Inno Setup 6.7.4 sans signature Authenticode.
- `src/Moneta.App` : WPF .NET 10.0.16 clair/sombre (`ReportsWindow` tableau de bord/rapports/6 graphiques/budget annuel/prévisions, `ScenarioWindow`, `LoanWindow` `Ctrl+L`, `RulesWindow`, `BudgetEditorWindow`, `QuickEntry` duplication simple clic BankPerfect, `TransactionWindow` suggestions automatiques).

## 3. Commandes utiles

```powershell
dotnet restore Moneta.slnx
dotnet test tests/Moneta.Tests -c Debug --verbosity minimal
dotnet test tests/Moneta.Tests -c Release --verbosity minimal
dotnet build tests/Moneta.DropDownTests/Moneta.DropDownTests.csproj -c Release -m:1
pwsh ./tools/Build-MonetaCandidate.ps1 -Version 0.7.0 -InnoCompiler private\mission18\toolchain\inno\ISCC.exe -Notes docs\releases\0.7.0.md
pwsh ./tools/Sign-MonetaCandidate.ps1 -ArtifactDirectory <candidateDir>
```

## 4. Points de vigilance et limitations connues

- **Absence de relecture humaine** des 13 langues ajoutées en mission 38 et des clés des missions 39–41 (revues techniques uniquement).
- **Échéancier d’emprunts :** `SchedulePlan` stocke des montants récurrents fixes basés sur la première échéance ; sans ajustement sur 120 mois (100k EUR, 3,5 %), l’écart cumulé atteint `-16 337,20 / +16 337,41 EUR` (échéances constantes) et `+17 354,50 EUR` d’intérêts (amortissement constant), bien que le tableau d’amortissement soit exact. Préciser `Loan.FirstInstallmentEstimateNote` (qui mentionne seulement « amortissement variable ») ou supporter des occurrences variables.
- **Coquille `en-US` préexistante :** `MainWindow.MonetaCanOpenAMigratedAndVerifiedCopy` (`Strings.en-US.resx` l. 3628) contient `L的original is retained.` au lieu de `The original is retained.` (à corriger en `0.6.1`/`0.7.0`).
- **Remboursements budgétaires :** aucun drapeau `IsRefund` sur `Transactions` ; par défaut `GrossExpenseOnly` n’assimile jamais les revenus ordinaires à des remboursements (`TreatSameCategoryCreditsAsRefunds` opt-in).
- **Autocomplétion sur 10 000 références :** ~98 ms pour un filtrage étroit (`09999` → 1 résultat) ; ~180–203 ms et ~17,5–17,7 Mio alloués pour des requêtes très larges (milliers d’éléments dans `ItemsSource` WPF).
- **Signature Windows :** pas de signature Authenticode sur l’installateur Alpha (seul le catalogue `moneta-update.json` est signé ECDSA P-256).
- **Essais physiques non exécutés :** multi-DPI matériel, plusieurs écrans physiques, lecteur d’écran Windows, impression sur imprimante physique.
- **Ne jamais modifier** `BudgetPlan`/`FrozenReports`/anciens digests sans tester une vraie migration depuis `0.5.0` et `0.6.0`.

## 5. Périmètre prévu de la version 0.7.0 (NON commencé)

- Protection des dossiers financiers.
- Chiffrement des dossiers et des sauvegardes.
- Mot de passe.
- Verrouillage automatique.
- Pièces jointes sécurisées.
- Sauvegardes sécurisées.

Ne pas commencer de portage macOS/Linux ni de refonte de la feuille de route.
