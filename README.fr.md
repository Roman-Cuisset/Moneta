<p align="right"><sub><a href="README.md">English</a></sub></p>

<p align="center">
  <img src="assets/branding/moneta-128.png" width="96" height="96" alt="Logo Moneta">
</p>

<h1 align="center">Moneta</h1>

<p align="center">
  <strong>Vos comptes, vos dépenses et vos budgets, simplement.</strong><br>
  Une application Windows locale pour gérer vos finances personnelles.
</p>

<p align="center">
  <a href="https://github.com/Roman-Cuisset/Moneta/releases/download/v0.8.0/Moneta-0.8.0-win-x64.exe"><strong>Télécharger Moneta 0.8.0 Alpha pour Windows</strong></a><br>
  <sub>Windows 11 x64 · installateur autonome · runtime .NET inclus · aucun SDK requis</sub>
</p>

<p align="center">
  <a href="https://github.com/Roman-Cuisset/Moneta/releases/tag/v0.8.0"><img alt="Statut : Alpha" src="https://img.shields.io/badge/statut-alpha-b45309?style=flat-square"></a>
  <a href="https://github.com/Roman-Cuisset/Moneta/releases"><img alt="Dernière version publique" src="https://img.shields.io/github/v/release/Roman-Cuisset/Moneta?include_prereleases&amp;label=version&amp;style=flat-square&amp;color=0e7490"></a>
  <a href="LICENSE"><img alt="Licence : MIT" src="https://img.shields.io/badge/licence-MIT-2ea44f?style=flat-square"></a>
  <img alt="Plateforme : Windows 11 x64" src="https://img.shields.io/badge/plateforme-Windows%2011%20x64-0b1f3a?style=flat-square">
  <a href="https://github.com/Roman-Cuisset/Moneta/releases"><img alt="Téléchargements des fichiers distribués sur GitHub" src="https://img.shields.io/github/downloads/Roman-Cuisset/Moneta/total?label=t%C3%A9l%C3%A9chargements&amp;style=flat-square&amp;color=475569"></a>
</p>

<p align="center">
  <a href="https://moneta-site.pages.dev">Site officiel</a> ·
  <a href="https://github.com/Roman-Cuisset/Moneta/releases">Toutes les versions</a> ·
  <a href="docs/releases/0.8.0.md">Nouveautés</a> ·
  <a href="docs/GUIDE-DE-PREMIERE-UTILISATION.md">Guide de première utilisation</a> ·
  <a href="docs/ALPHA_GUIDE.md">Guide Alpha</a> ·
  <a href="CHANGELOG.md">Journal des versions</a>
</p>

Moneta réunit vos comptes, vos opérations, vos devises, vos budgets et vos sauvegardes dans une application de bureau. Vos dossiers financiers restent des fichiers locaux que vous choisissez et maîtrisez. Aucun compte en ligne n’est nécessaire.

Le badge de téléchargements compte les fichiers distribués par GitHub pour toutes les versions, y compris les fichiers techniques. Une même personne peut télécharger plusieurs fichiers.

## Nouveautés de la 0.8.0 Alpha

- **Champs supplémentaires (Extra) et expressions décimales (schéma SQLite 14).** Définitions ordonnées par dossier (texte, nombre, date, booléen, UUID stables), saisie `F3`, colonnes facultatives, édition groupée prévisualisée, export JSON optionnel en CSV/XLSX et calculs décimaux bornés sécurisés (`abs`, rejet des cycles et divisions par zéro).
- **Modèles de tiers et catégories.** Chargement rapide `F10` combinant modèles et historique récent du compte, réordonnancement/déplacement des catégories libres de références, promotion confirmée de sous-catégorie et échange UTF-8 avec aperçu.
- **Portefeuilles d’investissement et patrimoine.** Plusieurs portefeuilles, 7 types d’instruments, achats, ventes, dividendes, frais, apports/retraits, transferts même devise, fractionnements, **FIFO** et **coût moyen pondéré**, règlement bancaire lié sans double comptage, cotations manuelles/CSV, valorisation historique et intégration au tableau de bord.
- **Taux de change manuel par virement.** Dialogue dédié avec conversion décimale exacte, aperçu du taux inverse, confirmation explicite et source déclarée distincte de l’estimation officielle.
- **Recherche avancée, dispositions du registre et graphiques.** Filtres Extra inclusifs (`≥`, `≤`, **Contient**), correspondance catégorie/sous-catégorie dans une même ventilation, export aligné sur ces prédicats, colonnes Débit/Crédit ou montant signé, solde natif par opération facultatif, bascule compacte/détaillée (`F4`), modèles de graphiques de rapports (dossiers ordinaires), aperçu avant impression et export PDF des 6 modes de graphiques et des 2 graphiques d’investissement.
- **Activité d’enregistrement et cycle de vie des fichiers SQLite.** Indicateur indéterminé discret, message `WriteFailed` clarifié, attribut Windows `Hidden` sur `-wal`/`-shm` actifs, suppression du marqueur `.lock` vide à la fermeture (compatibilité des marqueurs non vides et repli ACL), libération sûre avec lecteur concurrent, préservation stricte des WAL récupérables et remplacement atomique des exports via `File.Move(overwrite: true)`. 15 langues × **3 156 clés**.

