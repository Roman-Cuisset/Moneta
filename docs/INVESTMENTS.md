# Investissements et portefeuilles

Dans un dossier Moneta, ouvrez **Rapports → Investissements → Gérer** pour créer un portefeuille. Choisissez sa devise de référence, sa méthode de coût et son inclusion dans le patrimoine. Un compte de règlement est facultatif et peut être dédié à un seul portefeuille. Le choix de l’intitulé, par exemple PEA ou compte-titres, sert au classement.

1. Dans **Positions → Instruments**, créez les instruments. Indiquez leur devise de cotation et la précision des quantités, de zéro à douze décimales. Le symbole, la place et l’ISIN aident à distinguer les instruments. Leurs identifiants internes distincts permettent plusieurs instruments portant le même symbole. Les [devises actives](CURRENCIES_AND_SETTINGS.md) alimentent les choix de saisie.
2. Dans **Opérations**, saisissez les achats, ventes, revenus, frais, transferts, apports, retraits, positions d’ouverture et changements de quantité. Une position d’ouverture demande une note précisant son origine. Le formulaire recalcule automatiquement le brut des achats et ventes à partir de la quantité, du prix et du taux de règlement.
3. Dans **Cotations**, ajoutez un cours journalier et sa source. L’heure est facultative et comporte un décalage UTC. Pour corriger une observation, sélectionnez-la puis choisissez **Modifier**. La commande CSV affiche les cinq premières lignes et le nombre d’observations à ajouter. Le [format CSV](INVESTMENT_QUOTE_SOURCES.md) s’appuie sur les identifiants d’instrument.
4. Choisissez la date et la période glissante. L’évolution et les performances utilisent ce périmètre. Le tableau des positions montre le coût moyen dans la devise de l’instrument et les résultats dans la devise de référence. Le tableau des opérations reste consultable sur l’ensemble de l’historique, avec filtre par instrument. **Exporter** produit un CSV, un XLSX ou un PDF de la vue arrêtée.

Les boutons **Annuler** et **Refaire** couvrent les modifications du brouillon. Utilisez **Enregistrer** ou `Ctrl+S` pour les publier dans le dossier. Pendant un verrouillage, le formulaire en cours et les modifications déjà ajoutées au brouillon bénéficient des mécanismes de restauration de Moneta. Après déverrouillage, le formulaire attend une action explicite.

## Règlement bancaire

Pour réutiliser une écriture saisie ou importée, renseignez le flux, la date et la devise, puis choisissez **Chercher une écriture**. La liste contient les correspondances exactes encore disponibles. Pour enregistrer une nouvelle écriture en même temps qu’une nouvelle opération d’investissement, choisissez le compte dans **Créer une écriture dans**. Cette option ne s’applique pas aux apports et retraits. L’écriture et son lien sont alors traités comme une action de brouillon, puis enregistrés dans une seule transaction SQLite.

Un apport ou un retrait référence la jambe de crédit ou de débit d’un virement Moneta sur le compte de règlement. Créez ce virement dans le registre, puis liez-le à l’opération. L’écriture du compte reste la source du solde. Une position ou une cotation ne crée aucun mouvement bancaire. Une opération sans lien décrit un historique dont le règlement reste distinct.

Le bouton **Écriture bancaire** rejoint le registre. Le menu contextuel du registre permet de revenir à l’opération d’investissement liée. La suppression d’une opération d’investissement détache son écriture sans l’effacer. Pour corriger à la fois le flux et sa description, détachez le lien, corrigez l’écriture puis réassociez-la avant d’enregistrer. Le rapprochement protège les liens déjà utilisés et interdit d’associer une nouvelle opération à une écriture rapprochée. Une note sur l’opération d’investissement peut être corrigée indépendamment du règlement rapproché.

## Valeurs et conventions de calcul

