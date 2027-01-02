# Sauvegardes protégées

## Contrat et génération

Le dossier de travail est identifiable par l’usage 0 du [format 1](ENCRYPTED_STORAGE.md). La sauvegarde utilise l’usage 1. Son manifeste est intégré à l’en-tête et authentifié avec toute l’image par AES-GCM. Le nom des comptes, les montants, le contenu, les noms de pièces et l’identité financière restent à l’intérieur du chiffrement. La taille, le type, la génération, l’horodatage et le rapprochement de fichiers par sel sont observables. Il n’y a aucun fichier JSON de confiance à côté de l’archive protégée. Le SHA-256 renvoyé permet de comparer des octets, la preuve cryptographique provient du tag.

`BackupProtected` écrit une archive manuelle au chemin choisi. `BackupLibrary.RunProtected` traite les déclenchements manuels, quotidiens et après enregistrement selon `BackupPolicy`. L’appel prend uniquement l’état engagé, même si un brouillon existe. Depuis la **Mission 58** (schéma SQLite 15), le chemin géré est `versions-moneta/secure-<SHA256("Moneta/protected-backup-family/v1:" + BackupFamilyId)>/<génération N>.moneta` : il n’expose ni l’UUID financier ni le `BackupFamilyId` en clair et reste stable après déplacement, renommage, migration, rotation du mot de passe et restauration (tandis qu’un `Enregistrer sous`, une duplication indépendante ou une transition clair ↔ protégé crée une nouvelle famille isolée). Les anciens répertoires historiques fondés sur le sel (`secure-<SHA256(salt)>`) et les générations d’un ancien mot de passe restent reconnus et préservés dans l’historique sans suppression automatique. Les sauvegardes avant migration protégées résident dans `pre-migration/pm-<migrationId>/` avec des métadonnées `pre-migration.json` strictement non sensibles et une rétention minimale de **30 jours ET d’une sauvegarde indépendante vérifiée au nouveau format** ([Pérennité et récupération](FORMAT_DURABILITY_AND_RECOVERY.md)). Les chemins redirigés de la bibliothèque et les destinations actives dans son arborescence sont rejetés par les contrôles du gestionnaire. Utiliser un support local distinct et privé.

- Sous verrou de bibliothèque, vérifier les archives et leur génération avant de décider de la cadence. Une archive invalide ou horodatée dans le futur ne retarde ni la cadence ni n’évince les sauvegardes valides courantes lors de la rotation (`AUD-046`). La date quotidienne est locale, les intervalles utilisent UTC.
- Inscrire la nouvelle génération en dernier, après authentification et lecture de contrôle. Tout répertoire `.staging-*` créé par `BackupLibrary.Run` est systématiquement nettoyé en cas d’annulation ou d’échec avant publication, laissant l’historique intact. Après publication, interrompre éventuellement la rotation et remonter l’avertissement.
- Conserver de 1 à 100 générations vérifiées. Contrôler à nouveau le candidat à suppression et le nouvel exemplaire. Les fichiers inconnus, altérés, renommés ou d’une autre famille ne sont pas supprimés. La vérification complète coûte du temps pour les gros historiques. L’exécuter hors dispatcher et rendre l’annulation disponible. Une demande de sauvegarde manuelle émise pendant qu’une sauvegarde automatique est en cours est mise en file d’attente prioritaire (`RequestBackup(BackupKind.Manual)`) et exécutée dès la fin du travail courant (`AUD-046`).
- `ProtectedHistory` renvoie les générations vérifiées de la famille ouverte et un décompte non vérifié. Afficher ces anomalies. Ne pas supprimer les anciennes familles lors d’un changement de mot de passe.
- Avant de fermer la session protégée active lors d’un changement de mot de passe (`ChangePassword`) ou d’un retrait de protection sur copie (`RemoveProtectionCopy`), la robustesse du nouveau mot de passe, la destination cible et le mot de passe actuel (`MonetaFile.VerifyPassword`) sont vérifiés au préalable : une faute de frappe ne ferme plus le dossier ouvert (`AUD-046`).

## Informations à garder

| Élément | Secret requis |
|---|---|
| Dossier actif après changement | Nouveau mot de passe |
| Archive ou copie antérieure au changement | Mot de passe de cette génération |
| Archive postérieure | Nouveau mot de passe |
| Copie restaurée | Mot de passe de l’archive, nouvelle racine et nouveau sel de dossier |
| Sauvegarde historique en clair | Fichier plus son manifeste JSON historique, sans mot de passe |

La rotation de clé ne révoque pas les exemplaires déjà distribués. Depuis la M58, la restauration et la rotation du mot de passe conservent le même `BackupFamilyId` (les archives de l’ancien mot de passe restent consultables/préservées avec leur mot de passe d’origine sans être supprimées automatiquement par la rotation) ; seule une duplication indépendante ou un `Enregistrer sous` démarre une nouvelle famille isolée. Aucun mot de passe dans les noms ou les descriptions. Une archive isolée ne peut pas prouver qu’elle est la dernière génération existante.

## Vérifier et restaurer

1. Préserver les originaux. Identifier le type de fichier. Pour les archives claires, garder la procédure [historique](AUTOMATIC_BACKUPS.md), y compris la vérification du manifeste SHA-256 et des digests de l’époque.
2. Pour une archive protégée, appeler `InspectProtectedBackup` avec le mot de passe de l’époque. Ne pas se fier aux métadonnées avant succès. En bibliothèque, utiliser la version précédemment vérifiée. En cas d’échec, vérifier le choix de génération, essayer une autre copie intacte et ne jamais modifier l’archive pour la rendre acceptable.
3. Choisir une destination locale libre, hors bibliothèque. Passer la `ProtectedVersion` attendue à `RestoreProtected` pour détecter une substitution entre vérification et restauration. L’API ouvre l’image authentifiée, applique si nécessaire les migrations sur la copie, réauthentifie la nouvelle image, compare le contenu et rend un dossier rouvert.
4. Contrôler comptes, rapprochements, opérations, rapports figés et pièces avant utilisation. Une sauvegarde n’est une solution de reprise qu’après un essai de restauration. Ne jamais supprimer les dernières copies à cause d’une erreur.
