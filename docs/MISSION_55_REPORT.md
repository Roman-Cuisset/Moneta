# MONETA — MISSION 55 : RAPPORT FINAL INTERFACE, ERGONOMIE ET TRADUCTIONS (Cycle 0.9.0 Beta)

- **Date :** 31 décembre 2026
- **Cycle cible :** Moneta `0.9.0 Beta` (deuxième mission du cycle ; aucune publication ni changement de version publique dans cette mission)
- **Commit de référence sur `main` :** `d225e79` (`docs(m54): add Mission 54 consolidated report and update roadmap, architecture and performance audit`)
- **Branche de travail qualifiée :** `m55/ui-ergonomics-localization`
- **Commit applicatif qualifié :** `2c03381` (`fix(ui): bind BankImportWindow Format ComboBox via SelectedValue`)
- **Dépôt site officiel (séparé) :** `Roman-Cuisset/moneta-site` (`main`), `5acb309` → `bcb7202` (déployé sur Cloudflare Pages, vérifié en production)
- **Schéma SQLite / Format :** **Schéma 14 strictement inchangé**, format `.moneta` et chiffrement **`MONETASE v1` AES-256-GCM / PBKDF2-HMAC-SHA-256 (1 200 000 itérations)** intégralement préservés
- **Verdict d'intégration sur `main` :** **GO** — qualification visuelle et technique complète (Debug & Release : `1 086 / 1 086` tests, 0 avertissement, 0 erreur, 0 vulnérabilité NuGet, 15 langues × 3 164 clés)

---

## 1. Résumé exécutif

La Mission 55 renforce la cohérence visuelle, l'ergonomie desktop, la lisibilité en thèmes clair/sombre et la qualité linguistique de Moneta sans refonte gratuite ni régression des acquis M51–M54.

L'audit visuel initial sur données synthétiques a permis de corriger **les constats UI, DPI, ergonomie et i18n issus de l'audit M50** (`AUD-025`, `AUD-026`, `AUD-028`, `AUD-029`, `AUD-043`, `AUD-044`, `AUD-048`, `AUD-053`), ainsi que plusieurs défauts concrets détectés lors de l'inspection directe des captures d'écran :

- **Contraste thème sombre (`AUD-026`) :** style implicite `ListBox` basé sur `FinancialScopeList`, suppression de `Brushes.Black` dans `AdvancedWindow.Pick`, et correction du surlignage vert inactif simultané sur les `ComboBox` éditables.
- **Ergonomie, clavier et DPI (`AUD-025`, `AUD-043`, `AUD-044`, `AUD-053`) :** raccourcis `F10`/`F3` via `e.SystemKey`, menu système en DIPs (`TransformFromDevice`), séparateur décimal dynamique sur `CalculatorWindow`, suppression des menus vides `Plugins` et `Internet`, câblage de `AutomaticFieldCalculation`, suppression du doublon `MultiAccountStatement`, élargissement des colonnes/panneaux tronqués (`QuickEntry`, `MainWindow`, `ReportsWindow`, `ReferencesWindow`, `ExtraFieldsWindow`, `RulesWindow`, `LoanWindow`, `LedgerSearchWindow`), préservation du focus/curseur sur la révélation du mot de passe, masquage de `ProviderPanel` (`RUB ↔ BYN`) hors contexte, conservation de `IsSplit` lors des changements d'état de pointage, mise à jour en direct du délai d'inactivité `ProtectedSession.UpdateTimeout`, et sécurisation de fermeture sur `RatesWindow`/`RateSourcesWindow` (`AUD-029`).
- **Correction détectée par inspection visuelle après-coup :** sur `BankImportWindow`, le `ComboBox` `Format` enveloppait les valeurs d'enum dans `Choice<BankImportFormat>` tout en lisant/écrivant `SelectedItem` au lieu de `SelectedValue`, ce qui affichait un champ vide et aurait provoqué une `InvalidCastException` à l'analyse. Corrigé dans `2c03381` et re-vérifié visuellement (`Format: CSV`) + par test WPF dédié.
- **Corrections linguistiques et parité 15 langues (`AUD-028`, `AUD-048`) :** **208 améliorations terminologiques** dans `Strings.en-US.resx`, **1 précision** dans `Strings.resx`, **6 nouvelles clés** dans les 15 langues (remplaçant les dernières chaînes françaises codées en dur dans `MainWindow.xaml` et `Controls.xaml`), séparation `formatCulture` / `uiCulture` dans `QuickEntry` (`AUD-048`), rafraîchissement des `RoutedUICommand.Text` via `WindowCommands.RefreshLanguage()`, culture système initiale capturée dans `L.cs`, formatage localisé de `AttachmentCapacity.FormatBytes`, et renforcement de `L.ValidateAllResources()` pour contrôler les ensembles exacts d'indices de placeholders.
- **Site officiel (`Roman-Cuisset/moneta-site`, commit `bcb7202`) :** avertissement sobre et non alarmiste de mise à niveau manuelle depuis **Moneta 0.7.1 Alpha** ajouté sur la page de téléchargement dans les **15 langues**, en conservant la version publique affichée à **0.8.2 Alpha**. Vérifié localement (`astro check`, `astro build` 92 pages, `npm test` 10/10, captures Playwright desktop/mobile/sombre) et en production sur Cloudflare Pages (`HTTP 200`, `EN` et `FR`).

