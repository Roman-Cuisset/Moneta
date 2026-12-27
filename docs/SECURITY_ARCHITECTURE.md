# Sécurité des dossiers Moneta

### Données d’investissement · mission 47

Les tables d’investissement appartiennent à la même image SQLite et suivent les mêmes règles de protection et de sauvegarde que le registre. Le formulaire WPF restitue son état textuel par `IRecoverableModal` après déverrouillage. Les tâches de valorisation de la fenêtre se terminent ou s’annulent à la fermeture. La saisie et l’import d’une cotation restent locaux. [Cotations et confidentialité](INVESTMENT_QUOTE_SOURCES.md)

Décision de développement M42, Windows x64, .NET 10. Les services sont locaux. Le domaine financier ne manipule aucune clé. La distribution publique 0.6.0 ignore ces services. Voir [menaces](THREAT_MODEL.md), [format](ENCRYPTED_STORAGE.md), [sauvegardes](SECURE_BACKUPS.md), [documents joints](ATTACHMENT_STORAGE.md) et [intégration](MISSION_43_HANDOFF.md).

## Choix du moteur

| Critère | SQLCipher Community | SQLite SEE | Image SQLite en mémoire et AES-GCM .NET |
|---|---|---|---|
| Maintenance et maturité | [Zetetic depuis 2008](https://www.zetetic.net/sqlcipher/about/), dérivé SQLite | [Extension officielle](https://sqlite.org/see/doc/trunk/www/readme.wiki) | Moteur SQLite existant, primitives du runtime, nouveau format Moneta à auditer |
| Confidentialité et intégrité | [AES-256-CBC, IV et HMAC-SHA512 par page](https://www.zetetic.net/sqlcipher/design/) | Plusieurs variantes, garanties variables selon le codec | Authentification globale de chaque image et de son en-tête avant toute lecture SQL |
| Transactions, journaux, reprise | Pager SQLite, pages chiffrées dans WAL et journal, configuration des temporaires à qualifier | Intégration au pager, dépend du codec et de la compilation | Transaction dans une seconde base volatile, validation et renommage du fichier complet. Aucun rejeu de WAL protégé |
| Volumes | Accès aléatoire, intéressant pour les grands BLOB | Accès par pages | Réécriture O(taille du dossier), plusieurs représentations en RAM, limite v1 de 256 Mio |
| Intégration, installations et maintenance | Recompilation du moteur et du fournisseur crypto par cible, suivi de la base SQLite et de ses correctifs. [L’exemple Microsoft utilise un build non pris en charge](https://learn.microsoft.com/en-us/dotnet/standard/data/sqlite/encryption) | Moteur spécifique et contrat de diffusion | Mêmes DLL, sauvegardes historiques et moteur de requêtes. Aucun secret dans une chaîne de connexion |
| Licence | [Licence permissive avec obligations de notices](https://raw.githubusercontent.com/sqlcipher/sqlcipher/master/LICENSE.md), libre de redevance pour le code Community si conditions respectées | Licence payante, restrictions sur les sources et copies, écartée | MIT, Apache 2.0 et domaine public selon le composant. Distribution gratuite avec notices |
| Portage et pérennité | Portages existants, versions de codec et compatibilité de lecture à maintenir | Dépend du fournisseur | Image SQLite standard après authentification. Windows ARM64, macOS et Linux à tester par cible avec le même fournisseur SQLite et [AesGcm.IsSupported](https://learn.microsoft.com/en-us/dotnet/standard/security/cross-platform-cryptography) |

Les primitives éprouvées ne constituent pas un audit du produit. Aucun audit tiers indépendant du couple binaire/configuration exact n’a été établi pour ces options. SQLCipher reste pertinent si la limite mémoire devient bloquante. Un conteneur monté par le système ajouterait des droits, une dépendance de plateforme et un volume accessible hors de Moneta. Une base temporaire déchiffrée sur disque pourrait survivre à un arrêt brutal. Les deux ont été écartés. Ni DPAPI, ni TPM, ni compte en ligne ne sont requis. Un coffre système pourrait mémoriser un accès local sur demande dans une autre version, avec une analyse spécifique du vol de session.

## Chiffrement et récupération

Le profil 1 utilise PBKDF2-HMAC-SHA-256, 1 200 000 itérations, sel aléatoire de 32 octets, sortie de 32 octets. Le coût choisi vaut deux fois la référence PBKDF2-SHA256 de l’[OWASP](https://cheatsheetseries.owasp.org/cheatsheets/Password_Storage_Cheat_Sheet.html). Les [mesures](MISSION_42_REPORT.md) incluent l’exécution sur le poste et la latence complète d’ouverture. Ce choix ne vaut pas certification FIPS.

Argon2id résiste mieux au parallélisme matériel grâce à son coût mémoire. Le second profil de la [RFC 9106](https://www.rfc-editor.org/rfc/rfc9106.html#section-7.4) prévoit 64 Mio, trois passes et quatre voies. L’adopter ici demanderait une implémentation supplémentaire à distribuer, auditer et maintenir pour toutes les cibles. Le profil livré emploie la KDF native de .NET, avec le compromis explicite d’une moindre résistance au matériel spécialisé. Réévaluer Argon2id lors d’une nouvelle version de profil, sans abaisser le coût pour d’anciens fichiers. Ne jamais ajuster le travail demandé d’après une valeur arbitraire du fichier.

Les mots de passe acceptés ont 15 à 256 scalaires Unicode, avec UTF-8 strict, sans normalisation ni suppression d’espaces. Une chaîne toute blanche est refusée. Préférer une phrase aléatoire longue, unique, conservée dans un gestionnaire de mots de passe. Le minimum de longueur ne mesure pas l’entropie. Transmettre un tampon mutable par vue en lecture seule, effacer le tampon d’entrée dans le code appelant. Les racines épinglées sont effacées à la fermeture, les octets UTF-8, clés dérivées et images intermédiaires gérées dans les blocs de nettoyage. Les copies du GC, du runtime natif et des vues ne sont pas toutes contrôlables.

Le changement de mot de passe réauthentifie le fichier fermé, renouvelle sel et racine et réécrit une image vérifiée. Les anciennes copies restent lisibles avec leurs anciens secrets. Aucun secret universel, question, service de secours ou clé du développeur. Une clé de récupération locale aléatoire exigerait un second mécanisme de déverrouillage, des règles de révocation et une conservation séparée par génération. Cette voie est volontairement absente du profil 1. **La perte de tous les mots de passe utilisables peut être définitive.**

## Chaîne de distribution

Aucun paquet de chiffrement ajouté. SDK 10.0.401, runtime .NET et Microsoft.Data.Sqlite / Core 10.0.16, [licence du runtime](https://github.com/dotnet/runtime/blob/main/LICENSE.TXT) MIT. SQLitePCLRaw.bundle_e_sqlite3, config.e_sqlite3, core et provider.e_sqlite3 3.0.5 sous [Apache 2.0](https://github.com/ericsink/SQLitePCL.raw/blob/main/LICENSE.TXT). [Paquet SQLite 3.55.0](https://www.nuget.org/packages/SQLite/3.55.0) natif e_sqlite3, LICENSE.txt et [domaine public](https://www.sqlite.org/copyright.html). Conserver les licences tierces dans l’installateur et la mention de provenance du logiciel, sans relicencier ces composants sous MIT. [Notice](../packaging/notices/Moneta-Storage.NOTICE). Le laboratoire est un exécutable de développement hors paquet applicatif. La disponibilité d’une API en développement doit être revérifiée dans chaque publication autonome.
