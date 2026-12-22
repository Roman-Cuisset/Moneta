# Moneta — Document de transmission vers la mission 39

Ce document résume l’état exact du projet Moneta à l’issue de la **mission 38** (première des quatre missions préparant la **0.6.0 Alpha**), afin de permettre une reprise rapide, fidèle et économe en contexte lors de la **mission 39**.

---

## 1. État exact du projet

- **Version publique actuelle :** `0.5.0 Alpha` (tag `v0.5.0`, commit `72ff3371419cddc709703f9c6733023d7465f2f0`).
- **Version en préparation sur `main` :** `0.6.0 Alpha` (non publiée, aucun tag `v0.6.0`, aucune modification du site `moneta-site`).
- **Mission achevée :** **Mission 38** — Internationalisation (2 → 15 langues), dissociation des formats régionaux et extension des fournisseurs officiels de change (6 → 32 fournisseurs vérifiés en direct, couverture 154/154 devises).
- **Mission suivante (non démarrée) :** **Mission 39** — Rapports financiers avancés, tableaux de bord, indicateurs financiers, graphiques, comparaisons temporelles, évolution historique du patrimoine, valeur nette multidevise.
- **Missions ultérieures de la 0.6.0 :** Mission 40 (budgets annuels, prévisions, amortissement des emprunts, catégorisation automatique), Mission 41 (optimisation, qualification Windows physique complète, installateur, mise à jour et publication 0.6.0).
- **Plateforme et pile :** C#, .NET 10, WPF, SQLite (`Microsoft.Data.Sqlite 10.0.12`, `SQLitePCLRaw.bundle_e_sqlite3 3.0.5`), Windows 11 x64, Licence MIT.
- **Qualification de référence après mission 38 :** **841 / 841** tests unitaires et d’intégration réussis en **Debug** et **Release**, **0 erreur**, **0 avertissement**, **0 test ignoré**.

---

## 2. Langues disponibles et architecture de localisation

### Les 15 langues embarquées (100 % hors ligne)

| Code BCP-47 | Nom natif | Format régional par défaut (`Auto`) | Date par défaut | Famille CLDR |
|---|---|---|---|---|
| `fr-FR` | Français *(référence)* | `fr-FR` | `dd/MM/yyyy` | `One` (`0, 1`), `Other` |
| `en-US` | English *(secours 1)* | `en-US` | `MM/dd/yyyy` | `One` (`1`), `Other` |
| `ru` | Русский | `ru-RU` | `dd.MM.yyyy` | `One`, `Few`, `Many` |
| `de` | Deutsch | `de-DE` | `dd.MM.yyyy` | `One`, `Other` |
| `es` | Español | `es-ES` | `dd/MM/yyyy` | `One`, `Other` |
| `it` | Italiano | `it-IT` | `dd/MM/yyyy` | `One`, `Other` |
| `pt` | Português | `pt-PT` *(format `pt-BR` disponible)* | `dd/MM/yyyy` | `One`, `Other` |
| `pl` | Polski | `pl-PL` | `dd.MM.yyyy` | `One`, `Few`, `Many` |
| `be` | Беларуская | `be-BY` | `dd.MM.yyyy` | `One`, `Few`, `Many` |
| `uk` | Українська | `uk-UA` | `dd.MM.yyyy` | `One`, `Few`, `Many` |
| `nl` | Nederlands | `nl-NL` *(format `nl-BE` disponible)* | `dd-MM-yyyy` | `One`, `Other` |
| `cs` | Čeština | `cs-CZ` | `dd.MM.yyyy` | `One`, `Few`, `Many` |
| `zh-Hans` | 简体中文 | `zh-CN` | `yyyy-MM-dd` | `Other` |
| `ja` | 日本語 | `ja-JP` | `yyyy/MM/dd` | `Other` |
| `tr` | Türkçe | `tr-TR` | `dd.MM.yyyy` | `One`, `Other` |

### Architecture de localisation (`src/Moneta.Localization`)

