# Premiers pas avec Moneta Alpha

## Parcours ajoutés à la 0.6.0 Alpha

- Choisissez votre langue parmi **15 langues** et votre **format régional** de façon indépendante dans **Outils → Options → Langue**. Les devises natives et les montants enregistrés ne sont jamais modifiés. [Localisation](LOCALIZATION.md)
- Accédez aux **32 sources officielles de change** dans **Outils → Sources des taux de change** (filtre par nom, pays ou devise). [Fournisseurs officiels](OFFICIAL_RATE_PROVIDERS.md)
- Ouvrez **Rapports → Tableau de bord** pour consulter le patrimoine net, les avoirs, les dettes, l’épargne nette, le taux d’épargne, les moyennes mensuelles, les 6 graphiques et la décomposition des effets de change. Si une comparaison en mode cache seul manque de cotations, cliquez sur **Compléter les cours manquants**. [Analyses financières](FINANCIAL_ANALYTICS.md)
- Cliquez une fois sur une opération ordinaire du registre pour préremplir la barre de saisie rapide (**duplication rapide BankPerfect**) ; utilisez **×** ou `Échap` pour vider.
- Explorez **Outils → Budget annuel**, l’onglet **Prévisions** (avec **Scénarios…**), **Outils → Simulateur de crédit** (`Ctrl+L`) et **Outils → Règles de catégorisation**. [Budgets, prévisions, emprunts et règles](PLANNING_LOANS_RULES.md)
- À l’ouverture d’un dossier 0.5.0 (schéma 10), sélectionnez un emplacement distinct pour la copie au **schéma 11**. Moneta produit une archive vérifiée avant migration et **conserve le dossier original intact**. [Notes de version 0.6.0](releases/0.6.0.md)

## Parcours ajoutés à la 0.5.0

- Choisissez les devises actives dans **Outils → Devises et taux de change**. Dans **Sources des taux de change**, sélectionnez une source principale et, si elle est disponible, une source de secours par paire. Les anciens montants et cours restent disponibles. [Devises et sources officielles](CURRENCIES_AND_SETTINGS.md)
- Dans **Fichier → Importer**, choisissez le format du relevé, associez les comptes et vérifiez l’aperçu. Après validation, annulez ou enregistrez les écritures ajoutées au brouillon. [Préparer et vérifier un import bancaire](BANK_STATEMENT_IMPORT.md)
- Enregistrez avec **Ctrl+S** avant d’exporter les dernières modifications. Choisissez le périmètre du registre et le format. Pour un PDF ou une impression, vérifiez le document paginé dans l’aperçu. Les coordonnées bancaires sont accessibles depuis le compte. [Exporter, imprimer et gérer les coordonnées bancaires](EXPORTS_AND_PRINTING.md)
- À l’ouverture d’un dossier 0.4.0, sélectionnez un emplacement distinct pour la copie au schéma 10. Moneta produit une archive de récupération avant migration. Gardez l’original au schéma 9 avec ses sauvegardes. [Notes de mise à niveau](releases/0.5.0.md)

## Installer la 0.4.0 Alpha

Moneta s’installe sur Windows 11 x64. Téléchargez l’installateur depuis la release officielle et comparez son SHA-256 avec celui publié avant de l’ouvrir. L’installateur Alpha ne porte pas de signature Authenticode. Selon les paramètres de Windows, SmartScreen peut signaler un éditeur inconnu ou une réputation insuffisante. En cas de blocage, arrêtez l’installation et communiquez le message affiché. Votre profil Windows accueille l’application et ses raccourcis. Vous choisissez où stocker chaque dossier financier.

1. Lancez **Moneta-0.4.0-win-x64.exe**, puis ouvrez **Moneta** depuis le menu Démarrer.
2. **Fichier → Nouveau dossier**, puis **Comptes → Ajouter un compte**. Choisissez la devise native du compte. **Ctrl+S** choisit l’emplacement au premier enregistrement.
3. **Nouvelle** sous le registre ouvre une recette ou une dépense. **Virement** relie les écritures et conserve les montants natifs de chaque compte. **Ctrl+S** enregistre les brouillons.
4. **Comptes → Échéancier** programme les opérations. Confirmez une occurrence avant de l’enregistrer. **Rapports → Budgets** compare le prévu et le réalisé et indique les conversions indisponibles.
5. **Fichier → Sauvegarder le dossier** produit un fichier et son manifeste. Conservez-les ensemble sur un autre support. **Outils → Options → Sauvegardes** règle les sauvegardes versionnées.
6. **Fichier → Restaurer une sauvegarde** vérifie l’archive et crée une copie contrôlée à un nouvel emplacement. Ouvrez ensuite cette copie pour consulter les comptes et le registre.
7. **Aide → Rechercher les mises à jour** peut être utilisé hors de la recherche automatique du démarrage. Les notes signées s’affichent dans Moneta. **Télécharger et installer** vérifie le fichier et vous laisse enregistrer ou annuler la fermeture avant l’installation.

## Migration depuis la 0.3.0

La 0.4.0 utilise le schéma SQLite 9. À l’ouverture d’un dossier 0.3.0 (schéma 8), Moneta crée une copie migrée distincte, sauvegarde d’abord l’original sous `<copie>.avant-migration.moneta`, applique la migration dans une transaction, vérifie l’intégrité et rouvre la copie. L’original n’est jamais modifié et reste ouvrable par la 0.3.0. Une copie au schéma 9 ne peut pas être ouverte par une Alpha 0.3.0 : conservez l’original pour un retour arrière et effectuez une sauvegarde vérifiée avant toute mise à niveau.

