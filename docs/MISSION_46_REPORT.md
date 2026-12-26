# Moneta 0.8.0 Alpha · Mission 46

## Point de départ et périmètre

La mission reprend `main` sur `11313aa` avec un arbre initial propre. Le tag public `v0.7.1` désigne `56c5a23`, ancêtre du point de départ. Les vérifications de publication et de saturation de la M45 restent dans son rapport. Les travaux M46 utilisent des dossiers synthétiques et le poste hôte.

## Fonctionnalités

| Domaine | Réalisation |
| --- | --- |
| Champs supplémentaires | Définitions ordonnées par dossier, UUID stables, texte, nombre, date et booléen. Distinction entre champ absent et texte vide. Saisie détaillée et F3, détail, colonnes facultatives, recherche texte, filtres et tri typés, édition groupée prévisualisée, duplication et presse-papiers interne. Colonne JSON optionnelle en CSV/XLSX. |
| Calculs | Grammaire arithmétique bornée, montant natif signé et références par UUID, fonction `abs`, rejet des cycles, divisions par zéro et résultats non représentables. Déclenchement à la saisie et à la modification. Le moteur affecte les champs supplémentaires calculés. |
| Tiers | F10 avec modèles puis historique récent du compte. Création et édition de modèles, montant facultatif, reprise limitée à la devise native correspondante, résolution des références actives. Le formulaire attend une validation explicite. |
| Catégories | Échange UTF-8 avec aperçu et détection des doublons par parent. Réordonnancement des éléments de même niveau. Déplacement, promotion de la première sous-catégorie puis rattachement des autres quand les références le permettent. |

Les dossiers protégés conservent le contrôle de divulgation des exports CSV/XLSX. L’export de la liste texte des catégories est réservé aux dossiers ordinaires. L’ordre des colonnes supplémentaires du registre est une préférence de session. Les calculs travaillent en décimal représentable exactement. Une division donnant un développement infini échoue explicitement.

## Parité BankPerfect et import V5

Le lecteur qualifié a relu **21 fichiers natifs synthétiques** et chacune des empreintes est restée identique. Il a trouvé 120 UID, 67 références de compte sœur et 67 références de ligne sœur. Les fichiers relus ne contenaient aucun champ supplémentaire utilisateur ni modèle `whoN`. Les champs et occurrences bruts restent disponibles dans le modèle de lecture. Les modèles V5 acceptés par le plan existant gardent leur contenu brut en provenance. La direction et la devise des montants par défaut demandent un exemple natif avant de produire un modèle utilisable. Les Extra inconnus maintiennent leur diagnostic bloquant.

Une conversion Release de 10 000 opérations V5 synthétiques a passé la comparaison des virements, des montants, des dates, de la provenance, des soldes et de l’empreinte source. L’aperçu prend 1,00 s et le cycle mesuré prend 18,82 s avec la sauvegarde et la restauration de contrôle.

Le script historique des totaux exclut explicitement les comptes virtuels et le script XML transporte leur marqueur. La création, l’effet sur le patrimoine, les relevés et les rapports, ainsi que le périmètre du masquage des opérations, restent insuffisamment établis. Ces comportements demeurent ouverts. Le format texte des catégories dans Moneta est documenté. L’interopérabilité directe avec les fichiers texte natifs BankPerfect demande une fixture.

## Stockage et intégrité

Le schéma SQLite **13** introduit `ExtraFieldDefinitions` et `Transactions.extra_values`. Les montants financiers restent stockés en unités mineures. L’écriture des valeurs suit la révision de leur opération et la même transaction SQLite. Les valeurs de modèles sont enregistrées dans leurs données de catalogue. La migration exige une copie, une sauvegarde préalable et une comparaison avant publication. Pour un dossier protégé, les opérations SQLite de migration se déroulent en mémoire et la sauvegarde préalable est une copie chiffrée exacte de la source.

Les changements structurels de catégories gardent les UUID. Les contrôles de stockage et de présentation bloquent les déplacements qui toucheraient des écritures, ventilations, rapprochements, budgets ou règles. Les libellés figés par les rapports restent dans leurs instantanés. Les définitions utilisées ne peuvent pas être supprimées ou retypées. Le changement d’une expression ne réécrit aucune opération enregistrée.

## Qualification Debug, Release et sécurité

