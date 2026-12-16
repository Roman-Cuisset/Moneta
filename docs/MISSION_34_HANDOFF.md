# Moneta · transmission après la mission 33B

## État exact du projet

- Dépôt : `Roman-Cuisset/Moneta`, branche `main`, point de départ `92b9c3c` (fin de la 33A), travaux 33B sur cette branche.
- Version publique : **0.3.0 Alpha** (inchangée). Version en préparation : **0.4.0 Alpha**. Aucun tag, release, site ni publication n'ont été modifiés en 33B.
- Schéma financier SQLite : **9**, inchangé (aucune migration). Les préférences locales (`settings.json`) passent au schéma **4**, avec lecture rétrocompatible des schémas 1 à 4 et valeurs par défaut pour les champs ajoutés.
- Solution : .NET 10, WPF, SQLite, SDK 10.0.401, licence MIT, langues FR/EN, thèmes clair/sombre, devises EUR/BYN/RUB.
- Travaux 33B : interfaces des référentiels, relevé multicomptes, filtres enregistrés, colonnes personnalisables, filtre multicatégorie des rapports/graphiques, calculatrice, bloc-notes local, numérotation facultative des chèques, activation des commandes disponibles et inventaire des commandes encore grisées. Aucune modification du schéma financier ni des rapports figés existants.

## Fonctionnalités réalisées

### Référentiels (catégories, sous-catégories, tiers, modes de paiement)

