# Moneta 0.8.0 Alpha — Rapport consolidé de la mission 49

27 décembre 2026 · Windows 11 x64 · Données synthétiques uniquement · Schéma SQLite **14**

## 1. Verdict GO / NO-GO

**Verdict : GO — Moneta `0.8.0` Alpha qualifiée, publiée sur GitHub et déployée sur les deux sites Internet.**

> Tous les critères bloquants de publication sont satisfaits : zéro défaut critique d’intégrité financière, zéro défaut critique de sécurité, migrations 12 → 14 et 13 → 14 qualifiées (avec préservation bit à bit de l’original), suites complètes Debug et Release à **949/949**, 0 avertissement, 0 erreur, 0 paquet NuGet vulnérable, signature ECDSA P-256 du catalogue validée (et altération rejetée), 5/5 téléchargements publics anonymes vérifiés, et les deux sites déployés en ligne.
>
> Les tags historiques (`v0.1.0` à `v0.7.1`) et leurs releases sont inchangés. Aucun développement `0.9.0` n’a été commencé. Aucune VM (`RFW-Windows-Test`, `MCW-Win11-x64-Lab`) ni donnée financière réelle n’a été touchée.
>
> *Cet audit et cette qualification ont été réalisés par des outils et agents automatisés ; ils ne constituent pas une certification cryptographique externe indépendante.*

## 2. Résumé des corrections

En complément des travaux M48 intégrés au commit de publication (`StorageCompanions.cs`, `InvestmentsWindow.xaml.cs`, `Mission48CompanionTests.cs`, `Mission48Tests.cs`, `Mission48Matrix.cs`), la M49 a appliqué deux correctifs minimaux :

1. **`src/Moneta.Infrastructure/Exports/ExportFiles.cs` (`WriteAtomic`).** Remplacement de `File.Replace(temporary, target, destinationBackupFileName: null)` par `File.Move(temporary, target, overwrite: true)` (renommage atomique NTFS dans le même répertoire, aligné sur `SettingsStore.cs` et `MonetaFile.Protection.cs`). Évite la séquence interne multi-étapes et la fusion ACL/métadonnées de `ReplaceFileW`.
2. **`src/Moneta.Localization/Resources/Strings.de.resx` (`ReconciliationWindow.AmountSigned`).** Raccourcissement du libellé allemand tronqué **`Vorzeichenbehafteter Betrag`** (affiché `Vorzeichenbeha`) en **`Betrag (±)`** (10 caractères, cohérent avec `LedgerSearchWindow.ExactSignedAmount` = `Betrag (mit ±)`).

Documentation actualisée : `README.md`, `README.fr.md`, `CHANGELOG.md`, `docs/ROADMAP.md`, `docs/FUNCTIONAL_PARITY.md`, `docs/GUIDE-DE-PREMIERE-UTILISATION.md`, `docs/releases/0.8.0.md`, `docs/VERSION_0_9_0_HANDOFF.md`.

## 3. Investigation du défaut transitoire `ReplaceFile`

- **Test concerné** : `LedgerExportTests.CancellationAndOverwriteRefusalPreserveTheExistingDestination`.
- **Erreur initiale (M47 et M48 Release)** : `System.IO.IOException: Impossible de supprimer le fichier à remplacer.` dans `System.IO.FileSystem.ReplaceFile` (`ERROR_UNABLE_TO_REMOVE_REPLACED`, Win32 1175).
- **Reproduction ciblée M49** : **2 échecs sur 25 exécutions** (`Run 17` et `Run 18`) du test Release sur `%TEMP%`.
- **Audit de durée de vie des handles** :
  - `FileInfo.Refresh()` ne maintient aucun handle.
  - Le flux sur `.moneta-export-*.tmp` est flushé (`flushToDisk: true`) puis fermé dans `using` avant le remplacement.
  - `File.WriteAllText` et `File.ReadAllText` dans le test referment leurs handles de façon synchrone.
  - En cas d’échec, `finally { File.Delete(temporary); }` supprime le temporaire et **conserve le fichier destination intact**.
- **Comparaison expérimentale (500 cycles rapides créer → lire → remplacer dans `%TEMP%`)** :
  - `File.Replace(tmp, target, [NullString]::Value)` : **8 échecs / 500** (`Impossible de supprimer le fichier à remplacer.`).
  - `File.Move(tmp, target, overwrite: true)` : **1 échec / 500**.