---

## 2. Périmètre initial et final

- **Commit initial (`main`) :** `d225e79`
- **Branche de travail :** `m55/ui-ergonomics-localization`
- **Commit applicatif final qualifié :** `2c03381`
- **Suite de tests initiale :** `1 073 / 1 073` (`Moneta.Tests` + `Moneta.WpfTests`)
- **Suite de tests finale :** **`1 086 / 1 086`** (`1 057` `Moneta.Tests` + `29` `Moneta.WpfTests`, **+13 nouveaux tests ciblés M55**)
- **Ressources de traduction :** `15 langues × 3 158 clés` → **`15 langues × 3 164 clés`** (+6 nouvelles clés pour supprimer les chaînes XAML codées en dur)
- **Site officiel (`moneta-site`) :** `5acb309` → `bcb7202` sur `main` (dépôt indépendant)

---

## 3. Constats de l'audit M50 traités

| Réf. | Domaine | Statut M55 | Résumé |
|---|---|---|---|
| **`AUD-025`** | Raccourcis clavier `F10`/`F3` | **Traité** | Prise en compte de `e.Key == Key.System ? e.SystemKey : e.Key` dans `MainWindow.History.cs`. |
| **`AUD-026`** | Contraste thème sombre (`ListBox`, `AdvancedWindow`) | **Traité** | Style implicite `ListBox` basé sur `FinancialScopeList`, retrait de `Brushes.Black` dans `AdvancedWindow.Pick`, test automatisé vérifiant un contraste ≥ 4,5:1 en mode sombre. |
| **`AUD-028`** | Traductions anglaises & chaînes codées en dur | **Traité** | 208 corrections dans `Strings.en-US.resx`, 1 dans `Strings.resx`, 6 nouvelles clés dans les 15 langues, `L.cs` (culture système initiale + vérification exacte des indices de placeholders), `AttachmentCapacity.FormatBytes`, `WindowCommands.RefreshLanguage()`. |
| **`AUD-029`** | Fermeture sécurisée fenêtres taux | **Traité** | Garde `_closed` et captures `ObjectDisposedException` dans `RatesWindow.xaml.cs` et `RateSourcesWindow.xaml.cs`. |
| **`AUD-043`** | Ergonomie, DPI, focus & états | **Traité** | Conversion DPI `TransformFromDevice` (`WindowCaption`), séparateur décimal dynamique (`CalculatorWindow`), confirmation destructive (`BankImportWindow.DeleteProfile_Click`), préservation de `IsSplit`, `ReportPlots` (mesure dynamique des légendes, `_hoverTip`, `EmptyDonutMessageKey`), focus/curseur mot de passe (`NewDocumentWindow`, `PasswordDialog`), garde `_busy`/`_workspace.IsLocked` (`MainWindow.Rates`), mise à jour en direct du délai d'inactivité (`ProtectedSession.UpdateTimeout` + `DocumentWorkspace.ApplyAutoLockTimeout` + `SecurityCenterWindow`). |
| **`AUD-044`** | Menus morts & largeurs tronquées | **Traité** | Suppression des menus vides `Plugins` et `Internet`, câblage de `AutomaticFieldCalculation`, retrait du doublon `MultiAccountStatement`, élargissements ciblés (`MainWindow`, `QuickEntry`, `LedgerSearchWindow`, `ReportsWindow`), masquage de `ProviderPanel` (`RUB ↔ BYN`) si absent du dossier. |
| **`AUD-048`** | Séparation langue UI / format régional (`QuickEntry`) | **Traité** | `TransactionEntry.CreateQuickDraft(currency, formatCulture, uiCulture)` appelé avec `L.Culture` pour `QuickEntry.DefaultLabel`. |
| **`AUD-053`** | États de boutons & accessibilité (`ExtraFields`, `Rules`) | **Traité** | Largeur `ExtraFieldsWindow` (`560 → 680`), désactivation contextuelle de `Modifier`/`Expression`/`Supprimer`/`Monter`/`Descendre` ; largeur `RulesWindow` (`270 → 300`) et `AutomationProperties.Name` sur les contrôles de conditions. |