- Nouvelle fenêtre `ReferencesWindow` accessible par **Comptes → Gestion des catégories**, **Gestion des tiers** (`F5`) et **Modes de paiement**.
- Liste filtrée par recherche, hiérarchie catégories/sous-catégories, compteurs d'utilisation par référence (écritures actives, supprimées, ventilations, budgets, échéanciers actifs, rapprochements conservés).
- Création via `MainViewModel.AddReference` (catégorie racine, sous-catégorie sous une racine, tiers, mode), renommage via `RenameReference`, fusion via `MergeReference`, suppression via `DeleteReference`, avec annulation/rétablissement du brouillon et enregistrement par Ctrl+S.
- Confirmations explicites de fusion (source, destination, nombre d'écritures/ventilations/budgets/échéanciers réaffectés) et de suppression ; refus détaillés : référence historique protégée, sous-catégories à traiter d'abord, fusion de niveaux différents, écritures d'un compte archivé, ventilations, budgets, échéanciers actifs, suppression utilisée. Les écritures hors page affichée sont prises en compte par les services existants.

### Relevé multicomptes et filtres enregistrés

- `LedgerSearchCriteria` accepte `AccountIds` (liste explicite, vide = aucun résultat) et des identifiants stables `PayeeId`, `CategoryId`, `SubcategoryId`, `PaymentMethodId` en plus des filtres texte historiques. Les ventilations sont retrouvées par identifiant via `Allocations`.
- Fenêtre de recherche : sélecteur de comptes à cases à cocher (`CheckListPicker`) avec recherche, tout sélectionner/désélectionner, comptes archivés activables par **Inclure les archives**, période, filtres avancés, tri, pagination, compte d'origine, devise native, retour au registre par UUID.
- Filtres nommés enregistrés, appliqués, renommés et supprimés par dossier dans les préférences locales ; renommage de référence suivi par identifiant, fusion/suppression non réélargie silencieusement.

### Totaux et rapports — catégories des flux (demande prioritaire)

- `ReportCriteria.CategoryIds` : `null` = toutes les catégories, liste vide = aucun flux (résultat vide explicite), liste = catégories racines et/ou sous-catégories. L'ancien `CategoryId` est conservé pour la compatibilité des rapports figés et des appelants historiques. La validation refuse les doublons, `Guid.Empty` et la coexistence des deux formes.
- Le filtre SQL porte sur la catégorie/sous-catégorie effective (part ventilée sinon écriture), sans double comptage entre parent et sous-catégories, en excluant les virements internes et en conservant les frais séparés. Les soldes des comptes ne dépendent pas du filtre.
- Interface **Catégories des flux** : contrôle `CheckListPicker` (cases à cocher hiérarchiques, recherche, tout sélectionner/désélectionner, résumé fermé « Toutes les catégories », nom unique, « N catégories sélectionnées », « Aucune catégorie sélectionnée »), clavier et souris, liste maintenue ouverte pendant les sélections.
- Sélection mémorisée par dossier dans les préférences locales avec identifiants stables ; distinction conservée entre mode « Toutes les catégories » (nouvelles catégories incluses) et sélection personnalisée contenant actuellement toutes les catégories (future catégorie non ajoutée). Un identifiant supprimé/fusionné est ignoré sans revenir silencieusement à « toutes ».
- En sélection filtrée, l'anneau des dépenses affiche chaque catégorie sélectionnée individuellement (pas de regroupement « Autres catégories ») ; le regroupement historique au-delà de huit catégories reste actif sans filtre. Les tableaux, calendrier, flux, résumé et prévisions utilisent le contenu filtré ; le recalcul automatique à la sélection réutilise le moteur existant en mode cache seul (aucune requête réseau répétée).

### Colonnes personnalisables

- **Affichage → Colonnes du registre** masque/affiche Mode de paiement, Catégorie et Statut ; Date, Description, Débit et Crédit restent toujours visibles (même si le fichier de préférences tente de les masquer).
- Réordonnancement par glisser-déposer des en-têtes, ajustement des largeurs, **Réinitialiser la disposition**. Disposition mémorisée par dossier dans les préférences locales ; restauration par défaut en l'absence de préférence.

### Calculatrice

- `FinancialCalculator` : analyseur décimal récursif sûr (`+ − × ÷`, parenthèses, signes unaires, pourcentage postfixe `x % = x / 100`), sans évaluation de code ni flottant ; erreurs explicites (expression vide/invalide, division par zéro, dépassement).
- Fenêtre `CalculatorWindow` (**Outils → Calculatrice**, `Ctrl+Maj+C`) : clavier et boutons, clavier physique, résultat formaté selon la culture, bouton **Utiliser ce résultat** lorsqu'elle est ouverte depuis un champ de montant.
- Bouton `=` adjacent au montant dans la saisie détaillée (`TransactionWindow`) et la saisie rapide (`QuickEntry`), transfert explicite du résultat. Les expressions sont aussi acceptées directement dans les champs de montant passant par `MoneyInput.ParseLocalized` ; pas d'arrondi implicite au-delà de la précision de la devise, refus des résultats négatifs pour un montant non signé. Aucun enregistrement financier automatique.

### Bloc-notes

- **Outils → Notes** (`Ctrl+Maj+N`) : fenêtre `NotesWindow`, texte libre, Ctrl+S, état modifié, confirmation Enregistrer/Ignorer/Annuler à la fermeture, stockage local atomique UTF-8 dans `%LocalAppData%\Moneta\notes.txt` (`NotesStore`), limite 1 000 000 caractères. Aucun envoi externe.

### Numérotation automatique des chèques

- **Outils → Numérotation des chèques…** (`CheckNumberingWindow`) : activation facultative par compte, numéro de départ (1 à 99 999 999) et mode de paiement concerné, préférence locale par dossier et compte.
- `CheckNumbering` : format `n° N` (reconnaît `n°`, `N°`, `no `/`No ` en tête), calcul du premier numéro libre à partir du numéro de départ en tenant compte des écritures enregistrées et des brouillons (via `ICheckNumberSource` et les changements en attente), sans renuméroter l'historique.
- Saisie détaillée : proposition automatique dans le détail quand le mode correspond (sans écraser une saisie manuelle), refus d'un numéro déjà utilisé dans le compte (en excluant l'écriture en cours de modification). Saisie rapide : numéro libre inscrit dans les notes lors de la validation du brouillon. Cohérent avec annulation/rétablissement, suppression en brouillon et Ctrl+S.

### Commandes activées et audit des commandes grisées

Activées : Gestion des catégories, Gestion des tiers (`F5`), Modes de paiement, Relevé multi-comptes, Comptes → Sauvegardes (historique des sauvegardes), Outils → Notes, Outils → Calculatrice, Outils → Numérotation des chèques.

