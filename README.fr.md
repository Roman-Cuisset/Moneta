<div align="center">

<p align="right"><sub><a href="README.md">English</a></sub></p>

<img src="assets/branding/moneta-128.png" width="88" height="88" alt="Logo Moneta">

# Moneta

**Vos comptes, vos dépenses, vos budgets et vos investissements — en local.**

Une application Windows gratuite et hors ligne pour gérer vos finances personnelles.<br>
Vos dossiers financiers restent des fichiers `.moneta` locaux que vous maîtrisez — aucun compte en ligne requis.

<br>

**[⬇ Télécharger Moneta 0.9.0 Beta pour Windows](https://github.com/Roman-Cuisset/Moneta/releases/download/v0.9.0/Moneta-0.9.0-win-x64.exe)**<br>
<sub>Windows 11 x64 · installateur autonome · runtime .NET 10 inclus · aucun SDK requis</sub>

<p>
  <a href="https://github.com/Roman-Cuisset/Moneta/releases/tag/v0.9.0"><img alt="Statut : Beta" src="https://img.shields.io/badge/statut-beta-0284c7?style=flat-square"></a>
  <a href="https://github.com/Roman-Cuisset/Moneta/releases"><img alt="Dernière version publique" src="https://img.shields.io/github/v/release/Roman-Cuisset/Moneta?include_prereleases&amp;label=version&amp;style=flat-square&amp;color=0e7490"></a>
  <a href="LICENSE"><img alt="Licence : MIT" src="https://img.shields.io/badge/licence-MIT-2ea44f?style=flat-square"></a>
  <img alt="Plateforme : Windows 11 x64" src="https://img.shields.io/badge/plateforme-Windows%2011%20x64-0b1f3a?style=flat-square">
  <a href="https://github.com/Roman-Cuisset/Moneta/releases"><img alt="Téléchargements des fichiers distribués sur GitHub" src="https://img.shields.io/github/downloads/Roman-Cuisset/Moneta/total?label=t%C3%A9l%C3%A9chargements&amp;style=flat-square&amp;color=475569"></a>
</p>

**[Site officiel](https://moneta-site.pages.dev)** &nbsp;·&nbsp; **[Toutes les versions](https://github.com/Roman-Cuisset/Moneta/releases)** &nbsp;·&nbsp; **[Nouveautés](docs/releases/0.9.0.md)** &nbsp;·&nbsp; **[Guide de première utilisation](docs/GUIDE-DE-PREMIERE-UTILISATION.md)** &nbsp;·&nbsp; **[Journal des versions](CHANGELOG.md)**

<sub>Le badge de téléchargements compte les fichiers distribués par GitHub pour toutes les versions, y compris les fichiers techniques — pas le nombre d’utilisateurs distincts.</sub>

<br>

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/screenshots/moneta-dark.png">
  <source media="(prefers-color-scheme: light)" srcset="docs/screenshots/moneta-light.png">
  <img src="docs/screenshots/moneta-light.png" width="900" alt="Registre des opérations Moneta affichant un dossier fictif de démonstration">
</picture>

<sub>Le registre s’adapte automatiquement aux thèmes clair et sombre de GitHub. Données fictives de démonstration (interface en français).</sub>

</div>

<br>

> Un logiciel de finances personnelles ne devrait exiger ni compte dans le nuage, ni abonnement, ni l’envoi de votre historique bancaire à un tiers.
>
> **Moneta** réunit comptabilité quotidienne, soldes multidevises, budgets, investissements et sauvegardes locales chiffrées dans une application Windows native.

<br>

## Fonctionnalités principales

| Domaine | Ce que Moneta vous apporte |
| --- | --- |
| **Comptes et opérations** | Plusieurs comptes dans un même dossier, saisie rapide avec calculatrice et modèles de tiers (`F10`), virements liés, rapprochement bancaire, ventilations exactes, échéancier récurrent, édition/remplacement groupé, champs supplémentaires (`F3`), formules décimales, vue compacte/détaillée (`F4`) et Annuler/Refaire avant `Ctrl+S`. |
| **Plusieurs devises et cours officiels** | **154 devises ISO 4217** et **32 fournisseurs officiels de change** vérifiés (conversion strictement intra-fournisseur, jamais chaînée). Les cours sont mis en cache pour un usage hors ligne, et les virements acceptent un taux manuel explicite avec aperçu du taux inverse. Les montants d’origine ne sont jamais réécrits. |
| **Budgets, rapports et graphiques** | Budgets mensuels, annuels et personnalisés avec objectifs de revenus et alertes ; flux et répartitions par catégorie ; prévisions et scénarios isolés ; simulateur de crédit (`Ctrl+L`) ; tableau de bord patrimoine ; **6 graphiques WPF natifs**, modèles de graphiques nommés (dossiers ordinaires), aperçu avant impression et export PDF. |
| **Investissements et portefeuilles** | Plusieurs portefeuilles par dossier avec **7 types d’instruments**, achats, ventes, dividendes, frais, apports/retraits, fractionnements et transferts même devise. **FIFO** et **coût moyen pondéré**, règlement bancaire lié sans double comptage, cotations manuelles ou import CSV avec aperçu, et valorisation historique. |
| **Import et export** | Prévisualisation des relevés bancaires (**CSV, QIF, OFX/QFX**) avec contrôle des doublons et profils réutilisables. Export du registre, des rapports et des investissements en **CSV, XLSX, QIF, OFX ou PDF**. Import **BankPerfect V5** partiel pour le périmètre EUR pris en charge (l’original reste intact). |
| **Chiffrement local facultatif** | Protection des dossiers à la création ou sur une copie via **`MONETASE v1`** (`AES-256-GCM`, `PBKDF2-HMAC-SHA-256` 1 200 000 itérations, `HKDF-SHA-256`). SQLite fonctionne exclusivement en mémoire vive lorsqu’un dossier est protégé (aucun WAL/SHM en clair sur disque). Verrouillage manuel, par inactivité, `Win+L` et mise en veille avec brouillons scellés en mémoire (`MONETADR v2`). **Aucune récupération de mot de passe.** |
| **Sauvegardes et récupération** | Sauvegardes manuelles et automatiques versionnées avec manifeste d’intégrité (manifeste `AES-256-GCM` authentifié pour les dossiers protégés). La restauration crée toujours une nouvelle copie vérifiée. Les migrations de schéma produisent une copie distincte en préservant l’original bit à bit. |
| **Local et hors ligne** | Aucun compte en ligne, aucune synchronisation cloud, aucune télémétrie. L’accès réseau se limite aux sources officielles de change et au canal de mise à jour signé. Tout fonctionne hors ligne grâce aux cours en cache. |
| **15 langues hors ligne** | **Français, English, Русский, Deutsch, Español, Italiano, Português, Polski, Беларуская, Українська, Nederlands, Čeština, 简体中文, 日本語, Türkçe** — 3 164 clés par langue (47 460 chaînes), embarquées, avec formats régionaux de nombres et de dates indépendants. |

<br>

## Aperçu visuel

<table>
  <tr>
    <td width="50%" align="center">
      <img src="docs/screenshots/moneta-reports.png" alt="Fenêtre des rapports et graphiques Moneta avec données fictives"><br>
      <sub>Rapports, budgets et graphiques</sub>
    </td>
    <td width="50%" align="center">
      <img src="docs/screenshots/moneta-totals.png" alt="Fenêtre du solde net multidevise Moneta avec données fictives"><br>
      <sub>Total multidevise des comptes</sub>
    </td>
  </tr>
  <tr>
    <td width="50%" align="center">
      <img src="docs/screenshots/currencies-fr.png" alt="Sélecteur des devises actives Moneta en français"><br>
      <sub>Sélecteur des devises actives (154 codes)</sub>
    </td>
    <td width="50%" align="center">
      <img src="docs/screenshots/statement-import-fr.png" alt="Aperçu d’import de relevé bancaire Moneta en français"><br>
      <sub>Aperçu d’import de relevé bancaire</sub>
    </td>
  </tr>
</table>

<p align="center"><sub>Toutes les captures utilisent des données fictives. Consultez la <a href="docs/screenshots/README.md">galerie complète</a> pour d’autres vues (calculatrice, ventilation, référentiels, recherche, aperçu avant impression).</sub></p>

<br>

## Démarrage rapide

**Plateforme cible :** Windows 11 x64.

1. **Téléchargez** **[Moneta-0.9.0-win-x64.exe](https://github.com/Roman-Cuisset/Moneta/releases/download/v0.9.0/Moneta-0.9.0-win-x64.exe)** depuis la [release v0.9.0](https://github.com/Roman-Cuisset/Moneta/releases/tag/v0.9.0).
2. **Vérifiez l’empreinte** à l’aide du fichier [SHA256SUMS.txt](https://github.com/Roman-Cuisset/Moneta/releases/download/v0.9.0/SHA256SUMS.txt) publié :
   ```powershell
   Get-FileHash -Algorithm SHA256 -LiteralPath '.\Moneta-0.9.0-win-x64.exe'
   ```
   Empreinte SHA-256 attendue : `2fd40fc6f3d76be4caa415d423e2c45abaae18db65e6b7d525602214ed89f37d`
3. **Installez et lancez.** Exécutez l’installateur (installation dans votre profil Windows `%LOCALAPPDATA%\Programs\Moneta`, runtime .NET 10 inclus), puis ouvrez **Moneta** depuis le menu Démarrer.
4. **Découvrez sans risque (Mode démonstration).** Choisissez **Fichier → Mode démonstration** pour explorer des données fictives sans enregistrer de modifications.
5. **Créez votre dossier.** Choisissez **Fichier → Nouveau dossier**, ajoutez un compte via **Comptes → Ajouter un compte**, puis enregistrez avec **`Ctrl+S`**.

Pour un accompagnement complet, consultez le [Guide de première utilisation](docs/GUIDE-DE-PREMIERE-UTILISATION.md).

> [!IMPORTANT]
> **Mise à niveau depuis Moneta 0.7.1 Alpha :** fermez Moneta 0.7.1, téléchargez et exécutez manuellement **`Moneta-0.9.0-win-x64.exe`** une seule fois (après vérification du SHA-256 ci-dessus), **sans désinstaller votre version actuelle**. Vos dossiers `.moneta` et vos préférences sont conservés, et les mises à jour suivantes pourront à nouveau utiliser le canal intégré.

> [!WARNING]
> **SmartScreen et signature de l’installateur.** L’installateur 0.9.0 Beta n’est actuellement **pas signé Authenticode** (`NotSigned`). Windows SmartScreen peut afficher un avertissement concernant un éditeur inconnu. Ne désactivez **jamais** SmartScreen ni Microsoft Defender : vérifiez l’empreinte SHA-256 ci-dessus avant toute installation manuelle. Le canal intégré (**Aide → Rechercher les mises à jour…**) vérifie la signature **ECDSA P-256** du catalogue (`moneta-update.json`) et l’empreinte de l’installateur.

> [!NOTE]
> **Statut Beta et limites importantes.** Moneta **0.9.0 Beta** est une préversion publique — il ne s’agit pas encore d’une version 1.0.0 Stable. Testez-la d’abord avec un dossier fictif et conservez des sauvegardes indépendantes.
> - **Aucune récupération de mot de passe :** l’oubli de la phrase de passe d’un dossier protégé ou d’une sauvegarde chiffrée entraîne une perte définitive d’accès.
> - **Limites de capacité v1 :** dossier protégé de 256 Mio, 16 Mio par pièce jointe, 128 Mio cumulés, 4 096 pièces max, brouillons scellés en mémoire de 64 Mio.
> - **Absence de certification externe :** le chiffrement repose sur les primitives standard .NET et des tests automatisés, sans audit cryptographique tiers indépendant.
> - **Import BankPerfect partiel :** couvre un sous-ensemble qualifié de fichiers EUR BankPerfect V5 (8.0.0.373) ; les fichiers non pris en charge sont refusés plutôt qu’approximés.
> - **Migration de schéma (0.7.x → 0.9.0) :** l’ouverture d’un dossier schéma 12/13 crée une **copie migrée au schéma 14** avec sauvegarde préalable vérifiée en conservant l’original intact bit à bit. Les dossiers 0.8.0–0.8.2 s’ouvrent directement sans migration.
> - **Prévu avant la 1.0.0 Stable (M58–M60) :** migration transparente sur place avec rétention vérifiée 30 jours et schéma 15, installateur multilingue, relecture native des 13 langues restantes, qualification accessibilité/lecteur d’écran/multi-DPI/8 Gio RAM et essais RC.

<br>

## Aperçu technique

```mermaid
flowchart LR
    UI["Interface WPF (15 langues)"] --> Domain["Moteur décimal exact et règles"]
    Domain --> FX["Taux de change (32 sources officielles)"]
    Domain --> Storage["SQLite schéma 14"]
    Storage --> Plain[".moneta ordinaire + WAL/Manifeste"]
    Storage --> Enc["MONETASE v1 protégé (SQLite mémoire + AES-256-GCM)"]
    UI --> Update["Mises à jour signées ECDSA P-256"]
```

<details>
<summary><b>Détails d’architecture et de sécurité</b></summary>

<br>

- **Exécution et interface :** C# / .NET 10, application WPF native (sans Electron ni enveloppe WebView).
- **Base locale :** SQLite **schéma 14** (tables `STRICT` le cas échéant, pièces jointes internes vérifiées par `SHA-256`, portefeuilles d’investissement, champs supplémentaires). Les fichiers `-wal`/`-shm` actifs reçoivent l’attribut Windows `Hidden` lorsque les droits le permettent ; les marqueurs `.lock` vides sont supprimés à la fermeture (compatibilité des marqueurs non vides et repli ACL préservés).
- **Arithmétique financière exacte :** montants stockés en unités mineures entières natives et calculés avec des opérandes décimaux exacts et des règles d’arrondi explicites (sans dérive en virgule flottante).
- **Chiffrement facultatif (`MONETASE v1`) :** `AES-256-GCM` (tag 16 octets), `PBKDF2-HMAC-SHA-256` (1 200 000 itérations, sel 32 octets) et `HKDF-SHA-256` avec clés et nonces renouvelés à chaque écriture. Lorsqu’il est protégé, SQLite tourne strictement en mémoire volatile (aucun WAL, SHM ou journal en clair sur disque). Les brouillons scellés utilisent le format binaire **`MONETADR v2`** (plafond 64 Mio ; volatils en cas de coupure brutale).
- **Taux de change :** 32 fournisseurs officiels vérifiés (banques centrales et institutions), conversion croisée intra-fournisseur uniquement (aucun chaînage entre sources ou dates), garde-fous `CurrencyHistory` sur les dates officielles d’introduction ISO 4217.
- **Sauvegardes et écritures atomiques :** sauvegardes versionnées avec `.manifest.json` (ordinaire) ou manifeste intégré authentifié `AES-256-GCM` (protégé). Remplacement atomique des exports via `File.Move(overwrite: true)` dans le même répertoire.
- **Mises à jour signées :** le module intégré vérifie une signature ECDSA P-256 sur `moneta-update.json` et l’empreinte SHA-256 de l’installateur avant de lancer `Moneta.UpdateHost.exe` après confirmation.

</details>

<br>

## Documentation et versions

| Thème | Ressources |
| --- | --- |
| **Versions et historique** | [Notes de version 0.9.0 Beta](docs/releases/0.9.0.md) · [Toutes les versions](https://github.com/Roman-Cuisset/Moneta/releases) · [CHANGELOG.md](CHANGELOG.md) · [Archive README](README_ARCHIVE.md) |
| **Premiers pas** | [Guide de première utilisation](docs/GUIDE-DE-PREMIERE-UTILISATION.md) · [Guide Alpha](docs/ALPHA_GUIDE.md) · [Feuille de route](docs/ROADMAP.md) |
| **Fonctionnalités** | [Investissements](docs/INVESTMENTS.md) · [Champs supplémentaires](docs/ADDITIONAL_FIELDS.md) · [Taux de change manuels](docs/MANUAL_EXCHANGE_RATES.md) · [Budgets, emprunts et règles](docs/PLANNING_LOANS_RULES.md) · [Analyses financières](docs/FINANCIAL_ANALYTICS.md) |
| **Imports, exports et recherche** | [Relevés bancaires](docs/BANK_STATEMENT_IMPORT.md) · [Exports et impression](docs/EXPORTS_AND_PRINTING.md) · [Recherche et filtres](docs/SEARCH_AND_FILTERS.md) · [Périmètre BankPerfect](docs/BANKPERFECT_QUALIFICATION_10E.md) |
| **Sécurité et architecture** | [Architecture de sécurité](docs/SECURITY_ARCHITECTURE.md) · [Modèle de menaces](docs/THREAT_MODEL.md) · [Stockage chiffré](docs/ENCRYPTED_STORAGE.md) · [Sauvegardes automatiques](docs/AUTOMATIC_BACKUPS.md) · [Architecture](docs/ARCHITECTURE.md) · [Formats de fichiers](docs/FILE_FORMATS.md) |
| **Langues et cours** | [Localisation (15 langues)](docs/LOCALIZATION.md) · [Fournisseurs officiels (32)](docs/OFFICIAL_RATE_PROVIDERS.md) |

<br>

## Projet, licence et retours

Moneta est un projet libre indépendant inspiré de [BankPerfect](https://chelly.net/bankperfect/). Il ne s’agit pas d’une version officielle et le projet n’est ni affilié ni approuvé par BankPerfect ou son auteur.

- **Licence :** [licence MIT](LICENSE) — Copyright (c) 2026–2027 Roman Cuisset.
- **Composants tiers :** les composants tiers conservent leurs propres licences et notices. La notice du codec BankPerfect V5 figure dans [src/Moneta.BankPerfect/THIRD-PARTY-NOTICE.md](src/Moneta.BankPerfect/THIRD-PARTY-NOTICE.md) ; les autres notices accompagnent l’installateur.
- **Bogues et retours :** [ouvrir un ticket](https://github.com/Roman-Cuisset/Moneta/issues). **Ne joignez jamais de dossier financier réel ni de donnée personnelle à un ticket.**

<br>

<div align="center">
<sub><a href="README.md">English</a> · <a href="https://moneta-site.pages.dev">Site officiel</a> · <a href="https://github.com/Roman-Cuisset/Moneta/releases">Versions</a> · <a href="CHANGELOG.md">Journal des versions</a> · <a href="LICENSE">Licence MIT</a></sub>
</div>