[Notes de version](docs/releases/0.8.0.md) · [Guide des investissements](docs/INVESTMENTS.md) · [Champs supplémentaires](docs/ADDITIONAL_FIELDS.md) · [Taux manuels](docs/MANUAL_EXCHANGE_RATES.md) · [Rapport de mission 49](docs/MISSION_49_REPORT.md)

## Nouveautés de la 0.7.1 Alpha

- **Correction de la course enregistrement / verrouillage (`UseCommit` / `CommitEpoch` / `SaveOutcome`).** Élimine les fausses erreurs d’authentification ou de corruption lorsqu’un verrouillage survient après la validation disque, empêche la réintroduction de données en clair dans une session verrouillée, purge le brouillon obsolète et empêche tout brouillon pré-enregistrement périmé d’écraser un état validé.
- **Format de brouillon binaire v2 (`MONETADR`).** Supprime le surcoût Base64 des brouillons scellés en mémoire (~47,9 Mio → ~64 Mio utiles bruts dans le plafond de 64 Mio), avec validation stricte des troncatures/longueurs et pré-contrôle avant intégration des pièces volumineuses.
- **Conservation des formulaires financiers modaux (`IRecoverableModal`).** Préserve les saisies non validées des 7 fenêtres modales financières (`TransactionWindow`, `TransferWindow`, `ReconciliationWindow`, `BudgetEditorWindow`, `ScheduleEditorWindow`, `RulesWindow`, `LoanWindow`) sans jamais capturer de secrets ni valider automatiquement au déverrouillage.
- **Fiabilité et messages dans les 15 langues.** Libération explicite du `CancellationTokenSource` dans `MainWindow.Security.cs`, fermeture/annulation immédiate de `BackupHistoryWindow` au verrouillage, snapshot de `IsProtected`/`SessionGeneration` dans `MainWindow.Backups.cs` et 7 messages de sécurité normalisés NFC dans les 15 langues.

[Notes de version](docs/releases/0.7.1.md) · [Guide de première utilisation](docs/GUIDE-DE-PREMIERE-UTILISATION.md) · [Rapport de mission 45](docs/MISSION_45_REPORT.md)

## Nouveautés de la 0.7.0 Alpha

