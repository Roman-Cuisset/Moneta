# Moneta 0.8.0 Alpha · Mission 47

## Périmètre et situation Git

La mission repart d’un arbre propre sur `a157b88`, avec `14ce76d` comme commit fonctionnel M46. La lecture de `origin/main` au départ a confirmé `11313aa`. Les deux commits M46 étaient donc locaux. Le jalon public initial est `v0.7.1`. Les essais M47 utilisent des données synthétiques sur le poste de développement.

Le commit fonctionnel et documentaire M47 est `2a67fb58bab4dff9208d89d7a628dcc16b22a26d`. Le commit suivant contient ce rapport. La livraison à `origin/main` suit la chaîne `11313aa → 14ce76d → a157b88 → 2a67fb5`, puis le rapport, en avance rapide. La publication de la 0.8.0 Alpha relève de la M49.

## Fonctionnalités

| Domaine | Réalisation |
| --- | --- |
| Portefeuilles et instruments | Plusieurs portefeuilles par dossier, devises distinctes, méthode de coût persistante, compte de règlement et inclusion dans le patrimoine. Sept types d’instrument, identifiants stables, symbole, ISIN, place, précision et source. |
| Registre de titres | Achat, vente partielle et totale, revenus de trois types, frais, apports et retraits liés à des virements, transferts de titres, fractionnement, regroupement et ouverture documentée. Modification et suppression rejouent l’historique. |
| Opérations bancaires | Recherche d’une écriture existante par date, devise, sens et montant. Création explicite d’une écriture pour une nouvelle opération. Lien unique, navigation dans les deux sens et validation transactionnelle. |
| Valorisation et performance | Positions à date, coût, prix moyen, latence, réalisé, revenus, frais, résultat, effet de change latent, historique, répartition et export CSV/XLSX/PDF. Le tableau de bord ajoute les investissements inclus aux comptes et distingue les composantes. |
| Cotations | Saisie et correction datées, historique, import CSV avec aperçu et refus des conflits, métadonnées de source et statut d’ancienneté. |

## Architecture, intégrité et calcul

Les quatre tables SQLite `STRICT` de la version 14 se trouvent dans la base du dossier, avec contrôle des UUID, de l’identité de l’écriture bancaire et du rejeu. Les écritures existantes ne changent pas lors de la migration. Les opérations de portefeuille et les éventuelles écritures créées ensemble suivent une unité de sauvegarde et une entrée Annuler/Refaire. L’intégrité du lien est contrôlée sur les lignes enregistrées et à la réouverture. Les opérations rapprochées gardent leur protection. Les achats et ventes liés sont des conversions de capital dans les rapports de flux. Les frais incorporés sont détaillés du côté investissement.

Le moteur dispose de FIFO et du coût moyen pondéré. Le coût est recalculé à partir des transactions d’origine. Les frais d’achat sont capitalisés, les frais de vente diminuent le produit et les revenus sont nets des frais associés. Les transferts de titres conservent leur base. Les produits et fractions utilisent un arrondi au pair pour les unités mineures. L’ordre jour/séquence est stable. Les taux d’opération sont enregistrés par paire et les valorisations réutilisent le service historique de Moneta. Les trous de cotation et de change restent explicites. [Conventions détaillées](INVESTMENTS.md) · [Stockage](FILE_FORMATS.md)

Les liquidités ne figurent qu’au registre bancaire. Chaque titre est valorisé par portefeuille et par date. La répartition dans la fenêtre emploie le type, la devise ou l’instrument. Le tableau de bord affiche la valeur par portefeuille dans la devise d’affichage. Une position manquante rend le patrimoine consolidé indisponible et laisse la valeur des liquidités consultable.

## Fournisseurs et confidentialité

La saisie manuelle et le CSV sont disponibles hors ligne. L’examen des offres documentées n’a pas établi de couverture de cours d’actifs répondant aux conditions de distribution, de coût et d’accès souhaitées. Le contrat d’adaptation reçoit seulement des identifiants publics, la place, la devise et le jour. Les essais simulent une source indisponible, une réponse incohérente et un délai dépassé. Le change officiel utilise la filière existante. [Étude et conditions applicables](INVESTMENT_QUOTE_SOURCES.md)

Le verrouillage détache le modèle du dossier et ferme la fenêtre. L’état textuel du formulaire se scelle avec le brouillon protégé et se recharge sans validation automatique. Le même conteneur, les mêmes limites et la même filière de sauvegarde couvrent le portefeuille.

## Qualification des données et de l’interface

