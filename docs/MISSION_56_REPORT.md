# MONETA — MISSION 56 : RAPPORT FINAL MISES À JOUR, CI, MIGRATIONS ET QUALIFICATION AUTOMATISÉE (Cycle 0.9.0 Beta)

- **Date :** 31 décembre 2026
- **Cycle cible :** Moneta `0.9.0 Beta` (avant-dernière mission du cycle ; **aucune publication**, **aucun tag créé/modifié**, **aucune VM touchée**)
- **Commit initial (`main`) :** `492ad99` (`Merge branch 'm55/ui-ergonomics-localization' (Mission 55 — UI, ergonomics & localization)`)
- **Branche de travail :** `m56/updates-ci-migrations-qualification`
- **Schéma SQLite / Format / Crypto :** **Schéma 14 strictement inchangé**, format **`.moneta`**, **`MONETASE v1`** (`AES-256-GCM`, `PBKDF2-HMAC-SHA-256` 1 200 000 itérations) et catalogue signé **`format = 1`** intégralement préservés
- **Verdict d'intégration sur `main` :** **GO**

---

## 1. Résumé exécutif

La Mission 56 fiabilise et automatise durablement le système de mise à jour, `Moneta.UpdateHost`, la CI GitHub Actions, la provenance des artefacts, la qualification des migrations historiques, la validation des modifications non enregistrées dans le parcours réel de fermeture pour mise à jour, et la procédure de publication pour la **0.9.0 Beta** (M57) et toutes les versions suivantes.

Principaux acquis vérifiés :

