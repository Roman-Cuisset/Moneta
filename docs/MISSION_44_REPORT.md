# Moneta 0.7.0 Alpha — Rapport consolidé de la mission 44

26 décembre 2026 · Windows x64 · Dossiers synthétiques uniquement

**Verdict final : GO** pour la publication de **Moneta 0.7.0 Alpha** (préversion GitHub, `v0.7.0`).

> Cet audit et cette qualification ont été réalisés par des outils et agents IA sur le code source réel, les tests et un environnement Windows Sandbox isolé. **Ils ne constituent pas une certification cryptographique externe indépendante.**

## 1. État initial des dépôts

- `moneta` (`main`, synchronisé `origin/main`) : HEAD `b15c4bc` (commits M42 `861afbd`, `3e36069`, `3690118` ; commits M43 `4f254b3`, `e04c470`, `b15c4bc`).
- `moneta-site` (`main`, synchronisé `origin/main`) : propre, 15 langues / 90 pages.
- `roman-cuisset` (`main`, synchronisé `origin/main`) : propre, 9 langues (`de`, `en`, `es`, `fr`, `it`, `ja`, `pt`, `ru`, `zh`).
- Environnement : Windows 11 Pro Insider (26H2, 10.0.26320.10270), .NET SDK `10.0.401`, Inno Setup `6.7.4`, CNG `Moneta.Release.Alpha.P256` (`ECDSA_P256`), 31,75 Gio RAM, droits administrateur non élevés (`Admin=False`).

## 2. Audit cryptographique et du format (`MONETASE v1`)

- **Primitives vérifiées** : `AES-256-GCM` (tag 16 octets), `PBKDF2-HMAC-SHA-256` (1 200 000 itérations fixes, sel aléatoire 32 octets), `HKDF-SHA-256` avec contextes distincts (`Moneta/image/v1` pour l’image, `Moneta/draft/v1` pour les brouillons), `RandomNumberGenerator.Fill` pour les sels et nonces de 96 bits à chaque écriture.
- **Validation pré-allocation / pré-KDF** : magic `MONETASE`, version `1`, usage (`0` dossier / `1` sauvegarde), profil `1`, itérations strictement égales à `1 200 000`, taille `[512 ; 256 Mio]` multiple de 512, octets réservés à zéro. Tous les octets `0..119` sont authentifiés comme AAD.
- **Vecteurs & fuzzing borné** : vecteurs officiels RFC 5869, RFC 7914 et AES-GCM vérifiés ; **250 mutations déterministes** d’en-tête/corps (`Mission44AuditTests`), itérations malveillantes (`0`, `-1`, `1`, `100 000`, `1 199 999`, `1 200 001`, `50 000 000`, `int.MaxValue`) et bornes de taille rejetées proprement sans crash ni allocation excessive.
- **Absence de clé universelle / porte dérobée** : aucune clé en dur, aucun contournement d’authentification. La perte du mot de passe entraîne la perte définitive d’accès.

## 3. Anomalies réelles détectées et corrigées en M44

1. **`DocumentWorkspace.HandleSessionInvalidated` (Élevé — rétention mémoire)** : lors de l’expiration automatique par inactivité, `ClearViewStateAfterLock()` n’était pas appelé ; `Model`, `SavedSnapshot` et `_pendingAttachments` restaient référencés en clair dans `DocumentWorkspace`. **Corrigé** avec `lock (_stateSync)` autour de `ClearViewStateAfterLock()`.
2. **`ProtectedSession.CheckInactivity` (Élevé — perte de brouillon à l’inactivité)** : ajout du callback optionnel `beforeInactivityLock` avec une fenêtre de grâce strictement limitée à `StageDraft` (`allowInactivityDraftStage`, réinitialisé en `finally`) afin de sceller les brouillons **avant** l’expiration et la fermeture de SQLite.
3. **`ProtectedSession.InvalidationFailed` (Moyen — concurrence)** : accès synchronisé par `Volatile.Read`/`Volatile.Write`.
4. **`MainWindow.Security.cs` (Élevé — `Win+L` / veille / perte silencieuse)** :
   - `_lockingInProgress` rendu atomique via `Interlocked.CompareExchange`/`Exchange`.
   - Capture du brouillon (`QuickTransaction.CaptureDraftState()`) désormais systématiquement exécutée sur le `Dispatcher` WPF (auparavant levait une exception cross-thread sur le fil `SystemEvents` lors de `Win+L`/veille et perdait le brouillon en silence).
   - Indicateur `_draftSealFailed` affiché explicitement sur l’écran verrouillé et après déverrouillage en cas d’échec de scellement (ex. > 64 Mio).
   - Demande explicite d’enregistrement avant `RemoveProtectionAsync` si des modifications sont en attente.