---

## 4. Défauts graphiques corrigés et composants harmonisés

### 4.1 Système graphique et thèmes (`Controls.xaml`, `Light`/`Dark`/`HighContrast`)
- Conservation intégrale de l'identité visuelle, du logo, des icônes vectorielles et de la densité desktop existants.
- Style implicite `ListBox` aligné sur `FinancialScopeList` dans `Themes/Controls.xaml` (cohérence clair/sombre/contraste élevé).
- Correction de `IsInactiveSelectionHighlightEnabled="False"` sur `PART_EditableTextBox` des `ComboBox` (évite le surlignage vert simultané de plusieurs listes déroulantes).
- Alignement du chevron dans `CheckListPicker.xaml` (`Padding="10,5,10,5"`, `ContentPresenter Margin="0,0,18,0"`).
- Localisation dynamique des infobulles `UnavailableButton` et `UnavailableMenuItem` via `{loc:LocalizedText ...}`.

### 4.2 Ajustements de mise en page et d'ergonomie par fenêtre
- **`MainWindow.xaml` :** suppression des menus morts (`Plugins`, `Internet`) et du doublon `MultiAccountStatement`, câblage de `AutomaticFieldCalculation`, élargissement de `AccountsSelector` (`208 → 228`), `DocumentCaption` (`218 → 236`) et `RegisterStatusColumn` (`130 → 152`, `MinWidth="128"`), localisation des 3 états vides (`EmptyAccount`, `EmptyDemoAccount`, `EmptyNoAccount`) et de l'indication de barre d'état (`StatusStartHint`).
- **`QuickEntry.xaml` :** élargissement modéré de `Mode` (`MinWidth 57 → 74`), `Payee` (`79 → 92`), `Category` (`71 → 78`), `Direction` (`78 → 92`), `Amount` (`88 → 92`).
- **`ReportsWindow.xaml` / `.cs` :** élargissement de la liste des comptes (`205 → 250`, `Height="86"`, ellipsis/infobulle sans barre horizontale), masquage de `ProviderPanel` hors contexte `RUB`/`BYN`.
- **`ReferencesWindow.xaml` :** empilement pleine largeur de `MoveUpButton` et `MoveDownButton` (suppression de la troncature de « Descendre la priorité »).
- **`ExtraFieldsWindow.cs` / `RulesWindow.xaml` / `LoanWindow.xaml` / `LedgerSearchWindow.xaml` :** élargissements mesurés (`560 → 680`, `270 → 300`, `220 → 264`, `148 → 176`) et états de boutons contextuels cohérents.
- **`SettingsWindow.xaml.cs` :** ne restaure plus la langue à la fermeture si aucun aperçu n'a été déclenché (`_previewedLocale`).
- **`BankImportWindow.xaml.cs` :** libellés `CSV`/`QIF`/`OFX` en majuscules, confirmation avant suppression de profil, et correction de la liaison `Format.SelectedValue` (4 occurrences) détectée lors de l'inspection visuelle.
- **`InvestmentsWindow.xaml` / `ReportPlots.cs` :** libellé localisé `EmptyDonutMessageKey="ReportPlots.NoAmountToBeRepresented"` sur `AllocationPlot`, mesure dynamique des légendes et rafraîchissement de `_hoverTip`.

---

## 5. Traductions et cohérence linguistique

