# Localisation, langues et formats régionaux

Ce document décrit l’architecture d’internationalisation de Moneta (étendue de 2 à **15 langues** hors ligne lors de la mission 38, en préparation pour la version **0.6.0 Alpha**), les conventions de formats régionaux, le glossaire financier multilingue partagé avec les missions 39 et 40, ainsi que les procédures de contribution communautaire.

> **Portée de publication :** la version publique **0.5.0 Alpha** propose le français et l’anglais américain. Les 13 langues supplémentaires et la séparation des formats régionaux décrites ci-dessous relèvent de la branche de développement `main` préparant la **0.6.0 Alpha**.

---

## 1. Langues disponibles (15 langues)

Toutes les traductions sont **embarquées dans l’application** sous forme d’assemblys satellites `.NET` (`Moneta.Localization.resources.dll`) et fonctionnent **100 % hors ligne**, sans aucun service de traduction externe.

| # | Langue | Nom natif affiché | Code BCP-47 | Format régional par défaut (`Auto`) | Format de date par défaut | Famille de pluriels CLDR |
|---:|---|---|---|---|---|---|
| 1 | Français *(référence)* | Français | `fr-FR` | `fr-FR` | `dd/MM/yyyy` | `One` (`0, 1`), `Other` |
| 2 | Anglais *(secours 1)* | English | `en-US` | `en-US` | `MM/dd/yyyy` | `One` (`1`), `Other` |
| 3 | Russe | Русский | `ru` | `ru-RU` | `dd.MM.yyyy` | `One`, `Few`, `Many` (slave oriental) |
| 4 | Allemand | Deutsch | `de` | `de-DE` | `dd.MM.yyyy` | `One` (`1`), `Other` |
| 5 | Espagnol | Español | `es` | `es-ES` | `dd/MM/yyyy` | `One` (`1`), `Other` |
| 6 | Italien | Italiano | `it` | `it-IT` | `dd/MM/yyyy` | `One` (`1`), `Other` |
| 7 | Portugais | Português | `pt` | `pt-PT` | `dd/MM/yyyy` | `One` (`1`), `Other` |
| 8 | Polonais | Polski | `pl` | `pl-PL` | `dd.MM.yyyy` | `One`, `Few`, `Many` (polonais) |
| 9 | Biélorusse | Беларуская | `be` | `be-BY` | `dd.MM.yyyy` | `One`, `Few`, `Many` (slave oriental) |
| 10 | Ukrainien | Українська | `uk` | `uk-UA` | `dd.MM.yyyy` | `One`, `Few`, `Many` (slave oriental) |
| 11 | Néerlandais | Nederlands | `nl` | `nl-NL` | `dd-MM-yyyy` | `One` (`1`), `Other` |
| 12 | Tchèque | Čeština | `cs` | `cs-CZ` | `dd.MM.yyyy` | `One`, `Few`, `Many` (tchèque) |
| 13 | Chinois simplifié | 简体中文 | `zh-Hans` | `zh-CN` | `yyyy-MM-dd` | `Other` (invariable) |
| 14 | Japonais | 日本語 | `ja` | `ja-JP` | `yyyy/MM/dd` | `Other` (invariable) |
| 15 | Turc | Türkçe | `tr` | `tr-TR` | `dd.MM.yyyy` | `One` (`1`), `Other` |

### Conventions retenues pour les variantes régionales

Moneta ne duplique pas artificiellement des catalogues identiques pour gonfler le nombre de langues :

- **Portugais (`pt`) :** une seule traduction en portugais international neutre (lisible au Portugal et au Brésil), tandis que les conventions régionales **`pt-PT`** et **`pt-BR`** sont proposées séparément dans le sélecteur de format régional.
- **Chinois simplifié (`zh-Hans`) :** identifiant de script BCP-47 canonique (`zh-Hans`), mappé automatiquement depuis `zh-CN`, `zh-SG` et `zh-Hans-*` à la détection système, avec format régional par défaut `zh-CN` (`yyyy-MM-dd`). Le chinois traditionnel (`zh-Hant`) n’est pas simulé par une copie du chinois simplifié.
- **Espagnol (`es`), Allemand (`de`), Néerlandais (`nl`), Anglais (`en-US`) :** un catalogue linguistique unique par langue, combinable avec des formats régionaux distincts (`es-ES` / `es-MX`, `de-DE` / `de-CH`, `nl-NL` / `nl-BE`, `en-US` / `en-GB`).