- **Chiffrement local facultatif (`MONETASE v1`).** Protégez un dossier à la création ou sur une copie (`Comptes → Centre de sécurité`) avec les primitives .NET standard : `AES-256-GCM` (tag 16 octets), `PBKDF2-HMAC-SHA-256` (1 200 000 itérations, sel 32 octets) et `HKDF-SHA-256` avec clés et nonces renouvelés à chaque écriture. La base SQLite fonctionne exclusivement en mémoire volatile (aucun WAL, SHM ou journal en clair sur disque). **Aucune récupération n’est possible sans mot de passe.**
- **Verrouillage réel et brouillons scellés.** Verrouillage manuel (`Ctrl+Shift+L`), par inactivité (10 min par défaut, configurable), verrouillage de session Windows (`Win+L`) et mise en veille. Les vues, fenêtres secondaires et références en clair sont purgées. Les brouillons (saisie rapide, pièces jointes, historique Annuler/Refaire complet) sont scellés en RAM avant verrouillage (plafond 64 Mio ; volatils en cas de coupure brutale).
- **Sauvegardes protégées authentifiées.** Manifeste intégré authentifié par `AES-256-GCM`, historique par famille de sel, rotation vérifiée, alertes explicites (`Unverified`, `RotationIncomplete`) et restauration vérifiée vers une nouvelle copie. Les anciennes sauvegardes conservent leur mot de passe d’époque.
- **Pièces jointes internes (schéma SQLite 12).** Table `STRICT` `Attachments` avec contrôle `SHA-256`, ajout, renommage, retrait, export averti et ouverture externe volontaire via un répertoire temporaire privé nettoyé au verrouillage, à la fermeture et au démarrage suivant (PDF, PNG, JPEG, WebP ; 16 Mio/pièce, 128 Mio cumulés, 4 096 max ; 256 Mio max pour le dossier protégé).
- **Échéanciers d’emprunt exacts et notes de mise à jour.** Montants exacts par échéance (`ScheduleAmountSeries` / `TermsAt`), police sans-serif harmonisée (`Segoe UI Variable Text` + secours CJK) dans `ReleaseNotesDocument`, 131 nouvelles clés dans les 15 langues et correction de la coquille `en-US` (`The original is retained.`).
- **Migration schéma 12 et préférences 8.** L’ouverture d’un dossier 0.6.0 (schéma 11) crée une copie migrée et une sauvegarde vérifiée préalable en conservant l’original bit à bit intact.

[Notes de version](docs/releases/0.7.0.md) · [Architecture de sécurité](docs/SECURITY_ARCHITECTURE.md) · [Modèle de menaces](docs/THREAT_MODEL.md) · [Stockage chiffré](docs/ENCRYPTED_STORAGE.md)

## Nouveautés de la 0.6.0 Alpha

- **15 langues hors ligne et formats régionaux indépendants.** Français, anglais, russe, allemand, espagnol, italien, portugais, polonais, biélorusse, ukrainien, néerlandais, tchèque, chinois simplifié, japonais et turc (2 877 clés par langue, 43 155 chaînes). Langue, formats de dates/nombres, devises natives et sources de change sont dissociés.
- **154 devises et 32 sources officielles.** 152 devises multi-sources, 11 714 paires théoriquement convertibles intra-fournisseur sur 11 781 et garde-fous `CurrencyHistory` sur les dates officielles d’introduction (`ZWG`, `XCG`, `SLE`, `VES`, `MRU`, `STN`, `BYN`…).
- **Tableau de bord et rapports avancés.** Patrimoine net, avoirs, dettes, revenus, dépenses, taux d’épargne, moyennes mensuelles, décomposition des effets de change, 6 graphiques WPF natifs, regroupements par tiers et mode de paiement, et action explicite pour compléter les cours manquants en mode cache seul.
- **Duplication rapide BankPerfect.** Un simple clic sur une opération ordinaire préremplit les sept champs de la barre de saisie rapide sans modifier l’originale.
- **Budgets avancés, prévisions et scénarios.** Budgets mensuels, annuels (répartition exacte Jan–Déc) et personnalisés, objectifs de revenus, alertes configurables, séparation explicite dépense brute / crédits de même catégorie / remboursements opt-in, prévisions combinées sans déduction inventée et simulateur de scénarios isolé.
- **Simulateur de crédit (`Ctrl+L`) et catégorisation automatique locale.** Échéances constantes, amortissement constant et taux nul, remboursements anticipés, génération anti-doublon des échéances futures et moteur local indépendant de la langue intégré en saisie rapide, saisie détaillée, import bancaire et application en masse atomique.
- **Migration schéma 11.** À l’ouverture d’un dossier 0.5.0 (schéma 10), Moneta crée une copie migrée et une sauvegarde vérifiée avant migration en conservant l’original intact.

[Notes de version](docs/releases/0.6.0.md) · [Budgets, emprunts et règles](docs/PLANNING_LOANS_RULES.md) · [Analyses financières](docs/FINANCIAL_ANALYTICS.md)

## Nouveautés de la 0.5.0 Alpha