- **Audit structurel des 15 fichiers `.resx`** (`Strings.resx` FR référence + 14 langues satellites) :
  - **3 164 clés** par langue (`+6` nouvelles clés : `MainWindow.EmptyAccount`, `MainWindow.EmptyDemoAccount`, `MainWindow.EmptyNoAccount`, `MainWindow.StatusStartHint`, `Controls.UnavailableButton`, `Controls.UnavailableMenuItem`).
  - `L.ValidateAllResources()` renforcé : vérifie désormais **l'égalité exacte des ensembles d'indices de placeholders** (`{0}`, `{1}`, etc.), l'absence de valeur vide, l'absence de caractère artefact `▁`, la normalisation Unicode NFC et l'absence de séquences d'échappement littérales parasites. **0 anomalie sur 15 langues.**
- **Corrections ciblées de terminologie :**
  - **208 chaînes anglaises (`Strings.en-US.resx`)** corrigées pour éliminer les traductions littérales et fautes de frappe signalées en M50 ou visibles à l'écran (`_Description (required)`, `_Direction`, `S_ubcategory`, `_Debited amount`, `_Destination account (credit)`, `_Fee amount`, `Status`, `Type`, `Clear selection`, messages d'erreur, dates régionales, etc.).
  - **1 précision française (`Strings.resx`) :** `Security.AutoLockDisabled`.
- **Correctifs de code i18n :**
  - `L.cs` : capture de `OriginalCurrentCulture` et `OriginalCurrentUICulture` à l'initialisation statique pour `DetectSystemLanguage()` et `SystemRegionalFormat`.
  - `AttachmentDrafts.cs` : `FormatBytes` utilise désormais `L.FormatCulture`.
  - `TransactionEntry.cs` / `QuickEntry.xaml.cs` : séparation `formatCulture` / `uiCulture` (`AUD-048`).
  - `WindowCommands.cs` / `App.xaml.cs` : `WindowCommands.RefreshLanguage()` appelé depuis `App.ApplyLocale()`.

---

## 6. Qualification visuelle, résolutions et DPI

### 6.1 Environnement d'essai
- **OS :** Windows 11 Professionnel x64 (affichage natif `1920 × 1080` à **`125 %`** / 120 DPI).
- **Données :** dossier synthétique isolé (`Dossier Synthétique M55`, 3 comptes EUR/USD, catégories/sous-catégories, tiers, modes de paiement, champ Extra), préférences isolées en répertoire temporaire. Aucune donnée personnelle ni modification de `%LOCALAPPDATA%\Moneta`.
- L'utilitaire temporaire de capture (`tests/Moneta.WpfTests/M55VisualCaptureTemp.cs`) a été **supprimé avant la qualification finale**. Les captures sont conservées hors dépôt Git dans le répertoire scratch de session.

### 6.2 Distinction explicite : générées vs réellement inspectées

| Lot | Captures générées | Captures réellement inspectées visuellement | Couverture |
|---|---:|---:|---|
| **BEFORE (avant corrections)** | 74 PNG | **26 PNG** | `MainWindow` (FR Clair, EN Sombre, DE Clair, RU Sombre, `1920×1080`), fenêtres `02`–`17` (FR Clair `02`–`06` et EN Sombre `02`–`17`, où `09`–`17` avaient basculé en FR avant le correctif `SettingsWindow`). |
| **AFTER (après corrections)** | 79 PNG | **28 PNG** | `MainWindow` (`1280×720` FR Clair/Sombre, EN Clair/Sombre, DE Clair, RU Sombre ; `1366×768` FR Clair ; `1920×1080` EN Sombre ; `960×540` sim. 200 % EN Sombre), fenêtres `02`–`17` en EN Sombre (désormais intégralement en anglais), `16-references` en FR Clair, et re-capture `05-bankimport-fixed-en-dark` confirmant `Format: CSV`. |
| **Site officiel (`moneta-site`)** | 16 PNG | **7 PNG** | `download-en-desktop`, `download-fr-desktop`, `download-en-desktop-dark`, `warn-en-1440x900`, `warn-en-1440x900-dark`, `warn-fr-390x844`, `warn-ja-1440x900`. |