---

## 2. Sélecteur de langue et formats régionaux indépendants

Moneta sépare strictement cinq notions indépendantes :

1. **Langue de l’interface (`L.Culture`)** — textes, menus, dialogues, infobulles, noms d’accessibilité, PDF, impressions et tri/recherche linguistique.
2. **Format régional (`L.FormatCulture`)** — séparateurs décimaux, séparateurs de milliers, formats de date, saisie au clavier et calculatrice.
3. **Devise native du compte** — stockée dans le dossier `.moneta` en unités mineures entières exactes (`INTEGER`), jamais modifiée par la langue.
4. **Devise de présentation** — affichage estimatif à la demande, sans réécriture du registre.
5. **Source officielle de taux de change** — choisie par paire parmi les 32 fournisseurs officiels.

Dans **Outils → Options → Langue** (accessible même sans dossier financier ouvert, en thèmes clair et sombre) :

- Les **15 langues** s’affichent sous leur nom natif (`Français`, `English`, `Русский`, …, `Türkçe`), permettant à tout utilisateur de revenir facilement à une langue connue.
- Le **format régional** propose **22 options** :
  - `Auto` (format associé à la langue d’interface choisie),
  - `System` (format régional Windows du poste),
  - 20 conventions explicites avec aperçu en direct de date et de nombre (`fr-FR`, `en-US`, `en-GB`, `de-DE`, `de-CH`, `es-ES`, `es-MX`, `it-IT`, `pt-PT`, `pt-BR`, `pl-PL`, `ru-RU`, `be-BY`, `uk-UA`, `nl-NL`, `nl-BE`, `cs-CZ`, `zh-CN`, `ja-JP`, `tr-TR`).
- **Exemples pris en charge directement :** interface en russe avec comptes en EUR ; interface en allemand avec comptes en USD ; interface en français avec comptes en JPY ; interface en anglais (`en-US`) avec format régional européen (`fr-FR` ou `de-DE`).
- **Basculement immédiat :** le choix s’applique à chaud dans toute l’interface sans redémarrage et sans fermer ni modifier le dossier financier en cours. Enregistrer les options persiste `Language` et `RegionalFormat` dans `%LocalAppData%\Moneta\settings.json` (schéma 7, rétrocompatible v1–v6). Annuler rétablit le réglage précédent.
- **Détection à la première installation :** si aucun `settings.json` n’existe encore, `L.DetectSystemLanguage()` détecte la langue Windows (`CultureInfo.InstalledUICulture`) lorsqu’elle correspond à l’une des 15 langues ; sinon `fr-FR` est retenu. Les préférences existantes d’un utilisateur ne sont jamais écrasées.

### Saisie et invariants numériques

- Un changement de langue ou de format régional **ne réinterprète jamais** un montant stocké (un montant `1,25` ne devient jamais `125`) et ne modifie pas l’empreinte SHA-256 du dossier `.moneta`.
- `MoneyInput` et `FinancialCalculator` utilisent `L.FormatCulture` pour reconnaître le séparateur décimal attendu et accepter la saisie utilisateur sans ambiguïté ; les profils d’import CSV/QIF/OFX et d’export conservent leurs conventions explicites indépendantes de la langue d’interface.
- La recherche dans le registre (`MonetaFile.Search.cs`) emploie `L.Culture.CompareInfo` afin de gérer correctement les particularités de casse turques (`İ`/`i`, `I`/`ı`), les diacritiques polonais/tchèques et les caractères cyrilliques/CJK, tandis que les clés d’unicité persistées en SQLite (`FinancialRules.NameKey`) restent strictement invariantes (`ToUpperInvariant()`).
- Les données saisies par l’utilisateur (noms de comptes, tiers, catégories, sous-catégories, modes de paiement, libellés, notes) ainsi que les codes de rapprochement `NP`, `P`, `R` sont préservés sans traduction automatique.

---

## 3. Architecture technique et organisation des ressources

### Fichiers principaux

