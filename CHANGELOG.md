# Journal des versions

## 0.6.0 Alpha

Internationalisation complète dans **15 langues** hors ligne (2 877 clés par langue, 43 155 chaînes) avec formats régionaux dissociés, **32 sources officielles de change** couvrant les 154 devises ISO 4217 (152 multi-sources, 11 714 paires théoriquement convertibles intra-fournisseur sur 11 781) et garde-fous `CurrencyHistory` sur les dates officielles d’introduction. Nouveau tableau de bord financier, 6 graphiques WPF natifs, patrimoine historique multidevise, décomposition des effets de change, duplication rapide BankPerfect au simple clic, budgets mensuels/annuels/personnalisés avancés (avec distinction dépense brute / crédits / remboursements opt-in), prévisions combinées sans déduction inventée, simulateur de scénarios isolé, calculateur d’emprunts/amortissement/remboursement anticipé (avec détection anti-doublon et parsing décimal corrigé pour les locales à virgule) et moteur local de règles de catégorisation automatique indépendant de la langue d’interface. Schéma financier SQLite **11** (migration additive `v10-to-v11` sur copie avec sauvegarde vérifiée et conservation de l’original) et préférences locales **7**. [Notes de version](docs/releases/0.6.0.md)

## 0.5.0 Alpha

Catalogue de 154 devises avec sélection locale, six sources officielles de change paramétrables par paire, imports CSV, QIF et OFX/QFX, exports CSV, XLSX, QIF, OFX et PDF, aperçu et impression. La saisie propose une autocomplétion et accepte de sélectionner plusieurs fois de suite une même référence. Le schéma financier SQLite 10 ajoute les coordonnées bancaires structurées. [Notes de version](docs/releases/0.5.0.md)

## 0.4.0 Alpha

Interface Windows modernisée, saisie rapide et calculatrice harmonisées, comptes et total multidevise, opérations avancées avec ventilation et virements liés, référentiels, relevé multicomptes, filtres enregistrés, colonnes personnalisables, rapports multicatégorie, bloc-notes et numérotation des chèques. Le schéma financier SQLite 9 migre sur une copie après sauvegarde vérifiée. L’installateur Windows 11 x64 embarque .NET et WPF 10.0.16 ainsi que SQLite 3.55.0. [Notes de version](docs/releases/0.4.0.md)

## 0.3.0 Alpha

Barre de titre et dialogues harmonisés, petits écrans, tri global du registre, totaux annuels, suppression groupée, gestion des comptes et Annuler/Refaire dans le brouillon. L’installateur pour Windows 11 x64 embarque .NET et WPF 10.0.16 ainsi que SQLite 3.55.0. [Release v0.3.0](https://github.com/Roman-Cuisset/Moneta/releases/tag/v0.3.0) · [Notes de version](docs/releases/0.3.0.md)

## 0.2.0 Alpha

Interface FR/EN, association Windows des dossiers, ergonomie de la saisie et des cours, et détection des futures préversions avec catalogue signé. [Notes de version](docs/releases/0.2.0.md)

## 0.1.0 Alpha

Première préversion publique de Moneta pour Windows 11 x64. Le code source original est sous [licence MIT](LICENSE). [Release v0.1.0](https://github.com/Roman-Cuisset/Moneta/releases/tag/v0.1.0) · [Notes de version](docs/releases/0.1.0.md) · [Guide Alpha](docs/ALPHA_GUIDE.md)