- **Point central :** `L.cs` (`L.Culture` pour la langue UI, `L.FormatCulture` pour le formatage/saisie des dates et nombres, `L.RegionalFormat` avec **22 options** : `Auto`, `System` + 20 cultures explicites).
- **Catalogues `.resx` :** `Strings.resx` (`fr-FR`, référence) + 14 catalogues satellites (`Strings.<code-bcp47>.resx`), **2 627 clés chacun** (total **39 405 chaînes** NFC).
- **Chaîne de repli (fallback) :** `LookupStrict(target)` → `en-US` → `fr-FR` (`Strings.resx`). Pour les notes de version signées : `UpdateManifest.ResolveReleaseNotes(culture)` suit `LocalizedReleaseNotes[lang]` → `en-US` → texte signé d’origine avec avis explicite dans `UpdateWindow`.
- **Pluriels :** `L.PluralCategory(count, culture)` + `L.FormatPlural(baseKey, count, ...)` utilisant les suffixes `.One`, `.Few`, `.Many`, `.Other`.
- **Détection initiale :** `L.DetectSystemLanguage()` à la première installation sans `settings.json` ; les préférences existantes ne sont jamais écrasées.
- **Liaison WPF :** `{loc:LocalizedText Key}` et `Language="{loc:LocalizedLanguage}"` (`Window.Language` reste lié à `L.CultureName` pour une sélection correcte des glyphes Han entre `zh-Hans` et `ja`).
- **Polices PDF et impression :** `MonetaPdfFontResolver` (`src/Moneta.Infrastructure/Exports/DocumentExport.cs`) exploite les polices système Windows 11 (`Segoe UI`, `Microsoft YaHei`, `Yu Gothic`, `Arial`) avec extracteur `.ttc` face-0 en C# pur (0 police embarquée, 0 octet sur l’installateur).
- **Validation automatisée :** `L.ValidateAllResources()` (clés manquantes/vides/orphelines, accolades, indices `{0}`, normalisation NFC, interdiction des `\n`/`\r`/`\t` littéraux) et `L.FindUnusedKeys(srcRoot)`.
- **Glossaire financier multilingue :** maintenu dans [docs/LOCALIZATION.md](LOCALIZATION.md#4-glossaire-financier-multilingue-réutilisable-pour-les-missions-39-et-40) (17 concepts financiers essentiels × 15 langues).

### Règle impérative pour les missions 39 et 40

> **OBLIGATOIRE :** Toute nouvelle interface, libellé de graphique, titre de tableau de bord, indicateur, infobulle, message d’erreur, export PDF ou document imprimable ajouté en **missions 39 et 40** **DOIT être localisé immédiatement dans les 15 fichiers `.resx`** en respectant le glossaire financier de `docs/LOCALIZATION.md`. Aucune chaîne d’interface codée en dur n’est admise.

**Procédure d’ajout de nouvelles chaînes :**
1. Choisir une clé stable (`NomFenetre.Description` ou `NomModule.Cle` ; suffixer `.One`/`.Few`/`.Many`/`.Other` si pluriel).
2. Ajouter la clé dans `Strings.resx` (`fr-FR`), `Strings.en-US.resx` et les **13 autres fichiers** `Strings.<lang>.resx` avec les mêmes indices `{0}`, `{1:d}`, etc. (pas de format de date codé en dur comme `dd/MM/yyyy` dans les `.resx` — utiliser `{0:d}`, `{0:g}`, `{0:G}` ; pour `MM/yyyy`, formater avec `CultureInfo.InvariantCulture`).
3. Consommer via `{loc:LocalizedText ...}`, `L.Get(...)`, `L.Format(...)` ou `L.FormatPlural(...)`.
4. Vérifier immédiatement avec :
   ```powershell
   dotnet test tests/Moneta.Tests -c Debug --filter "Mission38LocalizationTests"
   ```

---

## 3. Catalogue des devises ISO 4217

- **Référence vérifiée :** SIX List One (`Pblshd="2026-09-17"`) — **154 devises monétaires actives**, 24 codes non monétaires (métaux, fonds, unités de compte, codes de test) exclus.
- **Fichiers embarqués :**
  - `src/Moneta.Core/Currencies/iso-4217.tsv` (code alphabétique, **code numérique ISO à 3 chiffres**, précision 0–3 décimales, noms FR/EN, symbole) ;
  - `src/Moneta.Core/Currencies/currency-names.tsv` (154 devises × 15 langues issues de Unicode CLDR 48 ; 1 seul manque comblé : `SVC` en `be` = `сальвадорскі калон`), chargé paresseusement par langue dans `CurrencyCatalog`.
- Les devises historiques présentes dans un dossier `.moneta` restent conservées sans suppression ni perte de précision.

---

## 4. Fournisseurs officiels de change (32 opérationnels, 18 exclus)

Référence complète : [docs/OFFICIAL_RATE_PROVIDERS.md](OFFICIAL_RATE_PROVIDERS.md) et matrices exploitables [docs/currency-coverage-matrix.csv](currency-coverage-matrix.csv) / [docs/currency-coverage-matrix.json](currency-coverage-matrix.json).

### 32 fournisseurs opérationnels (vérifiés en direct HTTPS le 2026-12-21)

- **6 fournisseurs 0.5.0 préservés :** `NBRB` (BYN), `CBR` (RUB), `ECB` (EUR), `BOC` (CAD), `NBP` (PLN), `CNB` (CZK).
- **26 nouveaux fournisseurs ajoutés en mission 38 :**
  - *Amériques :* `FED` (USD, H.10), `BCB` (BRL, PTAX 150 devises), `BCRA` (ARS).
  - *Europe :* `NB` (NOK), `SR` (SEK), `DN` (DKK), `BNR` (RON), `NBU` (UAH), `TCMB` (TRY), `BNM` (MDL), `NBRM` (MKD), `CBBH` (BAM), `INFOREURO` (EUR, Commission européenne — 152 devises mensuelles).
  - *Asie, Caucase & Asie centrale :* `BOJ` (JPY), `CFETS` (CNY), `NBK` (KZT), `CBA` (AMD), `NBG` (GEL), `CBU` (UZS), `NBT` (TJS), `CBAR` (AZN), `NRB` (NPR).
  - *Océanie, Moyen-Orient & Afrique :* `RBA` (AUD), `BOI` (ILS), `NBPB` (PLN, tableau B hebdomadaire — 120 devises), `CNBM` (CZK, mensuel — 122 devises).

### 18 institutions étudiées mais non intégrées (non comptées dans les 32)

Exclues pour motifs vérifiés (clé API obligatoire, restriction non-commerciale / absence d’autorisation, blocage anti-bot/WAF/Cloudflare, absence de flux structuré public, ou panne HTTPS) : `SNB` (CHF), `BoE` (GBP), `Banxico` (MXN), `MNB` (HUF), `NBS` (RSD), `RBI/FBIL` (INR), `BOK` (KRW), `MAS` (SGD), `HKMA` (HKD), `RBNZ` (NZD), `SARB` (ZAR), `CBUAE` (AED), `SAMA` (SAR), `BCEAO` (XOF), `BEAC` (XAF), `BNM-MY` (MYR), `BOT` (THB), `BI` (IDR). Détails complets dans [OFFICIAL_RATE_PROVIDERS.md](OFFICIAL_RATE_PROVIDERS.md).

### Matrice de couverture (avant → après mission 38)

| Indicateur | Version 0.5.0 (6 fournisseurs) | Après mission 38 (32 fournisseurs) |
|---|---:|---:|
| Devises du catalogue | 154 | **154** |
| Devises couvertes par ≥ 1 fournisseur | 63 (40,91 %) | **154 (100,00 %)** |
| Devises couvertes par ≥ 2 fournisseurs | 40 (25,97 %) | **152 (98,70 %)** |
| Devises disposant de cours historiques | 63 (40,91 %) | **154 (100,00 %)** |
| Devises nécessitant des taux manuels | 91 | **0** |
| Paires convertibles mono-fournisseur (sur 11 781) | 1 687 (14,32 %) | **11 714 (99,43 %)** |

**Nuance importante sur les 67 paires non convertibles :** `ZWG` n’est couverte que par `NBPB` (hebdomadaire, 120 devises) et `KPW` n’est couverte que par `CNBM` (mensuel, 122 devises). Comme Moneta interdit strictement le chaînage inter-fournisseurs et le mélange de dates, 67 paires impliquant `ZWG` ou `KPW` avec des devises absentes du même fournisseur restent honnêtement « cours indisponible ».

### Architecture des taux (réutilisée et étendue)

- `RateProviders` (métadonnées déclaratives des 32 fournisseurs : pays, devise de référence, type de taux, fréquence, historique minimal, couverture, lien officiel, générateur d’URL) ;
- `OfficialRatePolicy` (routage par paire avec respect des préférences existantes, règles historiques EUR/BYN, EUR/RUB, RUB/BYN, support des fournisseurs désactivés `DisabledRateProviders`, source de secours explicite) ;
- `OfficialRateClient` (HTTPS strict, TLS vérifié, 0 redirection/cookie, limite 1 Mio, timeout par défaut 15 s, aucune donnée financière transmise) ;
- `OfficialRateParsers` (+ `.Extended.cs` + `.International.cs`) (JSON, XML protégé XXE via `XDocument` + `DtdProcessing.Prohibit` + `XmlResolver = null`, CSV, SDMX, TXT) ;
- `ProviderRateCache` (NBRB/CBR sur `exchange-rates.sqlite` schéma 1 ; 30 autres fournisseurs sur `exchange-rates-<id>.sqlite` schéma 2 créés paresseusement) ;
- `RateConverter` & `HistoricalRateResolver` (calcul rationnel exact, arrondi unique `ToEven`, preuve de conversion complète, aucune conversion croisée inter-fournisseurs).

---

## 5. Invariants financiers et état des schémas

### Invariants intacts

- Montants stockés en unités mineures entières (`INTEGER`) selon la précision de chaque devise ; jamais de `double`/`REAL`.
- Jamais d’addition directe de devises différentes, jamais de cours indisponible remplacé par `0`, jamais de taux inventé.
- Virements multidevises : deux montants natifs, frais séparés et taux effectif validé figés.
- Rapports figés (`FrozenReports`) et preuves historiques (`*.fxproof.json`) jamais recalculés silencieusement.
- Un changement de langue ou de format régional ne modifie jamais les montants ni l’empreinte SHA-256 du `.moneta`.
- Clés d’unicité SQLite (`FinancialRules.NameKey`) invariantes ; recherche UI sensible à la culture (`L.Culture.CompareInfo`).

### État des schémas

| Stockage | Schéma | Évolution mission 38 |
|---|---:|---|
| Dossier financier `.moneta` | **10** | **Inchangé** (0 migration financière) |
| Préférences locales `settings.json` | **7** | v6 → **v7** rétrocompatible v1–v6 (`RegionalFormat`, `DisabledRateProviders`) |
| Cache historique NBRB / CBR | **1** | **Inchangé** (`exchange-rates.sqlite`) |
| 30 caches dédiés fournisseurs | **2** | **Inchangé** (`exchange-rates-<id>.sqlite`, création paresseuse) |

---

## 6. Résultats de qualification et performances

- **Tests automatisés (`Moneta.Tests`) :**
  - Debug : **841 / 841** réussis (0 échec, 0 ignoré, 0 avertissement, 0 erreur) — dont 7 tests de localisation M38 (`Mission38LocalizationTests`) et 7 tests de contrat hors ligne (`Mission38RateProviderTests` avec 26 fixtures officielles documentées sous `tests/Moneta.Tests/Fixtures/OfficialRates/`).
  - Release : **841 / 841** réussis (0 échec, 0 ignoré, 0 avertissement, 0 erreur).
- **Vérification réseau réelle (séparée des tests unitaires) :** **32 / 32** fournisseurs validés en direct en HTTPS le **2026-12-21**.
- **Qualification WPF (simulation automatisée `Moneta.DropDownTests`, Release, Windows 11 x64 125 % DPI) :**
  - Matrice 15 langues × 2 thèmes : **30 / 30 PASS**, **0 défaut de disposition** ; contrôles approfondis (14 fenêtres) sur `de`, `ru`, `be`, `zh-Hans`, `ja`, `tr` ; 45 captures synthétiques vérifiées.
  - 300 cas historiques de listes déroulantes : **0 / 300 échec**.
  - Saisie répétée et autocomplétion (Mission 36) : **4 / 4 PASS** (`Light`/`Dark` × `fr-FR`/`en-US`) + 10 000 références filtrées en **106 ms**.
- **Performances ciblées (Release) :**
  - Chargement à froid + basculement des 15 langues : **69,43 ms** (3,1–4,4 ms par langue satellite).
  - Basculement de langue à chaud : **0,0024 ms** (moyenne sur 50 bascules).
  - Mémoire managée supplémentaire (15 langues chargées) : **495,3 KiB**.
  - Recherche parmi 32 fournisseurs : **0,1124 ms** ; parmi 154 devises : **0,4237 ms**.
  - Profil léger (`EUR`, `BYN`, `RUB`) : **2 fournisseurs requis** (`NBRB`, `CBR` → max 2 requêtes, 0 si cache < 6 h).
  - Profil étendu (15 devises) : **4 fournisseurs requis** (`ECB`, `NBU`, `NBK`, `NBG` → 4 requêtes au lieu de 32).
  - Lecture de cache validée + reparsing : **1,009 ms** ; conversion rationnelle exacte : **11,19 µs**.
  - Empreinte disque des 14 DLL satellites : **4 717 KiB** (~4,61 MiB) ; **0 police embarquée**.
- **Dépendances & sécurité :** **0 nouveau package NuGet**, **0 vulnérabilité** (`dotnet list Moneta.slnx package --vulnerable --include-transitive`), **0 secret**, **0 donnée personnelle**.

---

## 7. Limites connues à garder en tête

1. **Relecture linguistique :** les 13 nouvelles traductions n’ont pas encore été relues par des locuteurs natifs humains.
2. **Paires `ZWG`/`KPW` :** 67 paires sur 11 781 restent non convertibles sans chaînage inter-fournisseurs.
3. **Qualification physique Windows :** les simulations WPF de mission 38 ne remplacent pas les essais physiques multi-DPI, lecteur d’écran, installateur et mise à jour, qui restent réservés à la **mission 41**.
4. **Absence de RTL :** les 15 langues sont LTR.

---

## 8. Commandes utiles pour la mission 39

```powershell
# Compilation et tests complets Debug / Release
dotnet restore Moneta.slnx -m:1
dotnet build Moneta.slnx -c Debug --no-restore -m:1 --disable-build-servers
dotnet test tests/Moneta.Tests -c Debug --no-build
dotnet build Moneta.slnx -c Release --no-restore -m:1 --disable-build-servers
dotnet test tests/Moneta.Tests -c Release --no-build

# Validation rapide localisation (15 langues) et contrats FX (32 fournisseurs)
dotnet test tests/Moneta.Tests -c Debug --filter "LocalizationTests|Mission38LocalizationTests|Mission38RateProviderTests"

# Qualification WPF 30 combinaisons, 300 listes déroulantes, saisie répétée et benchmarks
$exe = "tests\Moneta.DropDownTests\bin\Release\net10.0-windows\Moneta.DropDownTests.exe"
& $exe --mission38 private\mission-38\captures
& $exe
& $exe --mission36-entry
& $exe --mission38-benchmark private\mission-38\benchmark.json

# Audit des vulnérabilités NuGet
dotnet list Moneta.slnx package --vulnerable --include-transitive
```

---

## 9. Périmètre de la mission 39 (à démarrer dans une nouvelle session)

- Rapports financiers avancés.
- Tableaux de bord.
- Indicateurs financiers.
- Graphiques avancés.
- Comparaisons temporelles.
- Évolution historique du patrimoine.
- Valeur nette multidevise (exploitant le moteur de valorisation historique et les 32 fournisseurs officiels, en préservant strictement les invariants financiers et en localisant toutes les nouvelles chaînes dans les **15 langues** dès leur développement).
