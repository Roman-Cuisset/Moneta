# Format .moneta et persistance protégée

## Trois versions indépendantes

La détection `MonetaFile.Identify` est indicative. Elle reconnaît la signature SQLite et l’identifiant Moneta (0x4D4E5441), les conteneurs de travail et d’archive, la version protégée future ou un format invalide. Une signature ne certifie rien. L’ouverture authentifiée puis les contrôles SQLite et métier font foi. Les préférences restent en version 7. Le schéma SQLite 12 introduit [Attachments](ATTACHMENT_STORAGE.md). Les deux modes utilisent le même schéma.

### Conteneur protégé 1

Entiers en petit-boutiste. Le corps est une image SQLite autonome de 512 octets à 256 Mio, de longueur multiple de 512. Longueur exacte du fichier moins 136 octets. Pas de compression, de chemin interne ou de secret dans l’en-tête.

| Octets inclus | Valeur |
|---|---|
| 0–7 | ASCII `MONETASE` |
| 8 | Version du conteneur, 1 |
| 9 | Usage, 0 dossier, 1 sauvegarde |
| 10 | Profil 1, PBKDF2-HMAC-SHA256, HKDF-SHA256, AES-256-GCM |
| 11 | Zéro pour le dossier. Sauvegarde après enregistrement 0, quotidienne 1, manuelle 2 |
| 12–15 | 1 200 000 en int32, égalité stricte avant dérivation |
| 16–47 | Sel PBKDF2 du dossier |
| 48–79 | Sel HKDF indépendant par image |
| 80–91 | Nonce GCM de 96 bits |
| 92–107 | UUID de génération en ordre `Guid.TryWriteBytes` .NET, zéro pour le dossier |
| 108–115 | Millisecondes Unix UTC int64, zéro pour le dossier |
| 116–119 | Réservé, zéro obligatoire |
| 120–135 | Tag GCM de 128 bits |
| 136–fin | Corps chiffré |

Tous les octets 0 à 119 sont des données associées authentifiées (AAD). Toute nouvelle écriture génère 32 + 12 octets par `RandomNumberGenerator`. HKDF dérive une clé d’image de 32 octets à partir de la racine PBKDF2 de 32 octets, du sel d’image et du contexte UTF-8 `Moneta/image/v1`. Le nonce est donc renouvelé avec la clé même après restauration d’une ancienne copie. Aucune clé d’image ou racine sur disque. Authentifier avant de remettre un seul octet à SQLite. Toute évolution des choix de primitives exige un identifiant distinct, une suite de lecture de l’ancien format et une migration explicite.

## Ouverture et écriture

1. Valider le chemin local et obtenir le verrou exclusif coopératif `.lock`. Rejeter les compagnons SQLite et manifestes latéraux sur le parcours protégé. Refuser les profils inconnus avant allocation du corps et avant calcul de clé.
2. Valider le tag, utiliser [sqlite3_deserialize](https://www.sqlite.org/c3ref/deserialize.html) dans une connexion privée sans pool et sans extensions. Imposer `trusted_schema=OFF`, clés étrangères, journal et temporaires mémoire, suppression sécurisée SQLite. L’original fermé est la référence durable.
3. Contrôler version moteur, identifiant, schéma exact, historique, `integrity_check`, `foreign_key_check`, digest du registre, transferts, frais, sessions, échéances, ventilations, budgets, rapports figés, règles, prêts, provenance et pièces. Refuser les versions incompatibles. Aucune création en repli.
4. Lors de Ctrl+S, copier la base active en RAM via Online Backup. Exécuter la validation et la transaction normales sur la candidate. Une transaction SQLite réussie dans cette base reste provisoire. [Sérialiser](https://www.sqlite.org/c3ref/serialize.html), utiliser les octets 18 et 19 à 1 selon la documentation SQLite sur les copies issues du WAL, chiffrer et écrire une nouvelle `.part` exclusive du même répertoire.
5. Après `Flush(true)`, relire, vérifier l’empreinte des octets produits, déchiffrer, rouvrir et comparer l’état. Refuser une source modifiée depuis l’ouverture. Renommer localement avec remplacement pour Ctrl+S et changement du secret uniquement. Basculer l’état actif après publication. Une erreur avant renommage conserve le brouillon chez l’appelant et l’état antérieur. Un arrêt après renommage impose une réouverture de contrôle.
6. Fermer et libérer les clés et connexions. L’image principale, les BLOB, les tris, index et journaux protégés ne requièrent aucun fichier SQLite en clair sur disque. Les lecteurs de rapports, recherche, export et import ouvrent leur propre image mémoire du dernier état enregistré, contrôlée par l’empreinte de session.

La mémoire nécessaire peut représenter plusieurs fois la taille du fichier. Prévoir aussi l’espace de l’ancienne et de la nouvelle image. Un refus de taille exige de conserver l’original et de réduire les ajouts après décision utilisateur. Ne pas proposer de désactiver silencieusement la protection.

## Changements explicites et reprise

- `ProtectCopy` ouvre la source en lecture seule, avec son WAL éventuel, la valide et la copie par l’API Online Backup. Les migrations 1 à 12 se font uniquement sur la copie. L’historique et la projection du schéma original sont contrôlés. Le SHA-256 du principal source est vérifié avant publication. Ce hash ne remplace pas le contrôle logique de la copie cohérente.
- `RemoveProtectionCopy` exige le mot de passe, conserve l’original et vérifie une destination SQLite distincte. **Ce parcours produit délibérément une image en clair** dans la destination et, pendant l’écriture, une `.part` voisine. Un arrêt peut laisser ce fragment lisible. Choisir un emplacement privé. Ne pas supprimer la source sans décision de l’utilisateur.
- `ChangePassword` exige le secret actuel, crée un nouveau sel et une nouvelle racine et vérifie la nouvelle image avant remplacement. Les dossiers protégés copiés ailleurs et les anciennes archives ne changent pas.
- Si une écriture échoue, fermer les autres instances, vérifier accès et espace, conserver le principal et tout fragment séparément. Aucune promotion automatique de `.part`. Tester la réouverture sur copie, puis une restauration vers un nouveau nom si nécessaire. Pour un dossier clair, ne jamais supprimer WAL, SHM ou journal chaud pour contourner une erreur. Voir [formats historiques](FILE_FORMATS.md). Ne jamais créer de fichier vide au chemin endommagé.
