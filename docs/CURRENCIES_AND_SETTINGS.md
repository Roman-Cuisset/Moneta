# Devises, comptes et paramètres

## Catalogue et devises actives

Le catalogue embarqué contient **154 codes monétaires courants**, avec leur précision ISO, leur unité mineure implicite (10^−décimales), leurs noms français et anglais et leur symbole. Il provient de la [List One SIX, édition du 17 septembre 2026](https://www.six-group.com/dam/download/financial-information/data-center/iso-currrency/lists/list-one.xml) et des libellés de [Unicode CLDR 48](https://github.com/unicode-org/cldr-json/tree/48.0.0/cldr-json/cldr-numbers-full/main). Les noms et symboles de CLDR sont distribués avec leur licence. Les métaux, fonds, unités de compte et codes de test sont écartés. Le code interne VED est traité selon l’[amendement 170 de SIX](https://www.six-group.com/dam/download/financial-information/data-center/iso-currrency/amendments/dl_currency_iso_amendment_170.pdf).

**Outils → Devises et taux de change** ouvre les préférences locales. La recherche porte sur le code et sur les deux noms et ignore les accents. Les boutons globaux portent sur le catalogue entier, même pendant une recherche. Les nouvelles installations sélectionnent **EUR, BYN et RUB**. Une sélection vide est mémorisée. Les choix sont disponibles dès validation et s’appliquent aux dossiers ouverts par cette installation.

La création de comptes et de budgets utilise les devises actives. Les sélecteurs de consultation y ajoutent les devises des comptes et des budgets du dossier, y compris les comptes archivés. Le compte ou le budget en cours d’édition conserve son code d’origine, même désactivé. Les virements utilisent les devises natives des comptes choisis. Le choix du fournisseur, le convertisseur, les soldes, les graphiques, les rapports, les prévisions et la recherche du registre réutilisent les listes du modèle. Les comptes sélectionnés pour l’export fournissent leurs devises directement depuis le dossier financier.

Une définition déjà présente dans un dossier garde sa précision et son identité, y compris un ancien code et une précision différente du catalogue courant. Activer ou désactiver une devise ne modifie aucun dossier ni cours enregistré. La définition d’une nouvelle devise n’est ajoutée au fichier financier que si un compte ou un budget l’utilise et que le brouillon est enregistré. Les rapports figés gardent leurs propres montants et preuves.

Le fichier SQLite passe au **schéma 10** pour les coordonnées bancaires. Les montants restent des unités mineures entières signées, vérifiées par `ExactMoney`, avec un maximum de ±`long.MaxValue` unités mineures. JPY utilise 0 décimale, EUR 2 et KWD 3. La saisie avec une précision excédentaire est refusée. Le moteur de change calcule en fractions exactes et arrondit une seule fois, à la précision cible, au pair. Les exports reprennent la devise et la précision enregistrées sur l’opération, y compris si cette devise est désactivée dans les préférences.

## Choix des sources et provenance

**Outils → Sources des taux de change** permet d’enregistrer une source principale et, facultativement, une source de secours pour chaque paire compatible. Les choix sont symétriques. Le panneau des banques affiche leur historique minimal indicatif, devises observées, cotation et dernière réception, et offre une actualisation manuelle annulable. L’historique des publications reste accessible par la commande de consultation des cours.

Les préférences historiques restent EUR/BYN → NBRB, EUR/RUB → CBR et RUB/BYN → NBRB ou le choix CBR déjà enregistré. Les autres paires privilégient la BCE si elle couvre les deux branches, puis la banque de référence de l’un des codes, puis l’ordre des fournisseurs compatibles. La couverture annoncée décrit les publications observées, avec la disponibilité effective déterminée par les deux cotations d’un lot daté.

Lorsque la source principale échoue ou que le lot ne contient pas la paire, le moteur peut utiliser la source de secours choisie. L’interface et la preuve conservent la banque réellement utilisée et la principale qu’elle a remplacée. Les deux branches de toute conversion croisée proviennent du même lot. Les cours sont indicatifs. Les virements gardent les deux montants natifs, frais et taux effectif saisis par l’utilisateur.

| Banque | Référence et données | Historique et limites |
| --- | --- | --- |
| [NBRB](https://www.nbrb.by/engl/statistics/rates/ratesdaily.asp) | BYN par nominal, JSON quotidien | BYN courant depuis juillet 2016, conservation de l’ancien cache |
| [CBR](https://www.cbr.ru/development/sxml/) | RUB par nominal, XML, encodage déclaré | RUB courant depuis janvier 1998, date d’effet retournée, conservation de l’ancien cache |
| [BCE](https://data.ecb.europa.eu/help/api/data-examples) | SDMX CSV EXR, unités cotées pour 1 EUR, jours TARGET | Interface remontant à janvier 1999 selon la série. RUB suspendu et BYN absent. [Conditions BCE](https://www.ecb.europa.eu/services/using-our-site/disclaimer/html/index.en.html) |
| [Banque du Canada](https://www.bankofcanada.ca/valet-api-how-to/) | Valet JSON, CAD par unité, jours ouvrés vers 16 h 30 HE | Séries quotidiennes actuelles depuis janvier 2017, composition variable. [Conditions et attribution](https://www.bankofcanada.ca/terms/) |
| [NBP](https://api.nbp.pl/en.html) | JSON tableau A, taux moyen en PLN par unité | Depuis janvier 2002. Jours ouvrés, aucune substitution par les tableaux B ou C |
| [CNB](https://www.cnb.cz/en/faq/Format-of-the-foreign-exchange-market-rates) | Tableau TXT daté et nominal, CZK, jours ouvrés vers 14 h 30 locales | Avec janvier 2002 comme plancher prudent. [Conditions et attribution](https://www.cnb.cz/en/privacy-statement-and-disclaimer/disclaimer-copyright/) |

Les réponses restent dans les caches locaux, avec les octets reçus, la date d’effet, l’heure de réception, l’URL et SHA-256. Les nouveaux fournisseurs ont chacun leur fichier `exchange-rates-<id>.sqlite`, au schéma 2, indépendant du cache historique NBRB/CBR `exchange-rates.sqlite` au schéma 1. Un cache illisible reste en place et l’erreur est indiquée. Les historiques existants ne sont ni migrés ni purgés.

L’actualisation automatique activée par défaut concerne les paires nécessaires aux comptes et à la devise affichée. Un dossier fermé, un affichage purement natif et la sélection seule d’une devise ne lancent aucun téléchargement. La source de secours est chargée si la publication principale applicable manque. Les interfaces qui délivrent un tableau entier peuvent renvoyer des devises supplémentaires dans la même réponse. Les requêtes groupées, limitées et annulables ne transmettent ni compte, ni montant, ni référence personnelle. Un lot du jour reçu depuis moins de six heures évite un nouvel appel. En consultation historique, les sources qui ne publient qu’à date exacte peuvent laisser un jour non ouvré indisponible. Pour les estimations courantes, les publications antérieures admissibles restent datées et le cache conserve les derniers cours valides.

La BNS publie des séries structurées dont la fréquence et les conditions varient. L’usage général des données de son site est limité à des fins non commerciales. La BoE indique que ses cours sont de marché, sans statut de cours officiels, et oriente les demandes d’autorisation de réutilisation vers son service statistique. Ces deux banques ne sont pas proposées. [BNS, API](https://data.snb.ch/en/help_api), [BNS, conditions](https://www.snb.ch/en/srv/disclaimer_copyright), [BoE, documentation et permissions](https://www.bankofengland.co.uk/statistics/faqs)

Les autres points d’intégration repérés sont H.10 de la [Federal Reserve](https://www.federalreserve.gov/datadownload/Choose.aspx?rel=h10), le [service SWEA de la Riksbank](https://www.riksbank.se/en-gb/statistics/interest-rates-and-exchange-rates/retrieving-interest-rates-and-exchange-rates-via-api/faq--the-api-for-interest-rates-and-exchange-rates/), le [SDMX de Norges Bank](https://www.norges-bank.no/en/topics/statistics/open-data/), la série [DNVALD de Danmarks Nationalbank](https://www.nationalbanken.dk/en/frequently-asked-questions/questions-regarding-exchange-rates), le tableau [F11 de la RBA](https://www.rba.gov.au/statistics/historical-data.html), l’[API historique de la BoJ](https://www.stat-search.boj.or.jp/info/nme_aphelp_en.html), le [RSS daté de la Banque nationale du Kazakhstan](https://nationalbank.kz/ru/gb/vopros-otvet?page=87&query=) et les [taux indicatifs de la banque centrale de Turquie](https://tcmb.gov.tr/wps/wcm/connect/EN/TCMB%2BEN/Main%2BMenu/Core%2BFunctions/Exchange%2BRate%2BPolicy/Foreign%2BExchange%2Band%2BBanknotes%2BMarkets/Indicative%2BExchange%2BRates). Leur couverture historique et leurs conventions n’ont pas été qualifiées dans Moneta. Les cours danois redérivent principalement les cours BCE en DKK, et les publications turques distinguent achat, vente et billets.

## Préférences locales

Le fichier `%LocalAppData%\Moneta\settings.json` passe au **schéma 6**, avec lecture des versions 1 à 5. Il contient les codes actifs, les sources par paire et les profils d’import, en plus des préférences antérieures. Le réglage RUB/BYN historique et une désactivation ancienne de l’actualisation sont conservés. Une écriture utilise un fichier temporaire synchronisé puis un renommage atomique, sans écrasement silencieux d’un fichier invalide. Les sauvegardes financières n’incluent ni les préférences locales ni les caches de cours.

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
