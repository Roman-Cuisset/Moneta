# Fidélité fonctionnelle à BankPerfect

**Mission 58 (préparation 1.0.0 Stable — version publique inchangée : `0.9.0 Beta`).** Schéma SQLite **15** consolidé (`BackupFamilyId`, `Transfers.declared_rate`, index `Attachments_Transaction`), migration atomique sur place en 12 étapes, politique de rétention avant migration 30 jours + nouvelle sauvegarde vérifiée, récupération déterministe après interruption, regroupement d’actions inter-lots avec soulte compensatoire, 15 langues × 3 281 clés. [Pérennité et récupération](FORMAT_DURABILITY_AND_RECOVERY.md) · [Rapport M58](MISSION_58_REPORT.md)

**0.9.0 Beta (M57).** Transition Alpha → Beta intégrant performances/mémoire protégée (M54), ergonomie/thème sombre/localisation 15 langues × 3 164 clés (M55) et durcissement des mises à jour `1.0.0 Stable`, CI et qualification automatisée (M56), sans changement du schéma SQLite 14. [Notes de version](releases/0.9.0.md) · [Rapport M54](MISSION_54_REPORT.md) · [Rapport M55](MISSION_55_REPORT.md) · [Rapport M56](MISSION_56_REPORT.md)

**0.8.2 Alpha publiée (M53).** Consolidation de 33 constats d’intégrité, de concurrence, de confidentialité et d’exactitude financière (M51–M52) issus de l’audit indépendant M50, sans changement du schéma SQLite 14. [Release v0.8.2](https://github.com/Roman-Cuisset/Moneta/releases/tag/v0.8.2) · [Notes de version](releases/0.8.2.md) · [Rapport M51](MISSION_51_REPORT.md) · [Rapport M52](MISSION_52_REPORT.md) · [Rapport M53](MISSION_53_REPORT.md)

**0.8.1 Alpha publique.** Durcissement de `Moneta.UpdateHost` et garde-fou de packaging (M49B). [Notes de version](releases/0.8.1.md) · [Rapport M49B](MISSION_49B_REPORT.md)

**0.8.0 Alpha publiée (missions 46 à 49).** Moneta utilise le schéma SQLite 14, avec champs supplémentaires typés, calculs décimaux, chargement F10, gestion avancée des catégories, portefeuilles d’investissement (FIFO et coût moyen pondéré, cotations manuelles/CSV, valorisation historique, patrimoine) et taux manuel propre à un virement. Le registre affiche au choix les montants signés ou séparés et le solde natif. La recherche avancée filtre et trie les champs Extra sur le registre enregistré. Les modèles et l’impression/PDF des graphiques sont décrits dans le guide. Les formats V5 et texte natif BankPerfect conservent les limites décrites dans les rapports. [Guide des champs](ADDITIONAL_FIELDS.md) · [Guide des investissements](INVESTMENTS.md) · [Rapport M49](MISSION_49_REPORT.md)

**0.7.1 Alpha publique.** Correctifs de fiabilité (`Save`/`Lock`, brouillons binaires v2 `MONETADR`, conservation des 7 fenêtres modales financières `IRecoverableModal`, 7 messages localisés dans les 15 langues). [Version 0.7.1](releases/0.7.1.md) · [Guide de première utilisation](GUIDE-DE-PREMIERE-UTILISATION.md) · [Rapport M45](MISSION_45_REPORT.md) · [Imports](BANK_STATEMENT_IMPORT.md) · [Exports](EXPORTS_AND_PRINTING.md)

### Développement 0.7.0

| Capacité | État à la fin des fondations M42 | À intégrer et qualifier |
|---|---|---|
| Mot de passe et protection locale facultative | Création, ouverture, changement et transformations sur copie dans les services | Intégré en M43 (`NewDocumentWindow`, `PasswordDialog`, `SecurityCenterWindow`, `MonetaFile.Identify`) ; audit indépendant et qualification finale en M44 |
| Sauvegardes protégées | Manifeste authentifié, vérification, cadence, rotation par génération de clé et restauration | Intégré en M43 (`MainWindow.Backups.cs`, `BackupHistoryWindow`, `Unverified` / `RotationIncomplete`) |
| Verrouillage | Session, minuteur, annulation, fermeture et brouillon chiffré en RAM | Intégré en M43 (`ProtectedSession`, `WindowsSessionWatcher`, `ApplyLockedVisualState`, `DraftSnapshot` v1 avec Undo/Redo) |
| Pièces jointes | BLOB internes au schéma 12, références, empreintes et mutations transactionnelles | Intégré en M43 (`AttachmentsWindow`, `TransactionWindow`, renommage, export averti, temporaire privé nettoyé) |

Aucune équivalence du format protégé avec BankPerfect n’est revendiquée. [Contrats M43](MISSION_43_HANDOFF.md) · [Limites](THREAT_MODEL.md)

L’Alpha 0.4.0 livre l’interface Windows modernisée, la saisie rapide et la calculatrice harmonisées, les comptes et le total multidevise, les opérations avancées (copier/coller, modification et remplacement groupés, ventilation, conversion en virement, échéances), les référentiels protégés, le relevé multicomptes, les filtres enregistrés, les colonnes personnalisables, la sélection multicatégorie des rapports et graphiques, le bloc-notes, la numérotation des chèques et le schéma SQLite 9. [Notes de version](releases/0.4.0.md) · [Transmission 34](MISSION_34_HANDOFF.md)

**Limites après la mission 36.** La protection par mot de passe et le verrouillage restent prévus pour la 0.7.0. Les champs supplémentaires BankPerfect par opération restent hors périmètre et l’import V5 refuse les Extra non qualifiés. Les filtres enregistrés, sélections de catégories, colonnes et numérotation des chèques sont des préférences locales hors du fichier `.moneta`.

## Portée et légende

La mission 30 requalifie la saisie rapide, la modification détaillée, les comptes, la pagination, les brouillons et les totaux de Moneta. La saisie rapide déduit son libellé du tiers ou d’un texte par défaut localisé. Le formulaire détaillé conserve un libellé indépendant. Les règles et les variantes V5 qualifiées restent celles de la matrice d’import. [Interface](VISUAL_IDENTITY.md#finitions--mission-30) · [Périmètre BankPerfect](BANKPERFECT_COMPATIBILITY_MATRIX.md)

La mission 10E ajoute des preuves de reprise, de concurrence et de charge pour l’import EUR V5 qualifié. Les états de pointage et les dates source sont documentés avec les variantes BP8, le registre Moneta et la provenance de l’import. [Qualification avancée](BANKPERFECT_QUALIFICATION_10E.md)

Les cours officiels NBRB/CBR, l’historique hors ligne, le convertisseur indicatif et l’estimation du solde sélectionné sont en service depuis la mission 8. La matrice indique pour chaque commande les preuves BankPerfect et l’état dans Moneta.

La mission 15 ajoute le **Convertisseur historique** dans Outils, la valorisation d’une écriture à sa date et celle d’un solde à date. Le fournisseur, la date d’effet, les nominaux et le chemin sont affichés puis conservés dans une preuve exportable. Ce contrat est propre à Moneta. [Moteur historique](HISTORICAL_FX_ENGINE.md)

**Qualification mission 9 :** fonctionnalités et conventions financières conservées ; corrections des onglets clairs, de la petite hauteur du rapprochement et des noms UI Automation. Vérification contrôlée de huit surfaces en deux thèmes/quatre DPI WPF, sans prétendre à quatre configurations matérielles ni à une qualification complète par lecteur d'écran. [Preuves et limites](PERFORMANCE_AUDIT.md). Cette consolidation ne clôt aucune ligne de parité encore absente et ne démontre pas le format natif `.bp`.

**Missions 10A et 10B.** Quatre fixtures produites par BP8 8.0.0.373 et comparées au lecteur Rust BankPerfect 9.13.0 MIT figé à `990f5c7f712dab07c7fefc2921cbf60beee7f6b1` et au lecteur C# diagnostique. Celui-ci conserve les UID, dates, liens et montants sources, dont **0,0001 EUR** non représentable dans la cible. La qualification concerne la lecture de ce corpus. [Recherche](BANKPERFECT_FORMAT_RESEARCH.md) · [Mapping](BANKPERFECT_MAPPING.md) · [Matrice](BANKPERFECT_COMPATIBILITY_MATRIX.md) · [Vérités terrain](BANKPERFECT_FIXTURES.md)

**Mission 10C.** Le parcours natif V5 qualifié permet de créer un dossier Moneta séparé, avec aperçu, veto sur les anomalies bloquantes, provenance intégrée et vérification de sauvegarde/restauration. [Périmètre](BANKPERFECT_COMPATIBILITY_MATRIX.md#périmètre-de-conversion-10c)

**Mission 10D.** La conversion EUR est qualifiée sur une ouverture négative, une date de pointage saisie avant la date comptable et des virements distincts de même montant le même jour. L’audit local lie chaque jambe à son mouvement et à son compte cible. La valorisation des budgets et rapports par cours historiques fait l’objet d’une proposition. [Qualification 10D](BANKPERFECT_COMPATIBILITY_MATRIX.md#extension-qualifiée-en-mission-10d) · [Règles de valorisation proposées](HISTORICAL_FX_VALUATION.md)


- **Vérifié — local** : présence ou déclaration dans les fichiers lisibles de la référence ; ne prouve pas le bon fonctionnement à l'exécution.
- **Vérifié — manuel** : comportement ou chemin explicitement décrit par le manuel officiel ; présence exacte dans l'installation locale encore à confirmer visuellement.
- **À confirmer** : contradiction, absence de preuve ou détail uniquement observable en fonctionnement.
- **À développer** : statut de réalisation dans Moneta, distinct du statut de la preuve BankPerfect.

Les libellés documentaires restent normalisés. La capture privée fournie en mission 4 confirme l'ordre principal **Fichier | Édition | Affichage | Comptes | Opérations | Outils | Plugins | Internet | ?**, pas l'ordre des commandes dans les menus fermés ni leurs séparateurs. Les `Index` INI ne suffisent toujours pas à reconstruire les inconnus.

L'inventaire exhaustif des fichiers et familles d'extensions figure dans [BANKPERFECT_AUDIT.md](BANKPERFECT_AUDIT.md). Les références M01–M18 ci-dessous désignent les pages officielles consultées, recensées en fin de document.

**Décisions utilisateur acquises :** format natif `.moneta` sur SQLite, code indépendant, C#/.NET 10 LTS/WPF/MVVM léger et ressources graphiques **toutes créées spécialement pour Moneta**. La compatibilité concerne les fonctions et les repères, pas la réutilisation de logos/icônes. Le logo Moneta C est livré dans la version 0.2.0.

La [cartographie des commandes](UI_MENU_MAP.md) détaille fonction, fenêtre, contexte clavier, priorité et état documentaire ; l'[inventaire des écrans](UI_SCREEN_INVENTORY.md) définit les preuves visuelles encore nécessaires. La [stratégie d'importation](BANKPERFECT_IMPORT_STRATEGY.md) confronte les données à reprendre aux domaines de cette matrice ; [FILE_FORMATS.md](FILE_FORMATS.md) définit le cycle de vie `.moneta` et [VISUAL_IDENTITY.md](VISUAL_IDENTITY.md) les interdictions graphiques.

## État de Moneta 0.2.0 au 29 novembre 2026

Les états de réalisation ci-dessous ont été revus à partir des commandes WPF et de leurs traitements dans les projets Core, Infrastructure et Updates. Les conventions, campagnes d’essai et références BankPerfect des missions précédentes restent consignées dans leurs sections. Les jalons de développement figurent dans la [feuille de route vers la v1.0.0](ROADMAP.md).

**Interface.** Depuis la 0.3.0, la barre de titre, les boutons système et les dialogues utilisent le style Moneta, avec coins arrondis et bandes noires supprimées. La 0.4.0 harmonise le champ Sous-catégorie, le bouton de calculatrice, la fenêtre de calculatrice et les sélecteurs multiples à cases à cocher. [Notes de version](releases/0.4.0.md)

**Branche de développement — mission 26.** Moneta ajoute sa barre de titre et ses boutons de fenêtre. La saisie rapide garde ses champs éditables et ouvre ses listes et le calendrier vers le haut. La date reste saisissable au clavier et le formulaire détaillé utilise le même calendrier. Le registre inverse l’ordre global par date d’opération avant la pagination et mémorise le sens. F11 bascule l’affichage vers les dates de pointage. Les indicateurs visuels NP/P/R et les flèches des virements complètent les libellés, les gestes et les liens existants. [Cartographie des commandes](UI_MENU_MAP.md)

**Branche de développement — mission 26B.** **Totaux** ouvre l’année civile courante avec les douze mois et leur cumul. Les périodes mensuelle, trimestrielle, annuelle et personnalisée, la répartition détaillée et les rapports figés restent accessibles. La suppression par sélection du registre applique Ctrl+S à l’ensemble du lot, avec les deux jambes et les frais des virements concernés. Une écriture protégée bloque tout le lot. [Budgets et rapports](BUDGETS_AND_REPORTS.md) · [Commandes de sélection](UI_MENU_MAP.md)

**Branche de développement — mission 27.** Les confirmations, alertes et résultats adoptent les dialogues Moneta. Les choix explicites de sauvegarde, d’abandon ou d’annulation conservent leurs effets. L’offre de mise à jour affiche les deux versions et demande une confirmation après la vérification du téléchargement. [Commandes et clavier](UI_MENU_MAP.md)

**Protection des données.** Les sauvegardes versionnées et la restauration vérifiée sont disponibles. Le verrouillage du dossier est présenté par une commande désactivée. La protection renforcée reste au programme de la 0.7.0.

**Import BankPerfect V5.** Un courriel a été adressé à Fabio Chelly le **24 novembre 2026** au sujet des fichiers V5. La réponse reste attendue. Le périmètre EUR qualifié et les refus documentés restent la référence pour la 0.2.0. La consolidation relève de la 0.8.0. [Matrice de compatibilité](BANKPERFECT_COMPATIBILITY_MATRIX.md)

## Correspondance fonctionnelle

| Fonction BankPerfect | Emplacement connu / preuve | État de la preuve | Cible Moneta | Réalisation |
|---|---|---|---|---|
| Fichier regroupant plusieurs comptes, plusieurs fichiers possibles | M02 ; fichier `.bp` | Vérifié — manuel | Un dossier financier indépendant **`.moneta` SQLite** avec plusieurs comptes ; conserver la logique ouvrir/enregistrer | Réalisé. Le schéma 15 conserve les comptes, opérations, rapprochements, virements (avec taux déclaré optionnel), programmations, budgets, rapports figés, champs supplémentaires, pièces jointes indexées, portefeuilles et `BackupFamilyId`. |
| Nouveau fichier, solde initial | M02 : Comptes > Créer un nouveau fichier de comptes | Vérifié — manuel ; emplacement local à confirmer | Même commande et parcours | Partiel : nouveau dossier vierge nommé, solde initial par compte ajouté ; pas de solde initial global au dialogue de création |
| Ouvrir, enregistrer, enregistrer sous, imprimer | M02, M18 ; Fichier pour ouvrir/enregistrer ; détails des autres chemins à relever | Vérifié — manuel ; arborescence partielle | Mêmes gestes et raccourcis ; **Fichier > Ouvrir** ouvre `.moneta` ou propose la conversion d'un `.bp` ; aucun enregistrement vers `.bp` | Dossiers Moneta, conversion V5 compatible, aperçu et impression des relevés, rapports et graphiques. |
| Gestion et changement de compte | M02 | Le manuel documente la gestion dans Comptes, Ctrl+G et le sélecteur en haut à gauche | Ajouter, modifier, archiver, réactiver et réordonner | Missions 11 et 28. Création, propriétés descriptives, réorganisation, archivage, réactivation et suppression protégée. La branche de développement permet la correction du solde initial sous conditions et le changement de devise des comptes vierges éligibles. [Règles Moneta](ACCOUNT_MANAGEMENT.md) |
| Informations bancaires, monnaie du compte, RIB | M02 et `Scripts/Rib/rib.ini:2-6` | Vérifié par le manuel et la déclaration locale | Banque, référence et titulaire facultatifs | Propriétés livrées en mission 11. Le contrôle et l’impression de RIB restent à développer |
| Mot de passe d'un fichier | M02 : Comptes > Mot de passe | Vérifié — manuel ; protection cryptographique inconnue | Protection propre au format Moneta | Protection optionnelle du dossier et verrouillage livrés. [Architecture de sécurité](SECURITY_ARCHITECTURE.md) |
| Agencement principal | M01 et capture privée mission 4 : menus, outils, informations à gauche, filtres, tableau, saisie, état | Vérifié — manuel et disposition visible ; sous-menus non observés | Mêmes repères, identité moderne originale | Recherche rapide au-dessus du registre, filtres détaillés dans une fenêtre de consultation |
| Saisie intégrée ou fenêtre séparée | M03, M17 | Vérifié — manuel | Deux modes et navigation clavier | Réalisé. Dialogue détaillé et saisie rapide intégrée en 0.2.0. Depuis la mission 28, la saisie rapide renseigne le libellé à partir du tiers ou d’un texte neutre localisé. Le formulaire détaillé conserve le libellé modifiable. Ctrl+S enregistre les brouillons. |
| Opération : date, mode, tiers, détail, catégorie, montant | M03 ; champs visibles sur capture privée mission 4 | Vérifié — manuel et présentation | Saisie, modification, suppression explicites et calcul exact | Réalisé pour recettes/dépenses simples, notes/sous-catégories, UUID/révision et solde exact ; suppression logique confirmée, commit Ctrl+S |
| Modes de paiement natifs et personnalisés | M03 : Comptes > Modes de paiements | Vérifié — manuel | Sens débiteur/créditeur et modes personnalisés | Mission 33B : interface de gestion (création, renommage, fusion, suppression protégée, usages) sur le catalogue Moneta ; pas de modes natifs non supprimables distincts, sens toujours explicite à la saisie |
| Numérotation des chèques | M03 : numéro dans le détail, progression lors d'une nouvelle saisie | Vérifié — manuel | Reprendre le parcours, stockage structuré sans perdre le détail importé | Mission 33B : proposition facultative `n° N` par compte et mode configuré, premier numéro libre à partir du numéro de départ, doublons refusés, historique jamais renuméroté. Préférence locale au poste ; pas de reprise automatique des préfixes importés |
| Calculatrice dans le montant | M03 : expressions et priorité multiplication/division | Vérifié — manuel | Analyse arithmétique sûre en décimal, sans exécution de code | Mission 33B : analyseur décimal sûr (+ − × ÷, parenthèses, signes, pourcentage x/100), bouton dédié aux montants de saisie détaillée et rapide ; autres champs acceptent directement une expression. Aucun arrondi implicite au-delà de la précision de la devise |
| Auto-complétion et chargement d'un tiers | M03, M11 : Opérations > Charger un tiers | Vérifié — manuel | Réutiliser les modèles de tiers et l'historique selon le comportement à relever | Suggestions en saisie rapide et chargement F10 d’un modèle Moneta. L’import sémantique des modèles natifs V5 reste ouvert. |
| Pointage et rapprochement | M03 : contexte, dernière colonne, P/Espace et cycle NP/P/R ; [plugin public Rapprocher](https://chelly.net/bankperfect/wiki/Rapprocher.html), non attesté installé localement | Vérifié — manuel/public ; détails locaux à confirmer | Trois états distincts et relevé contrôlé, solde pointé explicite | Réalisé : NP/P individuel/multiple, totaux natifs, relevé/écart/invariants, R protégées, réouverture avec motif/historique. Écart MON : pas de cycle manuel vers/hors R ; pas de Magic/pause |
| Date de pointage | M09 : Opérations > Date de pointage ; Affichage pour la bascule, Ctrl+Maj+P/F11 | Vérifié — manuel | Date métier distincte, inconnue préservée | Réalisé : date de vérification P modifiable, première colonne basculable ; dates inconnues héritées non fabriquées et nouveaux pointages futurs refusés |
| Annuler/refaire | M17, M18 ; emplacement natif exact non établi | Vérifié — manuel pour les commandes | Annulation contrôlée, compatible avec persistance et historique de corrections | Mission 29. Édition, barre d’outils et Ctrl+Z/Ctrl+Y rejouent les actions validées dans le brouillon courant. [Périmètre Moneta](UNDO_REDO.md) |
| Copier/coller ou déplacer des lignes entre comptes | M05 : Édition > Copier/Coller | Vérifié — manuel | Préserver devises, références et invariants ; règles de déplacement à confirmer | 33A. Copier, couper, coller et dupliquer en interne. Déplacement des lignes NP entre comptes de même devise. |
| Saisie multiple | `Scripts/MultipleInput/multiple_input.ini:2-7` : Opérations | Vérifié — local | Saisie en série fidèle | 33A. F2 ouvre une série avec aperçu final et validation en bloc. |
| Modification groupée | M05 ; `Scripts/ModifyGroup/modifygroup.ini:2-8` : Opérations + contexte | Vérifié — manuel et local | Modification prévisualisée d'une sélection | 33A. Ctrl+M sur la sélection visible, un champ descriptif à la fois. |
| Remplacer du texte | M05 : Opérations > Remplacer ; `Scripts/Replace/search_replace.ini:2-7` : Édition | **À confirmer — chemins contradictoires** | Ne pas choisir le menu définitif sans capture locale | 33A. Ctrl+R dans le registre, menu Opérations et contexte. Aperçu littéral avant application. |
| Ventilation par catégories | M15 ; `Scripts/Ventilate/ventilate.ini:2-6` : Opérations + contexte | Vérifié — manuel et local ; détails de regroupement à confirmer | Ventilation équilibrée, total inchangé ; vue fidèle malgré modèle interne plus sûr | 33A. F6, deux à cent parts sur catégories existantes, reste exact, recherche et rapports. |
| Virement entre comptes et navigation entre ses lignes | M03 ; `Scripts/Transfer/transfer.ini:2-9` : Opérations + barre d'outils | Vérifié — manuel et local | Deux jambes liées et atomiques, navigation réciproque | **Réalisé 7C** : Opérations → Virement et outil existant, Ctrl+Maj+T dans le registre ; navigation UUID hors page comprise, correction/suppression d’ensemble, frais optionnels. Commandes liées explicites et protections Moneta ; détails BP non observés non déclarés identiques |
| Convertir une ligne en transfert | `Scripts/Transfer/convert_line_to_transfer.ini:2-8` : Opérations + contexte | Vérifié — local | Conversion atomique avec contrôle des lignes déjà existantes | 33A. Remplacement atomique d’une ligne NP simple, deux montants natifs et frais facultatifs. |
| Filtres par colonne, date, texte et montant | M04 : ligne d'en-tête du relevé | Vérifié — manuel | Filtres combinés dans une fenêtre de recherche | Mission 12. Texte littéral et montants signés exacts. La grammaire historique avancée et la saisie par en-tête restent ouvertes |
| Filtres enregistrés et périodes dynamiques | M04 ; `Scripts/Filters/setfilters.ini:2-9` : Affichage + barre d'outils déroulante | Vérifié — manuel et local | Périodes et réinitialisation rapides | Mission 12 et 33B. Périodes rapides conservées ; filtres nommés enregistrés par dossier dans les préférences locales, avec identifiants stables (renommage suivi ; fusion/suppression ne réélargissent pas le résultat). Les filtres ne modifient jamais les écritures |
| Cacher les lignes inutiles | M03/M04 : Affichage ; critères décrits différemment selon les pages | **À confirmer — règle de frontière** | Masquer sans supprimer ; valider la règle exacte avec jeu synthétique | À développer |
| Solde tenant compte ou non des filtres | M04, M17 : Outils > Options | Vérifié — manuel | Différencier clairement solde du compte et résultats | Les résultats indiquent leur nombre. Les soldes restent ceux du registre complet dans leur devise native |
| Affichage une/deux lignes ; une/deux/trois colonnes de montant | M01, M17 ; double niveau et montants séparés visibles sur capture privée mission 4 | Vérifié — manuel et disposition visible | Même densité et choix de présentation | F4 dans le registre, montant signé ou Débit/Crédit, solde natif facultatif, et colonnes Extra. [Recherche et dispositions](SEARCH_AND_FILTERS.md) |
| Gestion des catégories et sous-catégories | M10 : Comptes > Gestion des catégories | Vérifié — manuel | Ordre, renommage, déplacement, tri et conversion de niveau | M46 : ordre et déplacement des catégories dont les références le permettent. La création, le renommage et la fusion protégée restent dans le même catalogue. |
| Suppression d'une catégorie sans perdre ses sous-catégories | M10 : promotion de la première sous-catégorie | Vérifié — manuel | Promotion après validation des références d'opérations | M46 : promotion et rattachement des catégories libres de références, après confirmation. |
| Import/export de catégories texte | M10 : boutons de la gestion des catégories ; `.txt` | Vérifié — manuel | Prévisualisation et contrôles de correspondance | M46 : liste UTF-8 de Moneta, aperçu des ajouts et correspondances. Le format texte natif BankPerfect reste à qualifier. |
| Gestion des tiers | M11 : Comptes > Gestion des Tiers | Vérifié — manuel | Liste, création, renommage, fusion et suppression protégée | M46 : F10 charge des modèles et propose l’historique récent. Les montants sont facultatifs et dépendent de la devise. |
| Champs supplémentaires par opération | M09 ; `Scripts/ExtraValues/extra_values_edit.ini:2-8` : Opérations + contexte | Vérifié — manuel et local | Champs nommés, édition et affichage dans les informations | M46 : champs typés, calculs, saisie F3, détails, colonnes, recherche et exports. Le lecteur V5 conserve ses refus pour les données d’interprétation inconnue. |
| Calcul automatique des champs | `Scripts/Auto Fields/auto_fields.ini:2-10` : Outils ; déclencheurs ajout/modification | Vérifié — local | Étudier les règles existantes et proposer une expression sûre, sans reprendre le moteur Python | M46 : expressions décimales bornées sécurisées (`abs`, rejet des cycles, divisions par zéro et résultats non représentables) sur saisie et modification, sans exécution de code. |
| Échéancier : création, modification, application, rattrapage | M08 ; `Scripts/Scheduler/scheduler.ini:2-9` : Comptes + barre d'outils | Vérifié — manuel et local | Récurrences, application manuelle, rattrapage sans doublons | Mission 14. Création, modification, rappel, traitement confirmé, report, ignorance et historique. [Échéancier](SCHEDULED_TRANSACTIONS.md) |
| Ajouter une opération à l'échéancier | M08 ; `Scripts/Scheduler/scheduler_add.ini:2-7` : Opérations + contexte | Vérifié — manuel et local | Reprendre une opération comme modèle | 33A. Opérations et contexte pour une ligne ordinaire. Modèles réutilisables par compte. |
| Insertion automatique à l'ouverture | M08 ; `Scripts/Scheduler/scheduler_auto.ini:2-4` : déclencheur fichier | Vérifié — manuel et local | Insertion idempotente et message explicite, jamais un traitement silencieux incontrôlé | 33A. Option par série. Proposition des 100 premières échéances dues à l’ouverture, acceptation groupée en brouillon puis Ctrl+S. |
| Simulation d'échéances et prévision de solde | M08 ; `Scripts/Scheduler/scheduler.py:479-531`, `previsions.ini:2-7` | Vérifié — local : simulation manuelle insère des opérations sans avancer les définitions ; accès aux prévisions à confirmer | Simulation isolée, distincte des écritures réelles | Partiel. L’onglet Prévisions calcule les occurrences et projections sans écritures dans le registre. Le scénario historique qui insère des opérations de simulation reste ouvert. |
| Budget mensuel comparé au réalisé | M12 ; `Scripts/Budget/budget.ini:2-8` : Outils + barre d'outils | Vérifié — manuel et local | Catégories/sous-catégories, comptes, période et méthodes de calcul | Mission 16. Enveloppes mensuelles explicites, écarts, duplication et réalisation à cours historiques. [Budgets et rapports](BUDGETS_AND_REPORTS.md) |
| Budget annuel | `Scripts/BudgetYear/budget_year.ini:2-7`, `budget_year.py:172-205,475-558` : Outils | Vérifié — local | Tableaux nommés, douze mois Budget/Réel/Écart, comptes choisis et lignes associées à plusieurs catégories | **Réalisé mission 40** : budgets mensuels, annuels (Jan–Déc + Total) et personnalisés, dépenses et objectifs de revenus, ventilation exacte, alertes configurables, détection de chevauchements et copie d’année à année. [Guide](PLANNING_LOANS_RULES.md) |
| Graphiques filtrés, modèles et impression | M07 ; `Scripts/Charts/charts.ini:2-7` : Outils + barre d'outils | Vérifié — manuel et local | Mêmes périmètres de calcul, graphes lisibles | Sélection multicatégorie, modèles nommés locaux pour les dossiers ordinaires, aperçu et PDF des graphiques de rapport et d’investissement. Les modèles des dossiers protégés restent ouverts. |
| Totaux mensuels par catégorie et par tiers | M07 ; `Scripts/CategsTotals/categs_totals.ini`, `Scripts/PeopleTotals/people_totals.ini` : Outils | Vérifié — manuel et local ; erreur de raccourci dans M07 | Rapports annuels mensuels, HTML et tableur selon parité | Missions 16, 26B et **39** : catégories, sous-catégories, mois, comptes, devises d’origine, **tiers** et **modes de paiement** ; tableau annuel, moyennes, tableau de bord, indicateurs et exports CSV/XLSX/PDF unifiés. |
| Total des comptes | `Scripts/Totals/totals.ini:2-6` · Comptes | Vérifié — local | Comptes actifs par défaut, archives facultatives | Mission 32. Total net, détail par compte et par devise, conversion par paire et signalement des taux manquants. Les règles des comptes virtuels de BankPerfect restent à qualifier. |
| Relevé multi-comptes | `Scripts/AllAccountsView/all_accounts_view.ini:2-7` : Comptes | Vérifié — local | Vue transversale et archives sur demande | Mission 12 et 33B : sélection libre de plusieurs comptes, tout/aucun, inclusion facultative des archives, période et filtres avancés, filtres enregistrés, tri, pagination, compte d'origine et devise native, retour au registre par UUID. Aucun total inter-devises n'est additionné dans cette vue |
| Comptes virtuels et désactivation de compte | XML local `Scripts/Export XML/export_xml.py:27-30` ; `history.txt:12-14` ; `Scripts/Totals/totals.py:59-74` | Vérifié — local ; dialogue et effets complets à confirmer | Distinguer compte virtuel, compte désactivé et suppression ; reproduire les règles de totalisation après observation | À développer |
| Import CSV, QIF, OFX | M13 ; INI des dossiers `Import CSV`, `Import QIF`, `Import OFX` | Vérifié — manuel et local ; OFX2 public distinct | Prévisualisation, correspondances, anomalies et arbitrage des doublons | Mission 35, relevés bancaires et cartes, périmètre dans le contrat d’import |
| Export CSV, QIF, HTML, XML et tableur | M13 : Fichier > Exporter ; `Scripts/Export XML/export_xml.py:22-40`, `Scripts/Export CSV/export_csv.py:161-186` et INI | Vérifié — local : **XML tous comptes/toutes lignes ; CSV mode courant ou tous comptes** ; M13 généralise à tort | Périmètre explicite par format, contrôle de couverture ; tableur SYLK sous extension XLS, pas BIFF/XLSX | Réalisé (0.5.0–0.8.0) pour CSV, XLSX, QIF, OFX et PDF (avec colonne Extra JSON optionnelle et alignement sur les filtres avancés). HTML et XML BankPerfect restent ouverts. |
| Sauvegardes locales et externes | M06 ; Fichier > Enregistrer sur disque externe | Vérifié — manuel ; rétention locale dépendante de version | Sauvegardes automatiques vérifiables et destination externe | Réalisé. Sauvegardes SQLite manuelles et automatiques, destination configurable, versions et rotation après vérification. La qualification sur supports externes reste à compléter. |
| Liste et restauration de sauvegardes | M06 ; `Scripts/Backups/backups.ini:2-6` : Comptes | Vérifié — manuel et local | Vérifier avant restauration, préserver l’état actuel | Réalisé. Historique des sauvegardes, vérification et restauration vers une nouvelle copie rouverte et comparée. |
| Sauvegarde par courriel et FTP | M06 ; `Scripts/BackupMail/backup_mail.ini:2-8` : Internet pour le courriel | Vérifié — manuel et déclaration locale ; libellés contradictoires | Parité à arbitrer : pas de FTP clair ni de données envoyées sans consentement/protection | À développer |
| Deux monnaies, bascule d'affichage | M15 ; boutons de barre d'outils | Vérifié — manuel | Conserver les repères tout en distinguant monnaie comptable et valorisation | **Réalisé mission 8 selon convention Moneta** : sélecteur Devise d’affichage près du solde, natif réel + équivalent estimé, source/effet/récupération/cache ; pas de réécriture des lignes ni identité d’interface BP revendiquée |
| Inverser les monnaies avec conversion de toutes les lignes | M15 : Outils > Inverser les monnaies | Vérifié — manuel | **Arbitrage requis** : ne pas reproduire une réécriture rétroactive silencieuse | À développer |
| Convertisseur de devises | M15 ; `Scripts/Currencies/currencies.ini:2-7`, `currencies.py:20-89,150-186` : Outils | Vérifié — local : taux mémorisés sans dates, page HTML HTTP xe.com et calcul flottant ; aucun service actuel testé | Convertisseur EUR/BYN/RUB extensible, source officielle, historique/cache | Mission 8 pour l’indication. Mission 15 pour le calcul historique attesté et la preuve. Mission 48 (0.8.0) pour le taux manuel par virement multidevise. Un catalogue autonome de taux manuels reste ouvert. |
| Simulateur de crédit et amortissement | M15 ; `Scripts/Loan/loan.ini:2-8` : Outils | Vérifié — manuel et local | Capital, durée, taux, échéance, profils et amortissement exact | **Réalisé mission 40** : Outils → Simulateur de crédit (`Ctrl+L`), échéances constantes, amortissement constant, taux nul, remboursements anticipés, devises 0/2/3 décimales, génération confirmée d’échéances (capital en virement interne) et exports CSV/XLSX/PDF. [Guide](PLANNING_LOANS_RULES.md) |
| Calculatrice séparée | `Scripts/Calc/calc.ini:2-8` : Outils | Vérifié — local | Outil au même emplacement | Mission 33B : Outils → Calculatrice et Ctrl+Maj+C. Arithmétique décimale sûre, pourcentage x/100, transfert explicite du résultat vers les champs de montant de saisie. Aucun enregistrement automatique |
| Conversions numériques | `Scripts/Numerals/numerals.ini:2-6` : Outils | Vérifié — local | Préciser les conversions proposées avant implémentation | À développer |
| Vérifier une carte bancaire | `Scripts/Luhn/luhn.ini:2-6` : Outils | Vérifié — local | Contrôle mathématique Luhn, pas une validation bancaire | À développer |
| Reçu d'une liste de remboursements | M15 : Outils > Rapports > Reçu ; `Scripts/Receipt/receipt.ini:2-6` : Outils | **À confirmer — sous-menu non prouvé localement** | Impression du récapitulatif et du reste à payer | À développer |
| Notes et chargement automatique | `Scripts/Notes/notes.ini`, `notes_auto.ini` : Outils et déclencheur fichier | Vérifié — local | Notes distinctes des opérations, portée à confirmer | Mission 33B : Outils → Notes et Ctrl+Maj+N. Bloc-notes local unique (`%LocalAppData%\Moneta\notes.txt`, sauvegarde atomique, Ctrl+S, confirmation des modifications non enregistrées). Non associé au dossier financier et donc hors sauvegarde `.moneta` ; chargement automatique d'un fichier auxiliaire BankPerfect non repris |
| Titres : quantité, ISIN, prix unitaire, cours | M16 ; `Scripts/UpdateStock/update_stock.ini:2-7` : Internet | Vérifié — manuel et local ; source réseau historique non validée | Séparer transactions et valorisations ; ne jamais écraser un prix d'acquisition | M47 : portefeuilles, 7 types d’instruments, FIFO / coût moyen pondéré, règlements liés sans double comptage, cotations manuelles et import CSV, valorisation historique et patrimoine. Cotations réseau automatiques et transferts interdevises ouverts. |
| Options générales, sauvegarde, affichage, couleurs/police | M17 : Outils > Options ; `globalcolors.ini` | Vérifié — manuel et présence locale | Regroupement des réglages et lisibilité | Thèmes, FR/EN, densité du registre, devises, taux et options de sauvegarde versionnée. La recherche de mises à jour au démarrage est configurable. |
| Installation/gestion d'extensions | `Scripts/ManagePlugins/manage_plugins.ini:2-7` : Plugins | Vérifié — local | Inventorier les usages réels ; aucune exécution des anciens scripts ni installation distante implicite | À développer |
| Aide, manuel, mise à jour | M14, M18 ; `Scripts/Manuel/manuel.ini:2-8` : ? ; Internet pour la mise à jour | Vérifié — manuel et local partiellement | Aide accessible et mise à jour consentie | Partiel. Guide publié et fenêtre À propos. Le client 0.2.0 découvre les préversions Alpha, vérifie le catalogue signé et le SHA-256 de l’installateur, puis demande confirmation. Le passage de 0.1.0 à 0.2.0 est manuel. |
| Ouverture et conversion natives BankPerfect | Lecteurs Rust figé et C# comparés sur quatre fichiers BP8 natifs, [résultats 10B](BANKPERFECT_FIXTURES.md#qualification-c--mission-10b) | **Diagnostic V5 sur F00..F03** | **P0** : consentement, lecture seule, mapping et nouveau `.moneta` vérifié | Import V5 EUR qualifié sur les cas compatibles, avec aperçu, provenance et dossier cible séparé. Les liens ambigus de virement et les montants hors précision cible, dont BP-F03, restent bloquants. |

**Contraintes de migration découvertes dans les scripts :** XML n'exporte ni UID, ni liens de virements, ni date de pointage, ni champs supplémentaires, ni données d'échéancier/budget. Des notes et profils résident dans des fichiers auxiliaires. Les liens des virements directs diffèrent des branches d'échéancier examinées. Aucune désérialisation `pickle`, évaluation de règle ou exécution d'ancien plugin ne sera admise comme simple lecture d'un fichier importé. Voir les preuves et périmètres précis dans l'audit.

## Conventions de mission 7B à valider avec l’utilisateur

- Manuel et fichiers lisibles confirment les trois états, pointage de sélection, clic dernière colonne, P/Espace et date de pointage. `history.txt:305,317,533` signale verrou R, avertissement au dépointage et Ctrl+Maj+P ; `Scripts/Totals/totals.py:58-69` distingue états >0 et non pointés. Ce sont des preuves documentaires, pas une exécution du binaire.
- Le plugin public décrit relevé daté/numéroté, solde final et sélection à écart nul ; sa présence locale et ses règles de correction ne sont pas établies. Moneta ne copie pas son code et ne revendique ni Magic, ni pause/sauvegarde de session inachevée.
- R Moneta nouveau = relevé validé et conservé ; réouverture du dernier actif avec motif. P corrigée conserve date/état avec confirmation financière. Ouverture incluse une fois dans le solde pointé, mouvements futurs inclus dans actuel mais nouveau pointage futur refusé. Ces règles BP exactes restent à observer ; conventions Moneta explicites, pas compatibilité parfaite annoncée.
- Premier relevé part de l’ouverture du compte ; suivants de la dernière clôture active. Des anciens non rapprochés peuvent être candidats. Un R hérité sans session reste non attesté ; libération motivée auditable, pas de relevé inventé.
- Brouillon de validation/réouverture/libération à enregistrer avant autre mutation du registre. F11/Ctrl+Maj+P/P/Espace conservés ; Maj+P et Ctrl+Maj+R sont des choix Moneta, non des raccourcis historiques prétendument vérifiés.

## Conventions de virements livrées en mission 7C

- Deux comptes actifs distincts du même dossier ; principal strictement positif en devise native exacte, égalité hors frais si même devise, deux montants réels libres sinon. Magnitudes stockées avec sens séparé ; impact −débit/+crédit/−frais, sans valorisation d’affichage ni somme implicite de monnaies différentes.
- Rapport exact **crédit/débit principal**, hors frais, reçu pour **1 unité source**, conservé par les deux montants. Le quotient décimal n’est qu’un aperçu **approximatif**, omis s’il déborde ou devient zéro. Date du change et source déclarée/non vérifiée, défaut « Montants saisis par l’utilisateur » ; aucun taux officiel ou conversion imposée.
- Frais séparés sur source/cible/troisième compte actif dans sa devise native. Premier ajout positif ; frais déjà ajouté, brouillon compris, ramenable à zéro en conservant UUID/compte/lien. Comptes principaux fixes dès création, compte des frais fixe dès ajout ; correction de compte par suppression entière puis recréation, pas de remplacement de jambe.
- Pointage indépendant pour chaque jambe ; une seule R, frais compris et hors écran, rend l’ensemble consultable seulement et interdit toute correction/suppression financière. Réouverture/libération puis Ctrl+S obligatoire. Correction P conservant état/date avec confirmation ; aucune mutation financière isolée d’une jambe, même par l’API de stockage.
- Tout reste brouillon jusqu’au Save manuel, y compris sur dossier neuf ; SaveAs, concurrence, révisions et transaction couvrent l’ensemble. Suppression avant premier Save retire les brouillons ; suppression persistée conserve toutes les traces/liens ; frais nouveaux non enregistrés abandonnés si le principal persistant est supprimé.
- Schéma 5 additif, `Transaction` et instantanés V1 historiques inchangés ; migrations 1..4 sur copie et certificats originaux conservés. Digest/restauration couvrent entités, liens, frais, tombstones et historique, pas seulement des soldes égaux.
- **Ouvrir le virement lié… / Autre côté du virement / Supprimer le virement entier…** sont des commandes Moneta, dans Opérations/contexte ; bouton ↔ dans la ligne. Débit → crédit ; crédit/frais → débit, page de 100 chargée et sélectionnée par UUID. Ni nouveaux emplacements BP prétendus observés, ni transfert inter-dossiers, ni conversion d’une opération ordinaire en virement.
- **Preuves historiques 7C** : parcours Windows synthétique clair/sombre avec création/correction/frais, P/R indépendant, consultation/refus R, fermeture/réouverture, sauvegarde à chaud puis restauration ouverte ; 329 tests Debug/Release et mesures datées dans le README. Ces chiffres et parcours ne constituent pas la qualification de mission 8.
- La provenance BP reste prospective : UUID stables pour une future correspondance démontrée, sans faux identifiant source, faux jeu BP ou import annoncé. Les cours officiels sont désormais séparément livrés en mission 8 ; conversion de ligne et autres parités absentes restent explicitement à développer.


## Conventions de cours et valorisation — mission 8

- **Outils → Cours de change…** ouvre table officielle, choix de fournisseur/date, consultation du cache, actualisation/annulation, historique et convertisseur de montant. **Outils → Actualiser les cours officiels** reste actif. **Outils → Options → Devises et taux** règle source persistée et actualisation au prochain démarrage.
- La mission 32 applique la [politique par paire](CURRENCIES_AND_SETTINGS.md). Les nouvelles préférences activent le chargement des deux banques au démarrage. Les préférences antérieures restent respectées.
- Date demandée distincte de l’effet réel et de la récupération. Dernier cours d’effet ≤ date, ancien d’au plus 31 jours calendaires ; sinon **Cours indisponible**, sans estimation fictive. Publications futures conservées sans emploi avant effet, historique non purgé, 100 publications récentes affichées et archives plus anciennes consultables par date.
- Cache du jour demandé récupéré depuis ≤ 6 h ou cache historique applicable réutilisés par l’automatique ; actualisation manuelle forcée. Publication absente : jusqu’à sept dates antérieures (huit au total), délai global 20 s et 10 s par requête ; pas de retry HTTP/réseau. Annulation et choix plus récent empêchent une réponse obsolète de reprendre la main.
- Le solde natif demeure réel et indiqué séparément de l’estimation ; montants, opérations, pointage/rapprochements et état modifié inchangés. Choix de présentation = devises financières du dossier + EUR/BYN/RUB, sans enrichissement du catalogue financier. Conversion exacte avec nominaux puis arrondi final au pair ; API d’agrégat disponible, **pas de total multicomptes dans l’interface**.
- La saisie d’un **montant** à convertir n’est ni la saisie d’un **taux manuel**, ni une proposition appliquée à un virement. Les deux montants réels, frais, rapport effectif et source déclarée du virement restent figés.
- Cache public SQLite indépendant du `.moneta` schéma 5 ; erreur de persistance visible, cours validés conservés en mémoire sans promesse de survie au redémarrage. HTTPS fixe sans données financières, sans redirections/cookies ; limites de réponse et XML sans DTD/résolution externe. SHA-256 du contenu, **pas de signature officielle du flux** ; aucune télémétrie ni installation de mise à jour.
- **Preuves historiques de la mission 8 :** Debug/Release sans erreur/avertissement, **516 tests réussis par configuration**, 0 échec/ignoré, dont les 329 cas antérieurs ; clients .NET avec HTTP 200 NBRB/CBR pour 03/04 et 03/11/2026, XML Windows-1251. Parcours Windows clair/sombre, source persistée, natif/estimations, cache après redémarrage, réseau inaccessible puis rétabli, clavier/annulation pendant une connexion réellement retenue et CBR 05/04 → effet 04/04. Anciennes références refusées : NBRB avant 01/07/2016, CBR avant 01/01/1998, sans conversion automatique. SHA-256 financier entier inchangé après les conversions. [Documentation XML CBR](https://www.cbr.ru/development/SXML/) consultée ; [aide NBRB](https://www.nbrb.by/apihelp/exrates) en timeout de lecture, donc non réputée lue. Aucun quota/disponibilité/contrat exhaustif déduit ; mesures et limites visuelles détaillées dans le README.

## Ajouts demandés pour Moneta

Ces capacités ne sont **pas attribuées à BankPerfect** sans preuve.

| Besoin | État BankPerfect | Cible Moneta | Statut |
|---|---|---|---|
| EUR, BYN, RUB et autres codes monétaires | Le convertisseur et les monnaies de comptes sont vérifiés ; support BYN/RUB complet non établi | Registre extensible, précision par monnaie et dates de validité | Registre/précision et comptes natifs réalisés ; conversion indicative mission 8 pour les devises de présentation disponibles/cotées ; historique des périodes monétaires non réalisé |
| Cours officiels NBRB et CBR, unités et dates d’effet | Non établi dans BankPerfect ; contrats tiers étudiés dans ARCHITECTURE | NBRB prioritaire ; CBR alternative explicite, échelles variables, aucune substitution ou combinaison cachée | **Réalisé mission 8** pour les flux quotidiens : nominaux/date/source, cache indépendant et client sécurisé ; réserve documentaire NBRB/conditions complètes maintenue |
| Historique, cache hors ligne et taux manuel | Non établi pour les exigences demandées | Cours datés/sourcés, date demandée distincte de l’effet ; dernier antérieur signalé ; manuel étiqueté utilisateur | Historique/cache réalisés (mission 8), 32 sources officielles (0.6.0), taux manuel par virement multidevise (0.8.0). Un catalogue autonome de taux manuels reste ouvert. |
| Soldes convertis en euros | Totalisation et deux monnaies documentées ; équivalence au besoin non prouvée | Total EUR avec date/source du cours et absence de cours explicite | Solde du compte sélectionné (mission 8) et **Total des comptes** multicomptes + tableau de bord patrimoine (0.4.0–0.8.0, incluant portefeuilles d’investissement). |
| Transferts entre monnaies différentes | Transferts vérifiés ; garanties multidevises non établies | Deux montants natifs figés, rapport effectif, frais et transaction atomique | **Réalisé 7C et conservé mission 8**, source déclarée non vérifiée, frais séparés et rapport exact crédit/débit ; aucune suggestion officielle ni application automatique de change |
| Restauration et migration financièrement vérifiées | Restauration documentée ; contrôles internes inconnus | Vérifier intégrité, comptes, soldes, pointages, liens et anomalies | Sauvegarde et restauration vérifiées du format `.moneta` jusqu’au schéma **14** (0.8.0), migrations sur copie préservant l’original bit à bit. La compatibilité `.bp` relève de la qualification de l’importeur. |
| Format indépendant `.moneta` et association Windows | Sans équivalent BankPerfect revendiqué | SQLite versionné ; identité vérifiée au-delà de l'extension ; association `.moneta` consentie, jamais prise de contrôle de `.bp` | SQLite schéma **14** (0.8.0). Association Windows `.moneta` installée depuis la 0.2.0, avec maintien du choix d’application par défaut. |
| Identité visuelle originale | Les ressources BankPerfect restent en référence uniquement | Aucune réutilisation de logo, icône, image, illustration ou ressource extraite ; navigation fidèle mais graphisme original à valider séparément | Logo Moneta C, icône Windows, barre de titre et dialogues Moneta, thèmes clair/sombre et 15 langues livrés. |

## Raccourcis à préserver

Source par défaut : M18. « Local » désigne la déclaration INI correspondante dans l'inventaire d'audit. La table conserve la preuve historique, pas une promesse que toutes ces touches fonctionnent dans Moneta. Sont notamment opérationnels Ctrl+N/O/S, F12, Ctrl+Entrée/Maj+Entrée, Suppr/Ctrl+Suppr, P/Espace, Ctrl+Maj+P, F7/Maj+F7, F11 et **Ctrl+Maj+T** ; les gestes de registre restent limités à son DataGrid, sans interception des champs texte. État détaillé dans UI_MENU_MAP.

| Touche | Action | Preuve / réserve |
|---|---|---|
| F1 | Aide | M18 |
| Ctrl+F1 | Télécharger le manuel | M18 + local Manuel |
| F2 | Saisie multiple | M18 + local MultipleInput |
| F3 | Champs supplémentaires | M18 + local ExtraValues |
| F4 | Une/deux lignes | M01, M18 |
| F5 | Gestion des tiers | M11, M18 |
| F6 | Ventiler | M18 + local Ventilate |
| F7 | Filtres automatiques | M18 + local Filters |
| Maj+F7 | Annuler les filtrages | M04, M18 |
| F8 | Saisie séparée | M03, M18 |
| F9 | Sauvegarder par e-mail | M18 + local BackupMail ; M17 ambigu |
| Maj+F9 | Sauvegarder par FTP | M06, M18 ; arbitrage de sécurité requis |
| F10 | Charger un tiers | M03, M11, M18 |
| F11 | Afficher les dates de pointage | M09, M18 |
| F12 | Enregistrer sous | M18 |
| Ctrl+B | Budget | M18 + local Budget |
| Ctrl+D | Conversion de devises | M18 + local Currencies |
| Ctrl+E | Échéancier | M18 + local Scheduler |
| Ctrl+F | Calcul automatique des champs | M18 + local Auto Fields ; ne pas le remplacer par recherche |
| Ctrl+G | Gestion des comptes | M02, M18 |
| Ctrl+H | Cacher/afficher les lignes inutiles | M18 ; règle à confirmer |
| Ctrl+L | Simulateur de crédit | M18 + local Loan |
| Ctrl+M | Modifier un groupe | M18 + local ModifyGroup |
| Ctrl+N | Nouveau fichier de comptes | M02, M18 |
| Ctrl+O | Ouvrir | M02, M18 |
| Ctrl+P | Imprimer | M18 |
| Ctrl+R | Remplacer | M18 + local Replace ; menu contradictoire |
| Ctrl+S | Enregistrer | M02, M18 |
| Ctrl+T | Totaux par catégories | M18 + local CategsTotals |
| Ctrl+Alt+T | Totaux par tiers | M18 + local PeopleTotals ; M07 indique aussi Ctrl+T, contradictoire |
| Ctrl+Alt+Q | Importer QIF | Local `Import QIF/import_qif.ini:7` ; absent de M18 |
| Ctrl+Y / Ctrl+Z | Refaire / Annuler | M18 |
| Ctrl+0 | Vider la saisie | M18 ; zéro, pas lettre O |
| Ctrl+Suppr | Supprimer des opérations | M03, M18 |
| Ctrl+Entrée | Ajouter l'opération | M03, M18 |
| Maj+Entrée | Modifier l'opération sélectionnée | M03, M18 |
| Ctrl+Maj+C | Calculatrice | M18 + local Calc |
| Ctrl+Maj+N | Notes | M18 + local Notes |
| Ctrl+Maj+P | Modifier la date de pointage | M18 |
| Ctrl+Maj+T | Transfert de compte à compte | M03, M18 + local Transfer ; **réalisé Moneta 7C, uniquement dans le registre** |
| P / Espace | Pointer | M03 ; contexte du tableau, pas de la saisie |
| Entrée dans Montant | Ajouter l'opération | M03 ; contexte à préserver |
| Flèche bas / haut dans Date | Avancer / reculer d'un jour | M03 |
| PgDn / PgUp hors Date | Avancer / reculer la date de saisie | M03 |
| Suppr puis Entrée dans Date | Date du jour | M03 ; ne pas confondre avec suppression d'opération |

## Arbitrages et preuve visuelle attendue

1. Capturer chaque menu déroulé, sous-menu, séparateur, accélérateur Alt et menu contextuel sur **l'installation réellement utilisée**, sans donnée réelle. Comparer ses extensions aux 37 familles de la référence.
2. Résoudre Remplacer, Reçu, raccourci des totaux par tiers, F9/FTP et rétention des sauvegardes avant de figer les menus.
3. Observer sur données fictives le filtrage des soldes, la frontière des lignes inutiles, la ventilation, le rattrapage d'échéances et les virements entre deux devises.
4. Faire valider les écarts imposés par la fiabilité : écritures durables, corrections traçables, absence de réécriture par taux frais, protection des sauvegardes réseau. La fidélité de navigation n'autorise pas une perte de données.
5. Le catalogue public d'extensions n'est pas l'installation locale. Documents, Rapprocher, KDiff, Trader, OFX2, Accueil et Suite budgétaire ne sont pas réputés installés sans leurs fichiers ou une capture. Leurs usages éventuels sont à demander, pas à remplacer silencieusement par une application générique.

## Sources officielles consultées

| ID | Page |
|---|---|
| M01 | [Fenêtre principale](https://chelly.net/bankperfect/wiki/La%20fenetre%20principale%20de%20BankPerfect.html) |
| M02 | [Gestion des comptes](https://chelly.net/bankperfect/wiki/La%20gestion%20des%20comptes.html) |
| M03 | [Opérations de base](https://chelly.net/bankperfect/wiki/Les%20operations%20de%20base.html) |
| M04 | [Filtrage](https://chelly.net/bankperfect/wiki/Le%20filtrage.html) |
| M05 | [Modifier plusieurs opérations](https://chelly.net/bankperfect/wiki/Modifier%20rapidement%20plusieurs%20operations.html) |
| M06 | [Sauvegardes](https://chelly.net/bankperfect/wiki/Les%20sauvegardes.html) |
| M07 | [Rapports](https://chelly.net/bankperfect/wiki/Les%20rapports.html) |
| M08 | [Échéancier](https://chelly.net/bankperfect/wiki/L-echeancier.html) |
| M09 | [Champs supplémentaires](https://chelly.net/bankperfect/wiki/Les%20champs%20supplementaires.html) |
| M10 | [Catégories](https://chelly.net/bankperfect/wiki/La%20gestion%20des%20categories.html) |
| M11 | [Tiers](https://chelly.net/bankperfect/wiki/La%20gestion%20des%20tiers.html) |
| M12 | [Budget](https://chelly.net/bankperfect/wiki/La%20fonction%20Budget.html) |
| M13 | [Import et export](https://chelly.net/bankperfect/wiki/Import-export-donnees.html) |
| M14 | [Introduction](https://chelly.net/bankperfect/wiki/Introduction.html) |
| M15 | [Outils supplémentaires](https://chelly.net/bankperfect/wiki/Outils%20supplementaires.html) |
| M16 | [Fonctions boursières](https://chelly.net/bankperfect/wiki/Les%20fonctions%20boursieres.html) |
| M17 | [Options](https://chelly.net/bankperfect/wiki/Options.html) |
| M18 | [Raccourcis clavier](https://chelly.net/bankperfect/wiki/Recapitulatif%20des%20raccourcis%20clavier.html) |

Index : [manuel officiel](https://chelly.net/bankperfect/wiki/manuel.html). Pages d'âges différents, principalement 2010–2016 ; elles ne constituent pas une capture de la version locale.
