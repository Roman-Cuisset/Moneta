# Procédure durable de publication Moneta (0.9.0 Beta et versions suivantes)

> Ce document prépare la publication de **Moneta 0.9.0 Beta** (Mission 57) et des versions suivantes. Aucune publication n’est déclenchée automatiquement sur `git push` : toute mise en ligne publique requiert une autorisation explicite du mainteneur.

---

## 1. Matrice officielle des transitions de versions et canaux (`AUD-018`)

Le format de catalogue signé `moneta-update.json` reste en **`format = 1`** (strictement inchangé afin de rester 100 % compatible avec les clients `0.8.0`, `0.8.1` et `0.8.2` qui appliquent `UnmappedMemberHandling.Disallow`).

La politique de sélection repose sur `UpdateTrack` et sur l’indicateur GitHub `prerelease` (`true` = Alpha/Beta, `false` = Stable) :

| Version installée | Canal (`UpdateTrack`) | Release candidate GitHub | `prerelease` | Résultat | Motif |
|---|---|---|---|---|---|
| `0.8.2` (Alpha) | `Prerelease` *(défaut < 1.0.0)* | `v0.9.0` (Beta) | `true` | **Proposée** | Montée Alpha → Beta autorisée |
| `0.8.2` (Alpha) | `Prerelease` *(défaut < 1.0.0)* | `v1.0.0` (Stable) | `false` | **Proposée** | Montée Alpha → Stable autorisée |
| `0.9.0` (Beta) | `Prerelease` *(défaut < 1.0.0)* | `v0.9.1` (Beta) | `true` | **Proposée** | Montée Beta → Beta autorisée |
| `0.9.0` (Beta) | `Prerelease` *(défaut < 1.0.0)* | `v1.0.0` (Stable) | `false` | **Proposée** | Montée Beta → Stable autorisée (`AUD-018` corrigé) |
| `0.9.0` (Beta) | `Stable` *(choix explicite)* | `v0.9.1` (Beta) | `true` | **Ignorée** | Préversion exclue sur le canal Stable |
| `0.9.0` (Beta) | `Stable` *(choix explicite)* | `v1.0.0` (Stable) | `false` | **Proposée** | Passage Beta → Stable autorisé |
| `1.0.0` (Stable) | `Stable` *(défaut ≥ 1.0.0)* | `v1.0.1` (Stable) | `false` | **Proposée** | Correctif Stable autorisé |
| `1.0.0` (Stable) | `Stable` *(défaut ≥ 1.0.0)* | `v1.1.0` (Beta) | `true` | **Ignorée** | Préversion exclue par défaut en Stable |
| `1.0.0` (Stable) | `Prerelease` *(choix explicite)* | `v1.1.0` (Beta) | `true` | **Proposée** | Opt-in préversions explicite |
| `X.Y.Z` (toutes) | Tous | `≤ X.Y.Z` | `true/false` | **Refusée** | Rétrogradation et version identique interdites |
| `X.Y.Z` (toutes) | Tous | `draft: true` ou sans `moneta-update.json` | `true/false` | **Ignorée** | Publication incomplète |
| `X.Y.Z` (toutes) | Tous | Tag non canonique (`v0.9.0-beta`, `v0.09.0`) | `true/false` | **Ignorée** | Validation stricte `X.Y.Z` |
| `0.7.1` (Alpha) | — | `≥ 0.8.0` | `true/false` | **Mise à niveau manuelle requise** | Défaut de packaging M49B (`Moneta.UpdateHost` non autonome en 0.7.1) |

---

## 2. Signature Authenticode et avertissements Windows (`Zone.Identifier`)

- Le catalogue `moneta-update.json` est signé par **ECDSA P-256** (authentifie l’origine, la version, la taille, l’empreinte SHA-256 et les notes). **Cette signature n’est PAS une signature Authenticode Windows.**
- L’installateur `Moneta-<version>-win-x64.exe` est actuellement **`NotSigned`** (sans certificat Authenticode). Windows peut afficher *« Fichier ouvert — Avertissement de sécurité »* / SmartScreen « Éditeur inconnu ».
- **Interdictions absolues :** ne jamais supprimer `Zone.Identifier`, désactiver SmartScreen/Defender/UAC, ni contourner une invite de sécurité Windows.
- **Options futures pour Authenticode (hors périmètre Beta, aucun achat engagé) :**

