# Moneta · transmission vers la mission 36

## Point de reprise

Projet Roman-Cuisset/Moneta, branche `main`. Dernière publication 0.4.0 Alpha, commit de départ `971e55ca10c14ced90b260258d8cb28d35ee6085`. La 0.5.0 Alpha est en préparation. La mission 36 porte sur les exports, l’impression, les coordonnées bancaires et les interfaces complémentaires. La mission 37 porte sur l’installation, la mise à jour, les performances, la qualification de distribution et la publication.

Le SQLite financier reste au **schéma 9**. Les préférences locales passent au **schéma 6**, avec lecture des versions 1 à 5. Les caches NBRB/CBR restent au schéma 1, avec un cache distinct au schéma 2 pour chaque nouveau fournisseur. Données de qualification synthétiques et publications publiques des banques centrales uniquement.

## Points d’entrée et invariants

| Sujet | Composants à reprendre |
| --- | --- |
| Catalogue et choix actifs | `CurrencyCatalog` et la table SIX/CLDR embarquée dans `Moneta.Core/Currencies`. `MainViewModel.DisplayCurrencies` sert aux sélecteurs de consultation et `CurrencyChoicesForNewUse` à la création. `CurrencyRegistry` reste la définition financière persistée du dossier. Les options locales ne modifient aucune donnée native. |
| Change | `RateProviders`, `OfficialRatePolicy`, `OfficialRateClient`, `OfficialRateParsers`, `ProviderRateCache`, `HistoricalValuation`, `CurrentRates` et `RateSourcesWindow`. Six banques opérationnelles prévues par le code, calendrier et conventions dans le [contrat des devises](CURRENCIES_AND_SETTINGS.md). |
| Preuve de valorisation | `OfficialRateQuote.UnitsPerReference` conserve le sens natif publié (BCE). `RateConverter` utilise les fractions exactes. `HistoricalQuotation.FallbackFor` désigne la source principale si un secours explicite a été appliqué. Un rapport fige ses choix et les deux opérandes d’un seul lot. Les rapports antérieurs sans ces champs continuent à se relire selon leurs règles d’origine. |
| Relevés | `BankStatementReader`, `BankImportPlanner`, `BankImportReferenceMapping`, `MonetaFile.BankImport`, `MainViewModel.BankImport`, `BankImportWindow`. Les profils et les conventions d’import figurent dans [Import de relevés](BANK_STATEMENT_IMPORT.md). |
| File de brouillon | `PublishLedgerChanges` prépare toutes les projections avant publication. Le lot d’import a une entrée d’annulation. Le commit Ctrl+S applique comptes, références, écritures et ventilations en transaction SQLite. Un lot qui excède la capacité d’annulation est refusé avec invitation à réduire la sélection. |

Conserver les montants dans leur devise native, les montants réellement validés des deux jambes de virement et les frais séparés. Les rapports figés se rejouent avec leurs preuves et leurs critères historiques. Les opérations rapprochées restent protégées. Une conversion manquante reste explicitement indisponible. Le stockage utilise des unités mineures entières selon la précision du dossier. Les nouvelles devises du catalogue utilisent leur précision ISO sans réécriture rétroactive.

Pour les futurs exports CSV, Excel, QIF, OFX et PDF, repartir de `FinancialDocument`, `Transaction`, `Allocation`, `TransferDetails`, `ReportContent` et des modèles normalisés dans `Moneta.Core/Imports`. Les sélecteurs de la mission 36 doivent reprendre la sélection centralisée et conserver explicitement la devise d’une donnée historique exportée. Préserver les identifiants stables, le compte source, les dates, les unités natives et les contrôles d’exhaustivité. Les champs bancaires existants ne sont qu’une base de reprise des coordonnées.

## Qualification

```powershell
dotnet build Moneta.slnx -c Debug --no-restore -m:1
dotnet test tests/Moneta.Tests -c Debug --no-build
dotnet build Moneta.slnx -c Release --no-restore -m:1
dotnet test tests/Moneta.Tests -c Release --no-build
dotnet run --project tests/Moneta.DropDownTests -c Debug --no-build -- --mission35 <dossier-de-captures>
```

Le banc WPF ouvre les fenêtres réelles avec fichiers synthétiques. Les quatre combinaisons FR/EN et clair/sombre ont passé le parcours devises, sources et aperçu CSV qui ajoute puis annule un brouillon, en Debug et en Release. La matrice historique des listes a passé ses 300 cas en Release. Les gestes physiques, le lecteur d’écran et les configurations multiécrans font partie des essais Windows ultérieurs.