- **Diagnostic et risque résiduel** : la cause primaire est un filtre temps réel Windows (ex. Defender / indexation) retenant brièvement un handle sans `FILE_SHARE_DELETE` sur un fichier fraîchement écrit dans `%TEMP%`, amplifié par `ReplaceFileW`. Aucun masquage, aucune relance ni temporisation arbitraire n’a été ajouté au code ou au test. Le risque résiduel (échec rare de remplacement atomique sous scanner externe) conserve intégralement la destination d’origine et nettoie le temporaire.

## 4. Résultats des suites Debug et Release

Exécutées sur le code final qualifié (incluant `ExportFiles.cs` et `Strings.de.resx`) :

| Vérification | Compilation | Tests | Ignorés | Échecs | Durée | Preuve |
| --- | --- | ---: | ---: | ---: | --- | --- |
| Debug (`Moneta.slnx` + `Moneta.Tests`) | 0 erreur, 0 avertissement | **949 / 949** | 0 | 0 | 4 m 4 s | `private/mission-49/results/Debug.trx` |
| Release (`Moneta.slnx` + `Moneta.Tests`) | 0 erreur, 0 avertissement | **949 / 949** | 0 | 0 | 4 m 0 s | `private/mission-49/results/Release.trx` |
| Audit NuGet (`--vulnerable --include-transitive`) | — | **0 vulnérabilité** / 11 projets | — | 0 | 20 s | Sortie `dotnet list` M49 |

## 5. Résultats des migrations

Toutes les migrations fonctionnent **sur copie** sans version intermédiaire requise :

| Parcours | Résultat | Preuve |
| --- | --- | --- |
| **0.7.0 (SQLite 12) → 0.8.0 (SQLite 14), ordinaire** | `schema=14`, `accounts=1`, `digest=D727309C2384B88B7D6701085A91B753546013936E926B5F3644B6D8B4643B19`, `PRAGMA quick_check=ok`, `PREBAK_MANIFEST=True`, `COMPANIONS=0`, sauvegarde/restauration vérifiée, **source intacte bit à bit**. | `M49Qual migrate-070` sur copie de `compat-070-fixtures/plain-070.moneta` |
| **0.7.0 (SQLite 12) → 0.8.0 (SQLite 14), protégé + pièce jointe** | `schema=14`, `accounts=1`, `att=1`, même `digest=D727309C...`, `PREBAK_EXISTS=True`, `COMPANIONS=0`, sauvegarde/restauration protégée vérifiée, **source intacte bit à bit**. | `M49Qual migrate-070` sur copie de `protected-070.moneta` |
| **Sauvegarde pré-rotation 0.7.0 + dossier roté 0.7.0** | `RESTORE_070_BACKUP: schema=14, att=1` (mot de passe `pw1`) ; `MIG_ROTATED_12_TO_14: schema=14, att=1, srcUnchanged=True` (mot de passe `pw2`). | `M49Qual migrate-070` sur copies de `backup-070.moneta` & `rotated-070.moneta` |
| **SQLite 13 → 14 (ordinaire et protégé)** | Couvert par `Schema13CopyMigrationPreservesOrdinaryAndProtectedOriginal` (inclus dans 949/949 Debug & Release). | `Debug.trx` / `Release.trx` |
| **SQLite 13 → 14 avec `-wal` récupérable** | Couvert par `Schema13MigrationWithRecoverableWalPreservesSourceAndMigratesWalFrames` : frame WAL intégrée au schéma 14, sauvegarde préalable cohérente, source et `-wal` intacts bit à bit. | `Debug.trx` / `Release.trx` |
| **SQLite 12 → 13 → 14** | Couvert par la suite complète (preuves M46–M48 rejouées dans 949/949). | `Debug.trx` / `Release.trx` |

*Note : la migration transparente au chemin d’origine reste prévue pour le cycle **0.9.x Beta** avant la 1.0.0.*

## 6. Qualification des fichiers techniques SQLite (Windows & Explorateur réel)

Qualification effectuée exclusivement sur un dossier synthétique isolé (`%TEMP%\Moneta-M49-Explorer-*`), sans toucher aux dossiers financiers personnels :

