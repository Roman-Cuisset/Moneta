# Exportations, impression et coordonnées bancaires

Dans **Rapports → Graphiques**, **Aperçu avant impression** reprend le graphique sélectionné avec la période et la devise du calcul affiché. La vue d’ensemble des investissements compose deux pages, historique et répartition. Les graphiques sont rendus en mémoire sur fond clair. Les mêmes coordonnées sont utilisées dans l’aperçu, l’impression et le PDF. Le titre, la période, les remarques et les numéros de page restent du texte dans le PDF. Le réglage initial de ces pages est le paysage. Un graphique dense tient sur une page, avec une lisibilité qui dépend du nombre de séries et de points.

Les modèles nommés du graphique de rapport mémorisent les dates, les comptes, les catégories, la devise, le fournisseur, le type de graphique et la comparaison. Ils permettent d’appliquer, remplacer, renommer ou supprimer la configuration. Ils sont locaux et disponibles pour les dossiers ordinaires. Appliquer un modèle recalcule avec le cache existant et s’arrête si un compte, une catégorie ou une devise nécessaire est absent du périmètre actuel. Les modèles ne contiennent pas de montants ni de preuve de rapport figé.

## Choisir le périmètre

Dans **Fichier → Exporter**, choisir CSV, Excel, QIF, OFX ou PDF. Selon le point d’entrée, le dialogue propose le registre entier, les résultats de la recherche appliquée, la page affichée ou les opérations sélectionnées. **Relevé de comptes** sélectionne une période complète. Les comptes archivés figurent dans les choix sur demande. Les filtres de recherche et les catégories multiples peuvent s’ajouter au périmètre. Une opération ventilée est exportée avec sa ventilation complète si l’une de ses catégories correspond.

Le dialogue indique le nombre d’opérations et de comptes avant l’écriture. L’export lit la dernière version enregistrée. Une sélection contenant une opération de brouillon exige son enregistrement ou une nouvelle sélection. La date de départ et la date de fin sont inclusives. Les opérations supprimées ne figurent pas dans le résultat.

| Format | Données et limites |
| --- | --- |
| CSV | UTF-8 avec ou sans BOM, Windows-1252 et Windows-1251, virgule, point-virgule et tabulation. Date, décimales, en-têtes et colonnes configurables. Les montants restent numériques, signés ou en débit/crédit. Les champs passent par l’échappement CSV des guillemets et des sauts de ligne. Une référence non représentable dans l’encodage choisi arrête l’écriture. |
| XLSX | En-tête figé, filtre automatique, dates Excel, montants numériques lorsque la précision d’Excel suffit et texte décimal exact au-delà de 15 chiffres significatifs. Les ventilations, totaux par devise et soldes de relevé occupent des feuilles dédiées. Les feuilles longues sont découpées à la limite du format. Les textes sont des cellules de chaîne explicites. |
| QIF | Comptes bancaires de même devise, dates et décimales régionales, tiers, mémos, numéros de chèques, catégories, ventilations et références de virement entre comptes. Les deux jambes d’un virement doivent appartenir au périmètre. Les virements multidevises et les noms ambigus pour QIF bloquent l’export. Le rapprochement est ramené aux états QIF, les sauts de ligne sont aplatis et les données de devise et de mode de paiement ne sont pas transmises. L’importateur Moneta présente les références de virement QIF à résoudre dans son parcours habituel. |
| OFX XML 2.3 | Relevé complet par compte et devise natifs. Moneta exige des identifiants bancaires compatibles renseignés par l’utilisateur, fournit ses propres FITID stables et identifie l’émetteur comme Moneta. Le solde est calculé dans la même lecture, jusqu’à la date de fin. Les types et libellés suivent les limites d’OFX. Les catégories, ventilations, états de rapprochement et relations de virement ne sont pas représentés. |
| PDF | Document paginé avec texte sélectionnable, comptes, devises, totaux, en-têtes de tableau répétés et numéros de page. La mise en page et les marges sont communes avec l’aperçu d’impression. |

### Réimportation et totalisation