Les scénarios M47 utilisent des résultats attendus calculés séparément. Ils couvrent les deux méthodes de coût, la vente totale et partielle, la conservation de la base lors d’un transfert fractionnaire, le prix manquant après fractionnement, les taux manquants et datés, l’exclusion d’un portefeuille et l’absence de double comptage. Le test de règlement enregistre et relit l’écriture unique, puis vérifie que la modification d’un flux incompatible est refusée. Le scénario d’apport et de retrait rapproche une jambe de virement puis vérifie la protection du lien. Le scénario protégé verrouille un brouillon contenant une opération validée et un texte de formulaire incomplet, rejoue Annuler/Refaire, enregistre, sauvegarde et restaure dans un dossier distinct.

Les migrations ordinaires et protégées 13 → 14 vérifient la conservation bit à bit de l’original, l’identité et le registre. Le scénario de migration M46 traverse aussi 12 → 13 → 14 avec une écriture enregistrée. Les anciennes fixtures de migration retirent les tables 14 pour reconstruire un schéma réellement antérieur.

| Configuration | Compilation de la solution | Dernière suite complète |
| --- | --- | --- |
| Debug | 0 erreur, 0 avertissement | 938 réussis, 0 échec, 0 ignoré · 5 min 10 s |
| Release | 0 erreur, 0 avertissement | 938 réussis, 0 échec, 0 ignoré · 3 min 34 s |

Le premier passage Release a réussi 937 tests sur 938. Le test existant de remplacement d’un export a rencontré une erreur transitoire de `File.Replace`. Deux rejeux isolés ont réussi et le passage complet suivant a réussi. Les trois journaux TRX sont dans `private/mission47/results`. Les dernières retouches WPF et le banc de pagination ont été recompilés en Debug et Release avec zéro erreur et zéro avertissement.

Les 106 nouvelles clés ont été contrôlées dans les 15 jeux de ressources pour la parité, l’absence de doublon et Unicode NFC. Les cinq onglets et le formulaire d’opération ont produit **48 captures WPF** en français, allemand, japonais et chinois simplifié, en clair et sombre. Les fenêtres ont aussi été mesurées à leurs dimensions minimales. L’inspection a conduit à stabiliser les colonnes numériques et le défilement horizontal, à laisser la place aux en-têtes longs, à reprendre le calendrier Moneta et à afficher brut, frais et net avant validation. Les originaux sont dans `private/mission47/visual-final`. Les planches d’inspection sont dans `private/mission47/review`.

## Mesures Release sur le poste

Le banc compare les mêmes 30 000 écritures synthétiques. Le second dossier ajoute 24 000 opérations d’investissement sur 80 positions, 4 160 cotations et un historique de 52 points. Les deux dossiers ont été comparés après réouverture. Les balances et le nombre de lignes sont vérifiés sur chaque lecture du registre. Le rejeu vérifie 6 000 unités détenues, valorisées à 90 000 EUR dans le scénario.

| Mesure | Registre seul | Registre avec portefeuille |
| --- | ---: | ---: |
| Création et validation | 13,46 s | 16,71 s |
| Ouverture et validation, médiane de 5 passages | 4,56 s | 5,28 s |
| Première page après ouverture, médiane de 5 passages | 123 ms | 151 ms |
| Page de 100 écritures sur dossier déjà ouvert, médiane de 12 passages alternés | 137 ms | 135 ms |
| Rejeu des positions sur 52 dates, médiane de 5 passages |  | 144 ms |

L’ouverture du dossier investi effectue les contrôles de ses 24 000 opérations. Les premières pages varient entre 110 et 311 ms pour le registre seul et entre 137 et 181 ms pour le dossier investi. Les lectures répétées, alternées sur les deux dossiers déjà ouverts, n’ont pas montré de ralentissement médian du registre. Les mesures portent sur la lecture SQLite et le rejeu local. Elles ne comprennent ni un téléchargement de cours ni le coût d’écriture d’un dossier protégé volumineux. Les JSON sont dans `private/mission47/bench`.

## Limites retenues

- Les transferts de titres exigent la même devise de référence dans les deux portefeuilles. Un fractionnement doit pouvoir être exprimé à la précision de chaque lot. Les cotations du jour sont considérées postérieures au fractionnement.
- La fenêtre ne publie que le ratio latent/coût par position. Le TWR et le XIRR demandent des flux externes complets et des valorisations adéquates. Les rapports existants restent des instantanés des flux et soldes bancaires. Les exports dédiés restituent les valorisations d’investissement disponibles au moment de leur production.
- L’adaptation à un fournisseur de cotations réel et la relecture native des traductions restent des qualifications distinctes. Les essais matériels de coupure, de veille, de DPI multimoniteur et de lecteur d’écran ne font pas partie des résultats mesurés.

## Transmission

[Guide utilisateur](INVESTMENTS.md) · [Transmission vers la mission 48](MISSION_48_HANDOFF.md)
