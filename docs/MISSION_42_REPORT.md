# Moneta 0.7.0 Alpha — rapport consolidé de la mission 42

26 décembre 2026 · Windows x64 · Dossiers synthétiques uniquement

**GO pour le développement M43.** Les fondations sont implantées et vérifiées indépendamment de WPF. L’interface de sécurité et le raccordement du verrouillage aux vues et à Windows restent à réaliser. Ce verdict n’autorise aucune diffusion publique. Les limites principales sont la capacité de 256 Mio, le coût mémoire des images complètes et la perte possible d’accès sans le secret de la génération.

## 1 à 3 — Point de départ, audit et menaces

Arbre initial propre, branche `main`, HEAD et tête distante vérifiée `ce60e203a7c9e77fd48aaecb227fe23811f98f81`. Aucun AGENTS.md trouvé dans le projet. La [transmission 0.7.0](VERSION_0_7_0_HANDOFF.md) et le [rapport M41](MISSION_41_REPORT.md) font état de 873 tests par configuration sur la 0.6.0 publique, schéma 11, préférences 7. Les résultats ci-dessous concernent le nouveau code.

L’audit a suivi DocumentWorkspace, MainViewModel et son journal de brouillons, MonetaFile, MonetaBackup, BackupLibrary, les lecteurs annexes et l’empaquetage. Les dossiers historiques gardent la transaction SQLite WAL/FULL, le verrou local, le checkpoint et les manifestes de copie. Les chemins les plus exposés étaient les ouvertures indépendantes par chemin, les copies intermédiaires de SaveAs, sauvegarde et migration, les archives en clair, les recherches mémorisées, le bloc-notes, les exports et les erreurs locales. Les lectures protégées passent par un handle vivant. Les chemins de copie en clair refusent les handles protégés. Le bloc-notes et les préférences existantes restent externes.

Le [modèle de menace](THREAT_MODEL.md) couvre vol du dossier fermé ou de l’archive, accès au poste, tentative hors ligne, altération, corruption, accès simultané, arrêt, panne, espace insuffisant et fuite involontaire. Il précise les limites en cas de compromission du système, de lecture mémoire et de remplacement par un ancien fichier valide.

## 4 à 11 — Architecture, licences, format et secrets

- [Comparaison et sources officielles](SECURITY_ARCHITECTURE.md). SQLCipher Community est une option viable pour des volumes supérieurs, avec un moteur natif et une chaîne de maintenance propres. SEE impose une licence commerciale. L’image SQLite volatile conserve le moteur et la logique de validation existants. Une copie déchiffrée sur disque à chaque ouverture a été exclue.
- [Format](ENCRYPTED_STORAGE.md) facultatif `.moneta`, signature MONETASE, conteneur 1, profil 1. Les seules métadonnées publiques sont techniques. L’image et son en-tête sont authentifiés avec AES-256-GCM, tag de 16 octets. Une sous-clé HKDF-SHA-256 et un nonce aléatoire sont renouvelés par écriture. Un autre contexte protège les brouillons.
- PBKDF2-HMAC-SHA-256 via .NET, sel par dossier de 32 octets et 1 200 000 itérations fixes, contrôle avant dérivation. La comparaison avec Argon2id et les références OWASP et RFC 9106 sont dans la décision d’architecture. Le profil 1 favorise la maintenance par le runtime et accepte le coût mémoire inférieur de PBKDF2 pour un attaquant. Aucun secret inscrit dans les préférences, aucune identité Windows obligatoire.
- Réauthentification et nouvelle racine pour le changement de mot de passe. Remplacement après vérification. Pas de clé de récupération dans cette version. Un secret perdu peut rendre les données définitivement inaccessibles. Une copie ancienne reste accessible avec le secret de son époque.

## 12 à 20 — Conservation, exploitation et portage

