# Devises, comptes et paramètres

## Capacités réelles et limites

Le dossier financier conserve ses montants natifs au schéma SQLite 8. Les préférences et le cache des publications officielles sont indépendants du dossier. Les estimations ne changent ni les écritures, ni les frais, ni les rapports figés.

## Comptes et registre de devises

- `CurrencyRegistry` expose un référentiel observable en lecture seule, initialisé avec EUR, BYN et RUB. `Register` permet d'autres devises ; aucune énumération fermée ni plafond de comptes. La limite pratique reste la mémoire disponible, pas une promesse de capacité infinie.
- Le choix de la monnaie d’affichage laisse intacte la devise du compte. Les [propriétés du compte](ACCOUNT_MANAGEMENT.md) permettent de modifier la devise d’un compte vierge éligible.
- Chaque devise définit un code à trois lettres, une précision, un nom et des règles d’affichage. Les calculs conservent les montants natifs en décimal et les coefficients de change en fractions exactes.
- **Comptes → Ajouter un compte** : nom, devise native, type libre, solde initial français et notes. Plusieurs comptes peuvent partager une devise ; le registre provient du dossier ouvert, sans forcer EUR/BYN/RUB s'ils en sont absents. Le compte est sélectionné, sans opération. En mode démonstration il reste en mémoire ; dans un dossier réel il est marqué **non enregistré** jusqu'à `Enregistrer`.
- Nom 120 caractères, type 80, notes 2 000 ; aucun plafond produit du nombre de comptes. Solde signé borné par `±long.MaxValue` unités mineures, fraction sous l'unité mineure refusée sans arrondi silencieux ; stockage `INTEGER` relu exactement.

## Devise d’affichage et cours officiels

Le sélecteur du panneau gauche choisit uniquement `MainViewModel.DisplayCurrency`. Changer de compte rétablit sa monnaie native. Dans cette monnaie, le solde réel reste affiché, sans cours nécessaire ni faux taux publié égal à 1. Dans une autre, l’application affiche un **équivalent estimé**, le fournisseur, la date d’effet réelle, l’ancienneté, la réception et l’état réseau/cache ; sans publication applicable, **Cours indisponible**. Le solde natif reste visible séparément. Aucun changement d’opération, de précision native ou de `IsDirty`.

Les devises de présentation forment une collection observable distincte : référentiel financier du dossier complété par EUR/BYN/RUB. Cette union n’ajoute aucune devise à `Currencies` ; **Ajouter un compte** ne propose toujours que le référentiel financier réel.

Le contrat actif est le **lot structuré `OfficialRateSet`** : UUID, fournisseur, devise de référence, dates demandée/effective, réception UTC, endpoint, SHA-256 et liste de `OfficialRateQuote`. Chaque cotation conserve valeur officielle exacte, nominal, code de devise et métadonnées source. Une publication entière possède un seul fournisseur et une seule date d’effet. `RateRules` contrôle codes ASCII de trois majuscules (forme, pas certification ISO), unicité, valeur strictement positive exactement représentable en `decimal`, nominal de 1 à 1 000 000 000 et 1 à 1 000 cotations. Aucun ancien contrat passif ni alias n’est conservé.

### Sources, calculs et dates

La mission 32 centralise la sélection dans `OfficialRatePolicy.Resolve`. Les deux sens utilisent la même banque.

| Paire | Publication |
| --- | --- |
| EUR ↔ RUB | Banque centrale de Russie (CBR), référence RUB |
| EUR ↔ BYN | Banque nationale du Bélarus (NBRB), référence BYN |
| RUB ↔ BYN | NBRB par défaut ou CBR dans **Outils → Options → Devises et taux** |

Pour les autres paires, Moneta consulte la CBR si le RUB intervient, la NBRB sinon. Une conversion utilise un seul lot. Un échec laisse la valeur indisponible. Il n’entraîne aucun changement de banque. Les montants de même devise ne nécessitent aucune publication.

