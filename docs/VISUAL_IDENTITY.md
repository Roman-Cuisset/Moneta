# Identité visuelle Moneta — décisions et principes

La [galerie 0.3.0](screenshots/README.md) montre le registre clair et sombre, le formulaire d’opération, les comptes, les totaux, le calendrier des échéances et une fenêtre compacte. Les vues sont produites avec des données fictives.

## Identité officielle de la mission 17

![Symbole officiel Moneta](../assets/branding/moneta-128.png)

Le symbole reprend la référence approuvée avec des tracés redessinés. Le M blanc et les traits du registre encadrent le ruban turquoise et sa coche bleu nuit. Les angles extérieurs restent transparents. Le SVG principal est la source à partir de 32 pixels. Le SVG compact renforce les formes et conserve un seul trait de registre de chaque côté à 16 et 24 pixels. Le nom Moneta conserve un traitement typographique séparé dans la fenêtre principale et dans **À propos**.

| Ressource | Usage |
|---|---|
| `design/moneta-logo-source.png` | Référence approuvée, conservée inchangée localement et exclue de Git |
| `assets/branding/moneta.svg` et `moneta-compact.svg` | Tracés originaux Moneta, dessin maître et variante compacte |
| `assets/branding/moneta-{16,24,32,48,64,128,256,512,1024}.png` | Exports transparents, documentation et interfaces à différentes densités |
| `assets/branding/moneta.ico` | Sept images de 16 à 256 pixels, intégrées à l’exécutable et aux fenêtres WPF, disponibles pour les futurs raccourcis Windows et l’installateur |

La génération utilise les tracés SVG et le moteur WPF de Windows. Aucune ressource graphique ni police tierce à redistribuer. Régénérer depuis la racine avec la commande suivante.

```powershell
powershell -NoProfile -NonInteractive -Sta -File tools/Export-MonetaBranding.ps1
```

### Palette et contrastes

La marque utilise `#08152B` (bleu nuit), `#35D5BE` (turquoise) et `#FFFFFF` (blanc). L’interface décline ces couleurs pour la lecture et les états. Les valeurs suivantes sont les rapports de luminance des couleurs opaques déclarées, calculés sur les paires indiquées. La cible de conception est de 4,5:1 pour le texte courant et de 3:1 pour le contour actif des champs, le tableau ne constitue pas une qualification globale de l’accessibilité.

| Rôle | Clair | Sombre |
|---|---|---|
| Texte / surface | `#08152B` / `#FFFFFF` · 18,22:1 | `#F0F7FA` / `#17222D` · 14,88:1 |
| Secondaire / fond | `#485C6C` / `#F1F4F7` · 6,29:1 | `#AABEC9` / `#10171F` · 9,38:1 |
| Accent / surface | `#00665B` / `#FFFFFF` · 6,88:1 | `#65E7D4` / `#17222D` · 10,69:1 |
| Texte de sélection / sélection | `#103C35` / `#D6F0EA` · 10,18:1 | `#F3FFFF` / `#235247` · 8,68:1 |
| Texte / bouton principal | `#FFFFFF` / `#006B5E` · 6,43:1 | `#08152B` / `#35D5BE` · 9,90:1 |
| Avertissement / encart | `#804514` / `#FFF2DD` · 6,84:1 | `#FFD393` / `#382B22` · 9,75:1 |
| Contour de champ / surface | `#8194A2` / `#FFFFFF` · 3,14:1 | `#718895` / `#17222D` · 4,34:1 |

Le contraste élevé prend ses surfaces, son texte, son accent et la sélection dans `SystemColors`. L’interface conserve les libellés NP/P/R, les signes et les noms de séries. Les nuances du graphique regroupé correspondent aux catégories de la légende. L’onglet **Répartition** présente les mêmes regroupements sous forme de tableau.

### Typographie et interactions

- Segoe UI Variable Text, avec repli Segoe UI, à 13 DIP pour la lecture. Titres jusqu’à 26 DIP, sections à 16 ou 18 DIP, chiffres tabulaires dans les cartes et montants du registre alignés à droite.
- Boutons aux coins arrondis, avec styles principal, secondaire et destructif. Survol et appui ont des teintes distinctes. Le focus clavier reste visible par son contour.
- En-têtes de tableaux à 36 DIP, lignes de 40 DIP par défaut et 42 DIP pour le registre à deux lignes. Sélection contrastée, séparateurs fins, lignes virtualisées et défilement conservés. Les formulaires longs offrent un défilement indépendant de leurs boutons de validation.
- Le registre conserve ses colonnes, ses menus et ses raccourcis. **Nouvelle**, **Modifier** et la pagination restent hors de la zone défilante des champs. Au besoin, les commandes secondaires de la barre d’outils passent dans son menu de débordement.
- La synthèse des rapports regroupe recettes, dépenses et flux net en cartes. Une couverture incomplète reste nommée dans un encart distinct. Les prévisions, les valeurs absentes et les séries conservent leurs libellés.

### Mise à l’échelle Windows