| Domaine | Comportement livré |
|---|---|
| Migration et compatibilité | Copie cohérente par Online Backup, chaîne des migrations historiques, vérification de la projection originale, puis migration transactionnelle 11 → 12 pour les pièces. Contrôle du principal source et réouverture de la destination. Les versions futures sont refusées. |
| Journaux et arrêts | Base privée en RAM, temporaires et journal mémoire. Copie de travail distincte pour la transaction. Chiffrement, Flush(true), relecture, tag, intégrité, comparaison et renommage local. Le retrait volontaire utilise une destination et une étape en clair. Aucune promesse d’effacement physique. |
| Sauvegardes et restauration | [Manifeste intégré et authentifié](SECURE_BACKUPS.md), cadence, rotation après vérification, anciennes familles conservées, destination neuve et nouveau sel. Les archives claires conservent leur format et leur projection de digest d’origine. |
| Pièces | [Table STRICT](ATTACHMENT_STORAGE.md), lien à une opération active, UUID, nom, BLOB de 16 Mio au plus et SHA-256. Plafonds de 4 096 pièces et 128 Mio au total. Flux bornés, déplacement et retrait explicites, rejet des orphelins. Aucun lancement automatique. |
| Verrouillage | Minuteur, annulation, drainage des opérations, libération des clés et fermeture de SQLite. Brouillon opaque authentifié en RAM jusqu’à 64 Mio, fermeture définitive refusée s’il reste en attente. Aucun enregistrement implicite. Le modèle WPF complet reste à sérialiser dans M43. |
| Sorties | DisclosureWarning et ressources dans les 15 langues. Les sorties existantes, presse-papiers et spool restent hors du périmètre protégé. Les avertissements graphiques restent à brancher. |
| Portabilité | Cœur net10.0, aucune API TPM, DPAPI ou WPF dans le stockage. Moteur et primitives disponibles à vérifier sur chaque autre cible. Native Windows x64 seulement pendant M42. |

## 21 à 25 — Qualification exécutée

Les sorties de qualification sont isolées dans `private/m42-sec` et `private/m42-build`, hors Git. Le laboratoire utilise des répertoires temporaires synthétiques. Les copies historiques viennent des fixtures identifiées de M41. Les traces ne contiennent pas les secrets générés par le laboratoire.

| Vérification | Résultat observé |
|---|---|
| Restauration de la solution | 11 projets, SDK 10.0.401 |
| Debug | Build 0 erreur, 0 avertissement. Tests **894/894**, aucun ignoré, 2 min 47 s |
| Release | Build 0 erreur, 0 avertissement. Tests **894/894**, aucun ignoré, 3 min 13 s |
| Sécurité | 21 cas supplémentaires par configuration, dont vecteurs HKDF RFC 5869, PBKDF2 RFC 7914 et AES-GCM, mauvais secret, rotation, anciennes archives, refus des copies claires et séparation des images |
| Altérations | Magic, profil, coût excessif, version future, sel, nonce, dérivation d’image, tag, début, milieu, fin, troncatures, manifeste, génération inattendue et remplacement après verrouillage refusés |
| Incidents logiques | Destination existante ou indisponible, accès simultané et verrou Windows réels. Défaut d’écriture partielle avec code disque plein et accès refusé injectés, annulation et conservation du snapshot contrôlés |
| Arrêts réels de processus | **7/7** sorties forcées du processus enfant par Environment.Exit pendant création, protection, rotation du mot de passe, sauvegarde, restauration, enregistrement et transaction SQL non engagée. Réouverture et hash de référence contrôlés. Répétés avec les bibliothèques publiées localement |
| Recherche de clair | Marqueur synthétique et mot de passe recherchés dans les octets UTF-8 et UTF-16 des sorties protégées des scénarios, contrôle de signature, des fichiers de verrou et de l’absence de WAL, SHM et journal. Contrôle des fragments interrompus et des exceptions testées. Pas de traçage exhaustif du noyau ni d’inspection du fichier d’échange |
| Finance | Comparaisons des identités, montants natifs et soldes, rapprochements, virements et frais, allocations, budgets, échéances, rapports figés et restaurations. Test comparatif de valorisation historique et frais avec flux nets de 77,97 et solde converti de 19,8, prévisions, prêt, sélection des exports. Import, règles, Undo/Redo, enregistrement et copie protégée exercés. Les tests généraux complètent les comparaisons ciblées, sans duplication intégrale des 873 scénarios par mode |
| WPF Release | 300/300 contrôles des listes et scénario de duplication rapide dans les trois variantes fr-FR, en-US et de. Validation automatisée de 2 883 clés par catalogue dans les 15 langues |
| Publication locale | Application WPF autonome win-x64 avec .NET et Windows Desktop 10.0.16. Sonde sur copie utilisant le runtime, les DLL, les dépendances et la configuration de cette publication. 100 opérations, lectures, écritures, pièces, sauvegarde, restauration, déverrouillage et changement du mot de passe, puis historique et interruptions |