| Donnée | Convention |
| --- | --- |
| Ordre | Date de l’opération, puis son ordre d’ajout. Un changement rétroactif rejoue la suite. Une position négative est refusée. |
| Coût détenu | Somme des bases des titres encore détenus. L’achat incorpore ses frais au coût. Le prix moyen divise la base en devise de cotation par la quantité. |
| FIFO | Les ventes et transferts consomment les lots les plus anciens. Une sortie partielle arrondit son coût au centime ou à l’unité mineure applicable, et le reste est porté par le lot. |
| Coût moyen pondéré | Un prix de revient agrégé est recalculé à chaque entrée. La sortie emporte un prorata arrondi et le solde garde le résidu. Les opérations d’origine servent au recalcul après un changement de méthode. |
| Vente | Le réalisé est le brut converti, moins les frais convertis et le coût détaché. Une vente totale retire le solde de coût exact. |
| Revenus et frais | Dividendes, coupons et autres revenus sont nets de leurs frais. Les frais de vente et d’achat sont déjà pris dans leurs résultats. Seuls les frais autonomes sont retranchés séparément du résultat global. |
| Transfert de titres | La base historique et les dates des lots FIFO sont conservées. Un lot moyen porte la date la plus récente du lot agrégé. À destination, la méthode du portefeuille décide du traitement des lots entrants. Les deux portefeuilles doivent avoir la même devise de référence. |
| Fractionnement | Le rapport après/avant s’applique à chaque lot. Une fraction qui dépasse la précision est refusée. La base est conservée. À partir de la date du fractionnement, une cotation antérieure ne valorise plus la position. Une cotation du même jour est réputée postérieure au fractionnement. |
| Arrondi | Les produits, proratas et conversions utilisent des opérandes décimaux et un arrondi au pair à l’unité mineure de la devise. La conversion du prix de marché arrondit après conversion. Les montants bruts et frais de règlement sont enregistrés séparément. |
| Change | À l’opération, saisissez les taux historiques cotation → règlement et règlement → portefeuille, avec leur source. **Taux en cache** propose des valeurs datées à confirmer. La valorisation utilise ensuite le taux de la date du point et la dernière cotation connue à cette date. Une cotation vieille de plus de sept jours est signalée. |
| Effet de change latent | Base des titres détenus, convertie au taux de valorisation, moins la base historique en devise de référence. Le reste du latent traduit l’évolution du prix et les arrondis. |
| Patrimoine | Les comptes fournissent les avoirs liquides et les dettes. Les portefeuilles inclus ajoutent uniquement la valeur de leurs titres. Si une position incluse ne peut être valorisée, le patrimoine net est indisponible et les liquidités restent consultables. |

Le résultat absolu sur la période est la variation du latent, plus le réalisé et les revenus nets de la période, moins les frais autonomes. Les apports et retraits figurent séparément. Le pourcentage par position rapporte le latent au coût restant, si ce coût est positif. Les chiffres restent indicatifs pour l’usage fiscal.

Le TWR demande des valorisations fiables autour des flux externes et relie les rendements des sous-périodes. Le XIRR demande les flux externes datés des deux signes et une valeur finale fiable, puis résout un taux annualisé. Dans Moneta, les liens de règlement peuvent être facultatifs et des cours historiques peuvent manquer. Aucune performance annualisée ou globale en pourcentage n’est affichée avec ce modèle. [Méthodologie TWR et MWR](https://www.gipsstandards.org/standards/gips-standards-for-firms/gips-standards-handbook-for-firms/) · [Définition XIRR](https://support.microsoft.com/en-us/excel/functions/xirr-function)

Le tableau de bord calcule le patrimoine sur les dossiers enregistrés. Les achats et ventes liés sortent des flux ordinaires des rapports. Leurs frais intégrés figurent dans le rapport d’investissement. Le solde bancaire tient compte de l’écriture de règlement réelle. Les rapports figés historiques continuent de restituer leur instantané bancaire.