| Option | Coût indicatif | Avantages | Contraintes |
|---|---|---|---|
| **SignPath Foundation** *(OSS)* | Gratuit (sous éligibilité) | Certificat Authenticode reconnu, automatisable en CI GitHub Actions | Exige dépôt public open source, build CI reproductible, approbation de la fondation |
| **Certificat OV / EV commercial** | ~100–600 €/an | Signature immédiate et contrôle complet | Coût annuel, validation d’identité, HSM / jeton cloud requis depuis CA/B Forum 2023 |
| **Azure Trusted Signing** | ~10 $/mois (abonnement) | Intégration CI fluide, pas de HSM physique | Éligibilité géographique/juridique, abonnement récurrent |

---

## 3. Séquence de publication (M57 et suivantes)

**Principe d’arrêt propre :** chaque étape doit réussir intégralement avant de passer à la suivante. En cas d’échec, **ne pas poursuivre ni publier partiellement**.

### Étape A — Préparation des sources et documentation
1. Mettre à jour les versions dans `src/Moneta.App/Moneta.App.csproj` et `src/Moneta.UpdateHost/Moneta.UpdateHost.csproj`.
2. Rédiger `docs/releases/<version>.md` : **anglais en premier (`## English`), français en second (`## Français`)**, séparés par `---` (règle M54).
3. Mettre à jour `CHANGELOG.md`, `README.md`, `README.fr.md`, `docs/GUIDE-DE-PREMIERE-UTILISATION.md`, `docs/ROADMAP.md` et `docs/FUNCTIONAL_PARITY.md`.
4. Commiter et pousser ; vérifier `git status --porcelain` **vide**.

### Étape B — Qualification complète et construction du candidat
1. Vérifier que la CI GitHub Actions (`.github/workflows/ci.yml`) est verte sur le commit cible.
2. Compiler depuis l’arbre Git **propre** (sans `-AllowDirty`) :
   ```powershell
   $compiler = & ./tools/Get-MonetaBuildTools.ps1
   $artifacts = & ./tools/Build-MonetaCandidate.ps1 -Version 0.9.0 -InnoCompiler $compiler | Select-Object -Last 1
   ```
   Vérifier la génération de `PROVENANCE.json`, `SHA256SUMS.txt`, `moneta-update.unsigned.json`, `NOTES-DE-VERSION.md`, ainsi que la présence des 21 fichiers de licences/notices et le smoke test autonome de `Moneta.UpdateHost.exe` (code `2`).
3. Signer hors-ligne avec la clé CNG de production (jamais en CI non autorisée) :
   ```powershell
   & ./tools/Sign-MonetaCandidate.ps1 -ArtifactDirectory $artifacts
   ```
4. Contrôler le candidat signé :
   ```powershell
   & ./tools/Verify-MonetaCandidate.ps1 -ArtifactDirectory $artifacts -RequireSignedCatalog -JsonOut (Join-Path $artifacts 'VERIFY.json')
   ```
5. Qualifier en environnement Windows isolé (VM autorisée par le mainteneur uniquement, via `tools/Test-MonetaWindowsQualification.ps1 -Mode VmPlan` puis exécution approuvée). **Ne jamais reconstruire l’installateur après qualification.**

### Étape C — Publication GitHub (après autorisation explicite)
1. Poser et pousser le tag annoté `v<version>` sur le commit exact enregistré dans `PROVENANCE.json`.
2. Créer la release GitHub en **brouillon**, téléverser `Moneta-<version>-win-x64.exe`, `moneta-update.json`, `SHA256SUMS.txt`, `NOTES-DE-VERSION.md`, `GUIDE-DE-PREMIERE-UTILISATION.md`.
3. Relire le brouillon, puis publier (`prerelease: true` pour Beta, `prerelease: false` pour Stable).