Restent grisées (aucune fonctionnalité factice) : imports/exports CSV/QIF/OFX/HTML/XML/tableur, impression, RIB, disquette externe (0.5.0) ; Affichage sur deux lignes, masquage des lignes inutiles (règle historique à arbitrer) ; mot de passe et verrouillage (0.7.0, protection renforcée non anticipée) ; Charger un tiers (`F10`) et Champs supplémentaires (`F3`) (0.8.0 / stockage Extra à qualifier) ; budget annuel, totaux par tiers (0.6.0/0.8.0) ; calcul automatique des champs, conversions numériques ; `Ctrl+D` / inversion des monnaies (arbitrage requis) ; simulateur de crédit, vérification Luhn ; plugins, sauvegarde courriel/FTP, cours des titres, téléchargement du manuel. Détail dans `docs/UI_MENU_MAP.md`.

## Composants modifiés et ajoutés

- Core : `FinancialReports.cs` (`CategoryIds`, `MatchesCategory`, validation, budget, vérification), `LedgerSearch.cs` (multi-comptes et identifiants), `MoneyInput.cs` (expressions sûres), `FinancialCalculator.cs` (nouveau), `CheckNumbering.cs` (nouveau), `Presentation/MainViewModel.References.cs` (`AddReference`, `GetReferenceUsage`, `CheckTexts`, `NextCheckNumber`, `IsCheckNumberUsed`, messages explicites).
- Infrastructure : `MonetaFile.ReportReads.cs` (filtre multicatégorie et paramètres liés), `MonetaFile.Search.cs` (multi-comptes, identifiants stables), `MonetaFile.References.cs` (`ICheckNumberSource`).
- App : `CheckListPicker.xaml[.cs]` (nouveau), `ReportsWindow.xaml[.cs]` (sélecteur multicatégorie, mémoire par dossier, recalcul cache), `LedgerSearchWindow.xaml[.cs]` (comptes multiples, références stables, filtres enregistrés), `ReferencesWindow.xaml[.cs]` (nouveau), `PromptWindow.cs` (nouveau), `CalculatorWindow.xaml[.cs]` (nouveau), `NotesStore.cs` / `NotesWindow.xaml[.cs]` (nouveaux), `CheckNumberingSettings.cs` / `CheckNumberingWindow.xaml[.cs]` (nouveaux), `TransactionWindow.xaml[.cs]`, `QuickEntry.xaml[.cs]`, `MainWindow.xaml[.cs]`, `MainWindow.Columns.cs` (nouveau), `MainWindow.Tools.cs` (nouveau), `WindowCommands.cs`, `SettingsStore.cs` (schéma 4).
- Localisation : `Strings.resx` et `Strings.en-US.resx` (nouvelles clés parfaitement symétriques).
- Tests : `tests/Moneta.Tests/Mission33BTests.cs` (9 tests), `tests/Moneta.DropDownTests/Mission33BMatrix.cs` (nouveau, option `--mission33b`), `Program.cs`, `Moneta.Tests.csproj` (lien `NotesStore.cs`).
- Documentation : `ROADMAP.md`, `FUNCTIONAL_PARITY.md`, `UI_MENU_MAP.md`, `SEARCH_AND_FILTERS.md`, `BUDGETS_AND_REPORTS.md`, ce document.

## Décisions architecturales

