# Moneta · Transmission vers la 0.6.0

Moneta 0.5.0 Alpha pour Windows 11 x64 est publiée comme préversion au tag v0.5.0, commit 72ff3371419cddc709703f9c6733023d7465f2f0. La base qualifiée des missions 35 et 36 était cbe4b9ffb757b63765620a7b000725dbd976f080 et les changements de code de la mission 37 sont dans e75a0ae2eb84f11c8728d137cedb86c9a891fe13. Le site officiel est déployé depuis a7ebd6772ab2f539f8b3c84b035bac289ae1a84a. Le [rapport de qualification](MISSION_37_REPORT.md) donne les résultats, les mesures, l’empreinte de l’installateur et les réserves. [Release v0.5.0](https://github.com/Roman-Cuisset/Moneta/releases/tag/v0.5.0)

- **Architecture.** C#/.NET 10, interface WPF FR/EN clair et sombre. Le stockage financier SQLite reste local, avec sauvegarde et certificat distinct. Le catalogue de mise à jour authentifie les métadonnées et l’empreinte du paquet.
- **Schémas.** SQLite financier 10 pour les coordonnées structurées des comptes et migration sur copie depuis le schéma 9. Préférences locales 6 pour les devises actives, les réglages de change et les profils d’import. Caches NBRB/CBR au schéma 1 et autres fournisseurs au schéma 2.
- **Invariants.** Montants natifs exacts, deux montants natifs du virement, frais séparés, ventilations, preuves et taux de conversion, rapprochements, rapports figés, identifiants stables, sauvegardes vérifiées, opérations atomiques et historique des devises désactivées. Les cours indisponibles restent indisponibles.
- **Tests et performances.** 827/827 tests Debug et Release. Matrices WPF 34 à 36 dans les quatre combinaisons et 300 cas historiques des listes. Installation propre, mise à jour publique depuis la 0.4.0, migration sur copie et restauration exercées sur données fictives. L’optimisation de la mission 37 réduit les allocations OFX et XLSX. Chiffres, protocole et réserves dans le rapport.
- **Dépendances.** Candidat .NET/WPF 10.0.16 et SQLite via SQLitePCLRaw 3.0.5. Conserver les licences des bibliothèques d’export, notamment la version MIT de PDFsharp qualifiée avec cette Alpha.
- **Périmètre 0.6.0.** Reprendre les rapports financiers avancés, tableaux de bord, budgets, prévisions, amortissement des emprunts, catégorisation automatique et historique du patrimoine à partir de la [feuille de route](ROADMAP.md).

```powershell
dotnet restore Moneta.slnx -m:1
dotnet build Moneta.slnx -c Debug --no-restore -m:1 --disable-build-servers
dotnet test tests/Moneta.Tests -c Debug --no-build
dotnet build Moneta.slnx -c Release --no-restore -m:1 --disable-build-servers
dotnet test tests/Moneta.Tests -c Release --no-build
dotnet run --project tests/Moneta.DropDownTests -c Release --no-build -- --mission36-benchmark private/mission-37/exports
```

[Formats et migrations](FILE_FORMATS.md) · [Préférences et devises](CURRENCIES_AND_SETTINGS.md) · [Import des relevés](BANK_STATEMENT_IMPORT.md) · [Export et impression](EXPORTS_AND_PRINTING.md) · [Parité fonctionnelle](FUNCTIONAL_PARITY.md)
