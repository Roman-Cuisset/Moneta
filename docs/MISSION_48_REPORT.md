# Moneta 0.8.0 Alpha · Mission 48

## Périmètre et verdict

La mission part de `7b6f8ed`. Le dossier financier reste au schéma SQLite **14**. Le développement et les vérifications portent sur des données synthétiques. La qualification technique M48 est achevée sur le périmètre implémenté, avec les écarts documentés explicitement ouverts pour les jalons suivants. La publication, les tags et l’installation finale restent au jalon suivant (M49).

## Fonctionnalités et défauts corrigés

- **Virements multidevises.** Le taux manuel indique le sens et la date, calcule le crédit par le convertisseur décimal exact et prévisualise le taux inverse. L’utilisateur confirme avant de remplacer le montant proposé. Le dossier conserve les montants natifs et la source déclarée. L’estimation officielle reste distincte. Les dates d’introduction de `CurrencyHistory` et les protections des virements rapprochés restent applicables. [Guide des taux](MANUAL_EXCHANGE_RATES.md)
- **Recherche.** Comparaisons inclusives sur les dates et les nombres Extra, recherche partielle dans un Extra texte, portée conservée quand une référence change. Un Extra supprimé ne disparaît pas silencieusement d’un filtre nommé. Dans une ventilation, catégorie et sous-catégorie doivent correspondre à la même part. Le périmètre de l’export réutilise ces prédicats. [Guide du registre](SEARCH_AND_FILTERS.md)
- **Registre.** Montant signé ou colonnes Débit/Crédit, solde par opération facultatif, bascule compacte/détaillée avec F4 dans le registre, réinitialisation et colonnes Extra mémorisées pour les dossiers ordinaires. Le solde affiché est le solde natif de la projection du registre.
- **Graphiques.** Configurations nommées des rapports pour les dossiers ordinaires, modifiables et recalculées avec le cache existant. Fenêtre d’aperçu, impression et PDF du graphique de rapport et des deux graphiques de la vue d’ensemble des investissements. Le rendu réutilise les séries affichées et le moteur de pagination. [Guide des exports et graphiques](EXPORTS_AND_PRINTING.md)
- **Enregistrement.** La zone d’état indique l’activité en cours avec un indicateur indéterminé. Le travail reste sur le chemin asynchrone existant et les commandes incompatibles restent bloquées. Le message `WriteFailed` indique de vérifier l’espace et les droits d’écriture, sans exposer le détail de l’exception dans le texte utilisateur.

## Cycle de vie des fichiers techniques

Le pooling des connexions documentaires était déjà désactivé. La réservation `.lock` restait visible après libération de son handle, qui n’avait aucune disposition de suppression. Le checkpoint complet à la fermeture pouvait échouer sous un instantané de lecture et court-circuiter la libération de la connexion et du verrou. Une inspection en lecture seule a reproduit la création de `-wal` après fermeture et consolidation du dossier.

La libération ordinaire par l’interface utilise désormais un checkpoint passif et relâche la connexion et le verrou même sur erreur. SQLite garde les journaux disponibles pour les lecteurs concurrents. L’appel explicite à `Close()` conserve son contrôle strict de consolidation, son signalement quand la base est occupée et sa possibilité de réessai. Pour l’inspection et les lectures de migration ou de restauration, l’ouverture SQLite `immutable` est réservée aux images sans journaux sous un handle Windows qui interdit écriture et remplacement. Les lectures sur une source susceptible de contenir un journal gardent le chemin normal. SQLite gère seul les journaux et le mode WAL du dossier ordinaire.

Sur Windows, les WAL et SHM ordinaires sont masqués lorsque les attributs le permettent. Seul un marqueur vide, reconnu sous un handle exclusif, peut être rendu supprimable à la libération. La même règle couvre les verrous de la bibliothèque de sauvegardes. Une clôture ou un changement de dossier ne supprime aucune sauvegarde. Les certificats des sauvegardes avant migration restent visibles et associés à leur fichier financier.