1. **Aucune migration financière** : les nouvelles préférences (sélections de catégories des rapports, filtres enregistrés, dispositions de colonnes, configuration des chèques) vivent dans `settings.json` (schéma 4), indexées par identifiant de dossier, et ne modifient jamais le `.moneta`. Elles ne sont donc ni sauvegardées ni restaurées avec le dossier financier.
2. **Rapports figés compatibles** : `CategoryId` mono-catégorie est conservé ; `CategoryIds` est un champ optionnel ajouté. Les anciennes charges utiles se désérialisent sans modification et se rejouent ; les nouvelles conservent le filtre multicatégorie.
3. **Filtre multicatégorie exact** : le filtrage est effectué dans la requête SQL de lecture des flux (sur la catégorie/sous-catégorie effective des parts ventilées) et revérifié par `ReportContent.Verify`. Les soldes restent indépendants ; une liste vide reste explicite.
4. **Contrôle réutilisable** : `CheckListPicker` est partagé entre les catégories de rapports et les comptes du relevé ; il expose un mode « tout » distinct d'une liste explicite contenant toutes les entrées courantes.
5. **Bloc-notes local indépendant** : fichier texte unique sous `%LocalAppData%\Moneta` avec écriture temporaire + déplacement atomique. Choix assumé pour éviter une migration SQLite 9 → 10 non indispensable ; les notes ne sont pas associées à un dossier financier et restent hors sauvegarde `.moneta`.
6. **Calculatrice sans schéma** : analyseur décimal intégré à `MoneyInput` pour tous les champs de montant ; aucun code dynamique, aucun arrondi implicite. Un résultat au-delà de la précision de la devise est refusé.
7. **Numérotation des chèques sans compteur persistant** : le prochain numéro est toujours dérivé de l'état réel (enregistré + brouillons), ce qui rend annulation, suppression et sauvegarde cohérentes sans transaction supplémentaire ; seule la configuration locale (activation, départ, mode) est persistée.
8. **Champs supplémentaires BankPerfect** : examen réalisé ; le schéma 9 ne stocke pas de champs nommés par opération et l'import V5 refuse déjà les Extra non qualifiés (aucune perte silencieuse). Non implémenté en 33B ; à traiter avec la compatibilité 0.8.0.

## Résultats des tests

Configuration finale du 16 décembre 2026, Windows 11 x64, SDK .NET 10.0.401.

| Vérification | Debug | Release |
| --- | --- | --- |
| Compilation de la solution | 0 erreur, 0 avertissement | 0 erreur, 0 avertissement |
| MSTest (solution, dont 9 nouveaux tests `Mission33BTests`) | **784/784**, 0 ignoré, 0 échec | **784/784**, 0 ignoré, 0 échec |
| Rendus WPF `--advanced` (33A, non-régression) | 12/12 | 12/12 |
| Rendus WPF `--mission33b` (8 fenêtres × FR/EN × clair/sombre, contrôles de taille minimale) | 32/32 | 32/32 |
| Suite WPF historique des listes déroulantes | 0/300 échec (Debug) | non réexécutée |

Les journaux et captures sont dans `private/mission-33b` (répertoire local ignoré par Git) : `build-{Debug,Release}.log`, `test-{Debug,Release}.log`, `mission33b-{Debug,Release}.trx`, `wpf-advanced-{Debug,Release}.log`, `wpf-33b-{Debug,Release}.log`, `wpf-dropdown-Debug.log`, `captures/`.

Les neuf nouveaux tests couvrent : filtre multicatégorie exact (vide, parent, feuille, union parent+feuille, ventilation, regroupement « Autres catégories » limité aux catégories sélectionnées, rapport figé), renommage/fusion/suppression de catégorie dans les critères, création/usage/refus protégés des référentiels, réaffectation de 130 écritures au-delà de la page affichée, recherche multicomptes/archives/identifiants stables, persistance des préférences locales et compatibilité d'un ancien `settings.json`, calculatrice et expressions de montant, numérotation des chèques (premier numéro libre, brouillons, annulation, historique intact), sauvegarde atomique du bloc-notes.

## Performances et mesures

- Non-régression fonctionnelle mesurée par les suites ci-dessus (durées d'exécution : Debug 1 min 53 s, Release 2 min 17 s ; le temps inclut la compilation des tests et l'ensemble des 784 cas).
- Aucune nouvelle campagne synthétique 50 000 écritures n'a été exécutée en 33B ; la qualification approfondie 50 000/100 000 et la latence WPF réelle restent pour la mission 34. Points à surveiller : filtre multicatégorie SQL sur `Transactions`/`Allocations` (critère `LIKE` ciblé uniquement pour `CheckTexts`), recherche multicomptes avec `IN` sur les comptes sélectionnés, recalcul automatique des rapports déclenché après 350 ms de stabilité de sélection et en cache seul.
- Mécanismes anti-régression conservés : pagination de recherche à 100 lignes, lecture de rapport limitée à 50 000 flux/1 000 comptes (existants), aucune lecture complète du registre dans les nouvelles fenêtres, écritures de préférences atomiques groupées (délai de 400–500 ms pour les changements de sélection/largeur), filtres enregistrés sans écriture financière. Les références historiques de la mission 33A restent valides (50 000 écritures : aperçu 1,09 s, import contrôlé 111,84 s ; rapports : lecture 1,29 s, rendu WPF ~2,10 s selon `PERFORMANCE_AUDIT.md`/`BUDGETS_AND_REPORTS.md`).