| Configuration | Compilation de la solution | Tests automatisés | Durée des tests |
| --- | --- | --- | --- |
| Debug | 0 erreur, 0 avertissement | 928 réussis, 0 échec, 0 ignoré | 5 min 20 s |
| Release | 0 erreur, 0 avertissement | 928 réussis, 0 échec, 0 ignoré | 5 min 12 s |

Les tests de mission couvrent les migrations ordinaires et protégées 12 → 13 avec comparaison bit à bit des originaux, la prévisualisation, la réouverture de catégories réordonnées et promues, les refus concernant les catégories utilisées, la diffusion des Extra dans les copies et les modèles, la recherche décimale, les formules non représentables, le verrouillage, Annuler/Refaire et la restauration. Le scénario de verrouillage vérifie la réapparition immédiate de la ligne quand le compte sélectionné est identique avant et après le déverrouillage. Avant correction, le brouillon était chargé mais le registre gardait sa vue antérieure.

Les tests du cycle 0.7.1 ont été rejoués avec le nouveau schéma, y compris les sauvegardes, les rapprochements et la concurrence Save/Lock. Les enveloppes `MONETASE v1` et `MONETADR v2`, leurs paramètres cryptographiques et les limites de stockage sont conservés. Les mesures physiques de saturation M45 n’ont pas été répétées.

Les trois fichiers TRX sont conservés dans `private/mission46/results`. Les suites complètes ont précédé les derniers ajustements WPF de placement du focus et de dimensions. Les deux configurations WPF ont été reconstruites et les rendus Release ont été régénérés après ces ajustements.

## Performances mesurées

Le banc Release charge 30 000 écritures fictives par dossier. Il compare deux passages avec les champs vides et deux passages avec deux valeurs sur 15 000 écritures. Les passages sont intercalés et excluent la préparation du corpus.

| Mesure sur le poste | Champs vides | Champs renseignés |
| --- | --- | --- |
| Création et validation | 21,78 à 22,28 s | 21,33 à 22,92 s |
| Réouverture et contrôle du dossier | 7,15 à 7,34 s | 7,29 à 7,48 s |
| Première page de 100 écritures | 212 à 256 ms | 198 à 202 ms |
| Taille du fichier | 18,31 à 18,36 Mo | 19,82 à 19,83 Mo |

Le filtre de présence sur le champ numérique compte 15 000 résultats en 55 à 57 ms. La première page triée numériquement prend 189 à 205 ms. Ces deux passages décrivent ce corpus local. Les temps ne constituent pas un plafond pour le stockage protégé ni une comparaison à volume identique de tous les filtres. Le script et les mesures brutes se trouvent sous `private/mission46/bench` et `private/mission46/results/bench.json`.

## Internationalisation et vérification graphique

Les 15 jeux de ressources contiennent les mêmes clés. Les nouvelles chaînes sont en Unicode NFC. Les formats de saisie et d’affichage emploient le réglage régional indépendant de la langue. Les nombres et dates des Extra sont exercés dans les tests de stockage. Les 32 rendus WPF utilisent le français, l’allemand, le japonais et le chinois simplifié dans les deux thèmes.

L’inspection a conduit à sortir les commandes de liste texte de la zone de détails défilante, à corriger l’intitulé du déplacement de catégorie, à séparer la fermeture des actions de définition et à raccourcir l’aperçu d’import. La saisie F3 positionne le défilement sur les champs supplémentaires. Les fenêtres sont rendues sur le poste à leur taille normale après un essai à la taille minimale. Les contrôles matériels sur plusieurs écrans et la relecture linguistique native restent ouverts.

Les captures finales sont dans `private/mission46/visual-qualified`. L’inspection représentative couvre les quatre fenêtres dans les deux thèmes, avec l’allemand pour les libellés longs et le japonais et le chinois simplifié pour les écritures CJK.

## État Git

Commit fonctionnel `14ce76d1a554aacbbc49c08d554c5b7ab65249de` sur `main`. Le rapport et la transmission M47 accompagnent ce commit. Le tag public `v0.7.1` reste au commit initial de publication. La 0.8.0 Alpha est un jalon de développement.

## Transmission

[Guide utilisateur](ADDITIONAL_FIELDS.md) · [Format et migrations](FILE_FORMATS.md) · [Transmission M47](MISSION_47_HANDOFF.md)