### 6.3 Résolutions et facteurs DPI
- **Vérifications réelles sur l'écran natif `1920×1080 @ 125 %` :** fenêtres rendues à `1280×720`, `1366×768` et `1920×1080` DIPs — aucun chevauchement, aucune commande inaccessible, aucune troncature bloquante.
- **Vérifications simulées (rendu hors-écran, sans modifier les réglages Windows personnels) :**
  - `dpi144sim` (`1280×720` DIPs rendus à 144 DPI / `150 %`) — généré (non inspecté individuellement).
  - `dpi192sim` (`960×540` DIPs équivalent logique `1920×1080 @ 200 %` EN Sombre) — **réellement inspecté** : les barres de défilement horizontales apparaissent proprement sans chevauchement ni cassure de mise en page.
- **Non vérifié physiquement :** bascule réelle du paramètre Windows à 100 %, 150 % et 200 % multi-écrans et lecteur d'écran complet (NVDA/Narrateur — prévu en M59).

---

## 7. Site officiel — avertissement Moneta 0.7.1 Alpha

- **Dépôt séparé :** `Roman-Cuisset/moneta-site` (`main`), commit `bcb7202` (depuis `5acb309`).
- **Contenu ajouté :** `<aside class="callout callout-warn" id="upgrade-071" role="note">` intégré dans la carte de téléchargement (`#release-current`) de `src/components/InnerPage.astro`, traduit dans les **15 langues** (`src/content/ui-types.ts`, `ui-a.ts`, `ui-b.ts`) en reprenant les 4 points validés :
  1. défaut connu de la mise à jour automatique depuis `0.7.1`,
  2. téléchargement et installation manuels d'une version récente,
  3. aucune désinstallation préalable nécessaire (dossiers et préférences conservés),
  4. recommandation de conserver une sauvegarde vérifiée des dossiers financiers.
- **Version publique inchangée :** reste **Moneta 0.8.2 Alpha**. Site personnel non modifié.
- **Vérifications locales :** `astro check` (`0 error, 0 warning, 0 hint`), `astro build` (`92` pages générées), `npm test` (`10/10` réussis, incluant une nouvelle assertion vérifiant `id="upgrade-071"` et `0.7.1` sur les 15 pages de téléchargement).
- **Vérifications visuelles Playwright (Chromium) :** `overflow=False` sur `en`/`fr` (desktop `1440×900` & mobile `390×844`), `de`, `ru`, `ja` (desktop) et mode sombre (`en`). Rendu net, sobre et intégré à la charte `.callout.callout-warn`.
- **Déploiement Cloudflare Pages vérifié en direct :**
  - `https://moneta-site.pages.dev/en/download/` → `HTTP 200`, présence confirmée de `id="upgrade-071"` et `0.8.2`.
  - `https://moneta-site.pages.dev/fr/telecharger/` → `HTTP 200`, présence confirmée de `id="upgrade-071"` et `0.8.2`.

---

## 8. Qualification technique finale et performances

### 8.1 Résultats des compilations et tests (sur `2c03381` + tests M55)

| Contrôle | Résultat |
|---|---|
| `dotnet build Moneta.slnx -c Debug --no-restore` | **Réussi — 0 erreur, 0 avertissement** (46,24 s) |
| `dotnet test Moneta.slnx -c Debug --no-build --no-restore` | **`1 086 / 1 086` réussis** (`1 057` `Moneta.Tests` + `29` `Moneta.WpfTests`, 0 ignoré) |
| `dotnet build Moneta.slnx -c Release --no-restore` | **Réussi — 0 erreur, 0 avertissement** (42,77 s) |
| `dotnet test Moneta.slnx -c Release --no-build --no-restore` | **`1 086 / 1 086` réussis** (`1 057` `Moneta.Tests` + `29` `Moneta.WpfTests`, 0 ignoré) |
| `dotnet list Moneta.slnx package --vulnerable --include-transitive` | **0 package vulnérable** sur les 12 projets |
| Parité des 15 langues (`L.ValidateAllResources()`) | **0 anomalie** (3 164 clés/langue, ensembles de placeholders identiques) |
| Schéma SQLite / format protégé | **Schéma 14 inchangé**, en-tête **`MONETASE v1`** vérifié par test |