## Réserves connues

1. **Préférences locales hors dossier** : filtres enregistrés, sélection de catégories des rapports, colonnes et numérotation des chèques ne suivent pas le `.moneta` lors d'un transfert vers un autre poste ni dans les sauvegardes/restaurations financières. Si ce regroupement est jugé nécessaire, une évolution de la configuration ou une sauvegarde des préférences devra être décidée (hors schéma 9).
2. **Identifiants fusionnés/supprimés dans les préférences** : un filtre enregistré ou une sélection de rapports référence des UUID stables ; un identifiant disparu est ignoré ou affiché « référence introuvable » sans élargir le résultat. L'utilisateur doit resélectionner la référence fusionnée.
3. **Recalcul automatique des rapports** : utilise `HistoricalRateAccess.CacheOnly` pour éviter toute requête réseau répétée ; si des taux manquants ne sont pas encore en cache et que « Rechercher les taux manquants en ligne » est coché, l'utilisateur doit cliquer **Générer** une fois pour les récupérer. Le graphique en anneau montre toutes les catégories sélectionnées (liste potentiellement longue, défilement de la fenêtre). Les séries mensuelles des colonnes ne disposent pas d'un sélecteur de séries séparé.
4. **Bloc-notes** : fichier local unique non lié au dossier financier ; pas de multi-documents, pas de sauvegarde automatique en arrière-plan (Ctrl+S / confirmation).
5. **Champs supplémentaires Extra BankPerfect** : non implémentés ; voir décision architecturale 8.
6. **Calculatrice** : le pourcentage est une division par 100 (`x % = x / 100`), pas une logique contextuelle de calculatrice Windows ; pas de mémoire, pas de copier-coller dédié. Le bouton de transfert est présent sur les montants de saisie détaillée et rapide ; les autres champs de montant acceptent les expressions mais n'ont pas de bouton `=`.
7. **Référentiels** : la création passe par `MainViewModel.AddReference` (publication du catalogue en brouillon) ; la réorganisation de catégories, la promotion de la première sous-catégorie, l'import/export texte et les modèles de tiers F10 restent à développer.
8. **Contrôles WPF** : les rendus utilisent `RenderTargetBitmap` à 96 DPI avec thèmes clair/sombre, FR/EN et vérification de la taille minimale ; les clics physiques sur la popup du sélecteur, le glisser-déposer réel des colonnes, les lecteurs d'écran, les moniteurs multiples et les échelles DPI réelles ne sont pas couverts par cette campagne.
9. **Performances** : pas de mesure nouvelle sur 50 000 écritures pour les parcours 33B ; le test de charge BankPerfect 50 000 reste à refaire en mission 34.
10. **Commandes grisées** : voir la liste explicite dans `docs/UI_MENU_MAP.md` ; la protection par mot de passe reste prévue pour 0.7.0.

## Vérifications physiques restantes

