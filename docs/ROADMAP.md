# Moneta — feuille de route vers la v1.0.0

**0.9.0 Beta publiée.** Transition de la phase Alpha à la phase Beta (préversion Windows 11 x64, non Stable), intégrant performances et mémoire protégée (M54), ergonomie/thème sombre/localisation 15 langues × 3 164 clés (M55), canal de mise à jour prêt pour la 1.0.0 Stable, CI et qualification automatisée (M56), sans changement du schéma SQLite 14. [Release v0.9.0](https://github.com/Roman-Cuisset/Moneta/releases/tag/v0.9.0) · [Notes de version](releases/0.9.0.md) · [Rapport M54](MISSION_54_REPORT.md) · [Rapport M55](MISSION_55_REPORT.md) · [Rapport M56](MISSION_56_REPORT.md) · [Rapport M57](MISSION_57_REPORT.md)

**Mission 58 intégrée sur `main` (préparation 1.0.0 Stable — version publique inchangée : `0.9.0 Beta`).** Consolidation de la pérennité du format (**schéma SQLite 15** unique `v14 → v15`, `MONETASE v1`, `MONETADR v2` et catalogue `format = 1` inchangés), identité stable **`BackupFamilyId`** (hachage par domaine `secure-<familyHash>` pour dossiers protégés), **migration atomique sur place en 12 étapes**, **politique de rétention 30 jours + sauvegarde indépendante vérifiée au nouveau format** (suppression explicite uniquement), **récupération déterministe après interruption**, regroupement d’actions inter-lots avec soulte compensatoire, taux de change déclaré `Transfers.declared_rate`, dialogues WPF de migration/récupération, 15 langues × 3 281 clés, 1 146/1 146 tests Debug & Release et `SecurityLab crash-migration` 15/15. [Pérennité et récupération](FORMAT_DURABILITY_AND_RECOVERY.md) · [Rapport M58](MISSION_58_REPORT.md)

**0.8.2 Alpha publiée.** Consolidation des 33 constats d’intégrité, de concurrence, de confidentialité et d’exactitude financière (M51–M52) issus de l’audit indépendant M50, compatibilité ascendante des formules Extra historiques 0.8.0/0.8.1, sans évolution du schéma SQLite 14. [Release v0.8.2](https://github.com/Roman-Cuisset/Moneta/releases/tag/v0.8.2) · [Notes de version](releases/0.8.2.md) · [Audit M50](MISSION_50_AUDIT_REPORT.md) · [Rapport M51](MISSION_51_REPORT.md) · [Rapport M52](MISSION_52_REPORT.md) · [Rapport M53](MISSION_53_REPORT.md)

**0.8.1 Alpha publiée.** Correctif du mécanisme de mise à jour intégrée (`Moneta.UpdateHost`), schéma SQLite 14 inchangé. [Notes de version](releases/0.8.1.md) · [Rapport M49B](MISSION_49B_REPORT.md)

## Versions et périmètre validés

**Cycle 0.8.0 Alpha (M46–M49).** Taux propre à un virement, comparaisons Extra, dispositions du registre, modèles et aperçu des graphiques, état d’enregistrement, message d’écriture et assainissement du cycle de vie des fichiers techniques SQLite. Le schéma reste 14. Le [rapport M48](MISSION_48_REPORT.md) et le [rapport M49](MISSION_49_REPORT.md) détaillent la qualification et les écarts restants.

Les versions 0.1.0 à 0.6.0 sont des préversions Alpha publiques. La 0.4.0 utilise le schéma SQLite 9 et la 0.3.0 le schéma 8. La 0.5.0 introduit le schéma 10 pour les coordonnées bancaires structurées.

| Version | État | Périmètre |
| --- | --- | --- |
| **0.1.0** | **Publiée** le 22 novembre 2026 | Première Alpha publique pour Windows 11 x64. [Release v0.1.0](https://github.com/Roman-Cuisset/Moneta/releases/tag/v0.1.0) |
| **0.2.0** | **Publiée** le 25 novembre 2026 | Internationalisation FR/EN, ergonomie du registre et de la saisie, association Windows et détection des futures préversions Alpha avec catalogue signé. La mise à niveau depuis 0.1.0 est exceptionnellement manuelle. [Release v0.2.0](https://github.com/Roman-Cuisset/Moneta/releases/tag/v0.2.0) · [Notes de version](releases/0.2.0.md) |
| **0.3.0** | **Publiée** le 2026-12-10 | Suppression des bordures noires parasites, barre de titre personnalisée, boutons de fenêtre Moneta, dialogues personnalisés et coins arrondis du registre. Carte « Solde actuel » simplifiée, avec détails du cours sur demande. Gestion complète des comptes, incluant modification, suppression, devise et solde initial. Annuler/Refaire dans le brouillon. [Release v0.3.0](https://github.com/Roman-Cuisset/Moneta/releases/tag/v0.3.0) · [Notes de version](releases/0.3.0.md) |
| **0.4.0** | **Publiée** le 16 décembre 2026 | Mission 32 · interface Windows, change par paire et total des comptes. Mission 33A · opérations avancées, ventilation, conversion, échéances et services des référentiels. Mission 33B · interfaces des référentiels, relevé multicomptes, filtres enregistrés, colonnes personnalisables, sélection multicatégorie des rapports et graphiques, calculatrice, bloc-notes local et numérotation des chèques. Mission 34 · finitions de la saisie rapide, de la calculatrice et des sélecteurs multiples, qualification complète et publication. [Release v0.4.0](https://github.com/Roman-Cuisset/Moneta/releases/tag/v0.4.0) · [Notes de version](releases/0.4.0.md) · [Transmission 34](MISSION_34_HANDOFF.md) |
| **0.5.0** | **Publiée** | Catalogue de 154 devises, six fournisseurs officiels, import et échange CSV, QIF et OFX, classeur XLSX, PDF, impression, RIB et autocomplétion. [Release v0.5.0](https://github.com/Roman-Cuisset/Moneta/releases/tag/v0.5.0) · [Notes de version](releases/0.5.0.md) |
| **0.6.0** | **Publiée** le 24 décembre 2026 (préversion Alpha) | Missions 38 à 41 · 15 langues hors ligne (2 877 clés), formats régionaux dissociés, 32 sources officielles de change (154/154 devises, garde-fous `CurrencyHistory`), tableau de bord financier, 6 graphiques, patrimoine historique multidevise, décomposition FX, duplication rapide BankPerfect, budgets avancés, prévisions combinées sans correspondance inventée, simulateur de scénarios isolé, calculateur d’emprunts/amortissement/remboursement anticipé, règles de catégorisation automatique locales stables entre langues, schéma SQLite 11, préférences schéma 7. [Release v0.6.0](https://github.com/Roman-Cuisset/Moneta/releases/tag/v0.6.0) · [Notes de version](releases/0.6.0.md) |
| **0.7.0** | **Publiée** le 26 décembre 2026 (préversion Alpha) | Missions 42 à 44 · chiffrement local facultatif (`MONETASE v1`, `AES-256-GCM`, `PBKDF2-HMAC-SHA-256` 1,2M itérations, `HKDF-SHA-256`), verrouillage réel et brouillons scellés en RAM (64 Mio), sauvegardes protégées authentifiées, pièces jointes internes (`STRICT`, schéma SQLite 12, 16 Mio/pièce, 128 Mio/4 096), échéanciers d’emprunt exacts (`ScheduleAmountSeries`/`TermsAt`), `ReleaseNotesDocument` sans-serif, préférences schéma 8 (`AutoLockMinutes`), +131 clés dans les 15 langues, 913/913 tests Debug & Release. [Release v0.7.0](https://github.com/Roman-Cuisset/Moneta/releases/tag/v0.7.0) · [Notes de version](releases/0.7.0.md) |
| **0.7.1** | **Publiée** le 26 décembre 2026 (préversion Alpha) | Mission 45 · correction déterministe de la course `Save`/`Lock` (`UseCommit`/`CommitEpoch`/`SaveOutcome`), brouillons binaires v2 `MONETADR` (suppression du surcoût Base64, ~64 Mio bruts), conservation des 7 fenêtres modales financières (`IRecoverableModal`), `BackupHistoryWindow.ForceCloseForLock`, `CTS` libéré, 7 clés localisées dans les 15 langues, 922/922 tests Debug & Release, saturation VHDX réelle 8/8 opérations (`WriteFailed`, intégrité & reprise OK, 0 résidu), 244,22 Mio réel + rejet 351,39 Mio, migration graphique isolée `v11 → v12`, compatibilité 0.7.0 4/4, 30/30 captures visuelles ciblées. [Release v0.7.1](https://github.com/Roman-Cuisset/Moneta/releases/tag/v0.7.1) · [Notes](releases/0.7.1.md) · [Rapport M45](MISSION_45_REPORT.md) |
| **0.8.0** | **Publiée** le 27 décembre 2026 (préversion Alpha) | Missions 46 à 49 · champs supplémentaires Extra et expressions décimales, modèles de tiers F10, gestion avancée des catégories, portefeuilles d’investissement (FIFO / coût moyen pondéré, règlements liés, cotations manuelles/CSV, valorisation historique, patrimoine), taux manuel par virement, recherche Extra inclusive alignée sur l’export, dispositions du registre (`F4`, Débit/Crédit ou signé, solde facultatif), modèles de graphiques ordinaires et aperçu/PDF (6 modes + 2 graphiques d’investissement), indicateur d’activité d’enregistrement, assainissement des fichiers techniques SQLite (masquage `-wal`/`-shm`, suppression `.lock` vides, repli ACL), remplacement atomique des exports via `File.Move(overwrite: true)`, schéma SQLite 14, 15 langues × 3 156 clés. [Notes](releases/0.8.0.md) · [Guide des investissements](INVESTMENTS.md) · [Champs supplémentaires](ADDITIONAL_FIELDS.md) · [Rapport M49](MISSION_49_REPORT.md) |
| **0.8.1** | **Publiée** le 27 décembre 2026 (préversion Alpha) | Mission 49B · fiabilisation du handshake `started` de `Moneta.UpdateHost`, détection d’arrêt prématuré/timeout, diagnostics non sensibles `detail`, nettoyage `[InstallDelete]` des fichiers obsolètes de `0.7.1`, garde-fou bloquant de packaging, 15 langues × 3 158 clés, 953/953 tests Debug & Release. [Release v0.8.1](https://github.com/Roman-Cuisset/Moneta/releases/tag/v0.8.1) · [Notes](releases/0.8.1.md) · [Rapport M49B](MISSION_49B_REPORT.md) |
| **0.8.2** | **Publiée** le 29 décembre 2026 (préversion Alpha) | Missions 51 à 53 · 33 corrections d’intégrité, de concurrence, de confidentialité et d’exactitude financière issues de l’audit indépendant M50, compatibilité ascendante des formules Extra historiques 0.8.0/0.8.1, copyright `2026–2027 Roman Cuisset`, schéma SQLite 14 inchangé, 15 langues × 3 158 clés, 1 057/1 057 tests Debug & Release. [Release v0.8.2](https://github.com/Roman-Cuisset/Moneta/releases/tag/v0.8.2) · [Notes](releases/0.8.2.md) · [Rapport M53](MISSION_53_REPORT.md) |
| **0.9.0** | **Publiée** le 31 décembre 2026 (préversion Beta) | Missions 54 à 57 · passage d’Alpha en Beta, schéma SQLite 14 inchangé (`MONETASE v1`, `MONETADR v2`, catalogue `format = 1`). **M54** : performances, mémoire protégée (`6,35× → 2,31×` / `2,30×`), défilement `UpdateWindow` et notes anglais-premier / français-second ([Rapport M54](MISSION_54_REPORT.md)). **M55** : thème sombre, ergonomie, 208 améliorations anglaises, 15 langues × 3 164 clés et avertissement 0.7.1 sur le site ([Rapport M55](MISSION_55_REPORT.md)). **M56** : canal `Stable`/`Prerelease` (`1.0.0 Stable`), résilience `UpdateClient`/`UpdateHost`, CI GitHub Actions, provenance `PROVENANCE.json`, matrice `v1..v13 → v14` et 7 tests WPF `OnClosing` ([Rapport M56](MISSION_56_REPORT.md)). **M57** : qualification finale VM/interactive, `1 130/1 130` tests Debug & Release, publication GitHub et déploiement des deux sites ([Release v0.9.0](https://github.com/Roman-Cuisset/Moneta/releases/tag/v0.9.0) · [Notes](releases/0.9.0.md) · [Rapport M57](MISSION_57_REPORT.md)). |
| **1.0.0** | Prévue (M58–M60) | **M58 (terminée)** : pérennité du format et récupération (schéma SQLite 15, `BackupFamilyId`, migration atomique sur place, rétention 30 j + nouvelle sauvegarde, reprise déterministe, reverse split inter-lots, taux déclaré ; [Rapport M58](MISSION_58_REPORT.md)). **M59** : internationalisation complète et accessibilité. **M60** : qualification RC et publication `1.0.0 Stable`. |

Le périmètre et l’ordre des versions futures restent ajustables selon les retours utilisateurs. La compatibilité des données existantes, la sécurité financière et les performances sont des priorités permanentes. Les règles de migration, de restauration et de non-régression s’appliquent à chaque version. La [matrice de parité](FUNCTIONAL_PARITY.md) indique les capacités présentes et les écarts encore ouverts. Les pistes exploratoires hors feuille de route et sans engagement sont rassemblées dans [FUTURE_IDEAS.md](FUTURE_IDEAS.md).

### Suivi de l’import BankPerfect V5

Un courriel a été adressé à Fabio Chelly le **24 novembre 2026** au sujet des fichiers BankPerfect V5. La réponse reste attendue. L’import livré reste limité aux fichiers compatibles du périmètre EUR qualifié. En cas de références de virement ambiguës, Moneta signale le blocage et préserve le fichier d’origine. [Matrice de compatibilité](BANKPERFECT_COMPATIBILITY_MATRIX.md)

## Stabilité permanente du format à partir de la 1.0.0

Le cycle **0.9.x Beta** doit stabiliser le format avant la publication de la **1.0.0**. Il doit inventorier les extensions fonctionnelles raisonnablement prévisibles, établir le contrat de compatibilité et qualifier le mécanisme de migration. Après la 1.0.0, une modification du schéma SQLite exige une nécessité métier, d’intégrité ou de sécurité démontrée. Une correction de sécurité indispensable peut faire évoluer le format. Chaque lecteur publié doit conserver un parcours documenté et testé pour consulter ou migrer les anciens dossiers Moneta et refuser proprement les versions plus récentes qu’il ne comprend pas.

À partir de la 1.0.0, le parcours normal doit migrer automatiquement et conserver le nom et l’emplacement du dossier d’origine lorsque le stockage permet un remplacement atomique sûr. Une copie de travail validée et une sauvegarde préalable vérifiée précèdent le remplacement. Le parcours normal ne produit pas de série « Dossier migré », « Dossier migré2 ». Si un prérequis manque, l’application garde le dossier utilisable ou récupérable et indique la marche à suivre. Dossiers ordinaires et protégés bénéficient des mêmes garanties de récupération.

Pour la qualification Beta et la version 1.0.0, la règle de rétention implémentée en **M58** conserve chaque sauvegarde préalable vérifiée pendant **au moins 30 jours calendaires ET jusqu’à la disponibilité d’une sauvegarde indépendante vérifiée au nouveau format** (dans un espace dédié hors rotation ordinaire). La suppression reste ensuite une décision explicite et confirmée de l’utilisateur. Les garanties effectives, limites matérielles, états d’interruption et procédures sont détaillés dans [Pérennité du format et récupération](FORMAT_DURABILITY_AND_RECOVERY.md) et [Architecture](ARCHITECTURE.md).

## Portée et règle de lecture

Le cache public des cours reste indépendant du format financier. Depuis la 0.8.0, un taux de change manuel peut être saisi pour un virement multidevise ; un catalogue autonome de taux manuels reste ouvert pour la 0.9.0 Beta.

Les choix et invariants sont décrits dans [ARCHITECTURE.md](ARCHITECTURE.md). Le [manuel officiel](https://chelly.net/bankperfect/wiki/manuel.html) fournit des comportements documentés, pas une démonstration de l'interface locale complète. L'audit et la matrice de parité doivent relier chaque besoin à sa preuve, sa limite et sa validation ; la feuille de route donne l'ordre et les portes de sortie, pas un abandon des fonctions placées plus tard.

**Priorités :** P0 = préalable bloquant / protection des données ; P1 = parcours central ; P2 = complétude fonctionnelle et qualification. Une priorité ne supprime pas un besoin de parité. Les identifiants dans « Dépendances » désignent des résultats **acceptés**, pas simplement des tâches commencées. Chaque ligne dispose de sa validation. Un désaccord de fidélité reste ouvert jusqu'à arbitrage utilisateur explicite ; ne pas le résoudre en changeant discrètement le comportement.

La [stratégie d'importation](BANKPERFECT_IMPORT_STRATEGY.md) et le [format `.moneta`](FILE_FORMATS.md) définissent le périmètre de la conversion native. [UI_MENU_MAP.md](UI_MENU_MAP.md), [UI_SCREEN_INVENTORY.md](UI_SCREEN_INVENTORY.md) et [VISUAL_IDENTITY.md](VISUAL_IDENTITY.md) complètent les critères de parité et de conception.

Les sections d’historique et la planification technique numérotée conservent le contexte, les preuves et les critères des missions d’origine. Le tableau des versions ci-dessus donne les jalons actuels.

## Historique des missions

### Finitions et publication de la 0.4.0 — mission 34

La mission 34 corrige la cause réelle du champ **Sous-catégorie** vide de la saisie rapide : le modèle partagé des listes déroulantes laissait ouvrir une bordure vide au-dessus du libellé, et le champ n’était pas désactivé lorsque la catégorie ne proposait aucune sous-catégorie. Le gabarit commun masque désormais une liste vide, la saisie rapide désactive discrètement ce champ puis le réactive automatiquement. Le bouton de calculatrice utilise une icône vectorielle commune, la fenêtre de calculatrice adopte une disposition moderne compacte en conservant le moteur arithmétique qualifié, et `CheckListPicker` reprend le style Moneta hors du contrôle Windows standard avec popup arrondie, ombre légère, recherche et cases communes. La liste des référentiels suit le thème sombre. L’actualisation automatique des cours au démarrage reste activée par défaut ; une valeur fausse enregistrée par une version historique est conservée prudemment, car elle ne peut pas être distinguée d’une désactivation volontaire, et un indicateur de choix explicite est désormais enregistré (préférences schéma 5).

La migration 8 → 9 est requalifiée sur un dossier synthétique complet (soldes, virements et frais, rapprochement, budget, échéancier, rapport figé) : original intact, sauvegarde avant migration, copie vérifiée, intégrité SQLite, restauration et réouverture. Une copie au schéma 9 ne doit pas être ouverte par une Alpha 0.3.0 ; l’original schéma 8 reste utilisable avec celle-ci. Les suites Debug et Release, les rendus WPF FR/EN clair/sombre, les benchmarks 50 000 et 100 000 écritures, l’installation, la désinstallation et la mise à jour depuis la 0.3.0 sont qualifiés dans le rapport final de mission 34. [Notes de version](releases/0.4.0.md)

### Parité fonctionnelle et finalisation — mission 33B

La mission 33B termine les interfaces des référentiels (catégories, sous-catégories, tiers, modes de paiement) en réutilisant `RenameReference`, `MergeReference` et `DeleteReference` : création, renommage, fusion avec confirmation des conséquences, suppression protégée et affichage des utilisations. Refus historiques (écritures supprimées/archivées/rapprochées, instantanés de rapprochement) et coûts des opérations sont explicités. [Fenêtres et commandes](UI_MENU_MAP.md)

Le relevé multicomptes et la recherche avancée acceptent une sélection libre de comptes, l'inclusion facultative des archives et des filtres enregistrés par dossier dans les préférences locales, avec des identifiants stables pour les comptes, tiers, catégories et modes. Les colonnes du registre peuvent être masquées (hors colonnes financières essentielles), réordonnées, redimensionnées et réinitialisées ; la disposition est mémorisée par dossier dans les préférences locales. [Recherche et filtres](SEARCH_AND_FILTERS.md)

Dans **Totaux et rapports**, **Catégories des flux** devient un filtre multicatégorie à cases à cocher avec recherche, tout sélectionner/désélectionner, résumé lisible et état vide explicite. Le filtre s'applique aux flux (ventilations comprises, sans double comptage ni virements internes), pas aux soldes ; en sélection personnalisée, le graphique montre chaque catégorie sélectionnée sans regroupement « Autres catégories ». La sélection est mémorisée par dossier avec des identifiants stables. [Budgets et rapports](BUDGETS_AND_REPORTS.md)

La mission ajoute une calculatrice décimale sûre (indépendante et intégrée aux champs de montant), un bloc-notes local sauvegardé atomiquement, et une numérotation facultative des chèques par compte (numéro libre proposé, doublons refusés, historique jamais renuméroté). Les préférences restent locales et n'entrent pas dans le format `.moneta` (schéma 9 inchangé). Les champs supplémentaires Extra de BankPerfect restent à qualifier ; l'import existant les refuse toujours sans perte silencieuse. Les commandes encore grisées sont inventoriées dans la cartographie des menus.

### Audit de la 0.3.0 — mission 30

L’audit couvre le registre, les brouillons, les comptes, les sauvegardes, l’import V5 et les dépendances. Les marges du menu principal libèrent une ligne de registre supplémentaire dans la configuration étroite testée. Les branches du M ont une épaisseur uniforme mesurée perpendiculairement à leur axe. Les réserves de qualification Windows et les mesures de charge sont suivies dans les documents dédiés. [Identité visuelle](VISUAL_IDENTITY.md#finitions--mission-30) · [Performances](PERFORMANCE_AUDIT.md#mission-30--qualification-du-registre) · [Contrôles de distribution](ALPHA_RELEASE.md#revue-des-dépendances--mission-30)

Les suites Debug et Release comptent chacune 748 tests réussis, avec des compilations à zéro erreur et zéro avertissement. L’avis technique pour la qualification finale est favorable sous réserve des contrôles Windows physiques restants et de la revue du SQLite livré.

### Annuler et refaire le brouillon — mission 29

Le journal par dossier permet de rejouer les modifications validées, y compris les suppressions groupées, virements avec frais, comptes et occurrences. L’enregistrement réussi crée une nouvelle référence. Les rapprochements formels et les rapports figés délimitent l’historique. [Périmètre et garanties](UNDO_REDO.md)

### Dialogues personnalisés — mission 27

Les messages et confirmations de Moneta utilisent une boîte modale commune. Elle reprend la barre de titre, les thèmes et le focus des formulaires. Les suppressions, les brouillons et la confirmation finale d’installation proposent un choix sûr par défaut. Les sélecteurs de fichiers et l’élévation restent gérés par Windows. [Conventions des dialogues](VISUAL_IDENTITY.md#dialogues--mission-27)

### Gestion des comptes et petits écrans — mission 28

Les propriétés du compte sélectionné donnent accès à la correction du solde initial et au changement de devise des comptes vierges éligibles. Les rapprochements, écritures et références historiques déterminent les actions permises. Les dialogues suivent la surface utile du moniteur et les formulaires longs défilent au-dessus des actions. La saisie rapide tient sur une ligne avec un défilement horizontal de secours. Elle déduit le libellé de la nouvelle opération à partir du tiers ou d’un texte localisé. [Gestion des comptes](ACCOUNT_MANAGEMENT.md) · [Interface](VISUAL_IDENTITY.md#fenêtres-et-saisie-rapide--mission-28)

### Interface compacte, tableau des totaux et suppression groupée — mission 26B

La branche de développement harmonise les contrôles WPF dans les deux thèmes. Le bouton **Totaux** ouvre le tableau de l’année civile avec ses douze mois, ses regroupements et sa colonne Total. Le registre permet de supprimer en un brouillon une sélection qui comprend des opérations simples, des virements et leurs frais. Les protections financières s’appliquent à l’ensemble de la sélection. [Tableau des totaux](BUDGETS_AND_REPORTS.md#tableau-des-totaux) · [Commandes](UI_MENU_MAP.md) · [Interface](VISUAL_IDENTITY.md)

### Ergonomie de la fenêtre et du registre — mission 26

La branche de développement ajoute une barre de titre Moneta avec les commandes système, un registre arrondi, le tri global par date d’opération et une préférence d’ordre persistante. La saisie rapide ouvre les listes et le calendrier vers le haut. Les icônes de virement et les trois états de pointage restent lisibles sur une ligne sélectionnée. La carte « Solde actuel » conserve le résumé et les alertes, avec le détail du cours à la demande. [Commandes et gestes](UI_MENU_MAP.md) · [Interface et accessibilité](VISUAL_IDENTITY.md)

### Qualification et publication de la 0.2.0 — mission 25

Le canal Alpha recherche les préversions publiques sur GitHub et vérifie leur catalogue signé. Le passage de 0.1.0 à 0.2.0 se fait en lançant une fois l’installateur officiel. [Distribution et mises à jour](ALPHA_RELEASE.md) · [Notes de version](releases/0.2.0.md)

### Ergonomie quotidienne — mission 22, livrée en 0.2.0

Association Windows des dossiers `.moneta`, saisie rapide sous le registre, séparateurs décimaux indépendants de la langue, espacement des commandes et densité mémorisée. La consultation d’un cours historique dans la fenêtre des cours conserve son propre contexte. Une estimation courante privilégie la publication officielle applicable la plus récente disponible. Les rapports et virements historiques conservent leurs règles de valorisation. [Notes de version](releases/0.2.0.md)

### Français et anglais — mission 20

La 0.2.0 comprend les ressources d’interface françaises et anglaises, le choix persistant de la langue et l’actualisation à chaud. [Internationalisation et qualification](LOCALIZATION.md)

### Échéancier — mission 14

Les programmations de recette, dépense et virement, les retards, les reports et le journal de décisions sont intégrés au schéma 7. La confirmation suivie de Ctrl+S utilise la transaction du registre. [Échéancier](SCHEDULED_TRANSACTIONS.md)

### Valorisation historique — mission 15

Moteur en lecture seule pour les flux à leur date et les soldes à la date d’arrêté. Les chemins, dates, valeurs et nominaux restent dans la preuve exportable. Les résultats indisponibles et les dates futures ont des statuts distincts. [Moteur historique](HISTORICAL_FX_ENGINE.md)

### Budgets, rapports et graphiques — mission 16

Budgets mensuels, tableaux, graphiques et rapports figés sont livrés. Les rapports signalent la couverture et séparent le stock, les flux et la prévision. [Budgets et rapports](BUDGETS_AND_REPORTS.md)

### Missions 17 et 18 — préparation de la première Alpha publique
- **Mission 17 — Identité et finitions WPF.** Symbole officiel et icône Windows, palettes bleu nuit et turquoise, contraste élevé, registre, formulaires et synthèse des rapports modernisés. Les parcours et les limites de qualification sont documentés. [Identité visuelle](VISUAL_IDENTITY.md)
- **Mission 18 — Candidat Alpha 0.1.0.** Installateur Windows par utilisateur et mise à jour signée mise à l’essai dans Hyper‑V. L’ouverture du dépôt et la publication sont des décisions distinctes après l’audit de confidentialité. [Qualification du candidat](ALPHA_QUALIFICATION.md)

### Sauvegardes versionnées — mission 13

L’automatisation locale, l’historique et la restauration vers une nouvelle copie sont livrés. Avant Alpha, exercer la récupération sur un deuxième volume physique avec plusieurs systèmes de fichiers, et observer les incidents réels d’espace disque et de permissions. [Contrat de récupération](AUTOMATIC_BACKUPS.md)

### Recherche et registre multicompte — mission 12

Recherche et filtres combinés sur les opérations enregistrées, vue multicompte, tri stable et navigation par UUID livrés. Une piste pour la mission 13 consiste à améliorer les référentiels de tiers, catégories et modes avec des sélecteurs explicites, puis à étudier les filtres nommés. La valorisation historique reste une exigence pour les futurs rapports multidevises. Chaque dépense sera convertie au cours applicable à sa date. [Recherche et filtres](SEARCH_AND_FILTERS.md)

### Gestion des comptes — mission 11

Propriétés descriptives, ordre persistant, archivage, réactivation, consultation de l’historique et suppression confirmée d’un compte vierge sont disponibles dans Moneta. Les dossiers antérieurs passent au schéma 6 sur copie. [Règles de la mission 11](ACCOUNT_MANAGEMENT.md)

### Première conversion financière — mission 10C

Import V5 EUR borné avec aperçu, consentement et vérification exhaustive avant publication. BP-F00 à F02 constituent le périmètre positif de référence. BP-F03 qualifie le refus pour précision excessive. [Matrice](BANKPERFECT_COMPATIBILITY_MATRIX.md#périmètre-de-conversion-10c)

### Qualification complémentaire — mission 10D

Le corpus BP8 fictif couvre désormais une ouverture négative R, une date de pointage antérieure au jour comptable et plusieurs virements pouvant partager date, comptes et montant. Suivre les limites par cas avant d’élargir la conversion à d’autres builds ou devises. [Matrice de qualification](BANKPERFECT_COMPATIBILITY_MATRIX.md#extension-qualifiée-en-mission-10d)

Pour une mission suivante, compléter les variantes natives encore ouvertes et qualifier les limites de volume et la reprise après interruption. L’évolution pour les montants sous le centime et la valorisation historique des futurs rapports ont des études séparées. [Précision historique](HISTORICAL_MONEY_PRECISION.md) · [Valorisation historique](HISTORICAL_FX_VALUATION.md)

### Robustesse et bilan — mission 10E

La relance après arrêt repart de la source. Le corpus synthétique d’EUR exerce la conversion exhaustive et la restauration jusqu’à 50 000 lignes. La prochaine reprise du développement courant peut s’appuyer sur ce périmètre et un pilote ciblé avec des dossiers fictifs supplémentaires. Priorités restantes pour élargir l’import. Qualifier séparément les autres builds, devises et signatures d’ouverture, et mesurer les reprises sur d’autres systèmes de fichiers.

Les futurs budgets et rapports valoriseront chaque dépense passée avec le cours applicable à la date de cette dépense pour toute devise prise en charge. [Qualification 10E](BANKPERFECT_QUALIFICATION_10E.md) · [Valorisation historique](HISTORICAL_FX_VALUATION.md)

### Lecteur diagnostique C# — mission 10B

B02/B03 disposent d’une bibliothèque .NET 10 et d’une CLI interne. Lecture seule des quatre fixtures BP8 V5, provenance source, décimaux exacts, liens réciproques, diagnostics bornés et couverture JSON. [Résultats](BANKPERFECT_FIXTURES.md#qualification-c--mission-10b)

B04–B06 restent à traiter lors d’une mission ultérieure. Approuver les règles d’ouverture, UID, pointage, monnaies et provenance puis étendre le corpus aux domaines manquants avant de décider d'une conversion. Le cas `0,0001 EUR` exige une décision explicite.

### Étude du format et qualification — mission 10A

| Résultat | Validation / réserve |
|---|---|
| Source amont figée | BankPerfect **9.13.0**, MIT, commit `990f5c7f712dab07c7fefc2921cbf60beee7f6b1`, copie séparée ; codec V5 MIT attribué, aucun code propriétaire BankPerfect 8 intégré |
| Spécification V5 | Codec/substitution, encodage, en-tête, comptes, opérations, Extra et identités documentés avec symboles/lignes et niveaux de preuve ; V6/UCL/Shuffle distingués |
| Épreuves amont | **11 tests ciblés réussis**, séparés de la confrontation native ; sonde fictive montrant replis/renumérotation et panics Unicode/UID maximal |
| Référence BP8 | **8.0.0.373**, EXE public identique ; installation interactive propre dans l'invité après échecs initiaux, identité privée non lue ; aucune modification de la référence |
| Corpus | **F00..F03 produits et comparés**, hashes inchangés après lecture ; ouverture R, recette/dépense, liens réciproques, NP/P/R/date manuelle, hiérarchie et **0,0001 EUR** ; namespace 10A distinct de F00..F22 |
| Décisions proposées | C# strict/borné, Rust contre-vérification ; ouverture zéro/toutes lignes proposée. Pointage étayé pour ce build ; **fraction sous centime, provenance, autres devises/versions et domaines absents** à arbitrer |
| Non-régression | Builds Debug/Release : zéro erreur/avertissement ; **516 tests réussis par configuration**, aucun échec/ignoré ; moteur financier et SQLite schéma 5 inchangés |

Documents : [recherche](BANKPERFECT_FORMAT_RESEARCH.md), [mapping](BANKPERFECT_MAPPING.md), [matrice](BANKPERFECT_COMPATIBILITY_MATRIX.md), [fiches](BANKPERFECT_FIXTURES.md), [stratégie et trois options](BANKPERFECT_IMPORT_STRATEGY.md#imp-10--choix-dimplémentation-et-passage-vers-10b).

Ce sous-corpus fonde la qualification diagnostique de 10B. Budgets, échéances, ventilation, autres devises et variantes historiques restent à éprouver.

### Consolidation et préparation — mission 9

| Résultat | Validation / réserve |
|---|---|
| Diagnostic CPU | Même PID/TID pour CPU et JIT ; compilation étagée transitoire démontrée, contre-vérification layout/GC et contrôles natifs répétés. Une reprise tardive non entièrement attribuée reste signalée ; pas de commutateur runtime livré |
| Démarrage et volumes | Sans dossier, vide, 12/10 000 opérations et démonstration ; deux thèmes, visibilité/minimisation, réseau isolé et actualisation. Objectif interactif <2 s non garanti ; HWND/UIA distincts du premier pixel composé |
| Corrections WPF | Contenu d'onglet clair lisible, rapprochement défilant à petite hauteur, champs nommés pour UIA ; 64 combinaisons contrôlées, 125 % matériel seulement |
| Fiabilité | 516 tests Debug/Release conservés ; parcours Windows clair/sombre, erreur d'écriture/brouillon/reprise, P/R et virements/frais, sauvegarde/restauration comparées ; aucun changement financier ou de schéma |
| Préparation native | [Source publique BankPerfect 9 MIT et V5](BANKPERFECT_FORMAT_RESEARCH.md) identifiée, [mapping et décisions](BANKPERFECT_MAPPING.md) documentés ; aucun corpus local, lecteur ou conversion réalisé |

[Mesures, méthode et limites](PERFORMANCE_AUDIT.md). B01 progresse grâce à la description publique pertinente ; **B02/B03 ne sont pas clos** : corpus légitime, preuve de version et conventions restent indispensables. La suite Mission 10 doit commencer par BP-F00/F01/F02/F03 et extensions réellement utilisées, puis confronter V5 et données aux attentes. Un lecteur passif futur ne sera pas présenté comme un import complet ; provenance, inconnus et pertes doivent rester explicites. Aucun budget, échéancier ni redesign lancé.


### Cours et valorisations — missions 8 à 32

| Résultat livré | Portée / limite |
|---|---|
| Découverte et acquisition | **Outils → Cours de change…**, table officielle avec nominaux ; source/date, Consulter le cache, Actualiser et Annuler la requête ; ancienne entrée Actualiser les cours officiels active |
| Choix de source | EUR/RUB par CBR, EUR/BYN par NBRB, RUB/BYN au choix dans les paramètres avec NBRB par défaut. Chaque paire est symétrique. |
| Démarrage | Activé par défaut pour les nouvelles préférences. Moneta conserve le choix enregistré, charge les deux banques en arrière-plan et réutilise les publications du jour reçues depuis six heures au plus. |
| Dates et absence de cours | Dernière publication d’effet ≤ date de valorisation, âge maximal 31 jours ; ancienneté/date réelle explicites, futur conservé mais non utilisé avant effet, cours manquant/périmé non inventé ; jusqu’à sept dates antérieures interrogées pour publication absente, pas de retry HTTP/réseau |
| Historique hors ligne | Cache SQLite distinct du financier, réponse originale et SHA-256, publications immuables/corrections ajoutées ; 100 entrées récentes affichées, archives plus anciennes consultables par date, aucune purge automatique |
| Montant et solde | Convertisseur de montant français et équivalent estimé du compte sélectionné ; natif toujours réel et visible, source/effet/récupération/cache affichés, arrondi final au pair ; aucune modification des écritures ou de l’état modifié |
| Calcul d’agrégat | **Comptes → Total des comptes** et en-tête de **Totaux**. Le calcul additionne les contre-valeurs exactes avant un arrondi unique. Toute cotation manquante rend le total incomplet. |
| Erreurs et sécurité | Annulation/génération empêchant une réponse périmée de remplacer le choix courant ; mémoire validée conservée après échec de cache, persistance non confirmée signalée ; HTTPS officiel fixe sans données financières, cookies/redirections, DTD/résolution XML externe interdits |
| Virements et persistance | Deux montants réels, frais, rapport et source déclarée figés ; aucune suggestion de cours appliquée ; schéma financier 5, Save, sauvegardes et restauration conservés |
| Preuves acquises | Debug/Release : 0 erreur/avertissement, **516 tests réussis par configuration**, aucun échec/ignoré ; clients .NET réels HTTP 200 NBRB/CBR, Windows-1251, parcours WPF clair/sombre, redémarrage, cache hors ligne, annulation sous réseau retenu et retour réseau ; refus des anciennes unités BYR/RUB, fichier financier entier inchangé. Mesures et limites dans le README |

La [documentation XML CBR](https://www.cbr.ru/development/SXML/) a été consultée et les deux endpoints publics effectivement vérifiés. La [page d’aide NBRB](https://www.nbrb.by/apihelp/exrates) a expiré dans l’outil de lecture ; réponses API vérifiées ne signifient pas contrat complet, quotas ou horaires garantis. F01 garde cette réserve documentaire. F02 est livré pour cours/cache, convertisseur de montant et solde individuel, **pas** taux manuel ni total d’interface. Le [README](../README.md#preuves-acquises-de-mission-8) sépare les preuves courantes des campagnes historiques 7C/7B ; leur nombre de tests et leurs performances ne sont pas ceux de mission 8.

**Priorité de consolidation avant le prochain pilote :** profiler l’activité CPU visible, élevée et variable au dernier intervalle mesuré ; aucun « CPU nul » ni correctif causal déclaré en mission 8. Qualifier aussi la fenêtre composée, les moniteurs/DPI et les conditions documentaires des fournisseurs. Le corpus `.bp` synthétique peut être préparé séparément ; aucun import, budget ou échéancier n’est commencé implicitement.

### Livraison des virements liés — mission 7C, historique

| Résultat livré | Validation / limite |
|---|---|
| Principal même devise ou multidevises | Deux comptes actifs distincts, montants principaux positifs natifs exacts ; égalité hors frais en même devise, deux montants réellement saisis sinon ; aucune conversion imposée |
| Rapport et source | Crédit/débit hors frais, reçu pour 1 unité source ; opérandes exacts conservés, quotient seulement approximatif ; date/source déclarées non vérifiées, pas de cours officiel |
| Frais séparés | Débit source/cible/troisième compte actif en devise native ; positif au premier ajout, zéro conservant UUID/compte/lien ensuite ; première jambe ajoutable, pas de retrait/remplacement |
| Cycle complet | Brouillons avant premier fichier, Save/SaveAs, révisions d’entité et de jambes indépendantes, refus demi-patch/édition isolée, suppression logique atomique ; comptes existants immuables |
| Interaction 7B | NP/P/R indépendants, correction P conservant date/état ; n’importe quelle jambe R, frais compris, protège l’ensemble ; réouverture/libération puis Save préalable |
| Schéma 5 / archives | Deux tables additives, `Transaction` et instantanés V1 inchangés ; migration 1..4 sur copie, représentation/historique et certificats originaux préservés ; digest/sauvegarde/restauration couvrant tout le graphe |
| Interface | Opérations → Virement et outil existant, Ctrl+Maj+T limité au registre ; ouverture/suppression d’ensemble et navigation UUID vers page de 100, commandes liées explicitement Moneta |
| Qualification | Debug et Release : 329 tests réussis, aucun échec ni ignoré ; parcours Windows synthétique clair/sombre de création/correction/frais, suppression du brouillon entier, P/R indépendants, consultation/refus R, Save, fermeture/réouverture, sauvegarde à chaud/restauration ouverte ; mesures et portée de l’inspection visuelle dans le README |

Le [README](../README.md#vérifications-observées-de-mission-7c) donne chiffres et portée des observations **historiques 7C**. Les **261 tests Debug/Release de 7B** ci-dessous sont historiques ; les 68 cas supplémentaires de 7C les complètent. Restent à qualifier : conventions utilisateur, rendu composé natif/accessibilité/multi-DPI, frontières matérielles de panne et volumes plus importants ; ces réserves ne signifient pas que les virements restent à implémenter.

**Suite recommandée à l’issue de 7C, désormais réalisée en mission 8 pour cours/cache et valorisation individuelle :** F01/F02 et séparation du rafraîchissement T02 ci-dessus. Aucun connecteur réseau ni import BP n’avait été ajouté à 7C ; ce constat historique n’exclut pas les connecteurs mission 8. La future provenance d’import doit relier des UUID Moneta stables à des identifiants source effectivement démontrés, jamais inventer un faux corpus BankPerfect.

### Livraison du pointage et rapprochement — mission 7B

| Résultat livré | Validation / limite |
|---|---|
| Pointage individuel/multiple | NP/P via colonne, P/Espace, commandes partagées ; lot atomique, dates séparées, futurs refusés pour nouveau pointage ; sélection souris/clavier et garde des champs texte exercées |
| Soldes exacts | Actuel = ouverture + actifs ; pointé = ouverture + actifs P/R ; non pointé = actifs NP ; devise native, aucune prévision ni valorisation fictive |
| Relevé bancaire | Ouverture du compte puis clôture précédente, fin cohérente, candidats et écart nul plus invariants de chaque référence/révision |
| Correction traçable | Dernier relevé actif rouvrable avec motif/confirmation ; états antérieurs restaurés, instantanés/événements conservés ; R héritées traitées explicitement sans relevé inventé |
| Frontière de sauvegarde | Lot de validation/réouverture/libération à enregistrer avant toute autre mutation du registre ; échec conserve le brouillon, navigation autorisée |
| Schéma 4 et archives | Migration additive 3 → 4 sur copie, représentation v3 conservée ; concurrence/empreintes et restauration incluent opérations, sessions, snapshots et événements |
| Qualification | 261 tests Debug/Release ; parcours WPF réel et comparaison des restaurations ; inspection des arbres visuels clair/sombre, réserve sur capture composée native et mesures détaillées dans le README |

**Contexte historique avant 7C :** la validation utilisateur des conventions NP/P/R et de la fenêtre composée, ainsi que le coût des candidats sur gros dossier, restaient à qualifier. Les virements liés, y compris multidevises et frais, ont depuis été livrés en 7C, puis cours/cache en mission 8 ; l’import `.bp` reste distinct.

### Livraison du registre financier — mission 7A

| Résultat livré | Validation / limite |
|---|---|
| Schéma 3 normalisé | Opérations/référentiels à UUID stables, précision entière exacte ; migration additive 2 → 3 sur copie et chaîne 1 → 2 → 3 |
| Recettes/dépenses et corrections | Dialogue validant, brouillons conservés après erreur, même UUID et révision attendue ; Ctrl+S seul commit durable |
| Suppression contrôlée | Confirmation, marqueur conservé dans SQLite/sauvegardes, aucune suppression financière depuis un champ texte ; pas encore de corbeille ou historique complet |
| Registre et soldes | Pages réelles de 100, virtualisation conservée, solde initial + mouvements actifs, aucun total de page présenté comme solde du compte |
| Référentiels | Catégories/sous-catégories, tiers et modes personnalisés réutilisables ; gestion avancée/renommage/modèles de tiers encore absents |
| Concurrence et sauvegardes | Tous les champs d’opérations/références/tombstones inclus dans les comparaisons ; SaveAs préserve aussi les opérations non affichées |
| Qualification | 168 tests Debug et Release, 97 cas antérieurs conservés ; parcours Windows réel Light/Dark, fermeture/réouverture, sauvegarde/restauration et comparaison complète ; mesures et limites dans le README |

La mission 7B ci-dessus prolonge ce registre sans remplacer ses invariants. « Rapproché » n’est plus une simple bascule manuelle ; un relevé formel est exigé pour les nouveaux R. Cette convention Moneta réversible reste à valider contre les habitudes utilisateur BankPerfect.

S01/U01 couvrent maintenant registre, rapprochements simples et virements liés 7C, pas ventilations/filtres ni toute la parité. S02 reste manuel ; S03 couvre les schémas connus **1/2/3/4/5** ; S04 conserve ses limites matérielles. Le corpus `.bp` synthétique et sa spécification restent nécessaires indépendamment du registre.

### Livraison de persistance — mission 6

| Résultat livré | Validation / limite |
|---|---|
| Dossier vierge, création et ouverture `.moneta` | Schéma 2, identité contrôlée, UUID et dates stables, isolation ; aucune injection des 3 200 opérations fictives |
| Comptes multidevises persistants | Plusieurs comptes EUR/BYN/RUB et même devise, registre extensible, montant entier exact ; aucune limite produit de cardinalité ; pas encore d'édition/suppression de compte |
| Enregistrement manuel / Enregistrer sous | Ajout en mémoire marqué modifié, commit atomique seulement sur Enregistrer ; nouvelle copie sans écrasement pour Enregistrer sous ; proposition à la fermeture |
| Sauvegarde et restauration manuelles | API SQLite, copie autonome et manifeste final ; restauration vers nouveau chemin, réouverture/comparaison complète, dossier courant conservé |
| Versionnement et erreurs | Migration connue du brouillon interne 1 → 2 sur copie ; refus de schémas/versions inconnus ; conflits externes et fichiers compagnons protégés |
| Résistance observée | Verrous, rollback, checkpoint bloqué puis reprise ; processus tué après commit WAL et pendant transaction non validée, récupération exacte ; pas une coupure électrique matérielle |
| Qualification | Résultats des tests, parcours WPF réel Light/Dark et mesures dans le README ; disque plein forcé et tous supports/moniteurs restent à qualifier |

**Ordre proposé après mission 6, conservé comme historique :** accepter le cycle manuel et le format sur dossiers synthétiques, ajouter les opérations, qualifier les sauvegardes puis change daté et transferts. Depuis, 7A/7B/7C ont livré registre, rapprochements et transferts sans attendre les cours officiels. Obtenir le corpus `.bp` fictif nécessaire à B02/B03 reste indépendant, sans remplacer l’objectif natif par CSV.

**État historique de mission 6 :** S01 couvrait dossiers/devises/comptes ; U01 attendait la saisie d’opérations et S03 une seule transition interne. Les extensions 7A/7B/7C et leur couverture courante sont précisées ci-dessus. S02 reste partiel sans cadence/rétention automatiques, S04 demeure une qualification ouverte malgré les preuves de processus interrompu, S05 n’est pas commencé.

### Consolidation indépendante — mission 6.1

97 tests Debug/Release, trois protections de session confirmées, six cas de sauvegarde/verrou/readonly ajoutés et classification d'erreur de source verrouillé corrigée. Diagnostic CPU : pic attribué au thread de compilation étagée .NET, sans preuve de boucle WPF ; toutes les occurrences prolongées précédentes ne sont pas expliquées avec certitude. Aucun commutateur de désactivation des optimisations ni refonte livré. [Rapport, mesures et réserves](AUDIT_MISSION_6_1.md).

La mission 7A a réalisé le registre simple et le schéma 3 ; 7B a ajouté pointage/rapprochements et schéma 4 ; **7C a livré les virements et leurs règles liées, schéma 5**, sans service de cours à cette date. La mission 8 ajoute ses connecteurs/cache séparés sans migration financière.


### Livraison de préparation fonctionnelle — mission 5

- Sélection de texte distincte de la sélection de ligne : cause WPF adorner reproduite, correction partagée et contrôles Light/Dark actifs/inactifs/readonly/désactivés observés.
- Comptes de démonstration ajoutables/sélectionnables en mémoire, sans plafond produit, plusieurs comptes par devise ; référentiel extensible et affichage sans taux inventé.
- Thèmes déplacés dans Affichage, préférences conservées ; cinq rubriques Options. Mise à jour et cours : choix enregistrables uniquement, aucun service actif.
- 29 tests Debug/Release et scénarios Windows ; performances et témoin de l'ancien commit dans le README. Les tests initiaux sont conservés.
- Cette livraison historique préparait la persistance/sauvegarde désormais livrée partiellement en mission 6. Services NBRB/CBR et mises à jour signées restent des lots séparés ; les préférences seules ne ferment aucun jalon d'importation native ou de durabilité.


### Livraison de présentation — mission 4

Disposition rétablie : ordre des menus confirmé par capture, outils, panneau gauche réglable, registre avec modes et catégories à deux niveaux, filtres désactivés et ligne compacte readonly. Thèmes Light/Dark fonctionnels, contraste Windows prioritaire, pictogrammes originaux et aucun package graphique. Calculs et 12 tests de mission 3 conservés ; aucune persistance, importation ou prévision ajoutée.

Les résultats Windows, conditions de mesure et limites de qualification figurent dans le [README](../README.md). Les essais de mise à l'échelle synthétiques ne remplacent pas une campagne sur plusieurs moniteurs physiques. L'étape suivante reste la validation visuelle utilisateur, puis le lot financier/persistance autorisé séparément ; la refonte ne clôt aucun jalon natif `.bp` ou de durabilité.


### Livraison intermédiaire autorisée — mission 3

| Élément | État vérifié / limite |
|---|---|
| Solution et quatre projets | Moneta.slnx ; App WPF, Core, Infrastructure de données fictives, Tests MSTest ; SDK 10.0.401 présent, aucune dépendance système installée |
| Navigation en mémoire | Quatre comptes EUR/BYN/RUB/épargne, changement réel de relevé, sélection/détail, dates et nombres français ; solde initial et flux calculés en decimal, aucune consolidation de devises |
| Interface | Huit colonnes, clavier, défilement 3 200 lignes EUR, colonnes redimensionnables, détail en lecture seule ; menus futurs désactivés, ordre provisoire annoncé |
| Validation | Debug/Release : zéro erreur/avertissement ; 12 tests réussis dans chaque configuration ; UI Automation et inspection visuelle à 125 %, fenêtre normale/minimale ; fermeture par menu vérifiée |
| Performances | Mesures réelles et limites dans le README ; démarrage à chaud observé sous 2 s, objectif RAM <100 Mo non atteint ; autres facteurs DPI à tester |
| Stockage et migration | Aucun fichier `.moneta`, fournisseur SQLite, lecteur `.bp`, API de taux ou sauvegarde implémenté ; aucun jalon natif/persistance acquis |

Ce lot constitue une **validation partielle des intentions U01**, pas une réalisation du parcours ouvrir/saisir/enregistrer. Il ne clôt ni B03, ni D01–D03, ni S01–S05, ni U01–U04 dans leur totalité. L'autorisation de mission 3 permet ce prototype sans attendre le diagnostic natif ; elle ne contourne pas les portes de sûreté avant utilisation financière réelle.


## 1. Avant toute programmation : preuves et validation utilisateur

| ID / priorité | Livrable proposé | Dépendances | Critère de validation précis |
| --- | --- | --- | --- |
| E01 / P0 | Compléter l'inventaire documentaire avec version, source, fonction, écran/menu/raccourci et niveau de certitude. Séparer manuel, script local, observation utilisateur et proposition Moneta. | Audit et matrice de parité documentaires disponibles. | Chaque besoin possède une preuve liée ou le statut « inconnu » ; pas de menu complet, ordre complet ou écran exact déclaré observé sans capture. Les pages modifiées en 2016 ne sont pas attribuées sans preuve à une version de 2015. |
| E02 / P0 | Demander à l'utilisateur des captures légitimes de son BankPerfect sur un **dossier synthétique**, sans ouvrir ses comptes privés : fenêtre principale, menus, saisie intégrée/séparée, comptes, pointage, filtres, champs supplémentaires, transfert, échéancier, budget, rapports, bourse, sauvegarde/restauration et options pertinentes. | E01. | Captures sans données personnelles, version et scénario notés ; champs, libellés, ordre et états lisibles ; éléments absents de capture conservés comme inconnus. La mission présente ne lance aucun binaire pour les obtenir. |
| E03 / P0 | Définir avec l'utilisateur un jeu synthétique de référence : deux dossiers indépendants ; plusieurs comptes EUR/BYN/RUB ; soldes initiaux connus ; crédits/débits identiques légitimes ; dates égales, accents/séparateurs ; trois états de pointage ; ventilation ; transferts avec/sans frais ; échéances et champs personnalisés ; titres si utilisés. | E01 ; E02 pour les écrans nécessaires. | Liste de données et résultats attendus approuvée, sans identité bancaire réelle ; totaux de contrôle débit/crédit, soldes finaux et soldes pointés/rapprochés par compte/devise ; relations attendues et scénarios d'erreur explicités. Aucun montant de devises différentes additionné sans politique explicite. |
| E04 / P0 | Caractériser les exports neutres du jeu synthétique : CSV/QIF/XML et autres formats nécessaires ; comparer compte actif/visible et mode tous comptes ; inventorier transformations et informations absentes. | E03 ; exports fournis par l'utilisateur. | Pour chaque format/options, tableau champs présents/absents/transformés, compte(s), filtre(s), encodage, dates et nombre de lignes. XML multicomptes et option CSV multicomptes distingués du cas visible ; absence de liens/champs/échéances signalée. Aucun export présumé sauvegarde intégrale. |
| E05 / P0 | Arbitrer divergences documentaires et comportements à risque : sauvegarde explicite/automatique et annulation, FTP/mail/raccourcis, inversion des monnaies, actualisation des titres, simulation d'échéances insérant des lignes, doublons, lignes inutiles, menus divergents. | E01–E04. | Décision utilisateur datée pour chaque écart : comportement historique, proposition sûre, effet visible, raccourcis conservés/modifiés et raison. Les désaccords sur menus Remplacer/Reçu, totaux par tiers et critères de masquage ne sont pas gommés par une supposition. |
| E06 / P0 | Obtenir l'autorisation distincte de commencer la programmation après examen des inconnus ; confirmer modalités de stockage/sauvegarde, arrondis, couverture BP et écarts de parité, pas redemander le choix de stack déjà décidé. | E01–E05 ; diagnostic B03 ; architecture et FILE_FORMATS. | Accord utilisateur explicite sur les parcours et risques restants, licences candidates et lots autorisés. Si B03 est bloqué, aucune promesse de date native ni substitution CSV implicite ; une poursuite séparée doit être décidée. **Sans autorisation, aucun projet ni application provisoire.** |

Les sources de ces portes sont le [fichier multi-comptes](https://chelly.net/bankperfect/wiki/La%20gestion%20des%20comptes.html), les [opérations et trois états de pointage](https://chelly.net/bankperfect/wiki/Les%20operations%20de%20base.html), les [champs supplémentaires](https://chelly.net/bankperfect/wiki/Les%20champs%20supplementaires.html), les [raccourcis](https://chelly.net/bankperfect/wiki/Recapitulatif%20des%20raccourcis%20clavier.html) et les [imports/exports documentés](https://chelly.net/bankperfect/wiki/Import-export-donnees.html). Les exceptions locales sont établies par `reference-bankperfect/Scripts/Export XML/export_xml.py:22-40` et `reference-bankperfect/Scripts/Export CSV/export_csv.py:35-69,177-186`. Ces constats motivent E04 ; ils ne prouvent pas un aller-retour sans perte.

### Voie native `.bp` prioritaire

| ID / priorité | Livrable proposé | Dépendances | Critère de validation |
|---|---|---|---|
| B01 / P0 | Rechercher la documentation publique, exploiter les informations de l'API des scripts déjà audités et confronter les exports/imports, dans cet ordre. | E01 ; audit initial et stratégie d'importation. | Registre des sources/méthodes, faits/inférences/inconnus séparés ; aucune API hôte présentée comme schéma binaire ; limites des exports explicites. L'annonce historique d'une protection ne devient pas un algorithme supposé. |
| B02 / P0 | Recevoir le corpus strictement fictif puis comparer des changements isolés et plusieurs sauvegardes du même état. | B01 ; E03 ; production des fichiers par l'utilisateur ou autorisation distincte d'exécution. | Cas vide/compte/opérations/multicomptes/virement/pointage/catégories/ventilation/échéancier/devises, plus budgets/notes/champs/paramètres, selon le protocole ; SHA-256, tailles, valeurs attendues et différences observées consignés. Sans fichier : « non produit/non observé », jamais un résultat inventé. |
| B03 / P0 | Établir la spécification empirique du format de données et le diagnostic de faisabilité légale/technique, sans programmer le lecteur. | B01–B02 ; E04 comme témoins de contenu. | Versions et grammaire étayées par corpus indépendant, champs/reliquats inconnus et protections décrits. Analyse binaire uniquement de copies fictives, sans exécution ni contournement. Si protection/méthode intrusive requise : arrêt et validation préalable, pas de décodage de force. |
| B04 / P0 | Programmer ultérieurement le lecteur indépendant des seules versions `.bp` démontrées ; staging passif et provenance. | E06 ; B03 ; D01–D03. | Corpus à attentes exactes, fichiers tronqués/versions inconnues/tailles malformées rejetés proprement ; source jamais modifiée ; aucun pickle, règle ou composant BankPerfect exécuté. Chaque objet attendu identifié, pas seulement un nombre d'opérations non nul. |
| B05 / P0 | Réaliser Fichier > Ouvrir `.bp`, proposition de conversion, rapport puis création protégée d'un nouveau `.moneta`. | B04 ; U01–U02 ; S01–S03 ; T01 pour transferts. | Empreintes originales inchangées, stabilité source démontrée, destination sans écrasement ; rapport comptes/opérations/soldes/relations/inconnus, états complet/partiel/bloqué ; annulation/erreur ne publie pas de fausse réussite. Les données dont le module cible manque interdisent un résultat « complet ». |
| B06 / P0 | Qualifier la conversion native de bout en bout sur versions ciblées et jeux indépendants. | B05 ; S04 ; P01–P05 pour toutes les données transportables. | Toutes les rubriques du rapport et de la matrice de données confrontées aux valeurs attendues ; exactitude des soldes et des relations vérifiée ; sauvegarde/restauration et réouverture du `.moneta` réconciliées ; aucune information perdue déclarée reprise. Version non couverte explicitement refusée. |

État 10A : B01 et la spécification sourcée progressent ; **B02/B03 disposent de quatre fixtures comparées**, mais budgets/échéances/ventilation/devises/protections, répétitions et autres versions restent à qualifier. B04–B06 attendent autorisation et règles acceptées. Ni ces quatre succès de lecture ni un export multicomptes ne certifient la migration complète.

### Identité originale, validation séparée

| ID / priorité | Livrable proposé | Dépendances | Critère de validation |
|---|---|---|---|
| G01 / P1 | Étudier ultérieurement des directions graphiques originales et la lisibilité, sans changer l'organisation de navigation. | E02 ; VISUAL_IDENTITY ; validation séparée du travail graphique. | Choix utilisateur de la direction, des conventions et des essais ; aucune ressource BankPerfect ni pack réutilisé ; aucune identité définitive présumée dans cette mission. |
| G02 / P1 | Créer et valider les ressources originales puis vérifier leur provenance dans toute la chaîne de livraison. | G01 ; autorisation du lot graphique ; E06 avant intégration applicative. | Icônes et futures ressources documentées, cohérentes et lisibles ; contraste/focus/High Contrast et DPI 100/125/150/200 % exercés ; aucun actif de la référence dans source, compilation, documentation graphique distribuée ou installateur. |


## 2. Domaine exact et contrat de calcul — après autorisation seulement

| ID / priorité | Livrable proposé | Dépendances | Critère d'acceptation futur |
| --- | --- | --- | --- |
| D01 / P0 | Spécifier montants, sens, devises/périodes, échelles, quantités/prix, taux, bornes et arrondis ; séparer dates métier et horodatages UTC. | E06 ; E03 et arbitrages E05. | Exemples chiffrés approuvés pour 0,1 + 0,2, valeurs positives/négatives, milieu d'arrondi ±0,005, échelles 0/2/3, limites Int64 et decimal, division non finie et valeur non représentable. Montants comptabilisés exacts en unités mineures ; taux/prix textuels invariants exacts ; aucune dépendance à la culture de l'OS. |
| D02 / P0 | Réaliser ultérieurement le domaine et ses tests de calculs indépendants de WPF/SQLite. | D01. | Résultats exacts attendus, débordement et division par zéro visibles, aucune conversion par `double`/`float`, arrondi final explicite et politique identifiée. Toute fraction rejetée est expliquée, pas tronquée ; aller-retour sérialisation décimale sans altération ; culture fr-FR/invariante et dates autour des changements d'heure couvertes. |
| D03 / P1 | Définir opérations, catégories/sous-catégories, tiers modèles, modes, trois états de pointage et ventilation ; cycle de correction/suppression selon décision utilisateur. | D01–D02 ; E03. | Solde initial + crédits − débits = solde attendu par devise ; états et dates préservés ; ventilation totalisant exactement l'origine, sans double comptabilisation ; répartition négative traitée selon cas approuvé ; renommage de référentiel ne casse pas les opérations. Une correction volontaire conserve révision antérieure, date et raison ; aucun recalcul de cours/règle ne modifie implicitement l'historique. |

Fondements techniques : [précision de decimal](https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/builtin-types/floating-point-numeric-types), [arrondi explicite](https://learn.microsoft.com/en-us/dotnet/api/system.decimal.round?view=net-10.0), [types SQLite et affinités](https://www.sqlite.org/datatype3.html), [agrégats et débordement](https://www.sqlite.org/lang_aggfunc.html#sumunc). Les critères ci-dessus ne sont pas une revendication de tests déjà exécutés.

## 3. Persistance fiable avant données utilisateur

| ID / priorité | Livrable proposé | Dépendances | Critère d'acceptation futur |
| --- | --- | --- | --- |
| S01 / P0 | Choisir fournisseur/version SQLite corrigés et maintenus ; réaliser format `.moneta`, identité/version, schéma contraint, clés et transactions. | E06 ; D01–D03 ; FILE_FORMATS. | Deux dossiers isolés, plusieurs comptes par dossier ; fichier SQLite arbitraire ou version future non ouvert en écriture ; relecture exacte des montants/taux ; contraintes et références actives ; aucune somme financière flottante. Le correctif WAL requis est vérifié dans le moteur réellement embarqué, pas déduit du seul nom du package. |
| S02 / P0 | Réaliser sauvegarde automatique cohérente par API SQLite, déclenchements/cadence et rétention validés, manifeste minimal, vérification et restauration vers une copie distincte avant bascule. | S01 ; arbitrage E05 sur l'enregistrement. | Déclenchements et échec de destination externe observés, hors ligne compris. Sauvegarde prise alors que des commits existent en WAL, puis restauration réelle réussie ; empreinte, `integrity_check`, `foreign_key_check`, comptes, soldes, dates, champs et liens concordants. Destination inaccessible/disque plein ne détruit ni source ni dernière sauvegarde valide ; fichier partiel jamais annoncé valide. |
| S03 / P0 | Réaliser migrations numérotées et reprise contrôlée, sauvegarde validée avant migration. | S01–S02. | Migration de chaque version supportée avec mêmes comptes/soldes/liaisons ; interruption à chaque étape et manque d'espace sans perte de l'original ; réouverture d'une version future en écriture refusée clairement ; aucun retour arrière implicite ni création de base vide sur erreur. |
| S04 / P0 | Qualifier atomicité et durabilité locale : commit, crash, arrêt brutal, disque plein, erreur d'E/S, verrouillage, ouverture concurrente et croissance WAL. | S01–S03 ; transferts complets T01 pour les scénarios bilatéraux. | À chaque point de panne simulé sur base synthétique : état avant ou après commit, jamais demi-commande ; aucune réussite affichée avant commit ; données validées retrouvées après reprise ; brouillon non sauvegardé distingué ; restauration S02 encore possible. Version SQLite corrigée, mode journal/synchronisation effectifs et environnement de stockage consignés. |
| S05 / P1 | Préparer ultérieurement l'association Windows `.moneta` consentie, après existence d'une application réellement ouvrable. | E06 ; S01 ; U01. | Ouverture d'un chemin avec espaces/Unicode comme un argument unique ; fichier inexistant ou incompatible sans création implicite ; choix par utilisateur respecté, UserChoice non forcé ; `.bp` non réassocié. Aucune clé de registre ni aucun installateur créé dans la mission documentaire. |

L'[Online Backup API](https://www.sqlite.org/backup.html) fournit une copie cohérente ; copier à chaud le seul `.moneta`, ou ses auxiliaires séparément, ne remplace pas cette procédure. Les [contraintes WAL](https://www.sqlite.org/wal.html) imposent un stockage local ; les [contrôles d'intégrité](https://www.sqlite.org/pragma.html#pragma_integrity_check), [références](https://www.sqlite.org/pragma.html#pragma_foreign_key_check) et invariants métier sont distincts. [FILE_FORMATS.md](FILE_FORMATS.md) porte les règles de checkpoint, fermeture, récupération et restauration réellement exercée. S04 qualifie le socle ; les branches peuvent avancer après S01–S03 sans prétendre S04 acquis.

## 4. Écrans, raccourcis et parité du parcours principal

| ID / priorité | Livrable proposé | Dépendances | Critère d'acceptation futur |
| --- | --- | --- | --- |
| U01 / P1 | Réaliser le parcours WPF/MVVM principal à partir des captures approuvées : ouvrir/créer dossier, choisir compte, tableau, saisie intégrée/séparée, ajout/modification/suppression, solde et état sauvegardé. | E02–E06 ; D03 ; S01–S03. | Parcours synthétique complet sans souris lorsque prévu ; focus, ordre de tabulation, validation/annulation, dates et montants identiques aux cas approuvés ; Ctrl+Entrée ajoute et Maj+Entrée modifie sans confusion ; le comportement Ctrl+S/fermeture respecte E05. Aucune capture historique manquante inventée. |
| U02 / P1 | Réaliser modes/tiers/catégories, autocomplétion, pointage/rapprochement, dates de pointage, ventilation et champs supplémentaires. | U01 ; D03. | Les trois états et F11, F3, F6, F10 sont confrontés au scénario approuvé ; saisie/modification des champs sans perte ; sommes ventilées exactes ; déplacement entre lignes conserve la sélection et ne valide pas un brouillon accidentellement. |
| U03 / P1 | Réaliser filtres, masquage, tri, sélection multiple, modification de groupe, recherche/remplacement, annuler/refaire, notes et impression utiles selon inventaire validé. | U01–U02 ; E05 pour les divergences. | Même jeu de lignes attendu pour chaque filtre/composition ; annulation des filtres retrouve toutes les lignes ; aucun masquage assimilé à suppression ; totaux et état du filtre visibles ; raccourcis et menus de la matrice approuvée exercés, y compris interactions avec champs de saisie. Historique annuler/refaire n'abîme ni transferts ni données enregistrées. |
| U04 / P1 | Revue utilisateur écran par écran et inventaire clavier, accessibilité et affichage Windows. | U01–U03 ; T01 et F02 pour les commandes concernées. | Chaque entrée de parité du parcours principal porte résultat, preuve et décision ; tailles de fenêtre, mise à l'échelle, clavier français et absence de souris contrôlés. Aucune commande visible ne reste un bouton sans effet ; pas de raccourci déplacé pour raison de sécurité sans accord E05. |

Le [récapitulatif clavier](https://chelly.net/bankperfect/wiki/Recapitulatif%20des%20raccourcis%20clavier.html) est une base documentaire à confronter aux captures, pas une garantie d'identité avec tous les INI locaux. Les outils historiques comprennent notamment [prêt, conversion, reçu et ventilation](https://chelly.net/bankperfect/wiki/Outils%20supplementaires.html) ; ils sont couverts également par P04/P05, et non implicitement supprimés parce qu'absents du premier écran.

## 5. Imports et migration contrôlée

| ID / priorité | Livrable proposé | Dépendances | Critère d'acceptation futur |
| --- | --- | --- | --- |
| I01 / P1 | Réaliser les lecteurs de données neutres de parité (CSV, QIF, OFX, XML selon contrat), en voie secondaire distincte du natif BP. | E04–E06 ; D01–D03 ; S01–S03. | Cas valides/malformés : dates ambiguës, encodages, séparateurs, décimales, guillemets/multilignes, débit/crédit, champs inconnus et bornes. Chaque ligne a résultat/erreur ; aucune exécution de formule/script ni entité externe ; abandon sans écriture comptable. Ces lecteurs ne satisfont pas B04/B05 par substitution. |
| I02 / P1 | Réaliser provenance, doublons candidats, prévisualisation et validation atomique d'un lot. | I01 ; U01. | Deux opérations légitimement identiques ne sont jamais supprimées automatiquement ; import répété identifiable et expliqué ; décisions « importer / ignorer / différer » consignées ; ligne ignorée/rejetée comptée dans le rapport ; interruption avant/après commit sans lot partiel caché. |
| I03 / P0 | Piloter la migration BankPerfect native en priorité ; documenter séparément toute reprise partielle par export expressément acceptée. | B06 ; E04 ; U02 ; T01 ; P01–P05 pour les données présentes ; I01–I02 seulement pour la voie exports. | Comptes, monnaies, nombres de lignes, soldes initiaux/finaux/pointés/rapprochés, relations, ventilation, tiers modèles, catégories, échéances, budgets, notes, champs et paramètres confrontés au corpus. Empreinte `.bp` inchangée, rapport accepté, nouveau `.moneta` restaurable. Aucun résultat partiel présenté comme complet. |

Le [manuel](https://chelly.net/bankperfect/wiki/Import-export-donnees.html) décrit un critère historique de doublon date/mode/montant : il ne prouve pas l'identité de deux transactions. Les limites XML/CSV locales citées en E04 rendent nécessaire un rapport de pertes même lorsque les soldes concordent. Les données `cPickle` de l'échéancier (`reference-bankperfect/Scripts/Scheduler/scheduler.py:21-56`) ne doivent **jamais** être désérialisées depuis une entrée non fiable ; aucune évaluation de règles legacy pour compléter un import. Les fichiers annexes et données d'extensions nécessitent un inventaire distinct, pas une assimilation à des opérations exportées.

## 6. Transferts et cours officiels livrés — limites de parité

| ID / priorité | Livrable et statut | Dépendances | Critère / portée |
| --- | --- | --- | --- |
| F01 / P0 | **Implémenté en mission 8 pour les flux quotidiens NBRB/CBR** : référence, nominal, date d’effet réelle et encodage contrôlés ; documentation fournisseur encore partielle. | E06 ; D01 ; observations sourcées de l’architecture. | Endpoints réellement vérifiés avec le client .NET, documentation XML CBR lue ; aide NBRB en timeout, quotas/horaires/conditions et histoire complète des codes non démontrés. Ne pas assimiler un GET à un contrat complet ni fusionner BYR/BYN. |
| F02 / P1 | Cours officiels, conversion indicative et solde individuel. La mission 32 ajoute la sélection par paire et le total des comptes. Le taux manuel reste prévu. | F01, D02, S01–S03, U01 | Nominal, orientation, date et fournisseur propres à chaque conversion. [Politique de change](CURRENCIES_AND_SETTINGS.md) |
| T01 / P1 | **Réalisé en 7C**, conservé en mission 8 : transferts intradossier même devise/multidevises, frais, rapport effectif exact et navigation ; correction/suppression d’ensemble. | Domaine exact, stockage et 7B ; indépendant du service de cours. | Deux jambes principales et frais séparés, montants réels conservés, comptes distincts/immuables, crédit/débit hors frais, source déclarée ; brouillons/Save/SaveAs, protection R globale, demi-patches refusés, digest/restauration du graphe complet. **Aucune suggestion de cours officielle appliquée**. |
| T02 / P0 | **Séparation opérationnelle en mission 8** : taux officiel de valorisation sans modification du taux effectif, des montants ou frais réels. Qualification utilisateur et matérielle toujours distincte. | F02 ; T01 ; S04. | Régressions ciblées financières/P/R/schéma 5 et octets financiers/WAL inchangés réussies ; preuves courantes dans le README. La date/source de valorisation peut varier, pas les écritures. Ne pas déduire une conversion historique BYR/BYN ni une qualification Windows non observée. |

Les [observations FX de l'architecture](ARCHITECTURE.md#5-devises-officielles-historique-et-fonctionnement-hors-ligne) distinguent les GET NBRB (échelles EUR 1/RUB 100), les [contrats XML CBR](https://www.cbr.ru/development/sxml/) et les limites documentaires restantes. Le transfert historique reste intrafichier ; ne pas étendre implicitement l'atomicité à plusieurs dossiers.

## 7. Complétude de parité : échéances, budgets, rapports, bourse, extensions

| ID / priorité | Livrable proposé | Dépendances | Critère d'acceptation futur |
| --- | --- | --- | --- |
| P01 / P1 | Réaliser échéancier, récurrences, rattrapage à l'ouverture, insertion manuelle et simulation ; transferts récurrents si confirmés. | D03 ; S01–S03 ; U02 ; T01 pour transfert récurrent ; scénarios E03. | Exemple documenté d'une récurrence le 13 rattrapée en mai/juin/juillet ; ouverture répétée sans doublon ; insertion manuelle et simulation sans avancer à tort la prochaine occurrence ; fin de mois/29 février/fin de série et modification de série validées. Interruption après génération sans duplication ni demi-transfert. |
| P02 / P1 | Réaliser budgets mensuels et annuels nommés, prévisions selon modes et périmètres confirmés, avec catégories/sous-catégories et comptes concernés. | D03 ; U03 ; P01 pour prévisions dépendant de l'échéancier. | Budget type, tableaux à douze mois Budget/Réel/Écart, mois/année, « mois inclus / mois calculé », lignes non budgétées/à zéro et sous-catégories confrontés aux exemples approuvés ; réalisé et prévisionnel distincts ; pas de double comptage des ventilations/transferts ; devises agrégées uniquement selon politique validée. |
| P03 / P1 | Réaliser rapports, totaux catégories/tiers, vues tous comptes, export/impression et analyses confirmées. | U03 ; P02 ; F02 pour valorisations multidevises. | Chaque total se réconcilie avec les mêmes lignes et filtres du tableau ; impression/export indiquent périmètre/date/devise ; montants exacts ; aucun graphique de données dupliqué ajouté sans besoin validé. Solde transféré entre comptes non compté comme revenu nouveau du dossier. |
| P04 / P2 | Réaliser besoins boursiers réellement vérifiés : titres, quantités/prix exacts, cotations datées séparées, affichages et éventuelles transactions retenues. | E03/E05 pour bourse ; D01–D02 ; S01–S03 ; U02 ; P03. | Jeu synthétique boursier et règles de quantité/prix acceptés ; actualiser une cotation ne réécrit pas le prix d'origine sans décision explicite ; pas de mélange d'une quantité et d'un montant en unités mineures ; données hors ligne datées. Toute source de cours est réelle, autorisée et caractérisée ; fournisseur historique non supposé encore disponible. |
| P05 / P2 | Couvrir chaque autre outil/extension de l'inventaire validé : saisie multiple, calcul de champs, prêts/amortissement, reçus/RIB, notes et fonctions complémentaires effectivement requises ; implémentation indépendante uniquement. | E01–E06 ; U03 ; D02 ; S01–S03 ; P01–P04 selon fonction. | Pour **chaque** entrée, scénario synthétique, sortie attendue et résultat utilisateur documentés. Aucun lancement de Python/commande historique, copie de script/asset ou chargeur de plugins hérités ; aucune fonction déclarée couverte par un simple bouton ou un export sans contenu. Un besoin non réalisé reste une non-parité bloquante, sauf retrait de périmètre explicitement accepté. |
| P06 / P0 | Clore toute la matrice de parité et les écarts de sécurité avant pilote réel. | U04 ; I03 ; T02 ; P01–P05. | Chaque ligne : réalisé et vérifié, ou différence explicitement arbitrée avec l'utilisateur ; zéro « supposé identique », commande sans effet ou perte ignorée. Les écarts FTP/mail, sauvegarde/annulation, inversion de devise et actualisation des titres ont une décision distincte. |

Sources de comportement : [échéancier](https://chelly.net/bankperfect/wiki/L-echeancier.html), [budget](https://chelly.net/bankperfect/wiki/La%20fonction%20Budget.html), [bourse](https://chelly.net/bankperfect/wiki/Les%20fonctions%20boursieres.html), [outils supplémentaires](https://chelly.net/bankperfect/wiki/Outils%20supplementaires.html). Le manuel boursier décrit une actualisation du montant ; la séparation historique/valorisation proposée ne peut donc pas être déclarée strictement identique sans arbitrage E05.

## 8. Pilote, restauration/reprise et non-régression

| ID / priorité | Livrable proposé | Dépendances | Critère d'acceptation futur |
| --- | --- | --- | --- |
| Q01 / P0 | Répéter migration native, sauvegarde/restauration et reprise sur synthétique, sur Windows indépendant du poste de développement. | P06 ; S04 ; I03 ; B06. | `.bp` fictif → analyse → rapport → nouveau `.moneta` → fermeture/réouverture → sauvegarde → restauration indépendante → comparaison complète : mêmes comptes/soldes/relations/échéances/champs ; original inchangé ; dernière sauvegarde valide préservée après incident. Une sauvegarde jamais restaurée n'est pas qualifiée. |
| Q02 / P0 | Pilote utilisateur privé avec originaux et ancienne méthode conservés, procédure de retour définie ; aucune publication de données réelles. | Q01 ; accord utilisateur et politique de confidentialité/sauvegarde. | Rapport comptes/soldes/opérations/relations accepté ; anomalies bloquantes résolues ; panne/disque plein et restauration démontrées ; ancienne référence toujours disponible. Pas de bascule définitive si une information nécessaire n'est pas reprise et acceptée explicitement. |
| Q03 / P0 | Non-régression finale, mises à jour de format et maintenance .NET/SQLite ; documentation des écarts, association et ressources originales. | Q01–Q02 ; S05 ; G02 ; version identifiée. | Rejouer scénarios et migrations depuis chaque format supporté ; calculs, raccourcis, natif BP, imports répétés, cache, transferts, échéances et restauration conformes. Moteur corrigé/licences revalidés ; aucun secret, code ou ressource propriétaire, donnée privée ou fausse déclaration de capacité. |

## Conditions transversales de passage

| Règle proposée | Dépendances | Validation exigée à chaque porte concernée |
| --- | --- | --- |
| Aucune perte silencieuse, pas de fausse réussite. | Toutes les étapes à partir de D01. | Toute entrée refusée, transformée, manquante ou ambiguë est visible et comptée ; toute action durable a un commit réussi ; tout écart financier possède une explication. |
| Clean-room, licences et référence intacte. | E01 puis chaque ajout technique. | Sources comportementales traçables ; aucune copie de code/scripts/assets propriétaires ; aucune modification de la référence ou lecture d'`identity.dat` ; dépendances futures justifiées et licences consignées ; jamais de désérialisation pickle non fiable ou d'évaluation legacy. |
| Validation utilisateur des changements de parité pour sécurité. | E05 puis chaque divergence nouvelle. | Décision explicite avant mise en œuvre d'un comportement différent, y compris raccourcis ; ne pas reproduire aveuglément FTP clair/mail non chiffré ni présenter un retrait comme une parité. |
| Preuve proportionnée, sans extrapolation. | Chaque critère d'acceptation. | Lien/source, scénario, version, résultat attendu/réel et limites documentés ; une réponse API ponctuelle ne vaut pas disponibilité garantie, une base intègre ne vaut pas migration métier complète, des soldes égaux ne prouvent pas les liens. |

**Suite proposée après mission 3 :** revue visuelle utilisateur et captures BankPerfect, qualification DPI restante et profilage mémoire ; puis spécification des invariants/arrondis et lot SQLite avec migrations, sauvegarde/restauration exercée avant toute donnée réelle. La voie native attend toujours les fichiers fictifs et B02/B03. Toute nouvelle réalisation financière doit être explicitement autorisée ; le prototype ne justifie ni import natif inventé ni persistance prématurée.

## 9. Estimation de planification demandée

**[INFERENCE — estimation d'ingénierie, pas engagement ni mesure.]** Hypothèses : un développeur senior C# à temps plein, retours réguliers de l'utilisateur, Windows local, versions BP ciblées définies, corpus fictif disponible et format natif légalement lisible sans contournement. Le calendrier commence après autorisation de programmation ; attente de fichiers, arbitrage juridique ou information propriétaire indisponible non comprise.

| Résultat visé | Fourchette indicative | Condition de sortie |
|---|---|---|
| Première version utilisable pour les parcours quotidiens, incluant **conversion native BP des versions/cas approuvés**, comptes/opérations/référentiels/pointage, transferts EUR/BYN/RUB, cours/cache et sauvegarde/restauration | **4 à 7 mois** | Compatibilité démontrée sur les données utilisées, réconciliation et reprise après incident ; aucune perte acceptée implicitement. Ce jalon n'est pas une déclaration de parité complète. |
| Parité étendue et qualification complète, budgets/échéances/rapports/bourse/outils inclus selon matrice, déploiement et documentation de maintenance | **8 à 12 mois au total** | P06 et Q01–Q03 satisfaits ; toute différence fait l'objet d'un arbitrage, pas d'une suppression du besoin. |

Le format `.bp` est le risque dominant : **aucune date fiable du lecteur natif n'est possible avant B03**. Si le corpus révèle chiffrement/protection ou champs non interprétables, réestimer après décision autorisée ; la borne haute n'est pas une garantie de compatibilité. Ne pas annoncer « première version utilisable avec migration » en livrant uniquement un import CSV ou un écran sans mécanisme réel.
