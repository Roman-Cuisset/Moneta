# Transmission vers Moneta 0.8.0

26 décembre 2026 · Point de départ après clôture et publication de **Moneta 0.7.0 Alpha** (`v0.7.0`, schéma SQLite **12**, préférences **8**, conteneur protégé **`MONETASE v1`**).

## Acquis livrés en 0.7.0 Alpha

- Stockage protégé facultatif en RAM (`AES-256-GCM`, `PBKDF2-HMAC-SHA-256` 1 200 000 itérations, sel 32 octets, `HKDF-SHA-256`), zéro clé universelle, zéro récupération sans mot de passe.
- Verrouillage manuel (`Ctrl+Shift+L`), inactivité configurable (10 min par défaut), `Win+L`, veille/reprise, purge effective de l’interface et de `DocumentWorkspace`, brouillons scellés en RAM (64 Mio max) avec historique Annuler/Refaire.
- Sauvegardes protégées authentifiées avec rotation vérifiée après publication et alertes `Unverified` / `RotationIncomplete`.
- Pièces jointes internes (`Attachments` `STRICT`, SHA-256, 16 Mio/pièce, 128 Mio/4 096 max) et ouverture externe temporaire privée nettoyée.
- Échéanciers d’emprunt exacts (`ScheduleAmountSeries` / `TermsAt`) et notes de mise à jour sans-serif avec secours CJK.
- Audit indépendant M44 + **913/913 tests Debug & Release** (0 erreur, 0 avertissement) + **58/58 captures visuelles** + qualification réelle Windows Sandbox `0.6.0 → 0.7.0`.

## État des correctifs `0.7.1` (Mission 45 — 26 décembre 2026 — PUBLIÉE)

*Publiée en préversion publique `v0.7.1` (**922/922 tests Debug & Release**, 0 erreur / 0 avertissement, **0 paquet vulnérable**, saturation VHDX réelle 8/8 `WriteFailed` OK, migration graphique isolée `v11 → v12` OK, compatibilité 0.7.0 4/4 OK, 30/30 captures visuelles ciblées OK).*

1. **`DocumentWorkspace.Save()` / `Lock()`** : **CORRIGÉ** (`ProtectedSession.UseCommit`, `CommitEpoch`, `StageDraftIfCurrent`, `SaveOutcome`/`SaveState`, ordre de verrouillage strict `session.sync → _stateSync`, détachement hors verrou). Reproduit de façon déterministe sur 0.7.0 puis validé sur 0.7.1.
2. **Brouillons binaire v2 (`MONETADR`) & `Security.DraftSealFailedTitle`** : **CORRIGÉ** (suppression du surcoût Base64, capacité effective ~47,9 Mio → ~64 Mio bruts, pré-contrôle avant intégration, compatibilité lecture v1 JSON, 7 clés localisées dans les 15 langues en Unicode NFC).
3. **Fenêtres modales financières (`IRecoverableModal`)** : **CORRIGÉ** sur 7 fenêtres (`TransactionWindow`, `TransferWindow`, `ReconciliationWindow`, `BudgetEditorWindow`, `ScheduleEditorWindow`, `RulesWindow`, `LoanWindow`) — restauration sans validation automatique, aucun secret capturé.
4. **Correctifs secondaires** : `using` sur `CancellationTokenSource` (`MainWindow.Security.cs`), `BackupHistoryWindow.ForceCloseForLock()` + `_windowCts`, snapshot `IsProtected`/`SessionGeneration` (`MainWindow.Backups.cs`).
5. **Qualifications reportées à la `0.9.0 Beta`** (décision explicite M45) : création d’une VM Hyper-V dédiée à Moneta, coupures brutales de VM, véritable machine Windows 8 Gio RAM, transitions physiques `Win+L` et veille/reprise sur l’hôte.
6. **Pistes de stockage futur (> 256 Mio)** : voir ci-dessous (SQLCipher / conteneur paginé authentifié / Argon2id profil 2).

Rapport complet : [MISSION_45_REPORT.md](MISSION_45_REPORT.md).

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