La stratégie orphelins conserve toute pièce dont la nécessité de récupération reste incertaine. Le diagnostic part du fichier principal exact, recherche le dossier déplacé ou une sauvegarde utilisable et requiert l’arrêt de tous les lecteurs avant toute intervention explicite. Aucune suppression automatique ne porte sur un WAL, un SHM ou un certificat orphelin. [Procédure](FILE_FORMATS.md#fichiers-techniques-en-cours-dutilisation-m48) · [Cycle WAL SQLite](https://www2.sqlite.org/wal.html) · [Sémantique des handles Windows](https://learn.microsoft.com/en-us/windows/win32/fileio/closing-and-deleting-files)

## Contrat permanent de la 1.0.0

La [feuille de route](ROADMAP.md) et l’[architecture](ARCHITECTURE.md) fixent le principe d’un format stable, de migrations sûres au chemin d’origine et d’une rétention définie des sauvegardes préalables. Le cycle 0.9.x Beta doit concevoir et qualifier ces garanties. La migration de la 0.8.0 reste sur copie.

## Écarts et limites

| Sujet | Constat et preuve nécessaire |
| --- | --- |
| Comptes virtuels | Le script local des totaux exclut explicitement ce marqueur et l’export XML le transporte. Il manque des exemples natifs synthétiques et des résultats attendus pour le patrimoine, les relevés, la désactivation et les opérations intercomptes. |
| Masquage des opérations | Le manuel du filtrage décrit une frontière à la première opération non pointée. L’audit documentaire a relevé une indication différente dans le chapitre des opérations. Un dossier natif synthétique avec états NP/P/R mélangés, dates égales, tous pointés et aucun pointé est nécessaire pour fixer les limites. [Manuel du filtrage](https://chelly.net/bankperfect/wiki/Le%20filtrage.html) · [Audit de référence](BANKPERFECT_AUDIT.md) |
| Extra et modèles de tiers V5 | Le corpus M46 de 21 fichiers ne contient ni Extra utilisateur ni modèle `whoN`. Il faut des fixtures natives avec nom, valeur absente et vide, variantes numériques et textuelles, ainsi que des modèles de tiers avec sens et devise vérifiables. L’importateur conserve ses refus et sa provenance. |
| Recherche | Un critère Extra à la fois se combine avec les autres champs. Les opérateurs historiques OR/NOT et les champs de filtrage directement dans les en-têtes restent ouverts. |
| Historique du change manuel | Le virement consultable porte l’historique de ses montants et de sa source déclarée. Un catalogue réutilisable, éditable séparément et propre au dossier, ainsi que le stockage du taux exact déclaré avant arrondi, restent ouverts. |
| Graphiques | Les modèles nommés s’appliquent aux rapports sur dossiers ordinaires. Les modèles protégés ou propres aux investissements restent ouverts. Les graphiques très denses peuvent nécessiter une autre pagination. |

Le manuel confirme les choix une, deux ou trois colonnes pour montant et solde, et les deux densités du registre. [Options officielles](https://chelly.net/bankperfect/wiki/Options.html) · [Fenêtre principale](https://chelly.net/bankperfect/wiki/La%20fenetre%20principale%20de%20BankPerfect.html)

## Intégrité et transmission

Les mécanismes `UseCommit`, `CommitEpoch`, `StageDraftIfCurrent`, `SaveOutcome` et l’ordre du verrouillage restent ceux de la M45. Les conteneurs `MONETASE v1`, les brouillons `MONETADR v2`, les paramètres cryptographiques, les calculs FIFO et de coût moyen pondéré conservent leur implémentation. Le message d’erreur n’intervient pas dans le résultat du commit.

Les scénarios ciblés du stockage comparent les condensats du registre et le montant relu, valident SQLite, changent de dossier, suppriment la copie synthétique après fermeture, sauvegardent et restaurent en vérifiant les compagnons. La migration sur copie vérifie l’original et la sauvegarde protégée octet par octet. Un lecteur concurrent lit son instantané pendant et après la fermeture du rédacteur. Le WAL est conservé tant qu’il est nécessaire. Un scénario distinct interrompt un processus après un commit SQLite, rouvre les données, vérifie l’écriture et le solde, puis contrôle la disparition des compagnons. Sept interruptions sont également rejouées sur les parcours protégés de la bibliothèque de qualification. Les tests n’effectuent pas de coupure électrique et ne simulent pas un lecteur matériel ou réseau.

## Internationalisation et inspection

Les 15 jeux de ressources contiennent **3 156 clés** chacun, sans doublon et en NFC. Les captures des parcours modifiés couvrent le français, l’allemand, le japonais et le chinois simplifié, en clair et sombre. L’inspection a conduit à agrandir la zone de filtre lorsqu’elle contient des champs Extra, raccourcir les trois libellés allemands des montants, préciser la condition Extra, afficher le format de date régional dans l’aide et employer ce même format régional pour les pourcentages des graphiques.

Les essais WPF ouvrent et redimensionnent les fenêtres et vérifient le résultat Extra attendu, le montant crédité dans le virement, la présence de l’image dans l’aperçu et l’activité du dispatcher pendant la sauvegarde. Les captures permettent de vérifier le focus initial visible et le retour au crédit après la confirmation du taux, ainsi que le signe des débits indépendamment de la couleur. Une revue exhaustive de Tab et Maj+Tab, un lecteur d’écran, plusieurs DPI ou écrans physiques et une imprimante physique restent non qualifiés. Les fichiers PDF synthétiques contiennent l’image du graphique et les titres de la page. L’inspection de lisibilité s’appuie sur l’aperçu WPF partagé.

## Qualification finale (reprise Gemini Helium High)

- **Cycle SQLite et ACL Windows.** Les **7/7** tests ciblés initiaux (`Mission48CompanionTests`, réutilisation du `.lock` non vide de l’import BankPerfect, `BusyCheckpointIsReportedWithoutDeletingRecoveryWal`, migration sur copie schéma 13 ordinaire/protégée) ainsi que `Moneta.SecurityLab crash-wal` et les **7/7** interruptions protégées (`crash`) ont réussi en Release. Trois scénarios complémentaires ont été ajoutés :
  1. `WorkspaceCloseWithActiveReaderReleasesLeaseAndRecoversWal` (fermeture `DocumentWorkspace` avec lecteur concurrent : libération de `.lock`, conservation de `-wal` pour le lecteur, récupération à la réouverture et nettoyage des compagnons).
  2. `Schema13MigrationWithRecoverableWalPreservesSourceAndMigratesWalFrames` (source schéma 13 portant un commit uniquement dans `-wal` : migration sur copie vers le schéma 14 incluant l’écriture du WAL, sauvegarde préalable cohérente, source et `-wal` intacts octet par octet).
  3. `DeleteDeniedLockAclStillAllowsOpenSaveAndCloseOnWindows` — ce test a révélé que `GENERIC_WRITE` inclut `FILE_WRITE_ATTRIBUTES` : `StorageCompanions.OpenLease` dispose désormais d’un repli `readWriteData` (`GENERIC_READ | SYNCHRONIZE | FILE_WRITE_DATA | FILE_APPEND_DATA`) lorsque les droits refusent à la fois la suppression et la modification d’attributs. Le mapping `ERROR_ACCESS_DENIED` → `IOException` est volontairement conservé car un `.lock` vide en `delete-on-close` renvoie `STATUS_DELETE_PENDING` (`ERROR_ACCESS_DENIED`) au second ouvreur, permettant de continuer à signaler `DocumentError.InUse`.
- **Taux manuel bout en bout.** `ManualRateTransferRoundTripOrdinaryAndProtected` couvre la création, l’enregistrement, la fermeture, la réouverture, la modification (3 → 3,25 BYN/EUR) et la relecture des montants natifs et de la source déclarée sur dossier ordinaire et protégé.
- **Graphiques et investissements.** La matrice WPF `Mission48Matrix` vérifie désormais le rendu, la capture et la pagination des **6 modes** `ReportPlots` ainsi que la génération d’un **PDF de 2 pages** pour la vue d’ensemble des investissements (`Light` et `Dark`). L’inspection visuelle de `47-Positions-de-Light.png` a conduit à élargir `Currency` (`74`/`70` → `84`) et `Average` (`98` → `146`) dans `InvestmentsWindow.xaml.cs` afin que *Währung* et *Durchschnittspreis* s’affichent sans césure dans `Positions` et `Quotes`.
- **Builds et suites complètes.** Avant le dernier ajustement de largeur `Average` (`124` → `146`), Debug et Release ont compilé avec **0 avertissement, 0 erreur** ; la suite **Debug** a réussi **949/949** (3 min 58 s). En **Release**, le premier passage a atteint **948/949** (1 échec transitoire Windows `FileSystem.ReplaceFile` : *Impossible de supprimer le fichier à remplacer.* sur `LedgerExportTests.CancellationAndOverwriteRefusalPreserveTheExistingDestination`, qui a réussi **1/1 en 206 ms** à la relance immédiate). Après le réglage `Average` (`146`), la compilation **Release** de `Moneta.slnx` a terminé avec **0 avertissement, 0 erreur** et la matrice `--mission47` a été rejouée (**48/48 OK**).

## Mesures finales Release (sans charge parallèle)

Médianes Release de trois lectures paginées triées par un Extra numérique, sur le même compte et sur des données synthétiques (`--mission48-benchmark private/mission-48/bench-helium`).

| Écritures | Extra renseigné | Extra ≥ 90 |
| ---: | ---: | ---: |
| 50 000 | 401,0 ms | 333,0 ms |
| 100 000 | 738,2 ms | 549,7 ms |

Le scénario WPF sur un dossier protégé de 100 000 écritures a pris **16 678,3 ms (16,68 s)** pour l’enregistrement (contre 22,02 s lors de la mesure intermédiaire), avec contrôle de l’activité du dispatcher et du montant relu après réouverture. Le dossier de référence M45 est différent ; ce résultat n’établit pas une régression ni un gain comparatif par rapport à la M45.

## Captures inspectées

- `private/mission-48/bench-helium/48-ProtectedSave-fr-Light.png` : barre d’état compacte (*Enregistrement...* + indicateur indéterminé 4 px) lisible et alignée, 100 001 écritures.
- `private/mission-48/visual-helium/48-InvestmentCharts-fr-Light.pdf` : 2 pages paysage nettes (courbe valeur/coût en page 1, répartition en anneau en page 2 avec pourcentages régionaux FR).
- `private/mission-48/visual-helium/` : `48-ExtraFilter-de-Dark.png`, `48-ChartPreview-ja-Light.png`, `48-SignedRegister-zh-Hans-Dark.png` nets sans chevauchement.
- `private/mission-48/investments-helium/` : `47-Overview-fr-FR-Light.png`, `47-Positions-fr-FR-Dark.png`.
- `private/mission-48/investments-helium-final/` : `47-Positions-de-Light.png` (*Währung* et *Durchschnittspreis* sur une seule ligne), `47-Quotes-de-Dark.png` (*Währung* sur une seule ligne), `47-Transactions-de-Light.png`.

## Relais

Les écarts ouverts (comptes virtuels / masquage / Extra & `whoN` BankPerfect sans fixtures natives attestées, opérateurs OR/NOT, catalogue de taux manuels autonome, modèles de graphiques protégés et investissements, revue Tab/Maj+Tab exhaustive, lecteur d’écran, multi-DPI, imprimante physique) sont transmis explicitement. La [transmission M49](MISSION_49_HANDOFF.md) distingue les preuves existantes, les scénarios à rejouer et la qualification matérielle différée.