5. **`ProtectedEnvelope.Read` (Moyen — course sur taille de flux)** : lecture unique de `stream.Length`, `checked((int)length)` et contrôle `stream.ReadByte() == -1` après `ReadExactly`.
6. **`MonetaFile.Protection.cs` (`ProtectCopy`, Moyen — lien symbolique)** : rejet explicite des `FileAttributes.ReparsePoint` sur le fichier source (testé et validé).
7. **`MainWindow.Backups.cs` & `BackupHistoryWindow.xaml.cs` (Moyen — verrouillage / cohérence)** : garde `if (_workspace.IsLocked)` dans `RefreshBackupUi()` et remplacement de la constante `12` par `MonetaFile.CurrentSchemaVersion`.
8. **`NewDocumentWindow.xaml.cs` & `PasswordDialog.xaml.cs` (Moyen — hygiène mémoire)** : zéro-effacement de `_password` et `_current` à la fermeture si `DialogResult != true`.
9. **`src/Moneta.App/Moneta.App.csproj`** : passage de `<VersionPrefix>` de `0.6.0` à `0.7.0`.

## 4. Résultats de qualification exécutés sur le candidat final

| Vérification | Résultat mesuré |
|---|---|
| Restauration (`NuGetAuditMode=all`) | 11 projets, SDK `10.0.401` |
| Build Debug (`Moneta.slnx`) | **0 erreur, 0 avertissement** |
| Tests Debug (`Moneta.Tests`, `M44-Debug.trx`) | **913/913 réussis** (0 échec, 0 ignoré, 2 min 20 s) — +9 nouveaux tests M44 |
| Build Release (`Moneta.slnx`) | **0 erreur, 0 avertissement** |
| Tests Release (`Moneta.Tests`, `M44-Release.trx`) | **913/913 réussis** (0 échec, 0 ignoré, 2 min 26 s) |
| Audit NuGet transitif | **0 paquet vulnérable** sur les 11 projets |
| `Moneta.DropDownTests` Release | **300/300** (0 échec) + duplication rapide `fr-FR`, `en-US`, `de` (**3/3**) |
| `Moneta.SecurityLab crash` Release | **7/7** interruptions réelles de processus (`create`, `protect`, `rotate`, `backup`, `restore`, `save`, `transaction`) |
| `Moneta.SecurityLab historical` | `legacy-v10` (`7F959E7D...`) et `migrated-v11` (`F1CF9922...`) intacts bit à bit ; digest schéma 12 identique `1ACD7939...` |
| Matrice visuelle (`--mission43-visual`) | **58/58 captures PNG**, 0 échec ; 12 captures clés inspectées directement (`FR`, `DE`, `RU`, `ZH-Hans`, `JA`, Clair/Sombre, DPI 200 %, `ReleaseNotesDocument`, `LoanWindow`) |
| Localisation (15 langues) | Parité >= 3 000 clés, Unicode NFC, 0 caractère CJK parasite hors `zh-Hans`/`ja`, coquille `en-US` corrigée |
| Échéanciers d’emprunt exacts | Référence M41 vérifiée (100 000 / 18 662,99 / 500 / 3 000 / 122 162,99 EUR, solde 0,00), taux zéro, bissextile `2024-02-29`, fin de mois, remboursement anticipé (`ReduceTerm`/`ReducePayment`, solde restant 80 000,00 EUR), `JPY`/`KWD`, rétrocompatibilité sans `AmountSchedule` |
| Recherche de clair (UTF-8 / UTF-16) | 0 fuite de mot de passe, libellé, compte, tiers, IBAN/adresse, note, pièce ou brouillon dans le conteneur, sauvegardes, lock et fichiers temporaires |
| Limites de capacité testées | Pièce jointe exactement 16 Mio acceptée, 16 Mio + 1 refusée sans perte ; brouillon > 64 Mio refusé en préservant le brouillon antérieur ; nom NFD refusé / NFC accepté |
| Windows Sandbox `10.0.26100.0` | **9/9 étapes PASS** : install `0.6.0`, préférences v7 (`Dark`, `en-US`, `CBR`, `RefreshRatesAtStartup=false`), vérification catalogue `0.7.0` et SHA-256, mise à niveau `0.6.0 → 0.7.0` (`0.7.0.0`, raccourci, `.moneta`), lancement/fermeture propre, migration préférences `v7 → v8` intégralement préservée, désinstallation propre avec conservation bit à bit `v10`/`v11`, installation propre `0.7.0` |