Pendant le développement, la lecture du verrou exclusif par le scanner de test a été remplacée par un contrôle de longueur nulle. L’attente arithmétique d’un nouveau test a été corrigée à 100 − 15,55 + 20,45 = 104,90. La sonde initiale de version d’assemblage 1.0 ne pouvait pas charger les DLL 0.7.0. La sonde a été recompilée avec la version de publication, sans substitution des DLL applicatives. Aucun cas désactivé.

## 26 — Audit et reproductibilité

Aucun paquet applicatif nouveau. `dotnet list Moneta.slnx package --vulnerable --include-transitive --no-restore` après restauration avec NuGetAuditMode=all n’a identifié aucun paquet vulnérable sur les 11 projets selon les sources consultées (NuGet.org et source locale Microsoft). L’audit NuGet ne couvre pas toutes les vulnérabilités du code natif. Voir [versions, licences et redistribution](SECURITY_ARCHITECTURE.md) et [notice](../packaging/notices/Moneta-Storage.NOTICE). Les DLL publiées et la notice étaient présentes. Aucun fichier financier, PDB, journal, sauvegarde ou clé repéré par le contrôle d’extensions dans la publication.

| Preuve locale | SHA-256 |
|---|---|
| Debug.trx | `3CDAC3697492B47410A8578687685BDD5DB8C71556800D76971E87C6EFF4805E` |
| Release.trx | `76470ABFF72C428E6C075A61B76888DAEF0A0D5E5DAC5FC3811F4182DFF1E5A7` |
| e_sqlite3.dll, SQLite 3.55.0 | `5B003F2BDA18EDBF84CEC3C0A8DEB2A1B3B7BD1A045937C77F6E698C8B705BB4` |
| Moneta.Infrastructure.dll | `794671AA95D7B8418C03C55438C21DCD1D85160E36B82F337D63AC1DDCB1E2B2` |
| System.Security.Cryptography.dll | `BCDE2EEDDFFB4B7FCCC219C0291BF1D1C24BDE9825BEC2C30D46A2D03A46F6DF` |

Commandes de reproduction depuis la racine, dans un profil de test Windows. Les options de publication locale sont celles du projet pour l’application seule. Aucun script de signature ou de publication publique requis.

```powershell
dotnet restore Moneta.slnx -p:NuGetAuditMode=all
foreach ($c in 'Debug','Release') {
    dotnet build Moneta.slnx -m:1 -c $c --no-restore
    dotnet test tests/Moneta.Tests -c $c --no-build --no-restore
}
dotnet run --project tests/Moneta.DropDownTests -c Release --no-build
dotnet run --project tests/Moneta.DropDownTests -c Release --no-build -- --mission39-entry
dotnet run --project tools/Moneta.SecurityLab -c Release --no-build -- crash
dotnet run --project tools/Moneta.SecurityLab -c Release --no-build -- bench
dotnet publish src/Moneta.App -c Release -r win-x64 --self-contained true -m:1 -p:RuntimeFrameworkVersion=10.0.16 -p:Version=0.7.0 -p:DebugType=None -p:DebugSymbols=false -o private/m42-local/app
```

L’option `historical private/mission-41` du laboratoire est réservée aux fixtures synthétiques M41 locales avec les empreintes ci-dessous. Elles ne sont pas distribuées.

## 27 — Mesures comparatives

Poste Windows 11 x64, Intel Core i5-1235U, environ 32 Gio, stockage local NTFS. Exécutable Release, même corpus en mémoire par volume, trois comptes EUR/USD, catégories, budget annuel, règle, coordonnées bancaires et textes synthétiques. Deux passages par mode, ordre inversé au second passage. Documents de 4 Kio, 256 Kio et 4 Mio ajoutés dans une transaction. Le temps de préparation du corpus est exclu. La restauration inclut le contrôle du digest. Le changement de mot de passe comprend les deux dérivations.

**Durées moyennes en millisecondes**, chaque case donne clair / protégé. Un tiret indique une opération sans équivalent. La migration chronométrée est la protection sur copie du dossier courant avec les pièces. Les migrations de schéma 10 et 11 ont été vérifiées séparément pour la conservation, sans extrapolation de leurs temps à 100 000 lignes.

