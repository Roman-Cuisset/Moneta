# Pièces jointes internes

Le schéma 12 ajoute la table STRICT `Attachments`. Les liens externes seraient fragiles au déplacement et les répertoires compagnons exigeraient une coordination de deux publications. Le BLOB interne permet de sauvegarder le dossier complet, de vérifier le contenu et d’engager les modifications avec l’opération. Le prix est la taille du fichier et, pour le format protégé 1, la réécriture complète.

| Champ | Invariant |
|---|---|
| attachment_id | UUID stable, clé primaire |
| transaction_id | Référence explicite à Transactions, propriétaire existant et actif, ON DELETE RESTRICT |
| name | Nom de présentation NFC, 1 à 160 unités UTF-16, jamais interprété comme chemin |
| sha256 | SHA-256 hexadécimal du contenu, comparé à la lecture de contrôle |
| content | BLOB de 1 octet à 16 Mio |

Maximum 4 096 pièces et 128 Mio de contenus cumulés, dans la limite de 256 Mio de base pour un dossier protégé. La migration transactionnelle 11 → 12 crée la table vide, ajoute la ligne `attachments-v12` et relève les versions minimales de lecture et d’écriture. Les anciennes versions refusent cette copie. Le digest des pièces porte sur la suite ordonnée par UUID des métadonnées incluant longueur et empreinte recalculée. Les anciennes versions de manifeste gardent leur projection antérieure. La protection en clair reste une vérification de cohérence sans preuve d’authenticité contre un attaquant.

## Intégration transactionnelle

- `ListAttachments` expose les métadonnées. Transmettre une collection de `AttachmentEdit.Add`, `Move` et `Remove` à `Save` ou `SaveProtectedAs`. Une seule mutation par identifiant dans la transaction. `Add` reçoit un flux lisible positionné au début et une longueur exacte. L’appelant garde la propriété du flux. Repositionner ou rouvrir pour une nouvelle tentative.
- L’écriture réserve le BLOB, le remplit par blocs de 64 Kio et calcule son SHA-256. Tout flux court ou trop long, propriétaire incohérent ou dépassement annule la transaction. Les contrôles d’ouverture relisent aussi les BLOB, sans décodage.
- Conserver le lien si l’identifiant d’opération reste stable. Pour changer d’identifiant, déplacer explicitement dans la même transaction, avec contrôle de l’ancien propriétaire. Dupliquer une opération ne duplique aucune pièce par défaut. Une copie demandée reçoit un nouvel UUID. Une suppression logique avec pièce est refusée tant que chaque pièce n’est pas déplacée ou explicitement supprimée. Un identifiant de transaction lié à une jambe de virement doit suivre la même règle.
- `CopyAttachmentTo` contrôle le contenu avant copie vers le flux explicitement fourni. Exiger une confirmation de sortie et créer une destination neuve sans écrasement. Supprimer uniquement l’export incomplet créé par cet appel en cas d’erreur. Les ajouts non engagés ne sont pas dans la sauvegarde.

## Contenu non fiable

Noms admis pour PDF, PNG, JPEG et WebP. Refuser chemins, flux alternatifs, noms DOS réservés, séparateurs, contrôles, caractères de format, extension inconnue et traversées. Ni suffixe ni empreinte ne rendent un document inoffensif. Aucun aperçu automatique, script, vérification antivirus, appel shell ou décodage intégré. Ne pas créer de chemin d’extraction à partir du nom stocké.

M42 ne crée aucun temporaire d’ouverture externe. Si M43 en a besoin, préférer une exportation explicite. Pour un temporaire géré, choisir un répertoire privé non redirigé, un nom aléatoire et une création exclusive, enregistrer la propriété de la copie, nettoyer à la fin du lecteur et au démarrage suivant uniquement les copies attribuables à Moneta. Refuser les liens. Informer sur les fichiers récents, caches et copies de l’application externe. Un nettoyage n’assure jamais l’effacement physique.