### 8.2 Nouveaux tests permanents de non-régression (+13)
- **`tests/Moneta.Tests/Mission55LocalizationAndUiTests.cs` (6 tests) :** parité et placeholders sur 15 langues, terminologie EN/FR corrigée et nouvelles clés, isolation culturelle de `AttachmentCapacity.FormatBytes`, séparation `formatCulture`/`uiCulture` dans `CreateQuickDraft`, conservation de `LedgerRow.IsSplit` lors du basculement `ShowMarkingDates`, mise à jour dynamique de `ProtectedSession.UpdateTimeout` via `TimeProvider` et rejet de `TimeSpan.Zero`.
- **`tests/Moneta.WpfTests/Mission55WpfTests.cs` (7 tests) :** `WindowCommands.RefreshLanguage()` (texte + conservation des raccourcis), contraste thème sombre `ListBox` / `AdvancedWindow.Pick` (≥ 4,5:1), `BankImportWindow` `Format.SelectedValue` (`CSV`/`QIF`/`OFX`), `CalculatorWindow` séparateur décimal dynamique, conservation de `L.Culture` à la fermeture de `SettingsWindow`, gardes `ExtraFieldsWindow`/`ReportsWindow`, suppression des menus morts `Plugins`/`Internet` et `EmptyDonutMessageKey` sur `InvestmentsWindow`.

### 8.3 Préservation des performances M54
Aucune modification ne touche les chemins critiques de stockage, de chiffrement, de recherche SQLite ou de virtualisation du registre établis en M54. Les benchmarks complets M54 n'ont donc pas été inutilement rejoués.

---

## 9. Commits et synchronisation

### Dépôt `Roman-Cuisset/Moneta` (branche `m55/ui-ergonomics-localization`)
- `aab1136` — `fix(ui): fix dark mode ListBox, F10, DPI menu, layout clipping, dead menus and dialog ergonomics` (30 fichiers)
- `8136a72` — `fix(i18n): refine EN/FR translations, localize hardcoded XAML, refresh commands and system culture` (23 fichiers)
- `2c03381` — `fix(ui): bind BankImportWindow Format ComboBox via SelectedValue` (1 fichier)
- *(commit final tests + rapport M55 + mise à jour `ROADMAP.md` ajouté à la suite)*

### Dépôt `Roman-Cuisset/moneta-site` (branche `main`)
- `bcb7202` — `feat(download): add Moneta 0.7.1 Alpha manual upgrade warning in all 15 languages` (5 fichiers, déployé sur Cloudflare Pages)

---

## 10. Limitations résiduelles et suites prévues

- **Non vérifié dans cet environnement :** bascule réelle du scaling Windows à 100 % / 150 % / 200 % sur plusieurs écrans, impression physique/PDF réelle, et test complet avec lecteur d'écran (NVDA/Narrateur).
- **Captures non inspectées individuellement :** parmi les 79 captures AFTER générées, les 28 les plus représentatives ont été inspectées visuellement (l'ensemble des écrans principaux/secondaires en EN Sombre, les 6 combinaisons langue/thème de `MainWindow`, `1366×768`, `1920×1080`, `960×540`, `16-references` FR Clair et `05-bankimport-fixed`). Les variantes secondaires DE/RU des dialogues secondaires n'ont pas été inspectées une par une.
- **Reporté à M56 :** détection des versions stables `1.0.0`, durcissement CI, infrastructure de qualification et suivi de l'avertissement Windows éditeur inconnu / `ZoneId=3` (`AUD-010`, `AUD-018`, `AUD-033`, `AUD-035`).
- **Reporté à M58 :** évolution du schéma SQLite 15 et migration atomique sur place.
- **Reporté à M59 :** relecture linguistique humaine exhaustive des 13 langues autres que FR/EN et audit d'accessibilité approfondi.

---

## 11. Verdict

**GO.**

La Mission 55 est intégralement qualifiée : thèmes clair/sombre homogènes, ergonomie desktop affinée, défaut critique `BankImportWindow.Format` intercepté et corrigé, 15 langues alignées à 3 164 clés sans anomalie, site officiel mis à jour et vérifié en production, `1 086 / 1 086` tests réussis en Debug et Release avec 0 avertissement, 0 erreur et 0 vulnérabilité NuGet, schéma SQLite 14 et format `MONETASE v1` inchangés. L'intégration sur `main` est autorisée ; le dépôt est prêt pour la **Mission 56**.