| Action | 100 | 10 000 | 50 000 | 100 000 |
|---|---:|---:|---:|---:|
| Création et fermeture | 597,4 / 449,4 | 4 811,9 / 2 946,5 | 37 544,2 / 15 304,7 | 88 602,0 / 33 870,8 |
| KDF isolée | — / 334,3 | — / 339,4 | — / 396,6 | — / 357,4 |
| Ouverture | 104,7 / 365,3 | 1 510,3 / 888,0 | 12 326,7 / 3 016,2 | 28 414,3 / 8 325,7 |
| Déverrouillage | — / 409,6 | — / 862,1 | — / 3 485,1 | — / 6 608,5 |
| Première page | 16,4 / 3,7 | 28,2 / 23,0 | 167,6 / 89,6 | 337,6 / 346,9 |
| Page décalée | 4,1 / 3,1 | 30,2 / 187,6 | 158,3 / 87,8 | 343,7 / 251,8 |
| Recherche texte | 51,8 / 9,8 | 293,3 / 281,4 | 1 444,0 / 1 114,2 | 2 839,4 / 3 495,0 |
| Filtre catégorie | 8,3 / 7,2 | 86,3 / 78,2 | 435,8 / 290,0 | 854,2 / 735,4 |
| Totaux historiques | 28,8 / 6,0 | 93,2 / 81,6 | 450,0 / 315,4 | 978,0 / 801,6 |
| Rapport annuel | 15,5 / 6,8 | 84,9 / 99,1 | 439,6 / 356,1 | 954,2 / 895,1 |
| Enregistrement | 38,6 / 134,2 | 1 568,0 / 1 582,0 | 13 497,8 / 8 748,1 | 30 071,9 / 22 066,9 |
| Ajout de trois pièces | 201,9 / 138,5 | 2 150,3 / 1 711,0 | 14 364,7 / 9 751,5 | 31 695,0 / 18 959,1 |
| Lecture des trois pièces | 30,9 / 7,1 | 29,8 / 8,4 | 36,0 / 7,8 | 30,7 / 10,6 |
| Sauvegarde | 326,0 / 172,9 | 1 932,9 / 1 750,7 | 13 499,3 / 10 064,4 | 31 096,4 / 18 898,8 |
| Restauration et contrôle | 417,6 / 984,5 | 4 209,1 / 2 294,8 | 34 114,7 / 10 529,6 | 75 900,5 / 20 671,4 |
| Migration clair → protégé | 563,0 / — | 2 744,5 / — | 16 831,8 / — | 35 863,0 / — |
| Changement de mot de passe | — / 787,6 | — / 1 912,6 | — / 7 280,4 | — / 13 862,3 |

Les huit dérivations isolées vont de 267,9 à 418,2 ms, avec une médiane de 378,3 ms. La durée totale sur gros dossier tient surtout au parcours du registre et aux validations. Réduire le nombre d’itérations ne traiterait pas ce coût.

**Ressources.** Temps processeur et allocations gérées cumulés sur les treize actions communes et moyennés sur deux passages. La mémoire résidente indique le maximum des relevés en fin d’action, toutes actions du mode incluses. La taille disque correspond au dossier actif après ajout des pièces, compagnons SQLite éventuels compris. Les archives et copies de restauration ne sont pas incluses.

| Opérations | Mode | CPU (s) | Allocations (Mio) | Résidente relevée (Mio) | Disque (Mio) |
|---:|---|---:|---:|---:|---:|
| 100 | Clair | 1,9 | 10,3 | 157,9 | 9,1 |
| 100 | Protégé | 3,4 | 110,0 | 156,0 | 4,6 |
| 10 000 | Clair | 16,4 | 473,2 | 257,7 | 15,7 |
| 10 000 | Protégé | 11,8 | 839,2 | 341,3 | 11,3 |
| 50 000 | Clair | 121,5 | 2 342,3 | 394,4 | 42,7 |
| 50 000 | Protégé | 56,7 | 3 788,8 | 757,5 | 38,3 |
| 100 000 | Clair | 277,8 | 4 681,0 | 649,3 | 76,8 |
| 100 000 | Protégé | 118,9 | 7 490,0 | 992,3 | 72,4 |

Le pic du processus sur la campagne entière, PeakWorkingSet64, atteint **1 454,5 Mio**. Les allocations cumulées ne sont pas la RAM simultanée. Le processus est partagé entre les passages, le tas résiduel et les caches contaminent les relevés suivants. Le premier petit dossier inclut l’amorçage JIT. Le banc a tourné pendant d’autres builds et essais. Il s’agit de deux répétitions sur le poste de travail sans isolation CPU. Les gains apparents du mode protégé incluent le travail en RAM et des parcours de validation différents. Ils ne démontrent pas que chiffrer accélère SQLite.

