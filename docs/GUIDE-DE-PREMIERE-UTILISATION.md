# Moneta 0.9.0 Beta — Guide de première utilisation

*31 décembre 2026 · Windows 11 x64 · Logiciel libre et gratuit (licence MIT), 100 % local*

Pour les fonctionnalités avancées de la **0.9.0 Beta** (schéma SQLite **14**), consultez aussi : [champs supplémentaires Extra](ADDITIONAL_FIELDS.md), [portefeuilles d’investissement](INVESTMENTS.md), [taux de change manuels](MANUAL_EXCHANGE_RATES.md), [filtres et dispositions du registre](SEARCH_AND_FILTERS.md) et [aperçu/PDF des graphiques](EXPORTS_AND_PRINTING.md).

---

## 1. Statut de la version et sécurité de téléchargement

- **Statut Beta** : Moneta 0.9.0 Beta est une préversion publique (et non une version Stable 1.0.0). Testez-la d’abord avec des données synthétiques et conservez des sauvegardes indépendantes sur un autre support.
- **Absence de signature Authenticode Windows** : l’installateur `Moneta-0.9.0-win-x64.exe` a le statut **`NotSigned`**. Windows SmartScreen peut afficher un avertissement « éditeur inconnu ». Ne désactivez pas Microsoft Defender ou SmartScreen. Vérifiez toujours l’empreinte **SHA-256** publiée dans `SHA256SUMS.txt` avant une installation manuelle :
  ```powershell
  Get-FileHash -Algorithm SHA256 -LiteralPath '.\Moneta-0.9.0-win-x64.exe'
  ```
- **Signature du catalogue de mise à jour** : le canal intégré vérifie une signature **ECDSA P-256** sur `moneta-update.json` (distincte d’Authenticode).
- **Absence de certification cryptographique professionnelle externe** : l’architecture de chiffrement et son intégration ont fait l’objet d’audits et de tests automatisés assistés par IA, sans certification ni audit tiers indépendant.

---

## 2. Installation