- **Devises et cours.** Activez les devises utiles parmi 154 codes. Choisissez par paire une source principale et une source de secours parmi six fournisseurs officiels.
- **Imports bancaires.** Prévisualisez les relevés CSV, QIF et OFX/QFX, contrôlez les doublons et réutilisez les profils d’import.
- **Export et impression.** Exportez le registre enregistré en CSV, Excel, QIF, OFX ou PDF. Vérifiez le résultat dans l’aperçu avant impression.
- **Coordonnées bancaires et saisie.** Enregistrez, copiez ou imprimez les coordonnées structurées. L’autocomplétion ignore la casse et les accents et permet de sélectionner plusieurs fois une référence.

[Notes de version](docs/releases/0.5.0.md) · [Nouvelles captures](docs/screenshots/README.md)

## Nouveautés de l’Alpha 0.4.0

- **Interface Windows et saisie rapide modernisées.** Fenêtres arrondies, listes déroulantes et dossiers harmonisés. Le champ **Sous-catégorie** vide reste propre et discret lorsqu’aucune sous-catégorie n’est disponible, puis se réactive automatiquement avec la catégorie. Le bouton de calculatrice du montant reprend une icône vectorielle cohérente avec celle du calendrier.
- **Calculatrice modernisée.** Pavé numérique compact à quatre colonnes, symboles × ÷ − +, virgule ou point selon la langue, résultats alignés à droite, expressions longues et clavier conservés. `=` utilise la couleur d’accentuation ; **Utiliser ce résultat** n’apparaît que depuis un champ de montant.
- **Comptes et multidevise.** Propriétés des comptes, archivage et réactivation protégés. Les cours officiels s’appliquent par paire : CBR pour EUR/RUB, NBRB pour EUR/BYN et NBRB ou CBR pour RUB/BYN. Le **Total des comptes** consolide les soldes natifs avec la date réelle des cours. L’actualisation automatique au démarrage est activée par défaut ; une désactivation enregistrée est conservée.
- **Opérations avancées.** Copier, couper, coller, dupliquer et déplacer ; modifier ou remplacer un champ sur une sélection avec aperçu ; saisie multiple ; ventilation exacte en catégories et sous-catégories ; conversion en virement lié avec frais ; virements multidevises ; échéancier et modèles ; annuler et rétablir avant **Ctrl+S**.
- **Référentiels.** Une fenêtre commune gère catégories, sous-catégories, tiers et modes de paiement avec compteurs d’utilisation, fusion avec conséquences et suppression protégée.
- **Recherche, registre et rapports.** Relevé multicomptes à cases à cocher, filtres nommés enregistrés, colonnes personnalisables et sélecteur hiérarchique **Catégories des flux** filtrant tableaux, calendriers et graphiques sans modifier les soldes des comptes.
- **Outils.** Calculatrice indépendante ou intégrée, bloc-notes local, numérotation facultative des chèques par compte et historique des sauvegardes.

## Aperçu de Moneta

<p align="center">
  <img src="docs/screenshots/moneta-light.png" alt="Registre des opérations de Moneta en thème clair" width="900">
</p>
<p align="center"><sub>Le registre en thème clair, avec la saisie rapide corrigée et l’icône modernisée de la calculatrice. La capture utilise un dossier fictif de démonstration ; l’interface est en français.</sub></p>

<p align="center">
  <img src="docs/screenshots/moneta-dark.png" alt="Registre des opérations de Moneta en thème sombre" width="900">
</p>
<p align="center"><sub>Le même registre en thème sombre.</sub></p>

La [galerie de captures](docs/screenshots/README.md) présente aussi les propriétés de compte, le total multidevise, les référentiels, le relevé multicomptes, les rapports avec sélection multicatégorie, la ventilation, la recherche-remplacement et la calculatrice.

## Ce que Moneta permet de faire

### Comptes et opérations quotidiennes

Gardez plusieurs comptes dans un même dossier, saisissez recettes et dépenses, classez par catégorie et tiers, et reliez les virements entre comptes. Pointez les opérations et rapprochez un compte par rapport à un relevé en fin de période. Gérez catégories, sous-catégories, tiers et modes de paiement dans une fenêtre dédiée ; interrogez plusieurs comptes à la fois ; enregistrez des filtres nommés et personnalisez les colonnes du registre. Copiez, coupez, collez, dupliquez, modifiez ou remplacez des champs en lot, ventilez une écriture par catégories, convertissez une ligne en virement lié et programmez des opérations récurrentes.

### Plusieurs devises, une lecture claire

