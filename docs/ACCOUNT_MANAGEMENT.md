# Gestion des comptes

Le manuel BankPerfect place l’ajout, la modification et la suppression dans **Comptes → Gestion des comptes**, accessible par Ctrl+G. Il documente la banque et le numéro facultatifs ainsi que le sélecteur en haut à gauche. Moneta conserve le menu et le sélecteur et ajoute les commandes du compte sélectionné au panneau gauche. [Manuel BankPerfect](https://chelly.net/bankperfect/wiki/La%20gestion%20des%20comptes.html)

## Propriétés et ordre

Le nom est obligatoire. Le type, les notes, la banque, la référence bancaire et le titulaire sont facultatifs. Les saisies modifiées sont élaguées en bordure, Unicode compris. Le nom, la banque, la référence et le titulaire sont limités à 120 caractères, le type à 80 et les notes à 2 000. Un nom existant est repris tel quel tant que l’utilisateur ne le modifie pas. Le rang et la devise distinguent visuellement les homonymes. Les mouvements et les relevés continuent de référencer l’UUID.

**Monter** et **Descendre** déplacent le compte par rapport à son voisin affiché. Les comptes masqués gardent leurs positions. L’ordre enregistré est celui des comptes dans le dossier. Le dialogue Appliquer prépare un brouillon, Annuler le laisse intact, et Ctrl+S enregistre la modification. Un conflit avec une écriture SQLite extérieure fait échouer l’enregistrement et laisse le brouillon en mémoire.

## Devise native et solde initial — mission 28

La mission 11 fixait la devise native et le solde d’ouverture à la création. La boîte **Propriétés du compte** permet désormais les corrections suivantes.

| Action | Conditions | Effet |
| --- | --- | --- |
| Modifier les propriétés descriptives | Compte actif ou archivé | L’UUID et les références restent utilisables. Les rapports figés conservent leurs données historiques. |
| Corriger le solde initial | Compte actif, libre de rapprochement enregistré et de rapprochement en brouillon | Le formulaire affiche le montant actuel et l’écart. En présence d’écritures, la confirmation précise la répercussion sur les soldes. Les montants, dates, frais et états des écritures restent identiques. |
| Changer la devise native | Compte actif vierge, libre de dépendances financières ou de provenance | Le nouveau solde initial doit être saisi explicitement, même à zéro. La devise de présentation reste un choix indépendant. |
| Archiver ou réactiver | Les brouillons financiers du compte doivent être enregistrés avant archivage | L’identité et toutes les écritures restent consultables. L’archivage avertit des échéances actives concernées, dont l’inscription exige un compte actif. |
| Supprimer | Compte vierge, solde initial enregistré à zéro, aucune dépendance | Le dialogue porte sur le compte désigné et choisit **Non** par défaut. La suppression est enregistrée avec le dossier. |

Un rapprochement formel garde son solde d’ouverture de référence après réouverture. Si le verrou vient d’un pointage hérité de l’import, la correction devient possible après libération explicite et enregistrement de cet état. La correction du solde initial ne crée aucune écriture. Une ouverture importée représentée par une écriture reste dans son historique.

Les écritures actives, les suppressions logiques, les jambes de transfert et leurs frais, les échéances et leur historique, les budgets, les rapports figés qui référencent le compte ainsi que la provenance BankPerfect protègent la devise. Pour poursuivre dans une autre devise, créer un nouveau compte, effectuer un virement explicite au besoin et archiver l’ancien compte.

## Archives et suppression

Un compte archivé reste visible avec **Afficher les comptes archivés**. Son registre, ses soldes, ses relevés et ses liens sont consultables. Depuis la mission 12, le champ au-dessus du registre ouvre la recherche commune aux comptes actifs et archivés. Le mode multicompte propose l’inclusion explicite des archives. Un virement vers une contrepartie archivée réaffiche et sélectionne le compte correspondant. [Recherche et filtres](SEARCH_AND_FILTERS.md)

La saisie et le pointage sont réservés aux comptes actifs. La correction ou la suppression d’un virement exige que les comptes des deux jambes et des frais soient actifs. Un compte avec des écritures en brouillon doit les enregistrer avant archivage. La réactivation réutilise l’identité et l’ordre existants. Un rapprochement est à nouveau modifiable une fois la réactivation enregistrée, selon les protections habituelles.

**Supprimer le compte vierge…** indique les dépendances qui empêchent la suppression et propose l’archivage lorsque le compte conserve un historique. Une écriture retirée avant son premier enregistrement peut libérer le compte. Une suppression logique enregistrée reste une trace d’audit. Les contrôles sont confirmés par la transaction SQLite de Ctrl+S et les contraintes de références.

## Format et sauvegardes

En mission 11, les fichiers de schéma 5 étaient ouverts sur une copie migrée avec consentement. La transition vers le schéma 6 ajoutait trois colonnes facultatives et préservait l’ordre, le registre, les liens, la précision monétaire et le rapport BankPerfect. L’empreinte des sauvegardes couvre les propriétés, les UUID, l’ordre, l’état d’archivage et les valeurs monétaires natives. Les archives anciennes sont contrôlées avec leur empreinte d’origine avant migration de la copie. La mission 28 réutilise le schéma financier 8 et ses sauvegardes. Les informations bancaires restent dans le dossier local et ses copies. [Format SQLite](FILE_FORMATS.md)

## Qualification — mission 28

Les parcours Release sous Windows ont couvert les confirmations et annulations du solde initial, le changement de devise d’un compte vierge, l’archivage, la réactivation et la suppression protégée. L’ouverture et la modification sur une copie du dossier de qualification des versions 0.1.0 et 0.2.0 ont conservé ses trois comptes, 111 écritures, un virement et les soldes de référence.

Sur un Core i5-1235U et un registre fictif de 50 000 écritures, cinq essais après échauffement donnent une médiane de 0,01 ms pour la modification descriptive, de 72,9 ms pour la lecture des protections et de 456,4 ms pour la projection après correction du solde initial. Ces durées concernent le modèle et le stockage local avant Ctrl+S. Le recalcul du solde initial reste perceptible sur ce volume.

Depuis la mission 29, les corrections de compte sont réversibles pendant le brouillon. Une annulation restaure ensemble la devise et le solde initial. Les dépendances et protections ci-dessus s’appliquent à l’action d’origine. L’enregistrement crée une nouvelle référence pour le journal. [Annuler et refaire](UNDO_REDO.md)

## Validation Windows historique — mission 11

Debug et Release compilent sans erreur ni avertissement. Chacune des deux configurations réussit 624 tests, dont 8 nouveaux pour les comptes. Le parcours WPF en Release utilise des dossiers fictifs EUR, BYN et RUB sur Windows 11 à 125 %, en thèmes clair et sombre. Il exerce les commandes de compte, l’annulation du dialogue et de la fermeture, la sauvegarde durable, la consultation des relevés archivés, le suivi du virement et la réouverture. Le dossier restauré a été comparé par les propriétés complètes des comptes, le condensat du registre, les jambes du virement et son compte de frais ainsi que le rapprochement. Les chemins des fichiers de sauvegarde, de restauration et de réouverture sont fournis au composant de gestion de dossier.

Le dossier fictif `BP-F06` issu de BankPerfect, déjà converti vers Moneta v5 en mission 10E, a été migré vers v6 sur copie, renommé, archivé, réactivé, sauvegardé puis restauré. Les trois virements, les UID historiques et le rapport d’origine ont été vérifiés. Le rapport reste identique octet pour octet et l’empreinte du fichier v5 source est intacte. Une sauvegarde certifiée v5 de 1 000 écritures et 10 virements a aussi été restaurée en v6.

### Mesures

Un relevé Release sur le même PC (Core i5-1235U), avec 1 000 comptes fictifs et un registre vide. Les temps de stockage incluent les vérifications SQLite et la comparaison des copies. Les changements de propriétés et d’ordre sont chronométrés dans le modèle d’interface. La recherche archivée parcourt le compte en lecture séquentielle et charge seulement la page du résultat. Les mesures varient avec le disque et la taille du registre.

| Action | Durée |
| --- | ---: |
| Ouverture et chargement des 1 000 comptes | 102,4 ms |
| Renommage | 0,5 ms |
| Archivage | 0,2 ms |
| Réactivation | 0,1 ms |
| Réorganisation | 0,2 ms |
| Enregistrement | 169,4 ms |
| Sauvegarde vérifiée | 253,2 ms |
| Restauration vérifiée | 319,8 ms |

Après stabilisation de la fenêtre, un minuteur d’interface à priorité de saisie a continué de se déclencher pendant les quatre opérations sur fichier. Les écarts maximaux observés étaient de 58,8 ms à l’ouverture, 76,1 ms à l’enregistrement, 37,7 ms à la sauvegarde et 38,0 ms à la restauration. Les commandes financières restent désactivées pendant chacune de ces opérations.