Le manifeste déclare `PerMonitorV2`. Les fenêtres se bornent à la zone de travail disponible rapportée par le moniteur, convertie en DIP. WPF communique les changements de DPI via `Window.DpiChanged`. [Événement WPF](https://learn.microsoft.com/en-us/dotnet/api/system.windows.window.dpichanged?view=windowsdesktop-10.0), [zone de travail du moniteur](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-getmonitorinfow)

### Fenêtre principale et registre — mission 26

La barre de titre reprend le logo, le nom du dossier et les commandes système. Les bords de redimensionnement et la zone de déplacement restent gérés par Windows. La zone utile du moniteur borne le client maximisé. La zone d’agrandissement et de restauration répond à `HTMAXBUTTON`, le contrat Win32 des ancrages Windows 11. [Zone cliente Win32](https://learn.microsoft.com/en-us/windows/win32/winmsg/wm-nccalcsize) · [Ancrages Windows 11](https://learn.microsoft.com/en-us/windows/apps/desktop/modernize/ui/apply-snap-layout-menu)

Le clip arrondi englobe le registre, ses en-têtes et ses barres de défilement. Les lignes restent virtualisées. Les formes de pointage sont un cercle vide, une coche et une double coche, accompagnées d’un libellé. Les virements utilisent des flèches vectorielles et les commandes de ligne reprennent la couleur du texte sélectionné.

### Harmonisation des contrôles — mission 26B

Les contrôles partagés gardent la palette Moneta et resserrent les espacements. Les boutons et champs courants partent de 27 DIP, les en-têtes de grille de 31 DIP et le registre standard de 37 DIP. Les icônes de la barre d’outils font 16 DIP. Les menus, listes et infobulles utilisent des angles discrets et des chevrons communs. Les onglets marquent la sélection par un soulignement. Les contours de focus, la sélection contrastée et les noms accessibles restent disponibles. La barre de titre continue d’utiliser les interactions Windows de la mission 26.

La recherche rapide partage l’en-tête du registre. Les commandes de saisie, de suppression et de pagination restent en bas. Le tableau des totaux aligne ses chiffres à droite, fixe la colonne des libellés et distingue le cumul par un fond d’accent. [Périodes, filtres et moyennes](BUDGETS_AND_REPORTS.md#tableau-des-totaux)

### Dialogues — mission 27

Les boîtes de message associent un intitulé de catégorie et une icône vectorielle. Le contenu long défile au-dessus de la rangée de boutons. Les formulaires modaux partagent la barre de titre Moneta, avec fermeture et menu système. Les thèmes clair et sombre utilisent les ressources communes du registre.

Dans un futur dialogue, préciser l’action et ses conséquences dans le message visible. Passer les détails techniques séparément lorsqu’ils sont utiles et peuvent être copiés. Pour les choix irréversibles, utiliser le style destructif et conserver le refus comme action par défaut. Indiquer un propriétaire et fournir un accès clavier aux actions. Les sélecteurs de fichiers et de dossiers, l’UAC et l’alerte de secours du programme de mise à jour restent natifs.

### Fenêtres et saisie rapide — mission 28

Les fenêtres Moneta bornent leurs dimensions à la zone utile du moniteur de leur fenêtre en tenant compte du DPI WPF. Sur une faible hauteur, les marges diminuent et les champs longs défilent dans leur propre panneau. Les commandes de formulaire occupent une rangée indépendante du défilement. Les grands tableaux gardent leur zone de défilement et leur virtualisation. Les sélecteurs natifs conservent leur comportement Windows.

La grille de saisie rapide utilise une seule ligne, avec davantage d’espace pour le tiers, les catégories et le montant. Les listes et le calendrier ouvrent vers le haut. Le bouton affiche **Ajouter** dans une largeur réduite et conserve le nom accessible **Ajouter au brouillon**. Un défilement horizontal intervient à la largeur minimale des champs. [Commandes de saisie](UI_MENU_MAP.md)

Dans Mode, Tiers, Catégorie et Sous-catégorie, le champ de texte laisse 24 unités WPF à droite pour le bouton. Sens conserve toute sa surface cliquable. Sous Windows, la commande `dotnet run --project tests/Moneta.DropDownTests` ouvre une fenêtre de test avec des données fictives. Elle vérifie les zones cliquables, le sens d’ouverture, le focus, la capture et la sélection. Ce test interactif se lance séparément de `dotnet test`.

La qualification Release a utilisé un écran physique 1920 × 1080 à 125 %. Les zones utiles de six résolutions, de 1024 × 768 à 2560 × 1600, ont été simulées aux cinq échelles 100 %, 125 %, 150 %, 175 % et 200 %. Le registre, le formulaire de modification et les 19 ouvertures de fenêtres secondaires sur le profil compact ont été contrôlés dans chaque combinaison de langue et de thème. La simulation impose les dimensions logiques au client WPF. Elle laisse le DPI système à 125 %.

### Annuler / Refaire — mission 29

Les deux boutons partagent le style de la barre d’outils, ses icônes vectorielles et son menu de débordement. Leurs noms accessibles restent stables. L’infobulle décrit l’action disponible dans la langue active. Le menu Édition et le clavier donnent accès aux mêmes commandes. [Touches et périmètre](UNDO_REDO.md)

### Finitions — mission 30

Les originaux dans `assets/branding` sont `moneta.svg` pour le logo principal et `moneta-compact.svg` jusqu’à 24 px. Les anciennes branches verticales mesuraient 22 unités sur la grille de 256 et 2,3 unités sur celle de 24. Elles mesurent désormais **30,664** et **2,994** unités, selon l’épaisseur normale maximale des anciens segments obliques droits. Leurs contours sont parallèles et les angles extérieurs, la symétrie, les couleurs et les autres éléments du dessin sont préservés.

Le script `tools/Export-MonetaBranding.ps1` produit les PNG 16, 20, 24, 32, 48, 64, 128, 256, 512 et 1024 px. Le fichier ICO reprend les huit images jusqu’à 256 px pour le Shell Windows, l’exécutable et Inno Setup. La barre de titre WPF utilise le PNG 24 px et À propos utilise le PNG 256 px. Pour une future harmonisation du site FR/EN, le dépôt du site réutilise `public/brand/moneta.svg`, `public/brand/moneta-128.png` et `public/brand/moneta.ico`.

Le menu principal réduit son espacement horizontal lorsque la fenêtre mesure moins de 510 DIP de haut. Le texte, les raccourcis et les menus déroulants gardent leurs dimensions. Sur l’écran Windows 1920 × 1080 à 125 %, les simulations couvrent 6 résolutions et 5 échelles en Light et Dark, français et anglais. À 512 × 360 DIP, la hauteur du registre passe de 61,6 à 85,6 DIP dans le cas reproduit, avec une ligne d’écriture entière sous les titres. Le contrôle complémentaire de 19 fenêtres à faible hauteur a vérifié la visibilité des commandes de formulaire. Snap au survol, changements physiques de DPI entre moniteurs et lecteur d’écran restent à qualifier.

### Qualification Windows en Release — mission 17

- Builds Debug et Release avec zéro erreur et zéro avertissement. Les 666 tests MSTest existants passent dans chaque configuration. Les contrôles WPF ci-dessous ont été exécutés séparément et utilisent des dossiers fictifs locaux.
- Parcours exécutés dans les vraies fenêtres WPF, en clair et sombre, sous Windows 11, sur un moniteur 1920 × 1080 à **125 % natifs**. Vérifications avec comptes fictifs EUR/BYN/RUB, création et modification, recette et dépense, virement lié avec frais sur un troisième compte, pointage P, rapprochement R, recherche multicompte depuis une autre page, échéancier, historique des sauvegardes et réouverture d’une copie restaurée. Les empreintes de l’instantané source et de l’instantané restauré concordent au schéma 8. La consultation laisse le dossier propre.
- Les fenêtres de change, de valorisation historique, de paramètres et **À propos** ont été ouvertes et examinées. Les tests de présentation exercent les commandes routées correspondant à Ctrl+S, Ctrl+E, Ctrl+B, F7, Maj+F7 et P dans le registre, et vérifient le focus de saisie, le passage Tab et des noms UI Automation. Les captures montrent le client WPF sur données fictives.
- Les quatre facteurs 100 %, 125 %, 150 % et 200 % ont été reproduits par message `WM_DPICHANGED` sur les HWND WPF et confirmés par `VisualTreeHelper.GetDpi`. Registre et douze fenêtres secondaires dans les deux thèmes, soit 104 combinaisons ciblant la visibilité des actions principales. Pour le registre à **960 × 510 DIP** au facteur 200 %, contrôles des actions de saisie et de pagination, du défilement et du menu de débordement. Le pied du rapprochement affiche en permanence les totaux, l’écart et la validation pendant la saisie d’un relevé. Le poste reste configuré à 125 %.
- Les neuf PNG ont été vérifiés pour leurs dimensions, le canal alpha aux coins et les pixels d’antialiasing. Les tailles 16, 24 et 32 ont été examinées visuellement. Le fichier ICO expose sept tailles, l’icône est extractible du PE et Windows reçoit les petites et grandes icônes sur le HWND de la fenêtre.
- Le chargement du dictionnaire de contraste élevé et sa correspondance aux couleurs système ont été contrôlés depuis WPF. L’activation du mode dans Windows, les déplacements entre écrans physiques, le lecteur d’écran et l’icône d’un raccourci installé restent à qualifier avant diffusion.

### Comparaison de performances

Windows 11 x64, Core i5-1235U, 32 Gio de RAM, SSD NTFS, écran à 125 %, rendu WPF de niveau 2. Même dossier fictif de **50 000 opérations** et même taille 1 280 × 800 DIP, thème clair, mêmes commandes dans les deux binaires Release. L’empreinte SHA-256 du dossier concorde avant et après. Médianes de six répétitions par binaire après une répétition de chauffe. L’ouverture chronométrée du dossier inclut sa vérification SQLite et la première page. Le défilement alterne douze fois entre le début et la fin d’une même page. La recherche inclut l’ouverture de la fenêtre et l’affichage des 100 premiers résultats. Le graphique représente douze mois et la mesure inclut son rendu bitmap WPF.

| Mesure | Avant `1642c3a` | Mission 17 |
|---|---:|---:|
| Affichage WPF de la fenêtre principale vide | 224 ms | 130 ms |
| Ouverture du dossier et première page | 6,86 s (6,51–7,42) | 7,10 s (6,75–7,55) |
| Saut dans la page du registre | 100 ms | 27 ms |
| Recherche et affichage de la première page | 537 ms | 385 ms |
| Rendu du graphique | 3,79 ms | 3,18 ms |
| Lignes réalisées sur une page de 100 / éléments visuels de la grille | 11 / 757 | 11 / 757 |
| Mémoire résidente du processus après parcours | 337 Mio | 335 Mio |

Les plages d’ouverture du dossier se recouvrent. Le dossier est ouvert une fois par répétition. La mémoire inclut le processus entier et les fenêtres déjà exercées. Une prise courte immédiatement après une séquence a observé un pic CPU de 1 406 ms dans la nouvelle version. Une seconde mesure avec processus distinct, huit secondes de stabilisation et trois intervalles de trois secondes donne 31 ms CPU cumulées avant et 0 ms mesurables après. À la fin de ce contrôle, la mémoire est de 230 et 231 Mio respectivement. Cette séquence décrit le poste utilisé, avec cache système et compilation JIT. Le pic transitoire reste sans attribution.

## Historique des missions 4 et 5

**Mission 4 autorise la refonte graphique fonctionnelle du prototype existant**, pas un logo définitif ni l'extension du moteur financier. La structure est guidée par la capture BankPerfect privée fournie par l'utilisateur ; aucun nom, montant, chemin personnel, logo ou dessin de cette image n'est reproduit dans les livrables.

Thèmes Light/Dark, palettes, contrôles et pictogrammes originaux sont maintenant implémentés. Les principes `VI-01` à `VI-12` restent les règles de conception ; leur application partielle ne vaut ni conformité d'accessibilité complète ni réalisation des écrans financiers futurs. Voir [README](../README.md) pour les vérifications et mesures.

### Ajustements opérationnels de mission 5

La sélection de texte était recouverte par l'adorner historique WPF lorsque son opacité valait 1 ; il ignorait le premier plan sélectionné. `TextSelectionRendering` choisit le rendu du texte avant création des contrôles, les styles partagés activent la sélection inactive et couvrent le TextBox éditable des ComboBox. La sélection de ligne reste un mécanisme distinct. Captures avant/après et matrice de contrôles Light/Dark examinées ; gestes souris/clavier et Ctrl+Z natif vérifiés, sans recopier les données de la référence.

Le thème quitte la barre supérieure pour **Affichage → Thème → Clair / Sombre** et est conservé dans le profil local. Pas de suivi Light/Dark Windows non qualifié ; le contraste élevé système reste prioritaire. Un sélecteur de monnaie compact accompagne le solde : montant natif ou état lisible **Cours indisponible**, jamais une valeur convertie supposée.

Fenêtres de nouveau dossier, d'ajout de compte et de paramètres dans les mêmes ressources ; l'avertissement « mémoire uniquement » n'apparaît qu'en mode démonstration, un dossier réel indiquant au contraire qu'il faut Enregistrer. Aucun framework, logo ou ressource BP ajouté. Les détails et validations figurent dans [CURRENCIES_AND_SETTINGS.md](CURRENCIES_AND_SETTINGS.md) et le README ; les principes historiques ci-dessous sont maintenus.


### Comparaison structurelle et direction retenue

| Observation de disposition, sans données privées | Prototype mission 3 | Refonte mission 4 |
|---|---|---|
| Menus puis outils horizontaux | Ordre provisoire, outils absents | Ordre observé rétabli ; outils originaux à leur emplacement, fonctions futures désactivées |
| Informations de compte à gauche | Seulement sélection/solde en haut | Panneau gauche ajustable et défilant : compte, devise, solde actuel, sélection, emplacements pointé/à venir/prévision explicitement indisponibles |
| Registre principal, modes et cellules à deux niveaux, filtres d'en-tête | Libellé en colonne séparée, aucun mode/sous-catégorie/filtre | Mode, tiers/libellé et catégorie/sous-catégorie sur deux niveaux, débit/crédit alignés, filtres désactivés |
| Saisie compacte sous le registre | Grand détail inférieur réduisant le tableau | Détail déplacé à gauche ; champs readonly compacts et action Modifier désactivée |

Direction : desktop de productivité, pas application mobile ni grandes cartes. Surfaces neutres, accent indigo original, séparateurs décoratifs fins, frontières et focus distincts, nombres tabulaires, lignes de 42 DIPs. Fenêtre minimale 900 × 500 DIPs avec défilements et débordement des outils plutôt que chevauchements. `Segoe UI Variable Text` existe sur le poste et est prioritaire ; repli `Segoe UI`, aucune fonte embarquée. Aucune animation décorative, image bancaire ou logo définitif.

### Choix de présentation et alternatives

| Solution examinée | Compatibilité, maintenance et licence constatées | Intégration et coût pour Moneta |
|---|---|---|
| WPF natif, styles originaux — **retenu** | Contrôles du runtime .NET 10, aucune licence de pack tiers ajoutée | Commandes, DataGrid, clavier et virtualisation conservés ; styles compacts centralisés à maintenir dans le projet. Pas de dépendance graphique supplémentaire |
| [WPF UI](https://github.com/lepoco/wpfui) | [NuGet 4.3.0](https://www.nuget.org/packages/WPF-UI) : cible net10.0-windows7.0, dépendance WPF-UI.Abstractions ; [licence MIT](https://github.com/lepoco/wpfui/blob/main/LICENSE), notice à conserver si distribué | Fluent, thèmes et nombreux contrôles utiles à d'autres interfaces ; davantage de surface que les menus/tableaux nécessaires ici. Aucun package installé, aucune mesure comparative de performance |
| [ModernWpf](https://github.com/Kinnara/ModernWpf) | README consulté : branche 1.x active en préversion avec cible .NET 10 ; branche 0.9.x déclarée gelée/non supportée ; [MIT](https://github.com/Kinnara/ModernWpf/blob/master/LICENSE) et notices amont à conserver en cas d'intégration | Styles et contrôles supplémentaires, mais migration/préversion et couche superflue pour ce périmètre. Non installé, compatibilité déclarée et non testée dans Moneta |

Le [Fluent natif .NET 9](https://learn.microsoft.com/en-us/dotnet/desktop/wpf/whats-new/net90) et ses [améliorations .NET 10](https://learn.microsoft.com/en-us/dotnet/desktop/wpf/whats-new/net100) ont été examinés. Dans la [source correspondant au runtime 10.0.12](https://github.com/dotnet/wpf/blob/v10.0.12/src/Microsoft.DotNet.Wpf/src/PresentationFramework/System/Windows/Application.cs), `ThemeMode` reste marqué expérimental `WPF0001`. Moneta utilise des dictionnaires propres et ne masque pas cet avertissement. Les autres bibliothèques n'ont pas été benchmarkées : aucun gain mémoire/performance ne leur est attribué.

### Ressources et provenance de mission 4

- `Themes/Light.xaml`, `Dark.xaml`, `HighContrast.xaml` : palettes sémantiques ; aucun code couleur de présentation dispersé dans la fenêtre.
- `Themes/Controls.xaml` : contrôles WPF natifs avec gabarits Moneta, états survol/focus/sélection/désactivation, menus et débordements, sans pack tiers.
- `ThemeController` : palettes Light/Dark et priorité du contraste élevé ; depuis mission 5, choix de thème conservé par `SettingsStore`, sans stockage de données financières. Notifications libérées à la fermeture, légendes natives via DWM lorsque disponible.
- `MainWindow.Resources` regroupe douze `Geometry` originales Accounts/Open/Save/Undo/Redo/Lock/Budget/Totals/Chart/Filter/Schedule/Transfer, dessinées avec des primitives XAML pour Moneta et distribuées avec le code source sous [licence MIT](../LICENSE).
- Captures Moneta fictives et capture BP restent uniquement dans `screenshots-private/`, hors Git et hors ressources de compilation. Les captures BP ne sont pas incorporées à ce document.

## VI-01 — Origine absolument indépendante des ressources

**Toutes les ressources graphiques spécifiques à l'application seront spécialement créées, originales et propres à Moneta : logo, icônes, pictogrammes, illustrations, images de marque et leurs variantes.** Cette décision ne se limite pas à changer le nom ou l'extension d'un fichier.

Sont exclus :

- tout logo, icône, image ou autre ressource extrait de BankPerfect, de ses exécutables, DLL, scripts, archives, écrans ou répertoires ; aucune extraction, décompilation ou désassemblage n'est autorisé ;
- toute copie, réencodage, vectorisation, recolorisation, redessin fidèle, décalque ou adaptation d'une ressource BP, **même sous un autre nom** ou dans un autre format ;
- tout logo bancaire ou de carte présent dans la référence, y compris lorsqu'il représente une marque tierce et non BankPerfect ;
- tout pack d'icônes ou d'illustrations tiers réutilisé « pour démarrer » ou « temporairement ». Aucun pack tiers n'est admis sans réouverture explicite de cette décision par l'utilisateur ;
- tout asset BP intégré à `src`, ressources, paquets, `build`, installateurs, exemples, documents ou livrables. Les captures de référence ne deviennent pas des assets Moneta ni une bibliothèque d'images pour la documentation.

Les contrôles Windows standard et les fontes système, rendus comme éléments de la plate-forme plutôt qu'extraits/copiés en fichiers, ne constituent pas un pack graphique de marque repris. Leur emploi n'autorise pas la copie de ressources embarquées de BP ni l'introduction d'un pack d'icônes tiers.

## VI-02 — Compatibilité ergonomique, indépendance graphique

L'objectif de fidélité porte sur les **fonctions, repères, gestes et parcours**, non sur la reproduction des formes graphiques historiques. Il est possible de conserver une commande « Transfert », sa place fonctionnelle et Ctrl+Maj+T sans copier son dessin.

| À préserver ou vérifier | À créer indépendamment pour Moneta |
|---|---|
| Hiérarchie menus / comptes / outils / informations / filtres / relevé / saisie / état, documentée par M01 | Identité, détails de composition, dessins et traitement des surfaces |
| Commandes, contextes et raccourcis recensés dans MENU_MAP | Icônes et illustrations originales de ces mêmes concepts |
| Densité du tableau, distinction tiers/détail et catégorie/sous-catégorie | Tracé, proportions, géométrie, style et variantes des pictogrammes |
| Liste des comptes, saisie intégrée/séparée, filtres de colonnes | Palette propre, avec rôles sémantiques à valider et réglages accessibles |
| Emplacement/fonction d'un repère de compte ou de banque, **seulement comme repère ergonomique** | Aucun logo bancaire repris ; privilégier le libellé textuel et, si utile et validé, un symbole abstrait original Moneta |

La référence à un logo existant ne sert qu'à comprendre **où il se trouve et quelle fonction il remplit**. Elle n'est ni un modèle de dessin ni une instruction pour recréer sa silhouette. La présence d'un logo de banque dans BP ne justifie pas de l'afficher dans Moneta.

L'ordre principal est désormais confirmé par la capture mission 4. Séparateurs, sous-commandes et accélérateurs Alt restent inconnus ; ils ne sont pas déduits de l'ordre des tables.

## VI-03 — Desktop Windows moderne, sobre et stable

Principes proposés pour les futurs écrans `SCREEN-001` et `SCREEN-002` :

- une fenêtre Windows classique avec barre de menus, commandes compréhensibles et dialogues cohérents ; pas de remplacement par un ruban, un écran d'accueil marketing, une navigation par grandes cartes ou une réécriture de l'agencement sans arbitrage utilisateur ;
- des tableaux denses mais lisibles, tailles de lignes raisonnables et réglables si nécessaire, colonnes alignées, montants et monnaies clairement associés ; éviter les grands espaces décoratifs qui font perdre des lignes utiles ;
- une hiérarchie visuelle stable : l'ouverture d'un outil, un filtre ou un changement de compte ne déplace pas arbitrairement la saisie ou les principaux repères ;
- une présentation explicite des états, commandes dangereuses et erreurs ; un traitement sobre plutôt qu'une décoration forte, des animations imposées ou des effets transparents gênant la lecture ;
- les nouveaux outils BP→Moneta et les sous-fonctions de taux suivent les points d'entrée établis : Fichier > Ouvrir, Outils > Conversions de devises. Ils ne créent pas une nouvelle navigation principale pour des motifs graphiques.

Ces propositions ne sont pas une maquette et ne fixent ni pixels, ni dimensions, ni grille complète. Tout écart fonctionnel connu, notamment simulation sans écriture ou suppression d'une réécriture monétaire silencieuse, doit rester un arbitrage explicite, pas une « modernisation graphique » qui le masquerait.

## VI-04 — Lisibilité des données financières

- Fonte implémentée : `Segoe UI Variable Text` si disponible, puis `Segoe UI` ; tailles et poids restent affinables. Aucune fonte embarquée ou extraite de BP.
- Aligner les montants pour faciliter la comparaison ; expliciter devise et précision d'affichage. Distinguer montant natif, montant converti, total filtré, solde du compte et solde pointé par des libellés, pas seulement une couleur ou une position.
- Maintenir des en-têtes, états de sélection et informations de filtre lisibles. Le détail en seconde ligne et les sous-catégories doivent rester identifiables sans dépendre d'une infobulle.
- Prévoir le texte long, les libellés français, les signes, séparateurs décimaux et dates, sans tronquer silencieusement l'information essentielle. Une infobulle peut compléter, pas remplacer l'unique moyen de lecture.
- Pour `SCREEN-050/051`, distinguer aperçu, confirmation, résultat **complet/partiel/bloqué** et original BP conservé. Pour `SCREEN-046/052/053/055`, afficher source, date d'effet, unité/nominal, origine manuelle ou officielle, statut de cache et absence de cours ; aucune mise en couleur ne doit transformer une donnée absente en taux réputé disponible.

## VI-05 — Palette sémantique indicative, non définitive

La palette de travail est maintenant centralisée dans les trois dictionnaires `Themes/`. Elle n'est pas une identité de marque définitive. Les rôles ci-dessous restent applicables aux écrans futurs ; le contraste élevé substitue les couleurs système.

| Rôle | Intention indicative | Redondance obligatoire |
|---|---|---|
| Fond et texte principal | Neutres, sobres, fort contraste utile | Hiérarchie par texte et structure, pas par teinte seule |
| Sélection et focus | Accent limité, repérable au clavier | Cadre/focus distinct et état de sélection discernable |
| Action principale | Accent cohérent et parcimonieux | Verbe d'action visible, état activé/désactivé explicite |
| Validation / pointé / rapproché | Statuts différenciés sans reprendre les coches colorées BP | Libellé, symbole original et nom accessible pour chaque état |
| Avertissement / couverture partielle / cache ancien | Attention sans suggérer un échec total ni une réussite complète | Message explicatif et action possible |
| Erreur / conversion bloquée / taux manquant | Problème clairement identifiable | Texte d'erreur, contexte et conséquence ; pas simple rouge |
| Débit / crédit / solde | Comparaison lisible et non ambiguë | Signe, intitulé ou colonne ; ne pas coder le sens par rouge/vert seulement |
| Valeur officielle / manuelle / cache | Provenance indépendante de la valeur | Mention de source et date, origine en texte ; le cache n'est pas un fournisseur |

Une paire rouge/vert ne doit pas être le seul moyen de distinguer des états. Les couleurs historiques `globalcolors.ini` sont une preuve de personnalisation BP, **pas une palette à importer**. La présence de réglages couleur/police dans `SCREEN-040` ne permet pas de charger un thème BP comme asset Moneta.

## VI-06 — Icônes originales, cohérentes et légendées

La future famille d'icônes devra avoir des règles propres et cohérentes de tracé, épaisseur, angles, marges, taille optique et variantes d'état. Elle devra rester lisible dans une barre d'outils dense et à petite taille, sans recopier la géométrie de BP.

Le cahier fonctionnel pourra citer des **concepts**, par exemple ouvrir, enregistrer, ajouter, modifier, supprimer, filtrer, transférer, ventiler, échéancier, graphique, sauvegarde, devise et aide. Citer un concept courant n'autorise pas à reprendre le dessin de sa représentation historique. Les références graphiques, silhouettes et fichiers BP ne sont pas des matériaux de création.

Les actions importantes auront un libellé textuel lorsque l'espace le permet ; les boutons à icône seule auront un nom accessible et une infobulle explicite. Les états désactivés, sélectionnés, pointés et rapprochés devront être compréhensibles sans couleur seule. L'icône ne remplace ni la commande de menu ni le raccourci documenté.

La mission 4 réalise uniquement les douze pictogrammes d'outils originaux consignés ci-dessus. Aucun pack ni logo définitif.

## VI-07 — HiDPI et adaptation, objectifs futurs

Les futures fenêtres, tableaux, dialogues et icônes devront être examinés à **100 %, 125 %, 150 % et 200 %** sous Windows, avec textes réels de longueur synthétique représentative. Sont visés :

- absence de texte coupé, de chevauchement, de bouton hors fenêtre et de zone de saisie inaccessible ;
- tailles de clic et de focus cohérentes ; mise à l'échelle des pictogrammes originaux sans flou ou détail essentiel perdu ;
- visibilité des colonnes, barres de défilement, totaux et erreurs, sans exiger une résolution unique ;
- cohérence de la saisie séparée, calendriers et fenêtres modales ; adaptation entre écrans de facteurs différents à prévoir lors de la conception WPF.

Mission 4 : inspection native Windows à 125 % et scénarios de rendu WPF 100/125/150/200 % par messages `WM_DPICHANGED`, avec confirmation de `VisualTreeHelper.GetDpi`, deux thèmes et tailles normale/minimale. Le moniteur reste à 125 %, sans modification des réglages Windows ; les limites de taille du bureau sont respectées. Ces essais synthétiques ne qualifient pas les déplacements entre moniteurs physiques.

## VI-08 — Clavier, focus, accélérateurs et accessibilité

Les raccourcis de [la parité](FUNCTIONAL_PARITY.md#raccourcis-à-préserver) restent ceux de la cartographie ; particulièrement **Ctrl+F = Champs automatiques**, **Ctrl+D = Conversion(s) de devises**, **Ctrl+Maj+T = Transfert**. Une nouvelle fonction ne les détourne pas vers une recherche ou un panneau générique.

Objectifs futurs :

- toutes les tâches essentielles accessibles sans souris ; focus visible et non masqué ; ordre Tab/Shift+Tab logique, aucun piège clavier ; retour de focus prévisible après dialogue ;
- distinction des gestes tableau/Date/Montant, Entrée d'ajout versus Maj+Entrée de modification, et touches de navigation de date ; pas d'interception globale qui empêche la saisie normale ;
- accélérateurs Alt réellement relevés chez BP avant toute proposition de correspondance ; aucun Alt ni ordre de tabulation inventé dans cette mission ;
- prise en compte du **contraste élevé Windows**, des réglages de fonte système et des états de sélection/désactivation, sans images qui portent seules l'information ;
- noms, rôles, valeurs, états et relations de labels exposés par **Windows UI Automation (UIA)**, notamment pour grille, saisie, pointage, messages d'erreur, provenance des taux et rapport de conversion ;
- validation ultérieure au clavier et avec technologies d'assistance, en distinguant navigation visuelle, arborescence UIA et lecture effective. Une simple capture ne prouve pas l'accessibilité.

Mission 4 : interactions UIA/clavier exercées, champs financiers readonly et focus visibles ; contrastes des paires de texte calculés, résultats dans le README. Aucun essai de lecteur d'écran ni activation réelle d'un thème de contraste élevé Windows ; aucune conformité globale revendiquée.

## VI-09 — Concept graphique uniquement après accord utilisateur

La mission 4 constitue l'autorisation utilisateur de cette direction et de sa réalisation WPF. Elle ne valide pas un logo définitif ni les écrans financiers futurs. Toute nouvelle recherche de marque ou pack tiers demande son périmètre propre.

Les planches pourront comparer, si autorisé : sobriété du traitement, densité typographique, principes d'icônes et rôles de palette. Chaque proposition devra indiquer ce qui est exploratoire, préserver les repères fonctionnels, et montrer les états nécessaires sans reproduire une capture BP sous un nouveau nom.

La palette et les pictogrammes de mission 4 sont une direction applicative à valider visuellement par l'utilisateur, pas un logo définitif. Aucun asset de la référence n'est utilisé comme matériau graphique.

## VI-10 — Provenance et licence de chaque ressource future

Toute ressource spécialement créée devra disposer d'une provenance explicite avant intégration. Le registre futur associé aux ressources approuvées devra consigner au minimum :

| Information | Utilité |
|---|---|
| Identifiant stable, nom et chemin de la ressource | Lier version source, exports et usages UI |
| Auteur/créateur, date et contexte de création | Traçabilité de l'origine spécifiquement Moneta |
| Méthode/outils de création et éléments de référence autorisés | Montrer qu'aucun fichier ni forme BP n'a servi de matériau copié |
| Source de création originale et variantes exportées | Éviter d'intégrer un export sans origine connue |
| Licence/cession/autorisation applicable et éventuelles obligations | Rendre les conditions de livraison explicites, sans présumer les droits |
| Décision utilisateur, version approuvée et usages prévus | Distinguer exploration et ressource distribuable |
| Contrôle d'absence de contenu BP et de pack tiers non autorisé | Appliquer VI-01 à toute nouvelle variante |

La provenance des ressources créées en mission 4 est consignée ci-dessus. Elle n'établit ni licence de publication générale ni droit sur des marques tierces. Toute future ressource ou dépendance doit documenter ses propres conditions.

## VI-11 — Contrôle futur de la chaîne de livraison

L'interdiction de VI-01 s'applique à **tous** les chemins de livraison, pas seulement à l'icône principale : sources, ressources WPF embarquées, paquets, copies de build, installateurs, archives, raccourcis, associations de fichiers, documentation et exemples distribués.

Les contrôles futurs devront :

1. n'autoriser comme ressources graphiques spécifiques que les créations Moneta approuvées et tracées ; maintenir la référence BP hors Git et hors entrées de construction ;
2. vérifier les références et inclusions de fichiers, y compris copies indirectes, dépendances/paquets et ressources embarquées ; une exclusion Git seule ne prouve pas l'absence dans un build ;
3. contrôler la provenance, pas uniquement nom ou extension. Un asset renommé, réencodé ou incorporé en données reste interdit ; une comparaison d'empreintes peut aider pour copies exactes mais ne démontre pas à elle seule l'indépendance ;
4. examiner les sorties de build, installateurs et documents pour déceler logos/images BP ou packs non autorisés ; ne pas utiliser ces contrôles comme prétexte pour extraire/décompiler les binaires de référence ;
5. refuser la livraison de toute ressource sans origine/conditions claires ou contrevenant à VI-01, même si l'application fonctionne.

Le prototype compile ses seules ressources XAML Moneta ; aucun installateur n'est réalisé. Les vérifications de fichiers suivis et exclusions Git n'équivalent pas à une certification d'une future chaîne d'installation.

## VI-12 — Limites et sources

- L'inventaire de 29 logos PNG, les fonctions des repères historiques et `globalcolors.ini` sont établis dans [l'audit](BANKPERFECT_AUDIT.md). Leur existence ne confère ni droit ni autorisation de réutilisation ; la décision utilisateur est de ne rien reprendre.
- La hiérarchie de fenêtre et les modes d'affichage proviennent du [manuel officiel, fenêtre principale](https://chelly.net/bankperfect/wiki/La%20fenetre%20principale%20de%20BankPerfect.html). Les options de police/couleurs et styles sont décrites dans [Options](https://chelly.net/bankperfect/wiki/Options.html). Ces textes ne fixent pas l'identité Moneta.
- Les objectifs Windows s'appuient sur les documentations primaires Microsoft : [principes d'accessibilité Windows](https://learn.microsoft.com/en-us/windows/apps/design/accessibility/accessibility-overview), [présentation de UI Automation](https://learn.microsoft.com/en-us/dotnet/framework/ui-automation/ui-automation-overview), [WPF et haute résolution](https://learn.microsoft.com/en-us/windows/win32/hidpi/declaring-managed-apps-dpi-aware). Le premier guide traite notamment Windows App SDK/XAML ; le second est une introduction historiquement .NET Framework ; la page HiDPI signale elle-même son contexte historique Windows 8.1. Ces sources orientent les principes, pas une recette d'implémentation .NET 10 ; elles ne prouvent aucun test ni prise en charge par un code Moneta inexistant.
- Ce document fixe une politique de projet et des principes ergonomiques, **pas un avis juridique** sur BankPerfect, les marques bancaires, les licences ou la similarité d'interfaces. Une question de droits non résolue ne sera pas tranchée par une supposition de l'assistant.

### Résumé de décision

**Ergonomie structurelle rétablie, graphisme indépendant implémenté dans le périmètre mission 4. Aucun asset BP ou pack tiers repris, aucun logo définitif.** Les captures privées documentent les emplacements, jamais les données ou matériaux graphiques à réutiliser. Les validations restantes et mesures effectives sont dans le README.

## Fenêtres et registre du cycle 0.4.0

Le cadre natif conserve sa surface complète en maximisation. Moneta mesure en pixels les débords par rapport à la zone de travail du moniteur et les convertit en unités WPF pour le contenu. DWM gère les ombres et les arrondis des fenêtres restaurées. Les boutons de fermeture partagent les couleurs de survol et de pression, avec priorité aux couleurs système en contraste élevé.

La barre d’outils utilise trois densités en fonction de sa largeur. Les chevrons de pagination sont communs au registre, à la recherche, aux rapports et aux échéanciers. Sans dossier ou sans compte, les commandes de départ remplacent le registre vide.