Les préférences locales passent au schéma 5. L’actualisation automatique des cours au démarrage reste activée par défaut ; une valeur fausse enregistrée par une ancienne version est conservée prudemment, car elle ne peut pas être distinguée d’une désactivation volontaire. Les filtres enregistrés, sélections de catégories, colonnes et numérotation des chèques sont locaux au poste et ne suivent pas le fichier `.moneta`.

## Parcours de la 0.4.0

- Au premier accès à un fichier `.moneta` dans l’Explorateur, choisissez **Ouvrir avec → Moneta**. Si vous en faites l’application par défaut dans Windows, les prochains doubles-clics ouvriront le dossier. Si Moneta est déjà lancé, la demande rejoint sa fenêtre et reprend la confirmation de changement de dossier.
- Sous le registre, saisissez la date, le sens et le montant. Le tiers et les autres champs sont facultatifs. La saisie rapide reprend le tiers comme libellé ou utilise un libellé neutre. Le champ **Sous-catégorie** reste discret et désactivé tant qu’aucune sous-catégorie n’est disponible pour la catégorie choisie, puis se réactive automatiquement. La fenêtre détaillée permet de personnaliser le libellé. Les suggestions viennent de vos comptes et de vos opérations. Validez avec **Entrée** ou **Ajouter au brouillon**, puis enregistrez avec **Ctrl+S**. Une liste ouverte conserve son comportement de sélection. Une saisie non validée reste associée à son compte pendant la session. Avant de quitter le dossier, Moneta en demande la confirmation séparément des brouillons validés.
- Les champs acceptent `1234,56`, `1234.56`, `1 234,56` et `1,234.56`. Les espaces ordinaires et insécables peuvent grouper les milliers. Une écriture ambiguë telle que `1,234` est refusée. Pour une valeur à trois décimales, ajoutez un zéro final (`1,2340`) si la précision de la devise le permet. Pour les soldes signés et les filtres, placez le signe avant les chiffres. Les recettes et dépenses utilisent le champ **Sens**.
- Le bouton de calculatrice à droite du montant ouvre la calculatrice pour le champ. **Outils → Calculatrice** (`Ctrl+Maj+C`) l’ouvre indépendamment ; la commande **Utiliser ce résultat** n’est proposée que depuis un montant. Les expressions sont aussi acceptées directement dans les champs de montant.
- **Affichage → Densité du registre** mémorise **Standard** ou **Compact**. Sélectionnez une écriture pour consulter ses détails, y compris le tiers et la sous-catégorie. **Affichage → Colonnes du registre** personnalise les colonnes visibles et leur ordre.
- **Comptes → Gestion des catégories**, **Gestion des tiers** (`F5`) et **Modes de paiement** gèrent les référentiels avec compteurs d’utilisation, fusion et suppression protégée. **Comptes → Relevé multi-comptes** filtre plusieurs comptes et mémorise des filtres nommés. **Totaux et rapports** filtre les flux par catégories et sous-catégories sans modifier les soldes.
- L’actualisation au démarrage dépend du réglage **Outils → Options**. L’actualisation manuelle demande le cours du jour pour le registre. La fenêtre des cours permet de choisir une autre date. En cas d’échec réseau, le registre indique la date effective et le cache utilisé, ou l’indisponibilité du cours. Les montants natifs restent consultables et les valorisations historiques gardent leurs dates.

Utilisez **Ctrl+Z** et **Ctrl+Y** pour rejouer les modifications validées dans le brouillon. Un enregistrement réussi avec **Ctrl+S** ferme cet historique.

[Notes de version de la 0.4.0](releases/0.4.0.md)

## Si Moneta ne démarre plus

Gardez les originaux, les sauvegardes et leurs manifestes. Réinstallez un installateur Moneta vérifié. Ouvrez votre dossier en place ou restaurez une sauvegarde vers un nouveau dossier. Si le fichier actif est encore ouvert dans Moneta, utilisez **Sauvegarder le dossier** pour en faire une copie cohérente.

## Limites connues

L’Alpha couvre Windows 11 x64 et le périmètre qualifié des fichiers BankPerfect V5. Certains montants historiques inférieurs à l’unité minimale de leur devise sont refusés. Une conversion requiert un cours officiel applicable ou une copie valable en cache. Les sauvegardes contiennent des données financières en clair. Les mises à jour nécessitent un catalogue signé disponible, et Windows conserve ses protections d’exécution. Les imports/exports CSV, QIF, OFX, HTML, XML et tableur ainsi que l’impression restent prévus pour la 0.5.0 ; la protection par mot de passe pour la 0.7.0 ; les champs supplémentaires BankPerfect pour la 0.8.0. [Import BankPerfect](BANKPERFECT_QUALIFICATION_10E.md)

Les utilisateurs de l’Alpha 0.1.0 doivent télécharger et installer manuellement la version 0.2.0. À partir de la 0.2.0, le canal intégré consulte les préversions Alpha publiées sur GitHub et vérifie leur catalogue signé avant de proposer une installation. La 0.3.0 peut mettre à niveau vers la 0.4.0 par le canal intégré ou l’installateur officiel. La [liste des releases](https://github.com/Roman-Cuisset/Moneta/releases) reste disponible pour consulter l’historique.

Effectuez des sauvegardes régulières et vérifiez une restauration avant d’utiliser l’Alpha avec des données importantes.

Le code source original de Moneta est sous [licence MIT](../LICENSE). Le fichier `LICENSE` est installé à la racine de l’application et reste accessible depuis **À propos**. Les composants tiers conservent leurs propres notices dans `ThirdPartyNotices`.