En CSV, la colonne **Type de ligne** distingue `transaction` et `allocation`. Additionner uniquement les lignes `transaction` pour retrouver le montant du registre. Pour un aller-retour via l’importateur CSV, choisir les colonnes du fichier exporté et, si nécessaire, exporter les opérations principales seules. Une apostrophe de protection précède les textes susceptibles d’être interprétés comme des formules. Elle peut rester visible à la réimportation. Les synthèses CSV de rapports et de totaux présentent plusieurs tableaux successifs.

Les montants des deux jambes de virement restent en devises natives et les frais sont des opérations distinctes. Les colonnes de virement contiennent les unités mineures exactes de chaque jambe et leur devise, la date et la source du taux lorsqu’elles sont enregistrées. Les totaux natifs sont regroupés par devise. L’aperçu d’un rapport reprend ses valeurs calculées ou figées, les conversions manquantes et ses preuves historiques.

## Aperçu et impression

L’aperçu est accessible depuis le menu **Fichier**, le rapport calculé ou rejoué, le détail des totaux et les coordonnées bancaires. Il permet de choisir A4 ou Letter, portrait ou paysage et des marges de 18 à 90 points. **Actualiser l’aperçu** repagine le contenu. Après **Imprimer**, Windows permet de sélectionner l’imprimante et toutes les pages, la page courante ou un intervalle. **Enregistrer le PDF** fonctionne localement et sans pilote PDF. Les pages sont rendues en noir sur blanc quel que soit le thème Moneta.

## Coordonnées bancaires

**Fichier → Coordonnées bancaires** ouvre le compte sélectionné. Titulaire, banque, adresse, IBAN, BIC, numéro de compte national, code banque, code guichet, clé RIB et identifiant national complémentaire sont facultatifs. Les identifiants restent des chaînes et gardent leurs zéros initiaux. La référence historique des comptes demeure visible. Elle peut être modifiée dans les propriétés du compte.

L’IBAN est normalisé puis contrôlé contre le format national du registre embarqué et par modulo 97. Le BIC est validé sur sa structure à 8 ou 11 caractères. Ces vérifications se font hors ligne et portent sur le format. La boîte permet de copier une valeur, de copier l’ensemble, de vider les champs après confirmation, d’exporter en PDF et d’imprimer. La modification rejoint le brouillon et **Ctrl+S** l’enregistre dans le même dossier que le compte.

## Architecture et dépendances

- `MonetaFile.ReadExport` ouvre une transaction SQLite en lecture seule et vérifie l’identité et la version enregistrée du dossier. La recherche et l’export partagent les prédicats du registre. L’export lit le périmètre en une requête sans limite de page. Les allocations sont indexées en mémoire par identifiant de l’opération.
- `LedgerExport`, `LedgerTable` et `ExportFiles` portent les données normalisées, les colonnes facultatives, les notices de format et l’écriture. Un fichier temporaire au même emplacement est vidé sur disque avant l’installation atomique. Un fichier existant exige un accord explicite. Une annulation ou un échec d’encodage supprime le temporaire.
- `PrintableContent` et `DocumentExport` composent les pages. PDFsharp dessine ces pages dans un PDF local et WPF réutilise leurs coordonnées dans le visualiseur et le paginateur d’impression. Le rendu utilise Arial de Windows et distribue les sous-ensembles nécessaires dans le PDF.
- Les exports XLSX utilisent Open XML SDK 3.5.1 sous licence MIT. Les PDF utilisent PDFsharp 6.2.4 sous licence MIT. Markdig 1.7.0 sous licence BSD-2-Clause analyse les notes de mise à jour. Moneta rend les blocs dans un `FlowDocument` WPF, sans traiter le HTML ni charger les images distantes. Seuls les liens HTTP ou HTTPS explicites sans identifiants intégrés sont cliquables.
- Le registre national des IBAN est embarqué à partir des définitions Schwifty, figées au commit `6f1b64f4c9e4df8fcbea3510e67bf7f068c2cc5b`. [Registre Swift](https://www.swift.com/standards/data-standards/iban-international-bank-account-number) · [Données Schwifty](https://github.com/mdomke/schwifty/tree/6f1b64f4c9e4df8fcbea3510e67bf7f068c2cc5b/schwifty/iban_registry) · [Spécification OFX 2.3](https://financialdataexchange.org/wp-content/uploads/2025/12/OFX-Banking-Specification-v2.3.pdf)