- **`AUD-018` corrigé (rétrocompatibilité `0.8.0`/`0.8.1`/`0.8.2` préservée) :** `UpdateTrack` (`Stable` / `Prerelease`) autorise désormais les versions Alpha/Beta à détecter et installer **1.0.0 Stable (`prerelease: false`)**, tout en refusant strictement les rétrogradations, brouillons, tags non canoniques et catalogues incompatibles, sans ajouter aucun champ JSON non mappé dans `moneta-update.json` `format = 1`.
- **Résilience de `UpdateClient` et `UpdateStage` :** retry HTTP transitoire borné (1 tentative sur `HttpRequestException`, `502`/`503`/`504`), contrôle d'espace disque préalable (`taille + 32 Mio` de marge), nettoyage des stages incomplets, garde `ReparsePoint` sur `StagingRoot` et `stage.Directory`, et balayage `UpdateStage.SweepStale` au démarrage (conservation des stages récents, actifs `--update-result` et dossiers non-GUID).
- **`AUD-033` corrigé (`Moneta.UpdateHost`) :** paramètres extraits et testables (`UpdateHostSupport`), ajout de `/SUPPRESSMSGBOXES` et `/LOG=<stage.InstallerLog>`, attente bornée de l'installateur (10 min au lieu de `WaitForExit()` infini), contrôle `ReparsePoint`, lecture seule diagnostique de `ZoneId` (sans jamais supprimer l'ADS), et diagnostics non sensibles bornés à 256 octets (`hp`, `pp`, `s`, `ms`, `m`, `z`, `ip`, `ie`, `ic`, `w`).
- **Modifications non enregistrées dans le parcours complet de mise à jour :** **7 nouveaux tests WPF STA (`Mission56WpfTests`)** exercent `MainWindow.OnClosing` avec `_pendingUpdate` → `ConfirmReplacement` → `SaveAsync` → `StartUpdateHost` → `_workspace.Dispose` → `AuthorizeUpdate` (Annuler / Ne pas enregistrer / Enregistrer, dossier ordinaire, dossier protégé, pièce jointe en attente, `QuickEntry` non validé, échec d'enregistrement simulé par trigger SQLite, garde `_busy`).
- **`AUD-010` corrigé (migrations historiques) :** le faux test `MigrationV10ToV11PreservesAllDataAndCreatesPlanningTables` a été remplacé par une vraie migration **v10 → v14** via `MonetaBackup.Migrate`, complétée par une **matrice paramétrée v1..v13 → v14**, une **migration protégée synthétique v12 → v14** et le **refus propre des schémas futurs (v15, v99)**.
- **`AUD-035` traité (CI, provenance, outils durables) :** nouveau workflow `.github/workflows/ci.yml` (`push`/`pull_request`, cache NuGet, `concurrency`, audit vulnérabilités, tests séquentiels `Moneta.Tests` puis `Moneta.WpfTests`, smoke test autonome `Moneta.UpdateHost.exe`), amélioration de `prepare-candidate.yml`, épinglage SHA-256 d'Inno Setup 6.7.4 (`a549929319f9120716677c685535ca4671e4b937b5fdc87e2585f32d8eb30e8c`), exigence d'arbre Git propre + `PROVENANCE.json` + **21 fichiers de licences/notices** dans `Build-MonetaCandidate.ps1`, et création de `Verify-MonetaCandidate.ps1`, `Test-MonetaWindowsQualification.ps1`, `Verify-MonetaRelease.ps1` et `docs/RELEASE_PROCEDURE.md`.
- **Défaut réel CI intercepté et corrigé en qualification :** lors de la vérification réelle des commandes de `ci.yml`, `dotnet publish src/Moneta.UpdateHost -r win-x64 --no-restore` échouait (`NETSDK1047`) ; le `--no-restore` a été retiré. De plus, l'exécution séquentielle de `Moneta.Tests` puis `Moneta.WpfTests` évite un timeout STA transitoire observé sous forte charge CPU parallèle (`Mission54WpfTests.UpdateWindow_Long082Notes`).
- **Qualification finale complète :** **`1 130 / 1 130`** tests réussis en **Debug** et **`1 130 / 1 130`** en **Release** (**+44** tests vs M55 : `1 094` `Moneta.Tests` + `36` `Moneta.WpfTests`), **0 erreur**, **0 avertissement**, **0 dépendance NuGet vulnérable**, **15 langues × 3 164 clés**, `Moneta.UpdateHost.exe` autonome **13 177 386 octets** (exit code `2` en dossier vide), `Moneta.SecurityLab` **`crash` 7/7 + `crash-wal` OK**.

---

## 2. Constats de l'audit M50 traités

| Réf. | Domaine | Statut M56 | Synthèse |
|---|---|---|---|
| **`AUD-010`** | Faux test `v10 → v11` et couverture `UpdateHost` | **Traité** | Faux test réparé (`Mission40RulesTests`), matrice v1..v13 → v14 + v12 protégé + refus v15/v99, tests unitaires `UpdateHostSupport`, tests WPF `Mission56WpfTests` sur le parcours complet de mise à jour. |
| **`AUD-018`** | `UpdateClient` bloquant `1.0.0 Stable` | **Traité** | `UpdateTrack` (`Stable`/`Prerelease`), `DefaultTrackFor(installed)`, détection `0.8.2/0.9.0 → 1.0.0` (`prerelease: false`), matrice documentée et testée, compatibilité `format = 1` intacte. |
| **`AUD-033`** | Résiduels `Moneta.UpdateHost` / `UpdateStage` | **Traité** | `/SUPPRESSMSGBOXES`, `/LOG=...`, attente installateur bornée (10 min), garde `ReparsePoint`, balayage `SweepStale`, diagnostics non sensibles `BuildDiagnostics`, lecture seule `ReadZoneId`. |
| **`AUD-035`** | Provenance, SHA-256 Inno, notices & CI `push`/`PR` | **Traité (socle Beta)** | Workflow `ci.yml`, `global.json` aligné, SHA-256 Inno épinglé, arbre Git propre exigé + `PROVENANCE.json`, 21 notices obligatoires, `Verify-MonetaCandidate.ps1`. *(Installateur Inno Setup multilingue et lockfiles restent prévus en M59.)* |

---

## 3. Matrice des transitions de versions et canaux (`AUD-018`)

La matrice complète est documentée dans [RELEASE_PROCEDURE.md](RELEASE_PROCEDURE.md#1-matrice-officielle-des-transitions-de-versions-et-canaux-aud-018) et vérifiée par **13 combinaisons `[DataRow]`** dans `Mission56UpdatesAndMigrationsTests.ChannelTransitionMatrix_MatchesDocumentedPolicy` :

- **Par défaut avant `1.0.0` (`UpdateTrack.Prerelease`) :** accepte les préversions (`prerelease: true`) **et** les versions stables (`prerelease: false`). `0.8.2 → 0.9.0`, `0.8.2 → 1.0.0` et `0.9.0 → 1.0.0` sont toutes proposées.
- **Par défaut à partir de `1.0.0` (`UpdateTrack.Stable`) :** n'accepte que les versions stables (`prerelease: false`) ; un opt-in explicite vers `UpdateTrack.Prerelease` permet de suivre les préversions.
- **Refus systématiques :** rétrogradations (`<= current`), brouillons (`draft: true`), catalogues absents/non `uploaded`, tags non canoniques (`v0.09.0`, `v0.9.0-beta`), signatures ECDSA P-256 invalides, altérations de payload/installateur.
- **Rétrocompatibilité `0.8.0` / `0.8.1` / `0.8.2` :** `moneta-update.json` conserve strictement `format = 1` et les **7 propriétés exactes** (`format`, `version`, `architecture`, `installer`, `size`, `sha256`, `releaseNotes`) vérifiées par test contre `UnmappedMemberHandling.Disallow`.

---

## 4. Améliorations `Moneta.UpdateHost` et gestion des diagnostics Windows (`AUD-033`)

- **Fichiers modifiés/créés :** `src/Moneta.UpdateHost/UpdateHostSupport.cs`, `src/Moneta.UpdateHost/Program.cs`, `src/Moneta.UpdateHost/Moneta.UpdateHost.csproj` (`<InternalsVisibleTo Include="Moneta.Tests" />`), `src/Moneta.Updates/UpdateStage.cs`, `src/Moneta.Updates/UpdateClient.cs`, `src/Moneta.App/MainWindow.Updates.cs`.
- **Exécutable autonome vérifié :** `Moneta.UpdateHost.exe` publié en single-file trimmed `win-x64` (**`13 177 386` octets**, 0 fichier annexe `Moneta.UpdateHost.*`, code de sortie **`2`** depuis un dossier temporaire vide).
- **Attente bornée & arrêt sûr :** délai parent 120 s, délai installateur **10 minutes** (jamais d'attente infinie). En cas de timeout ou de code de sortie non nul, `UpdateHost` écrit un diagnostic compact non sensible dans `detail` (`<= 256` caractères : `reason;hp=<hostPid>;pp=<parentPid>;s=<sessionId>;ms=<elapsed>;m=<SROL>;z=<zoneId>;ip=<instPid>;ie=<0|1>;ic=<code>|w=<0|1>`), tente de relancer `Moneta.App.exe --update-result <id>` et ne laisse pas l'utilisateur sans diagnostic.
- **Journal Inno Setup :** `/LOG=<stage.InstallerLog>` ajouté à côté de `/SP-`, `/SILENT`, `/NORESTART`, `/SUPPRESSMSGBOXES`, `/RESTARTEXITCODE=3010`, nettoyé automatiquement par `stage.Clean()`.
- **Limitations Authenticode & `Zone.Identifier` :**
  - Le catalogue signé **ECDSA P-256** n'est **pas** une signature **Authenticode**.
  - L'installateur reste **`NotSigned`** (avertissement Windows *« Fichier ouvert — Avertissement de sécurité »* / éditeur inconnu possible).
  - La cause exacte du blocage observé en M53 en Session 0 avec `ZoneId=3` n'est toujours pas attribuée définitivement à SmartScreen faute d'événement Windows dédié.
  - **Aucune protection Windows n'a été contournée** (`Zone.Identifier` lu uniquement en lecture seule pour diagnostic, jamais supprimé ; SmartScreen/Defender/UAC intacts).
  - Les options futures d'Authenticode (SignPath Foundation gratuit OSS, certificat OV/EV commercial, Azure Trusted Signing) sont résumées sans engagement ni dépense dans [RELEASE_PROCEDURE.md](RELEASE_PROCEDURE.md#2-signature-authenticode-et-avertissements-windows-zoneidentifier).

---

## 5. Qualification des modifications non enregistrées dans le parcours de mise à jour

**Distinction explicite du niveau de validation :**

- **Testé de manière automatisée en M56 (`tests/Moneta.WpfTests/Mission56WpfTests.cs`, 7 tests WPF STA) :** exécution réelle de `MainWindow.OnClosing` avec `_pendingUpdate` renseigné, passant par `ConfirmReplacement()`, `SaveAsync()`, `RunIo(_workspace.Dispose)`, `StartUpdateHostAsync` et `AuthorizeUpdate` (à l'aide de coutures `internal` légères pour injecter le choix utilisateur et observer les appels helper/autorisation sans serveur HTTP externe ni blocage modal) :
  1. Dossier ordinaire + **Annuler** : Moneta reste ouverte, helper non lancé, mise à jour non autorisée, stage nettoyé, brouillon intact.
  2. Dossier ordinaire + **Ne pas enregistrer** : fermeture, helper lancé et autorisé, modification non enregistrée non persistée sur disque.
  3. Dossier ordinaire avec **pièce jointe en attente** + **Enregistrer** : écriture et pièce jointe persistées **avant** le lancement du helper et l'autorisation.
  4. Dossier **protégé** + **Enregistrer** : écriture chiffrée persistée et vérifiée à la réouverture avant autorisation.
  5. **Échec d'enregistrement** (trigger SQLite externe simulé) + **Enregistrer** : erreur signalée, fermeture bloquée, helper non lancé, modification conservée en mémoire.
  6. Opération occupée (`_busy == true`) : refus de démarrer un parcours concurrent de mise à jour.
  7. **`QuickEntry` non validé** (`EntryAmount`) refusé : fermeture bloquée, helper non lancé, stage nettoyé.
- **Non re-testé dans cette mission :** dialogue graphique réel déclenché de bout en bout par un serveur HTTP Lab local dans une VM Hyper-V (aucune VM démarrée sans autorisation explicite pour la M56).

---

## 6. Résultats des migrations et inventaire des fixtures historiques (`AUD-010`)

**Transparence impérative sur l'origine des fixtures :** le dépôt ne contient **aucun** fichier `.moneta` binaire produit historiquement par d'anciens exécutables publiés (`0.1.0`..`0.8.1`). Les tests de migration ci-dessous utilisent exclusivement des **bases SQLite synthétiques reconstruites via `MonetaFile.SchemaSql(version)`** (`BackupRestoreTests.BuildLegacy`), et ne sont **pas** présentés comme des artefacts produits par des binaires historiques archivés.

| Scénario testé | Nature de la fixture | Résultat |
|---|---|---|
| `v1` à `v13` → `v14` (13 cas paramétrés) | Synthétique (`SchemaSql(v1..v13)`) | **13/13 réussis** — `MigrationRequired` à l'ouverture directe, migration via `MonetaBackup.Migrate`, intégrité SQLite, soldes et comptes conservés, source intacte bit à bit, sauvegarde préalable créée |
| `v10 → v14` (`Mission40RulesTests` réparé) | Synthétique (`SchemaSql(10)`) | **Réussi** — vérifie la création réelle des tables `BudgetDefinitions`, `CategoryRules`, `Loans`, solde `734,56 EUR`, source inchangée |
| `v12 protégé → v14` (`MONETASE v1`) | Synthétique (`SchemaSql(12)` scellé `MONETASE v1`) | **Réussi** — `MigrateProtectedCopy`, solde `760 EUR`, source intacte bit à bit, en-tête `MONETASE v1` préservé |
| Schémas futurs inconnus (`v15`, `v99`) | Synthétique | **2/2 refusés proprement** (`DocumentError.UnsupportedVersion`) |
| Formules Extra historiques `/3`, `/0` (M53 `AUD-042`) | Synthétique | **Préservé** (suite `Mission53QualificationTests` verte) |

---

## 7. Audit et améliorations CI, provenance et outillage

### 7.1 Étapes désormais automatisées vs intervention humaine

| Étape | Statut avant M56 | Statut après M56 |
|---|---|---|
| Build, tests unitaires, tests WPF & audit NuGet sur `push`/`PR` | Manuel uniquement (`workflow_dispatch`) | **Automatisé** (`.github/workflows/ci.yml`, cache NuGet, `concurrency`, tests séquentiels) |
| Contrôle syntaxique des scripts `tools/*.ps1` | Absent | **Automatisé** (CI + `Test-MonetaWindowsQualification.ps1 -Mode SelfTest`) |
| Smoke test autonome `Moneta.UpdateHost.exe` en CI | Seulement dans `Build-MonetaCandidate.ps1` | **Automatisé** dans `ci.yml` + `Build-MonetaCandidate.ps1` + `Verify-MonetaCandidate.ps1` |
| SHA-256 d'Inno Setup 6.7.4 | Authenticode seul | **Épinglé + Authenticode** (`Get-MonetaBuildTools.ps1`) |
| Arbre Git propre & manifeste `PROVENANCE.json` | Autorisait arbre sale | **Bloquant par défaut** (`-AllowDirty` labo uniquement) + `PROVENANCE.json` |
| Vérification des licences/notices | 12/21 vérifiées | **21/21 vérifiées** |
| Vérification signature/altération/hashes candidat | Inline dans scripts ad hoc | **Automatisé** (`tools/Verify-MonetaCandidate.ps1`) |
| Vérification post-publication GitHub + 2 sites | Scripts ponctuels M53 | **Outillé** (`tools/Verify-MonetaRelease.ps1`) |
| Qualification Windows VM isolée | Scripts jetables M49B/M53 | **Harnais réutilisable** (`tools/Test-MonetaWindowsQualification.ps1` : `SelfTest`, `Local`, `VmPlan`, garde `RFW-Windows-Test`, JSON structuré, mode reprise, `settings.json` schéma 8 valide) |
| Signature CNG hors-ligne de production | Manuelle | **Reste humaine/hors-ligne** (clé privée jamais en CI) |
| Test interactif Session 1 + `ZoneId=3` / UAC | Manuel en VM | **Reste humain** (regroupé en une seule session autorisée) |
| Publication GitHub & déploiement des 2 sites | Manuel après autorisation | **Reste explicitement autorisé** (aucune auto-publication sur push) |

---

## 8. Résultats de la qualification finale M56

| Contrôle | Résultat |
|---|---|
| `dotnet build Moneta.slnx -c Debug --no-restore -m:1 -nr:false` | **0 erreur, 0 avertissement** (`1 m 22 s`) |
| `dotnet test Moneta.slnx -c Debug --no-build --no-restore` | **`1 130 / 1 130` réussis** (`1 094` `Moneta.Tests` + `36` `Moneta.WpfTests`, 0 échec, 0 ignoré) |
| `dotnet build Moneta.slnx -c Release --no-restore -m:1 -nr:false` | **0 erreur, 0 avertissement** (`35 s`) |
| `dotnet test tests/Moneta.Tests -c Release` | **`1 094 / 1 094` réussis** (`5 m 37 s`, 0 échec, 0 ignoré) |
| `dotnet test tests/Moneta.WpfTests -c Release` (séquentiel) | **`36 / 36` réussis** (`52 s`, 0 échec, 0 ignoré) |
| Audit NuGet (`--vulnerable --include-transitive`) | **0 dépendance vulnérable** sur les **12/12 projets** |
| Publication autonome `Moneta.UpdateHost.exe` (`win-x64`, trimmed single-file) | **`13 177 386` octets**, 0 fichier annexe, smoke test exit code **`2`** |
| `Moneta.SecurityLab crash` (7 processus isolés) | **7 / 7 réussis** |
| `Moneta.SecurityLab crash-wal` | **Réussi** |
| `tools/Get-MonetaBuildTools.ps1` (cache vérifié) | **Réussi** (SHA-256 + Authenticode `Pyrsys B.V.`) |
| `tools/Test-MonetaWindowsQualification.ps1 -Mode SelfTest` | **5 / 5 étapes réussies** (`VmTouched=False`) |
| Parité des ressources de localisation | **15 / 15 `.resx` × 3 164 clés** (`47 460` chaînes) |
| Schéma SQLite / Format / Crypto | **Schéma 14**, **`MONETASE v1`**, **`format = 1`** inchangés |

*Note sur la mesure Release initiale parallèle :* lors de l'exécution simultanée de `Moneta.Tests` et `Moneta.WpfTests` via `dotnet test Moneta.slnx -c Release`, `Mission54WpfTests.UpdateWindow_Long082Notes_ScrollsAtNativeWheelStepAndAvoidsBlockUiContainers` avait dépassé son timeout STA de 15 s sous forte contention CPU ; exécutée séquentiellement (comme configuré désormais dans `ci.yml` et `prepare-candidate.yml`), la suite complète `Moneta.WpfTests` passe **36 / 36** en `52 s`.

---

## 9. Scénarios réellement testés vs non testés

- **Réellement testés :** transitions Alpha/Beta/Stable (`UpdateTrack`), compatibilité `format = 1`, retry HTTP `503`/`502`, refus manque d'espace disque, téléchargement tronqué + nettoyage + reprise, `SweepStale`, `UpdateHostSupport` (args, `/SUPPRESSMSGBOXES`, `/LOG`, diagnostics, `ReadZoneId` lecture seule), publication autonome `Moneta.UpdateHost.exe` (code `2`), parcours WPF complet `MainWindow.OnClosing` avec `_pendingUpdate` (7 cas), migrations synthétiques v1..v13 → v14 + v12 protégé + refus v15/v99, `SecurityLab` (`crash` 7/7 + `crash-wal`), CI syntaxe/self-test, audit NuGet, 15 langues, `M54`/`M55` non-régression (inclus dans les 1 130 tests).
- **Non testés dans cette mission :** qualification en VM Hyper-V (`MCW-Win11-x64-Lab` non démarrée faute d'autorisation spécifique M56 ; `RFW-Windows-Test` strictement intacte), téléchargement CDN GitHub d'une release réelle (aucune release publiée en M56), exécution de véritables fichiers binaires créés par d'anciens exécutables `0.1.0`..`0.8.1` (non archivés dans le dépôt).

---

## 10. Liste des commits (`m56/updates-ci-migrations-qualification`)

| Commit | Objet |
|---|---|
| `2aba17a` | `fix(updates): support Stable track transitions, retries, disk check and stale stage sweep (AUD-018)` |
| `28d674c` | `fix(updatehost): add bounded installer wait, Inno log, reparse guard and diagnostics (AUD-033)` |
| `fd70984` | `ci(provenance): add CI workflow, pin Inno hash, enforce clean builds and add qualification tools (AUD-035)` |
| `9d72717` | `test(m56): repair v10 migration test and add v1-v13 matrix, UpdateHost and WPF update-close tests (AUD-010)` |
| *(commit suivant)* | `fix(ci): restore win-x64 for UpdateHost publish and run test suites sequentially` |
| *(commit final)* | `docs(m56): add Mission 56 consolidated report and update roadmap` |

---

## 11. Risques résiduels

- **Installateur non signé Authenticode (`NotSigned`)** et blocage Session 0 + `ZoneId=3` non définitivement attribué à SmartScreen.
- **Fixtures historiques binaires authentiques** non disponibles dans le dépôt (couvertes par reconstruction SQLite synthétique `SchemaSql(v1..v13)`).
- **Qualification VM réelle `0.8.2 → 0.9.0`** réservée à la **M57** avec autorisation explicite du mainteneur.
- **Travaux reportés (hors M56) :** installateur Inno Setup multilingue, `packages.lock.json`, relecture native des 13 langues restantes (M59), schéma 15 et migration atomique sur place (M58).

---

## 12. Verdict final

**GO.**

La chaîne de mise à jour, `Moneta.UpdateHost`, la CI GitHub Actions, la provenance des artefacts, la matrice de migrations et le harnais de qualification Windows sont durcis, documentés, testés (**1 130 / 1 130** en Debug et Release, **0 erreur**, **0 avertissement**, **0 vulnérabilité NuGet**, **15 langues × 3 164 clés**, `SecurityLab` vert) et prêts pour la **Mission 57** (gel, qualification VM et publication de **Moneta 0.9.0 Beta**). Aucune release n'a été publiée, aucun site modifié, aucune VM démarrée.