1. Téléchargez `Moneta-0.9.0-win-x64.exe` et `SHA256SUMS.txt` depuis la [release officielle v0.9.0](https://github.com/Roman-Cuisset/Moneta/releases/tag/v0.9.0).
2. Vérifiez son SHA-256 (voir ci-dessus).
3. Lancez l’installateur. Il s’installe dans votre profil Windows (`%LOCALAPPDATA%\Programs\Moneta`) avec le runtime .NET 10 inclus (aucun SDK requis).
4. Ouvrez **Moneta** depuis le menu Démarrer.
5. La désinstallation supprime uniquement l’application : **vos dossiers `.moneta` et vos sauvegardes sont conservés**.

---

## 3. Mise à jour depuis une version précédente

- **Depuis 0.8.0 / 0.8.1 / 0.8.2 Alpha (recommandé)** : ouvrez **Aide → Rechercher les mises à jour…**. Moneta détecte la 0.9.0 Beta, vérifie la signature ECDSA P-256 du catalogue, télécharge l’installateur depuis GitHub, contrôle son SHA-256, puis installe et redémarre via `Moneta.UpdateHost.exe` après votre confirmation.
- **Depuis 0.7.1 Alpha (mise à niveau manuelle requise)** : la 0.7.1 embarque un exécutable `Moneta.UpdateHost.exe` non autonome. Fermez Moneta 0.7.1, vérifiez le SHA-256 de `Moneta-0.9.0-win-x64.exe` et exécutez-le une seule fois **sans désinstallation préalable**.
- **Préférences locales** : langue, thème, format régional, devises actives et sources de taux sont conservés (préférences schéma **8**).

---

## 4. Migration d’un dossier ancien (schéma < 14 → schéma 14)

Les dossiers créés avec la **0.8.0 / 0.8.1 / 0.8.2 Alpha** (schéma 14) s’ouvrent directement sans migration. À l’ouverture d’un dossier existant au schéma 12 (ou antérieur) :

1. Moneta **refuse de modifier l’original en place**.
2. Moneta propose de créer une **copie migrée** au schéma **14** (champs supplémentaires Extra et portefeuilles d’investissement).
3. Une sauvegarde préalable vérifiée `<copie>.avant-migration.moneta` (et son manifeste `.manifest.json` pour les dossiers ordinaires) est créée.
4. **Le dossier original reste intact bit à bit** (y compris tout journal `-wal` récupérable éventuel) et demeure ouvrable avec sa version d’origine.
5. Pendant l’utilisation d’un dossier ordinaire sous Windows, les fichiers techniques `-wal` et `-shm` sont masqués lorsque les droits le permettent ; à la fermeture propre, le marqueur `.lock` vide est supprimé et les compagnons devenus inutiles disparaissent. Ne supprimez jamais manuellement un fichier `-wal` orphelin ou un certificat `.manifest.json`.

---

## 5. Créer un dossier protégé (chiffrement local facultatif)

1. Choisissez **Fichier → Nouveau dossier** (ou **Comptes → Nouveau fichier de comptes**).
2. Saisissez le nom du dossier et sélectionnez **Dossier protégé par mot de passe**.
3. Entrez une **phrase de passe longue et unique** de **15 à 256 caractères Unicode** (utilisez le bouton œil pour vérifier la saisie) et confirmez-la.
4. Choisissez l’emplacement du fichier `.moneta`.
5. **Protections techniques (`MONETASE v1`)** : `AES-256-GCM` (tag 16 octets), `PBKDF2-HMAC-SHA-256` (1 200 000 itérations, sel 32 octets), `HKDF-SHA-256` avec clé et nonce renouvelés à chaque écriture. La base SQLite fonctionne exclusivement en mémoire vive (aucun WAL, SHM ou journal en clair sur disque).

---

## 6. Protéger un dossier existant (sur copie)

1. Ouvrez le dossier non protégé et enregistrez vos modifications (`Ctrl+S`).
2. Ouvrez **Comptes → Centre de sécurité → Protéger une copie…**.
3. Choisissez une phrase de passe (15–256 caractères) et une **destination distincte** de l’original.
4. **Important** : l’original non chiffré est **conservé tel quel sur le disque**. Si vous ne souhaitez plus garder de copie en clair, archivez-la ou supprimez-la vous-même de manière réfléchie (l’effacement logique ne garantit pas un effacement physique sur SSD/NTFS).

---

## 7. Choix et conservation du mot de passe — aucune récupération

- Utilisez un **gestionnaire de mots de passe** fiable et conservez une copie hors ligne sécurisée.
- **Moneta est 100 % local** : il n’existe **aucun compte distant, aucune question secrète, aucune clé universelle et aucun moyen de récupération**.
- **En cas d’oubli du mot de passe, l’accès au dossier protégé et à ses sauvegardes chiffrées est définitivement perdu.**

---

## 8. Verrouillage automatique, manuel et brouillons scellés

- **Verrouillage manuel** : `Ctrl+Shift+L` ou **Comptes → Verrouiller maintenant**.
- **Inactivité** : **10 minutes par défaut**, configurable dans le Centre de sécurité (`1`, `5`, `10`, `15`, `30` min ou désactivé).
- **Événements Windows** : le verrouillage de session (`Win+L`) et la mise en veille verrouillent automatiquement le dossier. La reprise Windows **ne déverrouille jamais automatiquement**.
- **Effacement réel de l’interface** : les fenêtres secondaires sont fermées, les liaisons WPF, le registre et les références en clair en mémoire sont purgés.
- **Brouillons scellés en mémoire** : les modifications validées en brouillon (opérations, ventilations, rapprochements, virements, pièces jointes en attente, historique Annuler/Refaire), la **saisie rapide partielle** et les **fenêtres modales financières ouvertes** (saisie détaillée, virement, rapprochement, budget, échéance, règles, emprunt) sont scellées en RAM avant verrouillage dans un format binaire compact (`MONETADR` v2, plafond **64 Mio** sans surcoût Base64).
  - *Restauration sans validation automatique* : après déverrouillage, vos formulaires ouverts reviennent avec leurs champs intacts sans jamais comptabiliser automatiquement une opération inachevée.
  - *Attention aux arrêts brutaux* : les brouillons scellés en RAM restent **volatils** ; enregistrez régulièrement avec **`Ctrl+S`**.
  - *Attention en cas de dépassement imminent* : Moneta refuse proprement d’ajouter une pièce jointe qui dépasserait les 64 Mio en brouillon (*enregistrez d’abord avec `Ctrl+S`*) et conserve intact tout brouillon précédemment scellé en cas d’échec de scellement.

---

## 9. Sauvegardes protégées et restauration

- **Sauvegardes manuelles** : **Fichier → Sauvegarder le dossier**. Sur un dossier protégé, l’archive produite est chiffrée et authentifiée par `AES-256-GCM` (manifeste intégré, aucun JSON en clair à côté).
- **Sauvegardes automatiques** : **Outils → Options → Sauvegardes** (après `Ctrl+S` et/ou quotidienne, conservation de 1 à 100 versions). Une sauvegarde valide n’est jamais supprimée avant la validation complète de sa remplaçante. Les alertes `Unverified` ou `RotationIncomplete` signalent toute anomalie.
- **Restauration** : **Fichier → Restaurer une sauvegarde** (ou depuis l’historique des sauvegardes). La restauration crée une **nouvelle copie vérifiée** à un emplacement libre sans écraser l’existant.
- **Anciennes sauvegardes non chiffrées** : les sauvegardes créées avant la protection restent lisibles en clair et doivent être conservées ou protégées séparément.

---

## 10. Changement de mot de passe

1. Enregistrez vos modifications (`Ctrl+S`).
2. Ouvrez **Comptes → Centre de sécurité → Changer le mot de passe…**.
3. Saisissez l’ancien mot de passe, puis le nouveau (15–256 caractères) et sa confirmation.
4. Moneta génère un **nouveau sel** et vérifie intégralement la nouvelle image avant de remplacer le fichier.
5. **Les sauvegardes et copies créées avant ce changement conservent leur mot de passe d’époque** : notez quel mot de passe correspond à chaque génération d’archive.

---

## 11. Pièces jointes internes

- Sélectionnez une opération et cliquez sur **Pièces jointes** (ou depuis `TransactionWindow`).
- Formats acceptés : **PDF, PNG, JPEG, WebP** (noms Unicode NFC valides ; aucun script ou exécutable).
- Actions : ajout simple ou multiple, renommage (conserve l’UUID et le SHA-256), retrait, annulation de brouillon. **Les modifications sont enregistrées avec `Ctrl+S`**.
- **Export explicite** : crée un fichier **en clair** après avertissement, sans écrasement de fichier existant.
- **Ouverture externe volontaire** : extrait temporairement la pièce dans `%LOCALAPPDATA%\Moneta\temp-attachments` sous un nom GUID aléatoire, nettoyé au verrouillage, à la fermeture et au démarrage suivant. Moneta ne peut pas supprimer les copies ou historiques conservés par des applications externes (lecteur PDF, visionneuse, antivirus, fichiers récents Windows).

---

## 12. Limites de capacité v1

| Élément | Limite v1 |
|---|---:|
| Dossier protégé complet | **256 Mio** |
| Une pièce jointe | **16 Mio** |
| Cumul des pièces jointes | **128 Mio** |
| Nombre maximal de pièces jointes | **4 096** |
| Brouillon scellé en mémoire (binaire `MONETADR` v2) | **64 Mio** *(sans surcoût Base64)* |

En cas de dépassement imminent, Moneta refuse proprement l’ajout sans corrompre ni perdre les données déjà enregistrées.

---

## 13. Limites des exports, préférences et données externes

Sortent **explicitement** du périmètre chiffré :

- Exports **CSV, Excel (.xlsx), QIF, OFX, PDF** et fichiers produits pour l’aperçu ou le spouleur d’impression.
- Informations copiées volontairement dans le **presse-papiers Windows**.
- **Bloc-notes global** (`%LOCALAPPDATA%\Moneta\notes.txt`), non lié au dossier chiffré.
- **Retrait volontaire de protection** (produit une copie non chiffrée à un emplacement distinct).
- Pagination Windows, veille prolongée (hibernation), vidages mémoire et système d’exploitation compromis.
- En mode protégé, Moneta refuse d’enregistrer vos filtres de recherche nommés, sélections de catégories de rapports et numérotations de chèques dans les préférences locales en clair (`settings.json`).

---

## 14. Assistance et signalement

- Code source et suivi des anomalies : [GitHub Roman-Cuisset/Moneta](https://github.com/Roman-Cuisset/Moneta/issues)
- Site officiel : [moneta-site.pages.dev](https://moneta-site.pages.dev/)
- **Ne joignez jamais** de véritables dossiers financiers, mots de passe, coordonnées bancaires ou pièces jointes personnelles à un ticket public. Utilisez exclusivement des exemples fictifs.