- `src/Moneta.Localization/L.cs` — point d’entrée central (`SupportedLanguages`, `SupportedRegionalFormats`, `Culture`, `FormatCulture`, `DatePatternFor`, `SetLanguage`, `SetRegionalFormat`, `SetLocale`, `DetectSystemLanguage`, `Get`, `Format`, `PluralCategory`, `FormatPlural`, `Diagnostic`, `ValidateAllResources`).
- `src/Moneta.Localization/Resources/Strings.resx` — catalogue neutre de référence (français, **2 877 clés** après ajout des 48 clés de mission 39, 195 clés de mission 40 et 7 clés de mission 41).
- `src/Moneta.Localization/Resources/Strings.<code-bcp47>.resx` — 14 catalogues satellites (`en-US`, `ru`, `de`, `es`, `it`, `pt`, `pl`, `be`, `uk`, `nl`, `cs`, `zh-Hans`, `ja`, `tr`), chacun contenant l’intégralité des **2 877 clés** en Unicode normalisé NFC (**43 155 chaînes** au total).
- `src/Moneta.Core/Currencies/currency-names.tsv` — noms des 154 devises ISO 4217 dans les 15 langues (source Unicode CLDR 48, chargé paresseusement par langue dans `CurrencyCatalog`).
- `src/Moneta.App/LocalizedTextExtension.cs` & `LocalizedLanguageExtension.cs` — liaison dynamique XAML (`{loc:LocalizedText Key}` et `Language="{loc:LocalizedLanguage}"`). `Window.Language` reste lié à `L.CultureName` (et non au format régional) afin que WPF applique correctement la sélection de glyphes CJK entre `zh-Hans` et `ja`.

### Chaîne de langue de secours (Fallback)

Lorsqu’une clé est demandée via `L.Get(key, culture)` :

1. Lecture dans la culture cible (`Strings.<lang>.resx`).
2. Si absente ou vide et si la langue cible n’est ni `en-US` ni `fr-FR` : repli explicite sur **l’anglais (`en-US`)**.
3. En dernier recours : repli sur le **catalogue de référence français (`fr-FR`)**.
4. Pour les **notes de version signées** (`UpdateManifest.ResolveReleaseNotes`), si une traduction n’existe pas dans `LocalizedReleaseNotes` pour la langue active, repli sur `en-US`, puis sur le texte signé d’origine avec mention explicite dans `UpdateWindow`.
5. Les diagnostics canoniques persistés dans la provenance BankPerfect ou les preuves historiques gardent leur texte canonique sur disque et sont traduits à l’affichage via `L.Diagnostic(...)`.

### Pluriels (`L.FormatPlural`)

Les messages dépendant d’un compteur utilisent des clés structurées `<Base>.One`, `<Base>.Few`, `<Base>.Many`, `<Base>.Other` :
- **Slaves orientaux (`ru`, `uk`, `be`) :** `One` (`%10==1 && %100!=11`), `Few` (`%10 ∈ [2..4] && %100 ∉ [12..14]`), `Many` (autres).
- **Polonais (`pl`) :** `One` (`n==1`), `Few` (`%10 ∈ [2..4] && %100 ∉ [12..14]`), `Many` (autres).
- **Tchèque (`cs`) :** `One` (`n==1`), `Few` (`n ∈ [2..4]`), `Many` (autres).
- **Français (`fr-FR`) :** `One` (`n <= 1`), `Other` (`n >= 2`).
- **Chinois simplifié (`zh-Hans`) et Japonais (`ja`) :** `Other` (invariable).
- **Autres langues (`en-US`, `de`, `es`, `it`, `pt`, `nl`, `tr`) :** `One` (`n == 1`), `Other` (autres).

### Polices pour l’interface, les PDF et l’impression

