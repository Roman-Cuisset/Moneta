# Devises, comptes et paramètres

## Catalogue et devises actives

Le catalogue embarqué contient **154 codes monétaires courants**, avec leur code alphabétique ISO 4217, leur code numérique à 3 chiffres, leur précision ISO, leur unité mineure implicite (10^−décimales), leurs noms dans les **15 langues** de Moneta et leur symbole. Il provient de la [List One SIX, édition du 17 septembre 2026](https://www.six-group.com/dam/download/financial-information/data-center/iso-currrency/lists/list-one.xml) (vérifiée en mission 38 : exactement 154 codes monétaires actifs ; 24 codes non monétaires — métaux précieux, unités de compte, fonds et codes de test — sont exclus) et des libellés de [Unicode CLDR 48](https://github.com/unicode-org/cldr-json/tree/48.0.0/cldr-json/cldr-numbers-full/main) (distribués avec leur licence Unicode ; seul le libellé biélorusse absent de CLDR pour `SVC` a été complété). Les noms localisés (`currency-names.tsv`) sont chargés de manière paresseuse à la demande par langue. Le code interne VED est traité selon l’[amendement 170 de SIX](https://www.six-group.com/dam/download/financial-information/data-center/iso-currrency/amendments/dl_currency_iso_amendment_170.pdf).

**Outils → Devises et taux de change** ouvre les préférences locales. La recherche porte sur le code alphabétique, le code numérique, le nom dans la langue courante ainsi que les noms français et anglais, et ignore la casse et les accents. Les boutons globaux portent sur le catalogue entier, même pendant une recherche. Les nouvelles installations sélectionnent **EUR, BYN et RUB**. Une sélection vide est mémorisée. Les choix sont disponibles dès validation et s’appliquent aux dossiers ouverts par cette installation.

La création de comptes et de budgets utilise les devises actives. Les sélecteurs de consultation y ajoutent les devises des comptes et des budgets du dossier, y compris les comptes archivés. Le compte ou le budget en cours d’édition conserve son code d’origine, même désactivé. Les virements utilisent les devises natives des comptes choisis. Le choix du fournisseur, le convertisseur, les soldes, les graphiques, les rapports, les prévisions et la recherche du registre réutilisent les listes du modèle. Les comptes sélectionnés pour l’export fournissent leurs devises directement depuis le dossier financier.

Une définition déjà présente dans un dossier garde sa précision et son identité, y compris un ancien code historique et une précision différente du catalogue courant. Activer ou désactiver une devise ne modifie aucun dossier ni cours enregistré. La définition d’une nouvelle devise n’est ajoutée au fichier financier que si un compte ou un budget l’utilise et que le brouillon est enregistré. Les rapports figés gardent leurs propres montants et preuves.

Depuis la **mission 39**, `CurrencyHistory` recense les dates officielles d’introduction de **38 devises modernes, redénominées ou de remplacement** (notamment `ZWG` le `2024-06-25` selon l’amendement ISO 4217 n° 177 de SIX et `XCG` le `2025-03-31` selon la CBCS / amendement n° 176). `RateRules.Validate` refuse toute cotation antérieure à l’existence officielle de la devise concernée, et `HistoricalValuation` retourne immédiatement `MissingRate` sans appel réseau pour toute date antérieure. Les matrices `docs/currency-coverage-matrix.csv` et `.json` séparent désormais explicitement `provider_archive_start`, `currency_introduced_date`, `earliest_theoretical_history` et `earliest_verified_quote`.

Le fichier SQLite conserve le **schéma 10** (aucune migration de schéma financier en mission 38). Les montants restent des unités mineures entières signées, vérifiées par `ExactMoney`, avec un maximum de ±`long.MaxValue` unités mineures. JPY utilise 0 décimale, EUR 2 et KWD 3. La saisie avec une précision excédentaire est refusée. Le moteur de change calcule en fractions exactes et arrondit une seule fois, à la précision cible, au pair. Les exports reprennent la devise et la précision enregistrées sur l’opération, y compris si cette devise est désactivée dans les préférences.

## Choix des sources et provenance

**Outils → Sources des taux de change** permet d’enregistrer une source principale et, facultativement, une source de secours pour chaque paire compatible parmi les **32 fournisseurs officiels opérationnels** (6 fournisseurs historiques de la 0.5.0 préservés + 26 nouveaux fournisseurs vérifiés en direct en mission 38). Les choix sont symétriques et n’affichent que les fournisseurs compatibles avec la paire choisie, en distinguant les conversions directes et croisées (intra-fournisseur, même lot daté).

Le panneau des fournisseurs propose une recherche par nom, pays ou code de devise, un tri alphabétique, l’activation/désactivation facultative par fournisseur, la devise de référence, le nombre de devises couvertes, le type de taux, la fréquence, l’historique minimal, l’état du cache, la date de dernière réception, le lien officiel et une actualisation manuelle annulable. L’inventaire exhaustif des 32 fournisseurs opérationnels, des 18 institutions étudiées mais exclues et de la matrice de couverture des 154 devises est maintenu dans [OFFICIAL_RATE_PROVIDERS.md](OFFICIAL_RATE_PROVIDERS.md) (`currency-coverage-matrix.csv` / `.json`).

Les préférences historiques restent **EUR/BYN → NBRB**, **EUR/RUB → CBR** et **RUB/BYN → NBRB** (ou le choix CBR déjà enregistré). Les préférences existantes d’un utilisateur ne sont jamais écrasées. Pour les autres paires sans préférence explicite, le routage s’appuie sur la disponibilité réelle : fournisseur couvrant directement les deux devises (BCE prioritaire si les deux branches y figurent, puis banque de référence de l’une des devises, puis ordre déterministe des fournisseurs compatibles activés). Aucune chaîne inter-fournisseurs ni mélange de dates n’est autorisé.

Lorsque la source principale échoue ou que le lot ne contient pas la paire, le moteur utilise la source de secours choisie. L’interface et la preuve conservent la banque réellement utilisée et la principale qu’elle a remplacée. Les deux branches de toute conversion croisée proviennent du même fournisseur et du même lot daté. Les virements gardent les deux montants natifs, frais et taux effectif saisis par l’utilisateur.

Les réponses restent dans les caches locaux, avec les octets reçus, la date d’effet, l’heure de réception, l’URL et SHA-256 :
- Cache historique **NBRB et CBR** : `exchange-rates.sqlite` au **schéma 1** (préservé sans migration ni purge).
- **30 autres fournisseurs** : fichier dédié `exchange-rates-<id>.sqlite` au **schéma 2** (créé paresseusement uniquement lorsque le fournisseur est utilisé).

Un cache illisible reste en place et l’erreur est indiquée. L’actualisation automatique ne télécharge **que les fournisseurs requis** par les comptes et la devise de présentation actifs, en respectant les préférences par paire et les fournisseurs désactivés : un dossier limité à EUR, BYN et RUB ne déclenche que NBRB et CBR (au plus 2 requêtes, 0 si un cache du jour de moins de 6 h est valide). La concurrence réseau est bornée, annulable et strictement exempte de données financières personnelles.

## Préférences locales

Le fichier `%LocalAppData%\Moneta\settings.json` passe au **schéma 7** (branche de développement 0.6.0, avec lecture rétrocompatible des schémas **1 à 6**). Il ajoute :
- `RegionalFormat` (`"Auto"`, `"System"`, ou un code culturel explicite parmi 20 variantes régionales, afin de dissocier la langue de l’interface des formats de date et de nombre) ;
- `DisabledRateProviders` (liste facultative d’identifiants de fournisseurs officiels désactivés par l’utilisateur).

Les préférences existantes (langue enregistrée, devises actives, sources par paire, réglage RUB/BYN historique, désactivation d’actualisation, profils d’import) sont strictement préservées. Lors d’une **nouvelle installation** sans fichier `settings.json`, Moneta détecte la langue Windows (`CultureInfo.InstalledUICulture`) lorsqu’elle fait partie des 15 langues prises en charge, sinon utilise le français (`fr-FR`). Une écriture utilise un fichier temporaire synchronisé puis un renommage atomique, sans écrasement silencieux d’un fichier invalide. Les sauvegardes financières n’incluent ni les préférences locales ni les caches de cours.

## Commandes et raccourcis

`WindowCommands` centralise les intentions ; menus et outils partagent les mêmes commandes. Les commandes financières sans implémentation répondent `CanExecute=false`.

| Intention | Raccourci préparé | Décision et état |
|---|---|---|
| Ouvrir / Enregistrer | Ctrl+O / Ctrl+S | **Actifs** : ouverture/commit d'un dossier `.moneta` ; Enregistrer sous = F12. Aucune réécriture d'un `.bp` |
| Annuler / Refaire une écriture | Ctrl+Z / Ctrl+Y | [Historique du brouillon](UNDO_REDO.md) |
| Rechercher | Ctrl+F | [Recherche et filtres](SEARCH_AND_FILTERS.md) |
| Supprimer une opération | Suppr / Ctrl+Suppr dans le registre seulement | Mission 7A : confirmation puis suppression logique en brouillon ; Ctrl+S committe. Aucune suppression financière depuis un champ texte |
| Annuler / fermer un dialogue | Échap | Boutons WPF IsCancel, sans interception globale des champs |
| Nouvelle / modifier opération | Ctrl+Entrée / Maj+Entrée dans le registre | Mission 7A : même commande que menu/bouton, dialogue validant ; pas de raccourci global au détriment des champs |
| Pointer / basculer NP/P | P / Espace dans le registre | Colonne/contextes/menus partagent les commandes ; sélection multiple atomique, R protégées |
| Dépointer | Maj+P dans le registre | Choix Moneta explicite ; ne change aucun montant |
| Date / affichage de pointage | Ctrl+Maj+P / F11 dans le registre | Gestes historiques documentés ; date distincte de la date d’opération |
| Rapprochement bancaire | Ctrl+Maj+R dans le registre | Choix Moneta, pas raccourci BP attesté ; dossier enregistré/propre requis |

Le catalogue historique [UI_MENU_MAP](UI_MENU_MAP.md) reste une preuve BankPerfect, pas la liste des raccourcis financiers actifs dans ce prototype.

## Vérifications réalisées

Mission 5 : 29 tests Debug/Release — les 12 historiques inchangés, 10 tests de comptes/devises et 7 cas de préférences (dont corruption/version/écriture impossible). Tests WPF jetables : ajout par le véritable dialogue, 105 comptes et plusieurs comptes EUR, registre 3 200 lignes conservé, devise d'affichage sans conversion, thème enregistré/rechargé et deux options sauvegardées puis restaurées. Sélection TextBox/ComboBox active/inactive/readonly/désactivée examinée dans les deux thèmes ; gestes souris/clavier et Ctrl+Z natif vérifiés sous Windows.

Mission 6 : **91 tests Debug et Release**, les 29 précédents conservés, avec format/erreurs/verrous/checkpoint/résistance, sauvegarde-restauration, migration sur copie et transitions de dossier. Parcours WPF réel sur quatre comptes synthétiques EUR/BYN/RUB, sauvegarde, restauration comparée et réouverture. Mesures et limites, y compris le CPU non résolu d'une fenêtre de démonstration visible, dans le [README](../README.md). Pas de qualification de lecteur d'écran ou de plusieurs moniteurs physiques nouvelle dans cette mission.

Mission 8 : les contrats opérationnels ci-dessus ne constituent pas un décompte de qualification finale. Le client .NET réel a reçu les tableaux officiels NBRB et CBR en HTTP 200 pour le 3 avril 2026 et le jour local du parcours ; le XML CBR original Windows-1251 a été décodé sans réécriture des octets conservés. Les preuves historiques des missions 5/6 restent celles de leurs parcours, pas des essais des nouvelles fonctionnalités. Résultats finaux, scénarios Windows et limites de mesure de mission 8 sont centralisés dans le [README](../README.md).