### Étape D — Sites web (dépôts séparés)
1. **Site officiel (`Roman-Cuisset/moneta-site`, 15 langues) :** mettre à jour version, dates, notes, liens et empreintes sans altérer le design existant ni retirer l’avertissement `0.7.1`. Valider `astro check`, `astro build`, `npm test`, pousser et vérifier le déploiement Cloudflare Pages.
2. **Site personnel (`roman-cuisset`, 9 langues) :** mettre à jour **uniquement** la fiche Moneta dans les 9 langues sans toucher aux autres projets. Valider `astro check`, `astro build`, pousser et vérifier le déploiement Cloudflare Pages.

### Étape E — Vérification post-publication
```powershell
& ./tools/Verify-MonetaRelease.ps1 `
    -Repository 'Roman-Cuisset/Moneta' `
    -Tag 'v0.9.0' `
    -ExpectedVersion '0.9.0' `
    -ExpectedCommit '<commit-sha-exact>' `
    -ExpectedSha256 '<sha256-exact>' `
    -ExpectPrerelease `
    -FullDownload `
    -OfficialSiteBaseUrl 'https://moneta-site.pages.dev' `
    -PersonalSiteBaseUrl 'https://roman-cuisset.pages.dev'
```
- **Règle d’honnêteté réseau :** une vérification HTTP `Range` (`206`) ou API digest **ne remplace jamais** un téléchargement complet (`-FullDownload`). Si le débit CDN GitHub empêche temporairement le téléchargement intégral, documenter explicitement la limite (`METADATA_AND_API_DIGEST_ONLY`), vérifier ultérieurement dès le retour d’un débit normal ou depuis un autre réseau (ex. VM / runner CI), et indiquer le niveau exact de preuve dans le rapport final.
- Vérifier via `UpdateClient` isolé (sans écrire dans `%LOCALAPPDATA%\Moneta`) :
  - `CheckAsync(0.8.2)` détecte `0.9.0` avec signature ECDSA P-256 valide.
  - `CheckAsync(0.9.0)` retourne `null` (reconnue à jour).

---

## 4. Gouvernance du format de stockage et exigence de qualification (M58 → 1.0.0+)

À compter de la consolidation du **schéma SQLite 15** en Mission 58 ([Pérennité du format et récupération](FORMAT_DURABILITY_AND_RECOVERY.md)), toute future release qui envisagerait de modifier le schéma SQLite, le conteneur `MONETASE v1`, le brouillon `MONETADR v2` ou le catalogue `format = 1` doit satisfaire **tous** les prérequis suivants avant validation du candidat :

1. **Justification documentée :** besoin métier, d’intégrité ou de sécurité démontré (aucune évolution purement esthétique ou spéculative).
2. **Évolution consolidée :** une seule migration transactionnelle par cycle, jamais plusieurs versions intermédiaires inutiles.
3. **Qualification historique sur copies intactes :** rejeu de la matrice `v1..vN-1 → vN` et des fixtures authentiques des versions publiques précédentes (notamment `0.7.0`, `0.9.0 Beta`, puis `1.0.0`), avec vérification SHA-256 des originaux avant et après qualification.
4. **Refus propre par les lecteurs antérieurs :** preuve exécutée sur le binaire figé de la version publique précédente que le nouveau schéma est refusé proprement (`UnsupportedVersion`) sans modifier un seul octet du fichier.
5. **Qualification crash-reprise :** exécution réussie de `Moneta.SecurityLab crash`, `crash-wal` et `crash-migration` en Release.
6. **Note sur `0.9.0 Beta` :** la Mission 58 prépare la `1.0.0 Stable` sur la branche `main` sans publier de nouvelle release ni modifier le tag `v0.9.0`, le catalogue public ni les deux sites web. La version publique reste **`Moneta 0.9.0 Beta`** jusqu’à la qualification RC et la publication explicite de M60.
