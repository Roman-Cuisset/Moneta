# Journal des versions

## 0.8.2 Alpha

Version corrective consolidant les **33 constats** traités en M51 et M52 à la suite de l’audit indépendant M50, **sans évolution du schéma SQLite 14** (`MONETASE v1`, `MONETADR v2`, 15 langues × 3 158 clés, 154 devises, 32 fournisseurs officiels). Correctifs d’intégrité et de pièces jointes (`Save As` ordinaire atomique, blocage clair et mouvements réversibles sur virements/déplacements/Undo-Redo, suppression de comptes intermédiaires, `ApplyRuleBatch` avec IDs et révisions, références portefeuilles/emprunts/règles, sauvegardes concurrentes et rotation protégée), de concurrence et confidentialité (hiérarchie de verrous sans deadlock AB-BA, marshaling WPF `AccountTotalsView`, verrouillage forcé récursif, restauration complète des brouillons modaux, zéro fuite `settings.json` + nettoyage ciblé, `DisclosureGuard` sur tous les exports/PDF/impressions/preuves FX, effacement mémoire native, `Zone.Identifier`), et d’exactitude financière (budgets personnalisés mi-mois et annuels, déduction du remboursement anticipé en projection, devises 3 décimales, taux FX prévisionnel exact, fuseaux UTC±14, simulateur d’emprunt, filtres pré-introduction, seuils décimaux, imports OFX/CSV/QIF, sous-catégories exports, verrouillage `CostMethod` et compatibilité ascendante des anciennes formules Extra 0.8.0/0.8.1). Mention `Copyright (c) 2026–2027 Roman Cuisset` appliquée sur les fichiers propres à Moneta. Les utilisateurs de la **`0.7.1 Alpha`** doivent toujours installer manuellement la nouvelle version une seule fois, **sans désinstallation préalable**. [Notes de version](docs/releases/0.8.2.md) · [Audit M50](docs/MISSION_50_AUDIT_REPORT.md) · [Rapport M51](docs/MISSION_51_REPORT.md) · [Rapport M52](docs/MISSION_52_REPORT.md) · [Rapport M53](docs/MISSION_53_REPORT.md)

## 0.8.1 Alpha

Durcissement du mécanisme de mise à jour intégrée (`Moneta.UpdateHost` et `Moneta.App`), sans évolution fonctionnelle supplémentaire ni changement du schéma SQLite 14. Ajout du signal de démarrage `started` et détection d’arrêt prématuré/timeout (`UpdateClient.WaitForHelperReadyAsync`), répertoires de travail explicites, diagnostics techniques courts non sensibles (`detail`), nettoyage `[InstallDelete]` des 3 fichiers obsolètes `Moneta.UpdateHost.*` laissés par la `0.7.1`, garde-fou bloquant de build (`tools/Build-MonetaCandidate.ps1`), 2 nouvelles clés localisées dans les 15 langues (3 158 clés chacune). Les utilisateurs de la **`0.7.1 Alpha`** doivent exceptionnellement télécharger et installer manuellement la `0.8.1` une seule fois, **sans désinstallation préalable**. [Notes de version](docs/releases/0.8.1.md) · [Rapport M49B](docs/MISSION_49B_REPORT.md)

## 0.8.0 Alpha

Clôture du cycle 0.8.0 (missions 46 à 49) avec le **schéma SQLite 14**. Champs supplémentaires Extra typés et expressions décimales bornées, modèles de tiers `F10`, gestion avancée des catégories (ordre, déplacement, promotion, échange UTF-8), portefeuilles d’investissement (FIFO et coût moyen pondéré, règlements bancaires liés, cotations manuelles/CSV, valorisation historique, intégration patrimoine), taux de change manuel propre à un virement, recherche et filtres Extra inclusifs alignés sur les exports, dispositions du registre (Débit/Crédit ou montant signé, solde natif facultatif, `F4`), modèles de graphiques (dossiers ordinaires), aperçu/impression/PDF des 6 modes et des 2 graphiques d’investissement, indicateur d’activité d’enregistrement, assainissement du cycle de vie des fichiers techniques SQLite (masquage Windows des `-wal`/`-shm`, suppression des `.lock` vides avec compatibilité historique et repli ACL) et remplacement atomique des exports via `File.Move(overwrite: true)`. 15 langues × 3 156 clés (Unicode NFC, 0 doublon). [Notes de version](docs/releases/0.8.0.md) · [Transmission 0.9.0](docs/VERSION_0_9_0_HANDOFF.md)

## 0.7.1 Alpha

Correction déterministe de la course `Save`/`Lock` (`UseCommit`, `CommitEpoch`, `SaveOutcome`), brouillons binaires v2 `MONETADR` (suppression du surcoût Base64, ~64 Mio utiles), conservation des 7 fenêtres modales financières (`IRecoverableModal`), libération de `CancellationTokenSource` et `BackupHistoryWindow.ForceCloseForLock`, 7 clés localisées dans les 15 langues. [Notes de version](docs/releases/0.7.1.md)

## 0.7.0 Alpha

Chiffrement local facultatif (`MONETASE v1`, `AES-256-GCM`, `PBKDF2-HMAC-SHA-256` 1,2M itérations, `HKDF-SHA-256`), verrouillage réel (`Ctrl+Shift+L`, inactivité, `Win+L`, veille), brouillons scellés en RAM, sauvegardes protégées authentifiées, pièces jointes internes (schéma SQLite 12), échéanciers d’emprunt exacts et préférences schéma 8. [Notes de version](docs/releases/0.7.0.md)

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