- GET du tableau quotidien complet, à date explicite : `https://api.nbrb.by/exrates/rates?ondate=yyyy-MM-dd&periodicity=0` ou `https://www.cbr.ru/scripts/XML_daily.asp?date_req=dd/MM/yyyy`. Aucun compte, solde, mouvement, montant à convertir ou identifiant personnel n’est transmis.
- Avec `q(C) = valeur officielle(C) / nominal(C)` en monnaie de référence et `q(référence)=1`, convertir A vers B par **montant A × q(A) / q(B)**. L’identité est mathématique, pas une cotation bancaire inventée. Ni marge ni frais bancaires inclus.
- API financière publique en `decimal` ; coefficients décimaux et fractions en `BigInteger` privés pour éviter arrondi ou débordement intermédiaire. `RateConverter.ConvertAmount` n’arrondit qu’au résultat, à la précision cible 0..28, avec `MidpointRounding.ToEven`. Résultat non représentable : erreur explicite, aucun flottant de secours.
- Le [total des comptes](BUDGETS_AND_REPORTS.md) additionne les fractions exactes puis arrondit une seule fois au pair. Des lignes affichées séparément peuvent donc présenter un écart d’un centime avec la somme finale.
- La sélection retient la date d’effet la plus récente **≤ date de valorisation**, âgée d’au plus **31 jours calendaires inclus**, puis la réception la plus récente pour une correction à date identique. Les dates demandée au service, effective retournée et de valorisation restent distinctes. Une publication future peut être conservée mais jamais utilisée avant sa date d’effet ; pas d’interpolation ni de date réécrite.
- Les publications d’effet antérieur au **01/07/2016 pour NBRB/BYN** ou au **01/01/1998 pour CBR/RUB** sont refusées, même si leur réponse est numériquement valide. Les anciens roubles BYR et russes ne sont jamais étiquetés comme unités actuelles ni redénominés automatiquement. Ces frontières concernent les cours, sans réécrire les dates/montants des opérations ; preuves officielles dans [ARCHITECTURE §5.4](ARCHITECTURE.md#54-banque-centrale-de-russie--étude-complémentaire-mission-2).
- Les deux montants natifs, frais et rapport effectif des virements restent figés selon leurs saisies réelles. `TransferWindow` ne propose ni suggestion officielle automatiquement appliquée ni réévaluation d’écriture. Les protections NP/P/R et le schéma financier 5 restent inchangés.

### Cache, actualisation et interface

`%LocalAppData%\Moneta\exchange-rates.sqlite` est une base indépendante de données publiques, schéma **1**, `application_id=0x4D465831` (`MFX1`). Elle conserve les octets originaux et leur SHA-256 avec les métadonnées de chaque lot immuable, sans duplication des cotations numériques ni `REAL` monétaire. Historique append-only, sans purge automatique : les 100 publications les plus récentes du fournisseur sont affichées ; les plus anciennes restent recherchables par date. Schéma, intégrité, empreinte et reparsage de la réponse sont contrôlés ; cache corrompu/inconnu/inaccessible = erreur visible, jamais effacement ou recréation silencieuse. Voir [FILE_FORMATS](FILE_FORMATS.md#fmt-10--cache-public-de-cours-et-préférences--mission-8).

Le cache est lu hors dispatcher avant le réseau. Une réponse validée reste utilisable en mémoire si son enregistrement échoue ; l’interface précise alors **mémoire uniquement / persistance non confirmée**, sans annoncer un cache disque réussi. Une actualisation ultérieure hors ligne conserve ce lot applicable pour le même fournisseur et la même date de valorisation ; sa disponibilité après redémarrage n’est pas garantie.

**Outils → Cours de change…** permet de consulter librement une banque, une date, les nominaux et l’historique. Ce choix local ne modifie pas la préférence RUB/BYN. La conversion sélectionne automatiquement la publication de la paire à la date demandée. **Actualiser les cours officiels** force les deux chargements.

Les nouvelles préférences activent l’actualisation au démarrage. Chaque banque charge son cache en arrière-plan. Un lot demandé pour le jour même et reçu depuis six heures au plus évite une nouvelle requête. Les deux banques opèrent indépendamment. Les requêtes simultanées vers une même banque pour une même date partagent le téléchargement.

Chaque requête HTTP est limitée à **10 secondes**, la chaîne réseau et l’enregistrement à **20 secondes** au total. Seule une publication absente permet d’interroger jusqu’aux **sept dates calendaires précédentes** (huit dates au total) ; erreur HTTP/réseau ou réponse invalide = arrêt sans réessai caché. L’annulation et les générations de requêtes protègent les changements de source/date et la fermeture : aucun résultat dépassé ne remplace le choix courant. HTTPS et endpoints fixes, redirections/cookies désactivés, réponse ≤1 Mio et ≤1 000 cotations, XML sans DTD/résolveur externe et encodage déclaré respecté. HTTPS et SHA-256 ne constituent pas une signature bancaire du flux.

## Préférences locales opérationnelles

`SettingsStore` conserve le schéma **5** dans `%LocalAppData%\Moneta\settings.json`. Les schémas 1 à 4 restent lisibles. L’ancien champ `RateSource` devient le choix RUB/BYN ; un schéma 1 sans fournisseur utilise NBRB. Aucun historique de change n’est supprimé.

L’actualisation automatique au démarrage (`RefreshRatesAtStartup`) est **activée par défaut** pour une nouvelle installation ou lorsque le champ est absent. Le choix explicite est suivi séparément (`RefreshRatesAtStartupChosen`) depuis le schéma 5 : l’enregistrement des options marque le choix, les autres sauvegardes le conservent. Une valeur `false` enregistrée par une version historique (schéma 4 ou antérieur) est **conservée prudemment** : la 0.3.0 et les versions précédentes enregistraient `false` par défaut lors de toute sauvegarde, et rien ne permet de distinguer une ancienne valeur par défaut d’une désactivation volontaire. Cette limite historique est documentée ; aucune préférence n’est écrasée silencieusement. Au démarrage, `App.OnStartup` lance `CurrentRates.LoadAsync` sans bloquer l’interface : quand l’option est active, chaque fournisseur (NBRB et CBR) initialise sa session en parallèle, lit son cache hors dispatcher, réutilise une publication du jour reçue depuis six heures au plus et ne télécharge que si nécessaire ; quand elle est désactivée, les deux fournisseurs restent sur le cache sans requête réseau. La recherche des cours historiques manquants reste réglée séparément dans **Totaux et rapports**.

- Menu **Affichage → Thème → Clair / Sombre** : applique et conserve la préférence. Le sélecteur supérieur a été supprimé. Le contraste élevé Windows reste prioritaire. **Suivre Windows n'est pas proposé** : seule la sélection explicite des deux thèmes est qualifiée ici ; pas de suivi système annoncé sans essai.
- **Outils → Options → Devises et taux** présente la date d’effet et la dernière réception validée de chaque banque. Un ancien cours conservé après un échec garde ses dates initiales.
- Premier lancement sans fichier : valeurs en mémoire, pas d'écriture implicite. Sauvegarde dans un temporaire du même dossier, `Flush(true)`, puis renommage avec remplacement. L'état `Current` ne change qu'après succès. `File.Replace` a échoué sur ce poste pendant un test ; le renommage évite sa fusion inutile des métadonnées. Les erreurs restent remontées, sans faux succès ni réessai caché.
- JSON corrompu, incomplet, source inconnue ou version non supportée : avertissement visible, contenu conservé, écriture bloquée jusqu'à correction/déplacement puis redémarrage. Un fichier devenu invalide après chargement est également préservé. Aucun fichier invalide n'est silencieusement réinitialisé.
- Le renommage local des préférences ne remplace pas les garanties de transaction/sauvegarde financière. Aucun service permanent, télémétrie, compte cloud ou code de mise à jour n’est ajouté ; le réseau de cours ne part au démarrage que si sa préférence est activée et le cache insuffisamment frais.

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