À 100 000 opérations, l’enregistrement protégé prend en moyenne 22,1 s. Exécuter ce parcours hors du fil graphique et signaler sa progression. Les lectures secondaires rechargent une image, la vérification d’une bibliothèque complète multiplie le coût par le nombre de générations. Tester la pression mémoire sur un poste moins doté et la rétention maximale avant diffusion. Les pièces volumineuses et la limite absolue de 256 Mio ne sont pas qualifiées à saturation.

Le banc a été lancé pendant la campagne ciblée, avant les derniers contrôles de verrou, de nom Unicode, de profil de saisie, de lecture de l’original et de maintien du fichier temporaire en lecture jusqu’au renommage. Le profil cryptographique, le schéma et les corpus n’ont pas changé. La sonde finale de publication confirme le parcours sur petit volume. Les grands volumes ne constituent donc pas une mesure bit à bit de l’exécutable publié localement. SHA-256 des 240 relevés locaux JSONL `9FF28E5536CDC4DF7B91847C6AF5F689EAE6CF0203F3A8025B22B1B9F4CAC80E`.

## 28 — Conservation des originaux

La sonde compare les fichiers sources et les copies de travail avant et après. Les deux générations donnent le même digest logique au schéma 12, y compris après restauration des manifestes historiques et des archives protégées. Trois comptes, sept opérations, un virement avec frais, deux ventilations, budget, échéance et rapport figé dans le corpus M41.

| Source synthétique | SHA-256 identique avant et après |
|---|---|
| Schéma 10, legacy-v10.moneta | `7F959E7DDF3401186CAF82759D8A3FC29B26D568C72FFE8788D23499CB6C22B7` |
| Schéma 11, migrated-v11.moneta | `F1CF99223AF1933319E912156D61D24EB8D55DFAA46ADD13D59E0AF069B70BE2` |

Digest logique commun après migration `1ACD79399FC60F028CF5ABDD2C69D837CF26CDF579F17E8AE3B66D13E87D3563`. Les fichiers chiffrés, sels et nonces diffèrent à chaque création. Leur égalité binaire ne serait pas une preuve de conservation financière.

## 29 à 31 — Fichiers, commits et documentation

- `861afbd` — code et contrôles. FinancialDocument, MonetaFile et lecteurs, MonetaBackup, BackupLibrary, fichiers dédiés au conteneur, à la session et aux pièces, 15 ressources, notice, fixtures de migration, tests protégés et outil Moneta.SecurityLab dans la solution.
- `3e36069` — [architecture](SECURITY_ARCHITECTURE.md), [menaces](THREAT_MODEL.md), [format](ENCRYPTED_STORAGE.md), [archives](SECURE_BACKUPS.md), [pièces](ATTACHMENT_STORAGE.md), [transmission M43](MISSION_43_HANDOFF.md), formats historiques, sauvegardes, feuille de route et parité.
- Le commit documentaire de clôture porte ce rapport. L’inventaire exact s’obtient dans cet état par `git diff --name-status ce60e20..HEAD`. Les résultats bruts et les exécutables locaux sont exclus.

## 32 à 36 — Réserves, suite et verdict

Aucun défaut élevé ou critique identifié dans les parcours qualifiés. Cela ne constitue pas une expertise cryptographique indépendante. Le format ne prouve pas la fraîcheur d’un fichier sans référence externe. PBKDF2 est moins coûteux en mémoire qu’Argon2id. Les originaux et anciennes sauvegardes demeurent dans leur état de protection initial. Les répertoires doivent rester privés. La mémoire native, la pagination et le stockage physique ne sont pas intégralement effaçables. Toute exportation explicite crée un nouveau périmètre de confidentialité.

M43 doit intégrer les services et leurs erreurs dans WPF, réaliser la capture atomique de l’état d’édition réel avant verrouillage, gérer le cycle des tâches, les pièces et sorties, raccorder les événements Windows et terminer les corrections et la qualification visuelle listées dans la [transmission](MISSION_43_HANDOFF.md). Les brouillons non validés ne sont pas durables en cas d’arrêt brutal.

M44 devra contrôler indépendamment le format et les primitives, les limites de ressources, les permissions et courses de fichiers, les transitions de session Windows, les historiques volumineux et la reprise sur machine propre. Rejouer sur un volume d’essai saturé et en VM après coupure, installer et mettre à jour depuis 0.6.0 sur copies synthétiques. Non réalisés ici, de même que l’essai physique de panne, la qualification ARM64/macOS/Linux et la revue humaine des langues. Aucun tag, aucune release, aucun installateur public, catalogue ou site modifié.

**GO de développement pour M43 uniquement.** Publication 0.7.0 réservée à la décision de M44.
