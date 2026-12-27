# Transmission vers Moneta 0.9.0 Beta

27 décembre 2026 · Point de départ après la clôture et la publication de **Moneta 0.8.0 Alpha** (`v0.8.0`, schéma SQLite **14**, préférences **8**, conteneur protégé **`MONETASE v1`**, brouillons binaires **`MONETADR v2`**).

## 1. Défauts et limitations connus issus de la 0.8.0 Alpha

- **Installateur non signé Authenticode (`NotSigned`)** : SmartScreen peut avertir ; vérifier l’empreinte SHA-256 publiée. Le catalogue de mise à jour reste signé par ECDSA P-256 (`Moneta.Release.Alpha.P256`).
- **Remplacement de fichiers sous Windows (`File.Replace` / `File.Move`)** : des filtres temps réel Windows (ex. Defender/indexation sur `%TEMP%`) peuvent brièvement retenir un handle sans `FILE_SHARE_DELETE`. Le passage de `ExportFiles.WriteAtomic` à `File.Move(overwrite: true)` réduit nettement la fréquence (8 → 1 échec sur 500 cycles serrés), sans masquer l’erreur ni compromettre le fichier destination.
- **Écarts fonctionnels BankPerfect** : comptes virtuels (comportement complet patrimoine/relevés/intercomptes à attestater), frontière exacte du masquage historique des opérations, et import sémantique des Extra et modèles `whoN` V5 faute de fixtures natives attestées.
- **Recherche et ergonomie** : opérateurs booléens `OR`/`NOT`, filtres directement dans les en-têtes du registre, catalogue autonome de taux manuels et conservation séparée du taux déclaré exact avant arrondi.
- **Graphiques et investissements** : modèles de graphiques pour les dossiers protégés et propres aux investissements, cotations boursières automatiques (fournisseurs fiables/licences), transferts de titres interdevises, métriques TWR/XIRR.
- **Traductions** : parité vérifiée sur 15 langues × 3 156 clés (NFC, 0 doublon), mais sans relecture linguistique native exhaustive des 13 langues ajoutées depuis la 0.6.0. Certains libellés longs allemands peuvent encore être écourtés dans les grilles compactes (`Nicht angege...`, `nicht abgeh...`).
- **Brouillons en mémoire** : `MONETADR v2` reste volatil en RAM (non persisté sur disque en cas de coupure électrique brutale).

## 2. Travaux fonctionnels résiduels à arbitrer avant stabilisation

- Définir précisément les règles des **comptes virtuels** et du **masquage historique** uniquement si des fixtures synthétiques natives et résultats attendus sont disponibles (ou acter un choix Moneta explicite).
- Arbitrer le périmètre Beta des **modèles de graphiques protégés/investissements**, du **catalogue autonome de taux manuels** et des **filtres en en-tête / OR / NOT**.
- Maintenir le gel fonctionnel progressif propre au cycle Beta : privilégier la fiabilité, la clarté et la stabilité plutôt que l’ajout de fonctionnalités majeures.

## 3. Stabilisation du format et politique permanente 1.0.0 (critère de sortie obligatoire)

Avant la publication de **1.0.0**, le cycle **0.9.x Beta** doit concevoir, implémenter et qualifier la politique permanente inscrite dans [ROADMAP.md](ROADMAP.md) et [ARCHITECTURE.md](ARCHITECTURE.md) :

1. **Format stabilisé avant 1.0.0** : inventorier les évolutions de schéma raisonnablement prévisibles ; limiter toute modification post-1.0.0 à une nécessité métier, d’intégrité ou de sécurité démontrée.
2. **Compatibilité à long terme** : tout lecteur publié ouvre ou migre les anciens dossiers et refuse proprement les schémas plus récents inconnus.
3. **Migrations transparentes au chemin d’origine** (remplaçant la migration sur copie de la 0.8.0 lorsque techniquement sûr) :
   - conservation du nom et de l’emplacement exacts du fichier financier ;
   - copie temporaire sur le même volume, intégralement validée avant remplacement ;
   - sauvegarde préalable vérifiée (avec son certificat/manifeste), conservée au moins **30 jours** et jusqu’à disponibilité d’une sauvegarde indépendante vérifiée au nouveau format ;
   - remplacement atomique sûr ;
   - récupération déterministe après interruption ou panne ;
   - garanties strictement identiques pour les dossiers ordinaires et les dossiers protégés.
4. **Rétention documentée** : aucune suppression silencieuse d’une sauvegarde financière (suppression explicite utilisateur uniquement).

## 4. Étude exploratoire sécurité : SQLCipher et Argon2id (sans adoption présupposée)

- **SQLCipher Community** (ou conteneur paginé authentifié) : à évaluer uniquement si la limite actuelle de 256 Mio ou le coût de réécriture O(taille) à 100 000+ écritures devient un frein démontré pour les utilisateurs cibles.
- **Argon2id (RFC 9106)** : à étudier en tant que profil 2 éventuel du conteneur (en maintenant une lecture stricte et permanente du profil 1 `MONETASE v1` / `PBKDF2-HMAC-SHA-256` 1,2M itérations).
- Aucune adoption ni modification cryptographique n’est présupposée sans analyse de menace, benchmarks et audit adaptés.

## 5. Performances

- Suivre les médianes Release de référence 0.8.0 (50k/100k écritures tri Extra, enregistrement protégé 100k écritures).
- Évaluer une jauge de progression fine (au lieu d’un indicateur indéterminé) uniquement si la latence des très gros dossiers protégés justifie une refonte du chemin d’écriture.
- Profiler le démarrage, la consommation mémoire et l’espace disque sur une configuration modeste (**8 Gio de RAM**).

## 6. Accessibilité et internationalisation

- Audit clavier complet (`Tab` / `Maj+Tab`, focus visible, pièges à focus, raccourcis) sur l’ensemble des fenêtres principales et secondaires.
- Qualification réelle avec un **lecteur d’écran** (ex. Narrateur Windows / NVDA).
- Revue linguistique humaine native prioritaire pour l’allemand, le japonais, le chinois simplifié, le russe, le biélorusse, l’ukrainien, le polonais, le tchèque, le turc, l’espagnol, l’italien, le portugais et le néerlandais.
- Vérification de la troncature des cellules de tableaux dans les langues à libellés longs.

## 7. Qualification Windows réelle et matériel

Points explicitement reportés depuis les missions 45–48 et à qualifier dans un environnement isolé autorisé :

- Cycle complet **installation propre → mise à niveau → `UpdateHost` → désinstallation** dans un bac à sable Windows / VM saine.
- VM Hyper-V dédiée à Moneta et **coupures brutales / arrêt électrique simulé de VM** (complétant les tests de processus interrompu).
- Véritable machine / VM Windows avec **8 Gio de RAM**.
- Transitions Windows physiques **`Win+L`** et **veille/reprise** (non-déverrouillage automatique, conservation des brouillons).
- Matrice matérielle **multi-DPI et multi-écrans** (100 %, 125 %, 150 %, 200 %).
- Impression sur **imprimante physique** (pagination, marges, graphiques denses).

## 8. Compatibilité des données et préparation de la 1.0.0

- Vérifier les migrations de toutes les versions historiques publiques représentatives (notamment 0.4.0 à 0.8.0) vers la 0.9.x Beta puis la 1.0.0 candidate.
- Confirmer la politique de signature (Authenticode si un certificat est acquis ; sinon transparence complète et contrôle SHA-256 + catalogue ECDSA).
- Préparer la grille de critères de sortie **Beta → 1.0.0 Stable**.

*Aucun développement de la 0.9.0 n’est commencé dans la mission 49.*