- **Interface WPF & aperçu avant impression :** pile de polices système Windows 11 (`Segoe UI`, `Microsoft YaHei UI`, `Yu Gothic UI`, `Meiryo UI`, `Arial`), couvrant nativement le latin étendu (polonais, tchèque, turc), le cyrillique (russe, biélorusse, ukrainien), le chinois simplifié et le japonais.
- **Export PDF (`MonetaPdfFontResolver` dans `DocumentExport.cs`) :** résolveur PDFsharp exploitant exclusivement les polices système Windows 11 déjà présentes dans `%WINDIR%\Fonts` (`Segoe UI` pour latin/cyrillique/turc, `Microsoft YaHei` pour `zh-Hans`, `Yu Gothic` pour `ja`, avec extraction Pure-C# de la fonte d’indice 0 depuis les collections `.ttc` sans bibliothèque externe).
- **Impact licences et installateur :** **0 police embarquée**, **0 octet ajouté à l’installateur**, **0 nouvelle licence tierce**.

---

## 4. Glossaire financier multilingue (réutilisable pour les missions 39 et 40)

Ce glossaire fixe la terminologie financière de référence dans les 15 langues. Toutes les futures fonctionnalités des **missions 39** (rapports avancés, tableaux de bord, patrimoine historique) et **40** (budgets annuels, prévisions, amortissement des emprunts, catégorisation automatique) doivent s’appuyer sur ces termes pour rester cohérentes.

| Concept (FR / EN) | `ru` | `de` | `es` | `it` | `pt` | `pl` |
|---|---|---|---|---|---|---|
| Solde / Balance | Баланс / Остаток | Saldo | Saldo | Saldo | Saldo | Saldo |
| Débit / Debit | Дебет / Расход | Soll / Ausgabe | Débito / Cargo | Addebito / Dare | Débito | Obciążenie / Wydatek |
| Crédit / Credit | Кредит / Доход | Haben / Einnahme | Crédito / Abono | Accredito / Avere | Crédito | Uznanie / Przychód |
| Virement / Transfer | Перевод | Umbuchung | Transferencia | Trasferimento | Transferência | Przelew |
| Rapprochement bancaire / Bank reconciliation | Банковская сверка | Bankabgleich | Conciliación bancaria | Riconciliazione bancaria | Reconciliação bancária | Uzgodnienie bankowe |
| Échéance / Scheduled transaction | Платёж по расписанию | Terminbuchung | Operación programada | Operazione pianificata | Operação agendada | Zaplanowana operacja |
| Budget / Budget | Бюджет | Budget | Presupuesto | Budget | Orçamento | Budżet |
| Prévision / Forecast | Прогноз | Prognose | Previsión | Previsione | Previsão | Prognoza |
| Taux de change / Exchange rate | Обменный курс | Wechselkurs | Tipo de cambio | Tasso di cambio | Taxa de câmbio | Kurs wymiany |
| Devise native / Native currency | Исходная валюта | Originalwährung | Divisa nativa | Valuta nativa | Moeda nativa | Waluta źródłowa |
| Montant converti / Converted amount | Конвертированная сумма | Umgerechneter Betrag | Importe convertido | Importo convertito | Montante convertido | Kwota przeliczona |
| Frais bancaires / Bank fees | Банковская комиссия | Bankgebühren | Comisiones bancarias | Commissioni bancarie | Taxas bancárias | Opłaty bankowe |
| Patrimoine / Net worth | Совокупный баланс / Активы | Gesamtvermögen | Patrimonio | Patrimonio | Património | Majątek |
| Relevé / Statement | Выписка | Kontoauszug | Extracto | Estratto conto | Extrato | Wyciąg |
| Ventilation / Allocation | Распределение | Aufteilung | Desglose | Ripartizione | Repartição | Podział |
| Sauvegarde / Backup | Резервная копия | Sicherung | Copia de seguridad | Backup | Cópia de segurança | Kopia zapasowa |
| Restauration / Restore | Восстановление | Wiederherstellung | Restauración | Ripristino | Restauro | Przywracanie |

| Concept (FR / EN) | `be` | `uk` | `nl` | `cs` | `zh-Hans` | `ja` | `tr` |
|---|---|---|---|---|---|---|---|
| Solde / Balance | Баланс / Рэшта | Баланс / Залишок | Saldo | Zůstatek | 余额 | 残高 | Bakiye |
| Débit / Debit | Дэбет / Выдатак | Дебет / Витрата | Debet / Uitgave | Má dáti / Výdaj | 借方 / 支出 | 出金 / 借方 | Borç / Gider |
| Crédit / Credit | Крэдыт / Прыбытак | Кредит / Дохід | Credit / Inkomst | Dal / Příjem | 贷方 / 收入 | 入金 / 貸方 | Alacak / Gelir |
| Virement / Transfer | Перавод | Переказ | Overboeking | Převod | 转账 | 振替 | Transfer |
| Rapprochement bancaire / Bank reconciliation | Банкаўская зверка | Банківська звірка | Bankafstemming | Bankovní odsouhlasení | 银行对账 | 銀行照合 | Banka mutabakatı |
| Échéance / Scheduled transaction | Запланаваная аперацыя | Запланована операція | Geplande transactie | Plánovaná transakce | 计划交易 | 予定取引 | Planlı işlem |
| Budget / Budget | Бюджэт | Бюджет | Budget | Rozpočet | 预算 | 予算 | Bütçe |
| Prévision / Forecast | Прагноз | Прогноз | Prognose | Prognóza | 预测 | 予測 | Tahmin |
| Taux de change / Exchange rate | Абменны курс | Обмінний курс | Wisselkoers | Směnný kurz | 汇率 | 為替レート | Döviz kuru |
| Devise native / Native currency | Зыходная валюта | Вихідна валюта | Oorspronkelijke valuta | Původní měna | 原始货币 | 元の通貨 | Yerel para birimi |
| Montant converti / Converted amount | Канвертаваная сума | Конвертована сума | Omgerekend bedrag | Přepočtená částka | 换算金额 | 換算額 | Çevrilen tutar |
| Frais bancaires / Bank fees | Банкаўская камісія | Банківська комісія | Bankkosten | Bankovní poplatky | 银行手续费 | 手数料 | Banka ücreti |
| Patrimoine / Net worth | Агульны баланс / Маёмасць | Сукупний баланс / Капітал | Vermogen | Celkový majetek | 净资产 | 純資産 | Net varlık |
| Relevé / Statement | Выпіска | Виписка | Rekeningafschrift | Výpis | 对账单 | 明細 | Ekstre |
| Ventilation / Allocation | Размеркаванне | Розподіл | Verdeling | Rozdělení | 分摊 / 拆分 | 内訳配分 | Dağıtım |
| Sauvegarde / Backup | Рэзервовая копія | Резервна копія | Back-up | Záloha | 备份 | バックアップ | Yedekleme |
| Restauration / Restore | Аднаўленне | Відновлення | Herstellen | Obnovení | 恢复 | 復元 | Geri yükleme |

---

## 5. Guide de contribution aux traductions (GitHub)

Il n’est pas nécessaire de connaître le moteur financier C# ou SQLite pour corriger ou améliorer une traduction.

### Corriger une traduction existante

1. Ouvrez le fichier correspondant à votre langue dans `src/Moneta.Localization/Resources/Strings.<code>.resx` (par exemple `Strings.de.resx` ou `Strings.tr.resx`).
2. Comparez la clé avec la référence française (`Strings.resx`) et l’anglais (`Strings.en-US.resx`).
3. Modifiez uniquement la balise `<value>...</value>` en respectant :
   - **Tous les espaces réservés .NET** (`{0}`, `{1:d}`, `{2:N0}`, `{0:g}`…) avec leurs indices exacts et des accolades équilibrées ;
   - **Les raccourcis mnémoniques `_`** uniquement lorsqu’ils existent dans la source (format `标签(_X)` en chinois et japonais) ;
   - **Les codes techniques et noms propres inchangés** (`Moneta`, `BankPerfect`, `SQLite`, `CSV`, `XLSX`, `QIF`, `OFX`, `PDF`, `IBAN`, `BIC`, `SHA-256`, `ISO 4217`, `NP`, `P`, `R`, codes de devises `EUR`, `USD`…) ;
   - **L’encodage UTF-8 NFC** (sans caractère parasite ni espace involontaire supprimé).
4. Lancez la validation automatisée locale :
   ```powershell
   dotnet test tests/Moneta.Tests -c Debug --filter "LocalizationTests|Mission38LocalizationTests"
   ```
5. Ouvrez une Pull Request ciblant la branche `main` en mentionnant le code de langue (ex. `[i18n][de] Improve reconciliation terminology`). Ne joignez jamais de dossier `.moneta` réel ni de données bancaires personnelles.

### Ajouter une nouvelle langue (16e langue et suivantes)

1. Ajoutez la langue dans `L.SupportedLanguages` (`src/Moneta.Localization/L.cs`), son format régional par défaut dans `L.SupportedRegionalFormats` et sa règle de date dans `L.DatePatternFor` si nécessaire.
2. Vérifiez ou ajoutez sa règle de pluriels dans `L.PluralCategory` (`src/Moneta.Localization/L.cs`).
3. Créez `src/Moneta.Localization/Resources/Strings.<code>.resx` contenant toutes les clés de `Strings.resx`.
4. Ajoutez une colonne de noms de devises (issue de Unicode CLDR) dans `src/Moneta.Core/Currencies/currency-names.tsv` et référencez son indice dans `CurrencyCatalog`.
5. Vérifiez que la police système Windows couvre l’écriture dans `MonetaPdfFontResolver` (`src/Moneta.Infrastructure/Exports/DocumentExport.cs`) et dans les styles WPF.
6. Exécutez `dotnet test tests/Moneta.Tests` et le banc WPF (`Moneta.DropDownTests --mission38`).

### Ajouter une nouvelle chaîne d’interface (missions 39 et 40)

Toute nouvelle chaîne ajoutée au code C# ou XAML doit être inscrite **immédiatement dans les 15 fichiers `.resx`** (aucune chaîne d’interface codée en dur). Les tests `Mission38LocalizationTests` échouent immédiatement en cas de clé manquante, valeur vide, divergence de paramètres `{0}`/`{1}`, accolade non équilibrée ou normalisation non NFC.

---

## 6. Validation automatisée et réserves linguistiques

### Contrôles automatisés

`L.ValidateAllResources()`, `L.FindUnusedKeys(...)` ainsi que les suites `LocalizationTests` et `Mission38LocalizationTests` vérifient systématiquement pour les 15 langues :
- Présence de 100 % des **2 675 clés** de `Strings.resx`, absence de chaînes vides et absence de clés orphelines ;
- Syntaxe des accolades et correspondance exacte des indices de paramètres `{0}`, `{1}`, etc. ;
- Absence de séquences d’échappement littérales (`\n`, `\r`, `\t`) absentes de la référence ;
- Normalisation Unicode NFC ;
- Détection des clés potentiellement inutilisées via `L.FindUnusedKeys(srcRoot)` (en tenant compte des familles dynamiques `BankPerfectDiagnostics.*`, `RateSources.*`, `Export.Column.*`, `BankCoordinates.*`, `BankImport.*`, `Dialog.Kind.*` et des suffixes de pluriels `.One`/`.Few`/`.Many`/`.Other`) ;
- Pluriels grammaticaux (`One`, `Few`, `Many`, `Other`) sur chaque famille linguistique ;
- Couverture des **154 noms de devises × 15 langues** (2 310 libellés NFC) ;
- Détection Windows et préservation des préférences `settings.json` v1–v7 ;
- Indépendance langue / format régional / devise native / calculs financiers (montants, dates, calculatrice, recherche turque/cyrillique/CJK, imports/exports CSV/XLSX/QIF/OFX, génération PDF multilingue dans les 15 langues, sauvegarde/restauration).

### Qualification réalisée (mission 38)

- **Compilations & tests unitaires :** **841 / 841** tests réussis en **Debug** et **Release** (0 erreur, 0 avertissement, 0 test ignoré).
- **Qualification WPF (simulation automatisée, Windows 11 x64 125 % DPI) :** **30 / 30** combinaisons (15 langues × 2 thèmes Clair/Sombre), **0 défaut de disposition** ; contrôles approfondis sur 14 fenêtres pour les 6 langues les plus contraignantes (`de`, `ru`, `be`, `zh-Hans`, `ja`, `tr`), **300 / 300** cas historiques de listes déroulantes, saisie répétée et autocomplétion (4/4 profils + 10 000 références filtrées en 106 ms), 45 captures synthétiques inspectées. La qualification Windows physique multi-DPI et lecteur d’écran reste réservée à la mission 41.
- **Performances mesurées (Release) :** chargement à froid + basculement des 15 langues en **69,43 ms** (3,1–4,4 ms par langue satellite), basculement à chaud en **0,0024 ms** (moyenne sur 50 bascules), delta mémoire managée pour les 15 langues chargées simultanément **495,3 KiB**, empreinte disque des 14 assemblys satellites **4 717 KiB** (~4,61 MiB, 0 police embarquée).

### Réserves linguistiques connues

- **Absence de relecture humaine par des locuteurs natifs :** les 13 nouvelles traductions ajoutées en mission 38 ont été générées à partir d’un glossaire financier structuré et validées techniquement (placeholders, pluriels, rendu WPF et PDF), mais **n’ont pas fait l’objet d’une relecture humaine par des locuteurs natifs**. Elles ne sont pas présentées comme validées par des traducteurs humains ; les retours et corrections communautaires via GitHub sont explicitement encouragés.
- **Contenus externes et boîtes Windows :** les sélecteurs de fichiers natifs Windows suivent la langue du système d’exploitation ; les notes de version historiques signées restent affichées dans leur langue signée avec indication explicite si aucune traduction dédiée n’est présente dans le manifeste.
- **Écritures RTL non incluses :** les 15 langues actuelles sont toutes de gauche à droite (LTR) ; le support bidirectionnel / RTL n’est pas encore implémenté.