- Manipulation réelle de `CheckListPicker` (souris : popup maintenue ouverte pendant les clics, clic extérieur, Échap ; clavier : Tab, Espace, flèches, recherche, tout/aucun) en FR/EN, clair/sombre, petite fenêtre.
- Glisser-déposer réel des en-têtes du registre, redimensionnement, masquage/réaffichage et persistance après redémarrage ; rendu à 100 %, 125 %, 150 %, 175 %, 200 % et sur second moniteur physique.
- Parcours de saisie détaillée/rapide avec calculatrice (`=`, transfert du résultat), expressions invalides, division par zéro, dépassement, FR/EN.
- Parcours de numérotation des chèques (activation, proposition, modification manuelle, doublon refusé, annulation, suppression, sauvegarde) ; vérifier que les numéros importés restent inchangés.
- Bloc-notes : Ctrl+S, fermeture avec modifications non enregistrées, redémarrage, absence d'envoi externe.
- Fusion/suppression de références sur un dossier réel avec écritures hors page, comptes archivés, rapprochements conservés, ventilations, budgets et échéanciers actifs ; lecture des messages de refus.
- Campagne 50 000/100 000 écritures : import, recherche multicomptes, filtre multicatégorie des rapports, rendu WPF et mémoire ; comparaison aux références 33A/12.
- Boîte de dialogue des rapports : sélection vide, toutes/personnalisée avec toutes puis ajout d'une nouvelle catégorie, renommage/fusion/suppression de catégorie entre deux ouvertures, recalcul immédiat des graphiques/tableaux.

## Commandes de qualification (PowerShell)

```powershell
foreach ($configuration in 'Debug','Release') {
    dotnet build Moneta.slnx -c $configuration --no-restore -m:1 -nr:false -p:UseSharedCompilation=false
    if ($LASTEXITCODE) { throw 'Build' }
    dotnet test Moneta.slnx -c $configuration --no-build --no-restore -m:1 --logger "trx;LogFileName=$configuration.trx" --results-directory private/mission-34
    if ($LASTEXITCODE) { throw 'Tests' }
    dotnet run --project tests/Moneta.DropDownTests -c $configuration --no-build -- --advanced private/mission-34/captures
    if ($LASTEXITCODE) { throw 'WPF 33A' }
    dotnet run --project tests/Moneta.DropDownTests -c $configuration --no-build -- --mission33b private/mission-34/captures
    if ($LASTEXITCODE) { throw 'WPF 33B' }
    dotnet run --project tests/Moneta.DropDownTests -c $configuration --no-build
    if ($LASTEXITCODE) { throw 'WPF listes' }
}
$env:MONETA_BP_TEST_LOAD = '50000'
try {
    dotnet test tests/Moneta.Tests -c Release --no-build --no-restore --filter FullyQualifiedName~BankPerfectLoadTests --logger "console;verbosity=detailed"
} finally { Remove-Item Env:MONETA_BP_TEST_LOAD }
```

## Points à contrôler avant la publication de la 0.4.0 Alpha

1. Exécuter la campagne complète ci-dessus et la mesure 50 000/100 000 en mission 34 ; consigner les durées, allocations et comportement du dispatcher.
2. Vérifier la version de distribution 0.4.0, les notes de version, l'installateur, le catalogue signé et les captures publiques uniquement après autorisation expresse (aucune publication faite en 33B).
3. Revoir la compatibilité des dossiers : les dossiers 0.4.0 utilisent le schéma 9 déjà introduit en 33A ; rappeler qu'une Alpha 0.3.0 (schéma 8) ne doit pas ouvrir une copie migrée v9 ; tester migration 1→8 sur copie avec sauvegarde et vérification.
4. Vérifier qu'aucune préférence locale nouvelle (`settings.json` schéma 4) n'est nécessaire pour ouvrir un dossier : le logiciel doit fonctionner avec un `settings.json` neuf ou ancien (schémas 1 à 3).
5. Faire valider physiquement les surfaces 33B (fenêtres référentiels, relevé multicomptes, rapports multicatégorie, calculatrice, notes, numérotation des chèques) dans les deux thèmes, deux langues et échelles DPI, y compris les tailles minimales.
6. Vérifier l'absence de secrets, de données personnelles et de fichiers locaux (`private/`) dans le dépôt ; contrôler `git status`, les diffs, la licence et les notices tierces.
7. Contrôler que les commandes encore grisées correspondent bien à la feuille de route et qu'aucune fonctionnalité factice n'a été ajoutée.
8. Après ces contrôles et décision utilisateur, synchroniser `main` avec `origin/main` (déjà fait pour les modifications 33B) et préparer la qualification finale en mission 34.