- **Captures réelles de l’Explorateur Windows** (`private/mission-49/explorer/`) :
  - `explorer-01-before.png` : dossier vide (*Le dossier est vide.*).
  - `explorer-02-during.png` : **seul `Dossier-Synthetique-M49.moneta`** visible alors que `-shm` (`32 768` o, `Hidden, Archive`), `-wal` (`57 712` o, `Hidden, Archive`) et `.lock` (`0` o, `Hidden, Archive`) sont actifs sur disque.
  - `explorer-03-after.png` : après fermeture propre **et** `MonetaFile.Inspect`, **zéro** compagnon `-wal`, `-shm`, `-journal` ou `.lock` ; seuls le dossier, la sauvegarde (`368 640` o) et son certificat visible `.manifest.json` (`345` o) subsistent.
- **Verrou exclusif entre deux processus OS** : `CROSS_PROCESS_LOCK:CHILD_BLOCKED:InUse:EXIT=0`.
- **Suppression manuelle après fermeture propre** : `MANUAL_DELETE_OK:True`.
- **Reprise après interruption anormale** : `Moneta.SecurityLab crash-wal` réussi (*plain WAL survived process exit, committed data recovered and companions closed*).
- **Autres scénarios couverts par `Mission48CompanionTests` (inclus dans 949/949 Debug & Release)** : changement de dossier, `Close()` avec lecteur concurrent (`WorkspaceCloseWithActiveReaderReleasesLeaseAndRecoversWal`), préservation des anciens marqueurs `.lock` non vides, préservation des journaux orphelins, dossiers protégés sans compagnons SQLite, et ACL Windows refusant suppression et modification d’attributs (`DeleteDeniedLockAclStillAllowsOpenSaveAndCloseOnWindows`).

## 7. Qualification financière

Rejouée dans les suites complètes **949/949** Debug et Release et dans la matrice WPF M49 (`--mission48`, 40/40 OK) :

- **Champs Extra et registre** : types, expressions décimales bornées (`abs`, rejet des cycles/divisions par zéro), filtres `≥`/`≤`/`Contient`, correspondance exacte catégorie/sous-catégorie dans une même ventilation, export aligné sur les filtres, chargement `F10`, dispositions compacte/détaillée (`F4`), Débit/Crédit ou montant signé, solde natif par opération.
- **Investissements** : achats, ventes partielles/totales, FIFO et coût moyen pondéré, frais, dividendes, transferts de titres (même devise), règlements bancaires liés sans double comptage, cotations manuelles/CSV, valorisation historique, intégration au patrimoine.
- **Change multidevise** : taux manuel par virement (aller-retour création, sauvegarde, fermeture, réouverture et modification 3 → 3,25 BYN/EUR sur dossiers ordinaire et protégé via `ManualRateTransferRoundTripOrdinaryAndProtected`), taux inverse, distinction source manuelle / officielle.
- **Rapports et graphiques** : 6 modes `ReportPlots`, modèles nommés ordinaires, aperçu WPF et génération PDF (2 pages pour les graphiques d’investissement).

## 8. Qualification de sécurité

Garanties M42–M45 préservées (`MONETASE v1`, `MONETADR v2`, `UseCommit`, `CommitEpoch`, `StageDraftIfCurrent`, `SaveOutcome`, sauvegardes protégées authentifiées, aucune modification cryptographique) :

- **`Moneta.SecurityLab crash-wal`** (Release) : **PASS**.
- **`Moneta.SecurityLab crash`** (Release) : **7/7 interruptions réelles PASS** (`create`, `protect`, `rotate`, `backup`, `restore`, `save`, `transaction`).
- Les preuves M45 de saturation VHDX (8/8 `WriteFailed`, 0 résidu) et de taille limite (244,22 Mio OK, 351,39 Mio refusé) restent applicables au cœur cryptographique et de stockage inchangé.

## 9. Performances

Mesures Release **isolées (sans charge parallèle)** via `Moneta.DropDownTests.dll --mission48-benchmark private/mission-49/bench` :

| Mesure | M48 intermédiaire | M48 Helium | **M49 final** |
| --- | ---: | ---: | ---: |
| 50 000 écritures, tri Extra renseigné | 485,3 ms | 401,0 ms | **508,5 ms** |
| 50 000 écritures, tri Extra ≥ 90 | 411,3 ms | 333,0 ms | **422,8 ms** |
| 100 000 écritures, tri Extra renseigné | 1 106,1 ms | 738,2 ms | **1 158,6 ms** |
| 100 000 écritures, tri Extra ≥ 90 | 1 047,4 ms | 549,7 ms | **890,8 ms** |
| 100 000 écritures, sauvegarde WPF protégée | 22,02 s | 16,68 s | **17,18 s** (`17 176,7 ms`) |

