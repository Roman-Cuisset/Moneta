# Moneta · transmission vers la mission 37

## Point de reprise

La 0.4.0 Alpha publique reste le point de départ des essais de mise à jour. La 0.5.0 Alpha est en préparation. La mission 36 introduit le schéma SQLite financier 10. Les préférences locales restent au schéma 6, les caches historiques NBRB/CBR au schéma 1 et les autres caches de banque au schéma 2.

Le seul ajout du schéma 10 est `Accounts.bank_coordinates`, texte JSON nullable pour les coordonnées structurées. La migration depuis la v9 est additive et s’exécute sur une copie avec une transaction, un historique vérifié et une archive de récupération. Les sauvegardes des versions antérieures conservent leur représentation de certification. La v10 inclut les coordonnées dans la certification du compte. Le brouillon, l’annulation, les rapprochements, les rapports figés et l’écriture transactionnelle Ctrl+S utilisent les contrats existants.

## Composants

| Sujet | Reprise |
| --- | --- |
| Source d’export | `MonetaFile.Export.cs` lit la version enregistrée en transaction seule lecture et réutilise les prédicats du registre. Opérations, comptes, allocations et virements rejoignent `LedgerExport`. |
| Export fichier | `ExportFiles`, `ExcelExport`, `BankExchangeExport` gèrent les formats, les limites, la progression, l’annulation et la publication atomique. `ExportWindow` distingue tout le périmètre, recherche filtrée, page et sélection. |
| Documents | `PrintableContent` et `DocumentExport` composent des pages communes. `ExportPreviewWindow` et `PrintedPaginator` servent l’aperçu et le pilote Windows. PDFsharp écrit les pages en local. Les rapports rejoués utilisent les valeurs et preuves historiques capturées. |
| Coordonnées | `BankCoordinates`, le registre IBAN embarqué et `BankCoordinatesWindow` valident le format hors ligne. Les champs domestiques restent des chaînes pour conserver leurs zéros. |
| Saisie et visuel | `ReferenceComboBox`, `EntryCategories`, `ReleaseNotesDocument`, `RoundedProgress`, la géométrie Backspace et `ToolbarDocumentSelector`. Les notes de mise à jour restent dans WPF et la vérification du catalogue signé reste à son point d’entrée habituel. |

[Contrat des exports, formats et dépendances](EXPORTS_AND_PRINTING.md) · [Devises et preuves](CURRENCIES_AND_SETTINGS.md) · [Format et migrations](FILE_FORMATS.md). PDFsharp 6.2.4 (MIT), Open XML SDK 3.5.1 (MIT) et Markdig 1.7.0 (BSD-2-Clause) ont leurs mentions sous `packaging/notices`. Les versions ultérieures de PDFsharp exigent une réévaluation de la licence. Le domaine conserve les unités mineures entières, les deux montants natifs du virement, les frais distincts, les devises historiques même désactivées et les valeurs figées.

## Commandes de qualification

```powershell
dotnet restore Moneta.slnx -m:1
dotnet build Moneta.slnx -c Debug --no-restore -m:1 --disable-build-servers
dotnet test tests/Moneta.Tests -c Debug --no-build
dotnet build Moneta.slnx -c Release --no-restore -m:1 --disable-build-servers
dotnet test tests/Moneta.Tests -c Release --no-build
dotnet run --project tests/Moneta.DropDownTests -c Release --no-build -- --mission36 private/mission-36/captures-release
dotnet run --project tests/Moneta.DropDownTests -c Release --no-build
dotnet run --project tests/Moneta.DropDownTests -c Release --no-build -- --mission36-benchmark private/mission-36
```

Le parcours ciblé `--mission36-entry` est déjà qualifié sur 80 opérations enregistrées puis relues, dans les quatre combinaisons FR/EN et clair/sombre. Les mesures d’export génèrent uniquement des écritures synthétiques. Les captures et documents d’essai sont destinés à `private/mission-36`.

La solution compile en Debug et Release avec zéro erreur et zéro avertissement. **826 tests réussissent sur 826** dans chaque configuration. Le parcours WPF de la mission 36 réussit en Debug et Release dans les quatre combinaisons FR/EN et clair/sombre. La matrice historique des listes passe 300 cas sur 300 en Release, ainsi que l’ancien parcours saisie rapide, calculatrice et sélecteurs dans les quatre combinaisons.

Le relevé synthétique PDF a été relu avec extraction du texte français, cyrillique et du symbole ₽. Une page a été sérialisée dans un document XPS à partir du paginateur d’impression. Le parcours n’a pas utilisé de pilote physique. La vérification NuGet des dépendances directes et transitives n’a signalé aucune vulnérabilité connue dans les sources consultées.

### Mesures d’export, un passage en Release sur données synthétiques

| Étape | 50 000, ms | 100 000, ms | Allocations .NET à 100 000, Mio |
| --- | ---: | ---: | ---: |
| Lecture SQLite avec soldes | 711 | 1 330 | 123 |
| CSV | 178 | 162 | 79 |
| XLSX | 1 041 | 888 | 556 |
| QIF | 129 | 109 | 70 |
| OFX | 201 | 333 | 371 |
| PDF | 2 023 | 3 213 | 1 002 |

Les chiffres de mémoire sont les octets alloués cumulés pendant l’étape, exprimés en Mio. Les temps sur ces deux volumes comprennent des effets de chauffe. Le banc compte les opérations écrites dans les formats d’échange et les libellés rendus dans le modèle de pages PDF. Le relevé détaillé est dans `private/mission-36/mesures-exports.tsv`.

## Limites fonctionnelles à connaître

Les exports du registre s’appuient sur le dernier enregistrement et conservent la distinction entre la page et le résultat complet. Les exports QIF bloquent les virements multidevises et exigent les deux comptes pour un virement. OFX requiert les identifiants bancaires compatibles et omet les relations et ventilations qu’il ne représente pas. Les échantillons de relevés produits par Moneta sont des exports internes. La qualification des pilotes d’imprimante et des écrans physiques reste à effectuer sur les postes cibles.

## Périmètre de la mission 37

- Comparer les performances à la mission 34 sur 50 000 et 100 000 écritures, puis qualifier SQLite et les sauvegardes.
- Vérifier l’interface avec clavier et souris physiques, lecteurs d’écran, DPI Windows réels et plusieurs écrans. Qualifier les imprimantes cibles.
- Vérifier l’installation propre, la désinstallation, la migration sur copie et la mise à jour intégrée depuis la 0.4.0 publique. Vérifier la signature du catalogue et la compatibilité des documents et sauvegardes.
- Préparer la documentation bilingue, les captures officielles, la publication GitHub de la 0.5.0 Alpha et la mise à jour du site Cloudflare.