## 5. Artefacts qualifiés

- Installateur : `Moneta-0.7.0-win-x64.exe` (**69 416 518 octets**)
- SHA-256 : `38a051335c9348bd711031ecdb6b95920199503b24acbbfe084ecde0122d0b24`
- Catalogue signé : `moneta-update.json` (ECDSA P-256 `Moneta.Release.Alpha.P256`, `ECDSA_VALID=True`, `TAMPERED_REJECTED=True`)
- Authenticode Windows : **`NotSigned`** (non signé, documenté explicitement dans les notes, le README et les sites)
- Notes de version : `docs/releases/0.7.0.md`

## 6. Limites non bloquantes et contrôles non réalisés

- **Élévation administrateur absente (`Admin=False`)** : la création/montage d’un VHDX saturé et les coupures électriques de VM Hyper-V n’ont pas pu être exécutés dans cette session (compensés par 7/7 interruptions réelles de processus enfant et injections `0x80070070` / `AccessDenied`).
- **Essais physiques non réalisés** : machine dédiée 8 Gio RAM, transitions matérielles `Win+L`/veille-reprise, multi-DPI physique, multi-écrans physiques, lecteur d’écran et imprimante physique.
- **Limites d’architecture v1** : dossier protégé 256 Mio max, pièces 16 Mio unitaire / 128 Mio cumulés / 4 096 max, brouillons 64 Mio en RAM (volatils sur arrêt brutal), réécriture complète O(taille) à l’enregistrement (~22,1 s mesurés en M42 à 100 000 opérations).
- **TOCTOU Win32** : fenêtre inhérente entre `CheckOriginal` et `File.Move` hors NTFS transactionnel.
- **Effacement physique / sorties** : non garanti sur NTFS/SSD ; pagination Windows, dumps mémoire, presse-papiers, spouleur, `notes.txt` et exports explicites sortent du périmètre chiffré.
- **Langues** : pas de relecture humaine native des 13 langues ajoutées ni des chaînes de sécurité M43.
- **Certification** : aucun audit cryptographique professionnel externe.

## 7. Publication, sites et transmission

Les détails de publication GitHub (`v0.7.0`), vérification anonyme des artefacts, déploiement `moneta-site` (15 langues) et `roman-cuisset` (9 langues) sont suivis dans le compte rendu final de mission 44. Point de départ 0.8.0 : [VERSION_0_8_0_HANDOFF.md](VERSION_0_8_0_HANDOFF.md).