Gérez des comptes en **EUR**, **BYN** et **RUB**, en conservant chaque montant dans sa devise native. Les cours officiels NBRB et CBR peuvent être consultés par date et mis en cache pour un usage hors ligne. Les soldes convertis et les valeurs converties des rapports sont des estimations ; les opérations d’origine ne sont jamais réécrites. Le total des comptes additionne les contre-valeurs exactes avant un arrondi unique.

### Budgets et rapports

Fixez des budgets mensuels par compte et par catégorie, puis comparez le prévu et le réalisé. Les rapports couvrent les flux, la répartition par catégorie, les graphiques, les soldes à date, les prévisions et des instantanés figés que vous pouvez rouvrir. Le sélecteur multicatégorie filtre les flux sans modifier les soldes des comptes.

### Outils

Ouvrez **Outils → Calculatrice** (`Ctrl+Maj+C`) pour un calcul indépendant, ou utilisez le bouton de calculatrice près d’un champ de montant. Conservez vos notes locales dans **Outils → Notes** (`Ctrl+Maj+N`). Configurez une numérotation facultative des chèques par compte ; les opérations existantes ne sont jamais renumérotées.

### Sauvegardes, récupération et migration

Créez une sauvegarde manuelle avec son manifeste, activez des sauvegardes automatiques versionnées après un enregistrement ou une fois par jour, et restaurez vers un nouveau fichier après vérification. Conservez toujours la sauvegarde et son manifeste ensemble. Les sauvegardes ne sont pas chiffrées : stockez-les sur un support protégé.

### Import BankPerfect

Ouvrez les dossiers BankPerfect V5 qui relèvent du périmètre pris en charge et convertissez-les dans un nouveau fichier `.moneta`. L’original reste inchangé. La compatibilité est volontairement partielle : le périmètre actuel couvre un sous-ensemble testé de dossiers EUR enregistrés par BankPerfect 8.0.0.373, et les fichiers non pris en charge sont refusés plutôt qu’approximés. [Périmètre et limites](docs/BANKPERFECT_QUALIFICATION_10E.md).

### Mises à jour intégrées

**Aide → Rechercher les mises à jour…** affiche les notes de version signées et permet de télécharger puis d’installer une nouvelle version depuis Moneta. Vous décidez du moment de l’installation. La recherche automatique au démarrage peut être désactivée dans les options.

### Vos données restent chez vous

Moneta ne nécessite aucun compte en ligne et n’envoie pas vos dossiers financiers à un serveur. L’accès réseau se limite aux points d’accès officiels des cours et au canal de mise à jour signé. Vous pouvez travailler hors ligne ; les cours déjà mis en cache restent disponibles.

## Installation, premiers pas et mise à niveau

