# Transmission vers Moneta 0.8.0

26 décembre 2026 · Point de départ après clôture et publication de **Moneta 0.7.0 Alpha** (`v0.7.0`, schéma SQLite **12**, préférences **8**, conteneur protégé **`MONETASE v1`**).

## Acquis livrés en 0.7.0 Alpha

- Stockage protégé facultatif en RAM (`AES-256-GCM`, `PBKDF2-HMAC-SHA-256` 1 200 000 itérations, sel 32 octets, `HKDF-SHA-256`), zéro clé universelle, zéro récupération sans mot de passe.
- Verrouillage manuel (`Ctrl+Shift+L`), inactivité configurable (10 min par défaut), `Win+L`, veille/reprise, purge effective de l’interface et de `DocumentWorkspace`, brouillons scellés en RAM (64 Mio max) avec historique Annuler/Refaire.
- Sauvegardes protégées authentifiées avec rotation vérifiée après publication et alertes `Unverified` / `RotationIncomplete`.
- Pièces jointes internes (`Attachments` `STRICT`, SHA-256, 16 Mio/pièce, 128 Mio/4 096 max) et ouverture externe temporaire privée nettoyée.
- Échéanciers d’emprunt exacts (`ScheduleAmountSeries` / `TermsAt`) et notes de mise à jour sans-serif avec secours CJK.
- Audit indépendant M44 + **913/913 tests Debug & Release** (0 erreur, 0 avertissement) + **58/58 captures visuelles** + qualification réelle Windows Sandbox `0.6.0 → 0.7.0`.

## Candidats de correctif ciblé `0.7.1` identifiés par le complément M44

*Ne pas modifier silencieusement `v0.7.0` ; attendre une validation explicite avant toute publication `0.7.1`.*

1. **`DocumentWorkspace.Save()` / `Lock()` (Moyen–Élevé — concurrence post-commit / UX)** : déplacer la mise à jour d’état (`_savedSnapshot`, `_committedAttachmentCounts`, `ClearPendingAttachments`, `SetLedgerSource`, `AcceptSaved`, `ConfirmSavedOrDiscarded`) et le cas `newPath is not null` sous la cohérence de session afin d’éviter la fausse erreur `DocumentError.Locked` (« Authentification impossible ou fichier endommagé. ») et la réaffectation transitoire de `_savedSnapshot` quand le verrouillage survient après la validation disque.
2. **`Security.DraftSealFailedTitle` (Faible–Moyen — UX)** : préciser explicitement que les modifications non enregistrées depuis le dernier `Ctrl+S` (ou dernier scellement valide) ont été abandonnées au verrouillage, et documenter clairement dans l’UI la limite effective de **~47,9 Mio** de pièces jointes en attente due à l’encodage Base64 dans `DraftSnapshot`.
3. **`MainWindow.Security.cs` (`CaptureAndStageDraftOnDispatcher`) (Mineur)** : `using` sur `CancellationTokenSource(TimeSpan.FromSeconds(2))`.
4. **Lien documentaire `moneta-site`** : ajouter si souhaité un lien vers `docs/GUIDE-DE-PREMIERE-UTILISATION.md` à côté de `docs/ALPHA_GUIDE.md` sur `/documentation/`.

## Axes prévus pour 0.8.0 (non commencés dans M44)

1. **Gestion de portefeuille, cotations et valorisation d’actifs** : séparation stricte entre transactions et valorisations, sans jamais écraser les prix d’acquisition.
2. **Parité fonctionnelle BankPerfect restante** :
   - Champs supplémentaires (`Extra`) par opération (évolution dédiée du schéma SQLite).
   - Calcul automatique des champs / expressions sûres (hors Python).
   - Import/export texte de catégories, promotion de sous-catégories, réordonnancement.
   - Modèles complets de tiers (`F10`), comptes virtuels, règles de masquage.
   - Suivi d’éventuels retours sur BankPerfect V5 (Fabio Chelly).
3. **Architecture de stockage pour dossiers volumineux** :
   - Réévaluer **SQLCipher Community** (ou conteneur paginé authentifié) si la limite v1 de 256 Mio ou le coût de réécriture O(taille) à 100 000+ opérations devient bloquant.
   - Étudier **Argon2id** (RFC 9106) dans un futur profil 2 du conteneur (en conservant la lecture stricte du profil 1).
   - Étudier l’affichage de progression d’enregistrement asynchrone pour les gros dossiers protégés (100 000 opérations ≈ 22 s).
4. **Qualification complémentaire / qualité** :
   - Essais physiques sur VM 8 Gio RAM, volume VHDX réellement saturé, coupure électrique VM, `Win+L`/veille physique, multi-DPI matériel, lecteur d’écran et imprimante.
   - Relecture linguistique humaine native des langues ajoutées (notamment `Security.*` et `Attachments.*`).
   - Étude d’une signature Authenticode (certificat) si un canal de diffusion grand public est envisagé.
5. **Intégration bancaire** : étude exploratoire uniquement si 100 % sûre, locale et sans compte distant imposé.

*Aucun développement 0.8.0 n’a été commencé dans la mission 44.*
