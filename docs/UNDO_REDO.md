# Annuler et refaire le brouillon

L’Alpha 0.3.0 inclut ces commandes dans le menu Édition et dans la barre d’outils. Consultez les [notes de version](releases/0.3.0.md) pour le parcours de mise à niveau.

Utilisez **Édition → Annuler** ou **Refaire**, les boutons de la barre d’outils, ou **Ctrl+Z** et **Ctrl+Y** dans la fenêtre principale. **Ctrl+Maj+Z** rétablit aussi la dernière action annulée. Les infobulles indiquent la prochaine action. Dans un champ de texte ou une liste éditable, les raccourcis conservent leur comportement d’édition WPF.

Le journal appartient au dossier courant. Changer de compte, de page, de tri, de sélection, de filtre, de langue, de thème ou de devise de présentation conserve le journal. Une nouvelle modification après une annulation retire les actions rétablissables. Une validation refusée ou un formulaire sans changement effectif ne crée aucune entrée.

## Périmètre

| Action validée dans le brouillon | Comportement |
| --- | --- |
| Opération simple | L’ajout, la modification et la suppression sont réversibles. Une validation du formulaire détaillé ou de la saisie rapide forme une seule entrée. |
| Suppression groupée | Une entrée pour le lot, les virements associés et leurs frais. |
| Virement | Création, modification, frais et suppression sont réversibles ensemble. Les UUID, révisions, montants natifs, références et cours déclarés sont repris à l’identique. |
| Compte | Ajout, propriétés, ordre, solde initial, changement autorisé de devise, archivage, réactivation et suppression d’un compte vierge sont réversibles. La suppression d’un compte ou son changement de devise attend la validation ou l’effacement d’une saisie rapide non validée sur ce compte. |
| Pointage courant | Pointage, dépointage autorisé et date de pointage sont réversibles. |
| Échéancier | Création, modification, suspension, reprise, retrait, report, exclusion et comptabilisation sont réversibles. L’écriture ou le virement d’une occurrence et la décision correspondante avancent ensemble. |
| Budget | Création, modification ou suppression de la définition sont réversibles. |
| Référentiels ajoutés pendant la saisie | Les tiers, catégories, sous-catégories et modes de paiement sont liés à leur action. Les insertions reviennent avec les mêmes identifiants. L’ordre inverse des actions retire d’abord les écritures qui les utilisent. |
| Rapprochement formel et libération d’un R importé | La création, la réouverture et la libération passent par leurs commandes spécialisées. Elles créent une frontière qui efface les deux piles. |
| Rapport figé | Le gel crée une frontière et conserve la preuve dans le brouillon. Les rapports dynamiques restent des consultations du dossier enregistré. |

## Enregistrement et cycle de vie

**Ctrl+S** et **Enregistrer sous** effacent les deux piles lorsque la nouvelle référence a été enregistrée. Un refus par SQLite conserve le brouillon, ses révisions et le journal. Revenir exactement à la référence enlève l’indicateur de modification du modèle. Un dossier qui n’a jamais été enregistré demande encore une destination.

Une sauvegarde simple du dossier durable conserve l’historique. Une restauration vers un autre fichier ne change pas le dossier ouvert. L’ouverture de la copie restaurée, un import ou le remplacement du dossier ouvrent un nouveau journal. L’abandon et la fermeture suivent les confirmations Moneta. Annuler la fermeture préserve le brouillon et le journal.

## Contrat technique

Le journal conserve les différences des modifications déjà validées. Les dictionnaires de transactions et de virements ne retiennent que les valeurs avant et après pour les UUID modifiés. Les comptes et collections de métadonnées conservent une différence de séquence. Les pages, le fichier SQLite et les arbres visuels WPF restent hors du journal.

Le rejeu prépare les nouvelles valeurs, contrôle les références et calcule les pages utiles avant de publier le résultat. Il utilise la même projection du registre que les commandes ordinaires. L’UUID de la ligne sélectionnée sert d’ancre lorsque la ligne existe encore. L’ordre et le compte sélectionnés sont conservés lorsque le compte reste visible. Une opération échouée laisse les deux piles en place. Pour un dossier SQLite ouvert, un changement signalé par `data_version` bloque le rejeu. L’enregistrement continue de vérifier l’instantané complet et les révisions dans sa transaction.

Le journal conserve au plus **200 actions** et **16 Mio de coût estimé**. L’estimation couvre les valeurs avant/après, leurs textes et leurs références. Elle peut compter plusieurs fois une valeur partagée. Les actions les plus anciennes sont retirées en premier et l’interface signale la limite. Une action qui dépasse seule le budget reste dans le brouillon avec un message indiquant que le journal est réinitialisé. Le budget du journal est indépendant des données nécessaires au brouillon lui-même.

Le schéma SQLite 8 reste utilisé. Une éventuelle annulation après enregistrement demanderait un mécanisme distinct de correction durable et auditable.

La mission 30 exerce les deux piles avec une action qui dépasse seule le budget estimé. Un déplacement à travers une longue liste de comptes archivés efface le journal, conserve l’ordre et les soldes de la liste résultante, laisse le brouillon modifié et affiche le motif de la réinitialisation.

## Actions groupées 33A

Un lot, une ventilation, une conversion, un rattrapage confirmé ou une modification de référence produit une action. Les différences de métadonnées incluent les parts ordonnées. Couper garde un instantané interne au dossier et ne modifie rien avant Coller. Annuler un déplacement rétablit les écritures et les soldes sans réarmer la coupe. Le plafond de 200 actions et 16 Mio reste applicable.