Le client .NET a chargé les publications réelles du 17 décembre 2026 pour NBRB (30 cotations), CBR (54), BCE (29), BoC (24), NBP (32) et CNB (30). Le flux CSV BCE a été qualifié sans compression annoncée. La suite reproductible utilise des réponses synthétiques pour la cotation, les identités de publication, le cache et le secours. Le périmètre des banques étudiées, leurs restrictions et les limites calendaires sont décrits dans [Devises et paramètres](CURRENCIES_AND_SETTINGS.md).

Les virements QIF non résolus, les corrections OFX, les comptes de titres et les agrégats d’investissement sont signalés ou exclus du périmètre. BankPerfect V5 conserve les règles du lecteur et sa protection des Extra non qualifiés.

Les compilations Debug et Release de la solution ont obtenu zéro avertissement et zéro erreur. Les deux suites ont réussi **814 tests sur 814** sans test ignoré, dont 112 cas dans les classes BankPerfect. Les 27 nouveaux cas couvrent entre autres le catalogue, les préférences, la précision, les virements, les rapports figés avec une politique de change capturée, les imports, l’annulation et la restauration.

Temps relevés en Release avec les fichiers synthétiques de la suite. Ils couvrent l’analyse du contenu et la préparation de l’aperçu en mémoire, avec un compte cible et un registre vide.

| Format | Écritures | Lecture | Aperçu |
| --- | ---: | ---: | ---: |
| CSV | 50 000 | 685 ms | 219 ms |
| CSV | 100 000 | 1 085 ms | 482 ms |
| QIF | 50 000 | 675 ms | 414 ms |
| OFX XML | 50 000 | 1 516 ms | 240 ms |

Verdict de reprise **GO pour la mission 36**. La qualification de distribution reste au périmètre de la mission 37.

## Corrections esthétiques demandées pour la mission 36

1. **Notes de mise à jour.** Rendre le Markdown avec titres, gras, italique, listes, liens sûrs et espacement harmonisé. Utiliser un rendu natif WPF qui n’exécute pas de HTML distant.
2. **Barres de progression.** Créer un style Moneta commun avec extrémités arrondies, accent, piste harmonisée, modes déterminé et indéterminé, animation légère, clair/sombre et DPI. Le réutiliser pour mise à jour, imports, sauvegardes et restaurations.
3. **Calculatrice.** Centrer la croix intérieure de Backspace et assurer la symétrie des diagonales en préservant la forme extérieure, la taille et la composition du bouton.
4. **Barre d’outils sans dossier.** Masquer le sélecteur de comptes, son texte « Aucun dossier ouvert » et l’espace correspondant. Réafficher le sélecteur à l’ouverture. Conserver le message central et les commandes de création et d’ouverture.

## Saisie des références

La saisie rapide, la saisie détaillée et l’éditeur d’échéances proposent les modes de paiement, tiers, catégories et sous-catégories du dossier. Les correspondances de début de nom précèdent les correspondances partielles. La casse et les accents sont ignorés pendant la recherche. Les sous-catégories dépendent de la catégorie courante. Les flèches déplacent le surlignage et Entrée ou un clic valide la suggestion. Échap ferme les suggestions en conservant le texte saisi. La validation d’un brouillon ou d’une échéance reste une action distincte.

Dans la reproduction initiale, l’ajout vidait le texte de « Carte » tout en conservant sa sélection dans la liste WPF. Au clic suivant sur « Carte », la sélection demeurait identique et le texte du brouillon restait vide. `ReferenceComboBox` réinitialise ensemble le texte et la sélection. Lors d’un rafraîchissement du catalogue, une référence choisie suit son identifiant si son nom change. La sélection est vidée si cet identifiant a disparu du catalogue.

Le parcours `--mission36-entry` du banc WPF enchaîne dix créations rapides et dix créations détaillées par combinaison de langue et de thème. Les assertions portent aussi sur les quatre identifiants de référence et les montants lus dans le fichier SQLite rouvert. Il utilise un dossier synthétique temporaire. L’option par défaut du même banc exécute la matrice historique des listes.

La qualification ciblée en Debug a réussi dans les quatre combinaisons FR/EN et clair/sombre, soit 80 opérations contrôlées après réouverture. Elle couvre la resélection après ajout, la souris et le clavier simulés, la recherche de suggestions, les sous-catégories dépendantes, les échéances, les filtres du registre et la numérotation des chèques. Le scénario de filtrage WPF sur 10 000 références synthétiques a retrouvé la dernière référence en 297 ms, traitement de l’interface compris. La matrice historique a réussi 300 cas sur 300. Les 87 tests ciblés du domaine, du stockage, des sauvegardes et de l’historique des brouillons ont réussi. La compilation du banc a produit zéro erreur et zéro avertissement.

```powershell
dotnet build tests/Moneta.DropDownTests -c Debug --no-restore -m:1
dotnet run --project tests/Moneta.DropDownTests -c Debug --no-build -- --mission36-entry
dotnet run --project tests/Moneta.DropDownTests -c Debug --no-build
```