1. Téléchargez **[Moneta-0.5.0-win-x64.exe](https://github.com/Roman-Cuisset/Moneta/releases/download/v0.5.0/Moneta-0.5.0-win-x64.exe)** et lancez-le. L’application s’installe dans votre profil Windows avec le runtime .NET inclus.
2. Ouvrez **Moneta** depuis le menu Démarrer.
3. Pour découvrir l’application sans créer de dossier, choisissez **Fichier → Mode démonstration**. La démonstration utilise des données fictives et ne peut pas enregistrer de modifications financières.
4. Pour commencer votre propre dossier, choisissez **Fichier → Nouveau dossier**, puis **Comptes → Ajouter un compte**.
5. Appuyez sur **Ctrl+S** pour enregistrer et choisir l’emplacement du fichier `.moneta`.

Pour importer un dossier BankPerfect compatible, utilisez **Fichier → Importer → BankPerfect (.bp)…**.

L’application est disponible en français et en anglais américain ; les noms de menus ci-dessus sont ceux affichés en français.

Depuis l’Alpha 0.3.0, choisissez **Aide → Rechercher les mises à jour**, ou fermez Moneta puis lancez l’installateur officiel. Depuis l’Alpha 0.1.0, suivez d’abord le [passage manuel à la 0.2.0](docs/releases/0.2.0.md). Effectuez une sauvegarde vérifiée avant la mise à niveau.

**Schéma 10 et migration depuis la 0.4.0.** L’ouverture d’un dossier au schéma 9 crée une copie au schéma 10 après sauvegarde vérifiée et contrôle d’intégrité. Gardez l’original pour l’ouvrir dans la 0.4.0. Les préférences locales passent au schéma 6 et comprennent les devises actives, les sources de change et les profils d’import.

Le statut Authenticode de l’installateur 0.5.0 est `NotSigned`. Windows peut afficher un avertissement SmartScreen concernant un éditeur inconnu. Moneta vérifie le catalogue signé (ECDSA P-256) et l’empreinte de l’installateur. Pour une installation manuelle, comparez le fichier à la [somme SHA-256 publiée](https://github.com/Roman-Cuisset/Moneta/releases/download/v0.5.0/SHA256SUMS.txt).

## 0.5.0 Alpha

Moneta est utilisable, mais encore en Alpha. **Windows 11 x64** est la seule cible qualifiée et l’interface est disponible en **français et en anglais américain**. Certaines fonctions peuvent évoluer. L’import BankPerfect se limite au périmètre V5 pris en charge et refuse les fichiers non pris en charge. Les conversions nécessitent un cours officiel ou un cache valide, et certains montants historiques inférieurs à l’unité minimale sont refusés plutôt qu’arrondis. Les dossiers et les sauvegardes ne sont pas chiffrés, et l’installateur ne porte pas encore de signature Authenticode.

Versions prévues : imports/exports CSV, QIF et OFX, échanges avec un tableur et impression (0.5.0) ; budget annuel, rapports avancés et simulateur de crédit (0.6.0) ; protection par mot de passe et verrouillage (0.7.0) ; champs supplémentaires BankPerfect et parité avancée (0.8.0). [Feuille de route](docs/ROADMAP.md).

Essayez d’abord Moneta avec un dossier fictif, conservez des sauvegardes indépendantes et vérifiez une restauration avant de l’utiliser avec des données importantes.

## Langues

La version publique actuelle (**0.5.0 Alpha**) est disponible en **français** et en **anglais américain**. Ouvrez **Outils → Options → Langue** ou **Tools → Options → Language** pour basculer immédiatement, puis enregistrez pour retrouver votre choix au prochain démarrage.

**En préparation pour la 0.6.0 Alpha (sur `main`) :** Moneta s’étend à **15 langues embarquées hors ligne** — Français, English, Русский, Deutsch, Español, Italiano, Português, Polski, Беларуская, Українська, Nederlands, Čeština, 简体中文, 日本語 et Türkçe — avec formats régionaux dissociés et **32 fournisseurs officiels de change** couvrant les 154 devises ISO 4217. Ces nouveautés ne sont pas encore incluses dans l’installateur public 0.5.0. [Langues, formats régionaux et contribution aux traductions](docs/LOCALIZATION.md) · [Fournisseurs officiels de change](docs/OFFICIAL_RATE_PROVIDERS.md)

## Documentation et retours

- [Guide Alpha](docs/ALPHA_GUIDE.md) — installation, premiers pas, migration et récupération.
- [Documentation technique](docs/) — architecture, formats de fichiers, import BankPerfect et rapports.
- [Journal des versions](CHANGELOG.md) et [notes de version](docs/releases/0.5.0.md).
- [Signaler un problème](https://github.com/Roman-Cuisset/Moneta/issues).
- [Archive du README technique](README_ARCHIVE.md) — historique détaillé des missions et des vérifications.

Les rapports de bogues et les retours précis sont bienvenus. Ne joignez jamais de dossier financier réel ni de donnée personnelle à un ticket.

## Licence

Moneta est distribué sous [licence MIT](LICENSE). Copyright © 2026 Roman Cuisset.

Les composants tiers conservent leurs licences et notices. La notice du codec BankPerfect V5 se trouve dans [src/Moneta.BankPerfect/THIRD-PARTY-NOTICE.md](src/Moneta.BankPerfect/THIRD-PARTY-NOTICE.md) ; les autres notices accompagnent l’installateur.

Moneta est un projet indépendant inspiré de [BankPerfect](https://chelly.net/bankperfect/). Il ne s’agit pas d’une version officielle et le projet n’est ni affilié ni approuvé par BankPerfect ou son auteur.

<p align="center"><sub><a href="README.md">English</a> · <a href="https://github.com/Roman-Cuisset/Moneta/releases">Toutes les versions</a> · <a href="LICENSE">Licence MIT</a></sub></p>