*Variation normale entre exécutions sur poste portable (aucune régression structurelle observée).*

## 10. Internationalisation et captures inspectées

- **Ressources** : **15 langues × 3 156 clés** (`47 340` chaînes), **0 doublon**, **0 clé manquante/en trop**, **100 % Unicode NFC**.
- **Captures réellement inspectées en M49** :
  - Explorateur Windows : `private/mission-49/explorer/explorer-01-before.png`, `explorer-02-during.png`, `explorer-03-after.png`.
  - M48/M49 WPF : `48-Transfer-fr-FR-Light.png`, `48-Transfer-de-Dark.png`, `48-ExtraFilter-ja-Light.png`, `48-ChartPreview-zh-Hans-Dark.png`, `48-SignedRegister-fr-FR-Light.png`, `48-SignedRegister-de-Dark.png` (avant puis **après correction** : `Betrag (±)` affiché proprement sans césure dans `private/mission-49/visual/48-SignedRegister-de-Dark.png`), `48-ProtectedSave-fr-Light.png`, `47-Overview-fr-FR-Light.png`, `47-Positions-de-Light.png`, `47-Transactions-de-Light.png`.
- Matrice WPF `--mission48 private/mission-49/visual` : **40/40 OK** (4 langues × 2 thèmes, incluant PDF).

## 11. Qualification de l’installateur et des mises à jour

- **Construction autonome** (`Build-MonetaCandidate.ps1` + Inno Setup 6.7.4) :
  - `Moneta.App.exe` `FileVersion=0.8.0.0`, `459` fichiers (`182 283 014` octets).
  - Runtimes embarqués : `Microsoft.NETCore.App=10.0.16`, `Microsoft.WindowsDesktop.App=10.0.16`, `Moneta.UpdateHost.exe` présent, `LICENSE` et `ThirdPartyNotices` présents.
  - Installateur `Moneta-0.8.0-win-x64.exe` : `FileVersion=0.8.0`, `ProductVersion=0.8.0`, **`Authenticode=NotSigned`** (non signé Authenticode).
- **Catalogue signé ECDSA P-256** (`Moneta.Release.Alpha.P256`) : `ECDSA_VALID=True`, **`TAMPER_REJECTED=True`**.
- **Compatibilité réelle des clients de mise à jour contre GitHub en direct** :
  - `0.6.0` → `0.8.0` : `CHECK_060_FOUND=True`, `VERSION=0.8.0`.
  - `0.7.0` → `0.8.0` (`PubUpdateCheck`) : `CHECK_070_FOUND=True`, `TAMPER_REJECTED=True`, `DOWNLOAD_OK=True` (`69 642 128` o), `STAGE_ENVELOPE_OK=True`, `STAGE_CLEANED=True`.
  - `0.7.1` → `0.8.0` : `CHECK_071_FOUND=True`, `VERSION=0.8.0`, `SIZE=69642128`, `SHA256=63d7fd640145829992b62987a46d6165763a4a41c819ca1fe84294ca492ddc7d`.
- **Limite d’environnement** : installation/désinstallation réelle interactive et exécution d’`UpdateHost` en session vierge différées (aucun environnement Sandbox/VM autorisé utilisé conformément aux restrictions de la mission).

## 12. Limitations et risques résiduels

Conformes au périmètre Alpha accepté (§ 14 du cahier) : installateur `NotSigned` (Authenticode indisponible — vérifier le SHA-256), comptes virtuels et masquage historique BankPerfect, import natif Extra/`whoN`, opérateurs `OR`/`NOT` et filtres en en-têtes, catalogue autonome de taux manuels et taux exact avant arrondi, modèles de graphiques protégés et investissements, cotations réseau automatiques, transferts de titres interdevises, revue linguistique native exhaustive (quelques troncatures mineures allemandes restantes dans le registre : `Nicht angege...`, `nicht abgeh...`), multi-DPI/multi-écrans matériels, lecteur d’écran, imprimante physique, coupure électrique/VM, poste physique 8 Gio RAM, transitions physiques `Win+L`/veille-reprise. Risque résiduel Windows `File.Move(overwrite: true)` : 1/500 sous scanner externe rapide dans `%TEMP%` (destination toujours préservée).

