# Champs supplémentaires, tiers et catégories

## Champs supplémentaires

Dans **Opérations → Définitions des champs**, créez un champ texte, nombre, date ou oui/non. Vous pouvez renommer et réordonner les champs. Changer le type ou supprimer une définition utilisée exige que ses références soient libérées. Les écritures supprimées, les instantanés de rapprochement et les modèles conservés restent pris en compte.

Ouvrez une opération ordinaire en saisie détaillée ou utilisez **F3** sur une ligne éditable. Cochez un champ pour le renseigner. Pour le texte, vous pouvez laisser la zone vide tout en conservant la case cochée. Les valeurs enregistrées apparaissent dans le détail de l’opération. **Affichage → Champs supplémentaires** permet d’ajouter leurs colonnes pour la session en cours.

Sélectionnez plusieurs lignes puis utilisez **F3** pour renseigner ou retirer une valeur commune. La prévisualisation récapitule les valeurs qui changeront, y compris les résultats calculés. Validez le lot puis utilisez **Ctrl+S** pour l’enregistrer. **Ctrl+Z** et **Ctrl+Y** agissent sur le brouillon.

Dans la recherche avancée, choisissez un champ et, selon le besoin, une valeur exacte, la présence ou l’absence de valeur. Le tri emploie le type du champ et couvre tous les résultats. Les filtres recherchent les opérations enregistrées. En CSV ou XLSX, sélectionnez **Champs supplémentaires** pour inclure un objet JSON par opération. Ses clés sont les libellés des champs. Une valeur texte vide y figure comme `""` et une valeur absente omet sa clé.

## Expressions numériques

Dans la gestion des définitions, sélectionnez un champ nombre et ouvrez **Expression**. La fenêtre indique la syntaxe de l’opérande `{amount}` et les identifiants à copier pour référencer les autres champs numériques. Le montant est signé dans la devise native. Exemple pour un débit de 80 unités, `abs({amount}) * 0.15` donne 12.

Utilisez les opérateurs `+`, `-`, `*`, `/`, `%` (pourcentage postfixé), les parenthèses, `abs(…)` et le point décimal dans les expressions. Laissez la formule vide pour la retirer. Une dépendance absente produit une valeur calculée absente. Une division par zéro, une référence invalide, un cycle ou un résultat non représentable exactement provoque un refus explicite. Un changement de formule s’applique lors de la prochaine saisie ou modification de l’opération. Les montants du registre suivent leurs propres règles de validation.

## Modèles de tiers

**F10** affiche d’abord les modèles puis les tiers présents dans les 100 opérations les plus récentes du compte. Les choix d’historique portent la date de l’opération source. **Nouveau** crée un modèle et **Modifier** édite un modèle rattaché au compte actif. Laissez le montant vide si le modèle doit servir à des montants variables. Moneta reprend le montant uniquement quand la devise du modèle correspond à celle du compte de destination. Une fois le formulaire prérempli, relisez et validez l’opération. Un modèle n’engendre aucune échéance et peut être retiré dans le sélecteur.

## Listes de catégories

Les boutons de la fenêtre **Comptes → Gestion des catégories** permettent de monter ou descendre un élément parmi ses voisins, de déplacer une catégorie admissible et d’importer ou exporter la liste texte. Chaque catégorie principale occupe une ligne. Indentez chaque sous-catégorie avec une tabulation. Le fichier utilise UTF-8. Un nom contenant des caractères de contrôle ou commençant par un guillemet est exporté comme chaîne JSON entre guillemets.

L’aperçu d’import distingue **Ajouter** et **Conserver**. Les homonymes de même niveau sont rapprochés dans leur périmètre, sans changement d’UUID ni écrasement du libellé existant. Supprimer une catégorie principale peut promouvoir sa première sous-catégorie et rattacher les autres à celle-ci, si les catégories concernées sont libres de références. La confirmation cite la catégorie promue. L’export texte est disponible pour les dossiers ordinaires.