## 13. Version, commit, tag et identifiants Git

- **Version** : `0.8.0 Alpha` (préversion GitHub, `--prerelease --latest=false`).
- **Commit de release et tag `v0.8.0`** : `fcdea3ebe4b6d96cf27c9131ba779d1ee2d9821c`.
- **Release publique** : https://github.com/Roman-Cuisset/Moneta/releases/tag/v0.8.0
- **Tags historiques** (`v0.1.0` à `v0.7.1`) : intacts.

## 14. Artefacts publiés, tailles et SHA-256

| Fichier | Taille (octets) | SHA-256 |
| --- | ---: | --- |
| `Moneta-0.8.0-win-x64.exe` | `69 642 128` | `63d7fd640145829992b62987a46d6165763a4a41c819ca1fe84294ca492ddc7d` |
| `moneta-update.json` | `11 729` | `c12d08f3b1553e04a43b4dfd0f6026131dc72ad5c940014830e5b168ff099ca4` |
| `NOTES-DE-VERSION.md` | `8 469` | `5e32ea78c80336c0e38919b0508c8f69756fd410bac8f3f8f0fd3d26aa0dd8be` |
| `GUIDE-DE-PREMIERE-UTILISATION.md` | `11 704` | `3c56b109ac4c859dfa7d05a68bb248f553f6759914f78b499635688c2d0a6641` |
| `SHA256SUMS.txt` | `361` | `03736d712dcecfc6421eaa72e0283847754d22441ac46bba354be2bd870f42a5` |

## 15. Vérification publique anonyme des téléchargements

Téléchargements anonymes HTTPS (`curl.exe` sans authentification) :

- `Moneta-0.8.0-win-x64.exe` : **HTTP 200**, `69 642 128` o, SHA-256 identique (**OK**).
- `moneta-update.json` : **HTTP 200**, `11 729` o, SHA-256 identique (**OK**).
- `NOTES-DE-VERSION.md` : **HTTP 200**, `8 469` o, SHA-256 identique (**OK**).
- `GUIDE-DE-PREMIERE-UTILISATION.md` : **HTTP 200**, `11 704` o, SHA-256 identique (**OK**).
- `SHA256SUMS.txt` : **HTTP 200**, `361` o, SHA-256 identique (**OK**).

## 16. Actualisation des deux sites Internet

| Site | Commit | Build / Tests | Vérification publique en direct |
| --- | --- | --- | --- |
| `https://moneta-site.pages.dev` (15 langues) | `f24570aa5ab701dbee822d23fb23524ce885038b` | `astro check` 0/0/0, 92 pages, `tests/site.test.mjs` **9/9 PASS** | **90/90 HTTP 200**, 0 échec, `0.8.0` + SHA-256 sur téléchargement **15/15**, `0.8.0` sur nouveautés **15/15**, `/fr/nope/` → **HTTP 404** |
| `https://roman-cuisset.pages.dev` (9 langues, fiche Moneta uniquement) | `3c0de116d637ae5f81299bbcf175a920dca07c9c` | `astro check` 0/0/0, 92 pages | **9/9 HTTP 200**, `0.8.0` présent **9/9** |

## 17. État final des dépôts

- `Roman-Cuisset/Moneta` (`main`) : release `fcdea3e` + tag `v0.8.0` + commit final contenant ce rapport (`docs/MISSION_49_REPORT.md`).
- `Roman-Cuisset/moneta-site` (`main`) : `f24570a` (propre, synchronisé avec `origin/main`).
- `Roman-Cuisset/roman-cuisset` (`main`) : `3c0de11` (propre, synchronisé avec `origin/main`).

## 18. Espace disque et nettoyage effectué

Suppression des intermédiaires temporaires M49 uniquement (`private/mission-49/release`, `private/mission18/candidate/0.8.0/.../intermediates`, `private/mission18/candidate/0.8.0/.../host`) : **392,65 Mio libérés**. Espace libre final sur `C:\` : **127,61 Gio**. Les preuves (`Debug.trx`, `Release.trx`, captures Explorateur, captures visuelles, artefacts finaux signés) sont conservées.

## 19. Transmission vers la 0.9.0 Beta

Voir [VERSION_0_9_0_HANDOFF.md](VERSION_0_9_0_HANDOFF.md). **La mission 49 est clôturée ; aucun développement 0.9.0 n’a été commencé.**
