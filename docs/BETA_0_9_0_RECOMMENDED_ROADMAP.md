# MONETA — Feuille de route recommandée vers la Beta 0.9.0 et la 1.0.0 Stable

**Date :** 27 décembre 2026  
**Statut :** Proposition issue de l’[audit indépendant Mission 50](MISSION_50_AUDIT_REPORT.md) — soumise à arbitrage avant toute modification de la [ROADMAP.md](ROADMAP.md) officielle.  
**Principe directeur :** la fiabilité, l’intégrité des données financières, la sécurité et la récupération après incident priment strictement sur l’ajout de fonctionnalités.

---

## 1. Objectifs de Moneta 0.9.0 Beta

Faire passer Moneta d’une Alpha riche en fonctionnalités à une **Beta crédible, utilisable au quotidien par des utilisateurs externes** (avec précautions usuelles d’une préversion), reposant sur cinq engagements mesurables :

1. **Zéro perte silencieuse et zéro blocage d’enregistrement (`Ctrl+S`)** sur les opérations quotidiennes (pièces jointes, `Enregistrer sous`, comptes, virements, budgets personnalisés, règles de catégorisation, verrouillage/déverrouillage).
2. **Justesse financière vérifiée** sur les budgets, prévisions de trésorerie, emprunts, taux historiques (tous fuseaux horaires) et devises à 0/2/3 décimales.
3. **Sécurité et confidentialité sans faille de contournement UI** : verrouillage réel et non blocable, zéro fuite en clair de dossier protégé dans `settings.json`, avertissement de divulgation systématique à l’export/impression.
4. **Fluidité quotidienne soutenable** : fin du gel UI de 60 s sur sauvegardes protégées, `Save` ordinaire et protégé nettement accéléré, pic mémoire protégé ramené sous contrôle pour les postes à 8 Gio de RAM.
5. **Confiance et qualité perçue** : interface anglaise professionnelle (zéro traduction cassée), menus propres sans sections mortes, import bancaire tolérant aux exports réels, client de mise à jour prêt pour `1.0.0 Stable`, et chaîne de build/test couvrant réellement WPF, `UpdateHost` et les migrations historiques.

---

## 2. Définition objective des jalons (critères de sortie)

### 2.1 Ce qui BLOQUE la déclaration `0.9.0 Beta` (GO / NO-GO strict)

| Domaine | Critère objectif vérifiable | Réf. Audit |
|---|---|---|
| **Intégrité données & sauvegarde** | 0 perte silencieuse (`SaveAs` + PJ, `RestoreModalDrafts`) ; `DeleteEmptyAccount` (tout index), `ApplyRuleBatch`, budgets `Custom` (tout jour), suppression/déplacement avec PJ et suppression comptes liés prêts/portefeuilles passent `Ctrl+S` ou sont proprement bloqués avant mutation. | `AUD-001`, `AUD-002`, `AUD-005`, `AUD-006`, `AUD-007`, `AUD-011`, `AUD-023` |
| **Stabilité & concurrence** | 0 deadlock AB-BA (`_stateSync` / `ProtectedSession.sync`), 0 crash cross-thread (`AccountTotalsView`), 0 race `CheckInactivity`/`_pendingAttachments`, 0 crash `RatesWindow`/`ReportsWindow`. | `AUD-003`, `AUD-004`, `AUD-029`, `AUD-031` |
| **Exactitude financière** | Remboursement anticipé déduit en projection de trésorerie ; `EvaluateAnnual`, `Evaluate` (devise/portée), `IncomeTarget`, taux FX prévisionnel non arrondi, simulateur crédit (`ReduceTerm` + fins de mois), `ValidateDate` (UTC±14), parseurs FX pré-introduction et saisie `MoneyInput` 3 décimales corrigés et testés. | `AUD-008`, `AUD-012`, `AUD-013`, `AUD-014`, `AUD-019`, `AUD-020`, `AUD-022`, `AUD-027`, `AUD-030` |
| **Sécurité & confidentialité** | Verrouillage forcé récursif de toutes les fenêtres enfants (y compris `NotesWindow` dirty et petites-filles) ; 0 écriture `settings.json` de profils bancaires ou `DocumentId` pour dossiers protégés ; avertissement de divulgation actif sur 100 % des exports/PDF/impressions/preuves FX ; numérotation de chèques fonctionnelle en mode protégé. | `AUD-015`, `AUD-016`, `AUD-017`, `AUD-024`, `AUD-034`, `AUD-036` |
| **Performances quotidiennes** | Contrôle `Daily` no-op protégé (10 versions × ~17 Mio) < 100 ms sans bloquer l’UI ; pic RAM delta `SaveProtected` ramené de `6,34×` à **≤ 3,0×** ; `Open`/`Save` ordinaire 50k lignes + 16 Mio PJ divisé par ≥ 3 (`TransactionCatalog` + suppression double validation) ; `SearchOperations` protégé < 150 ms. | `AUD-009`, `AUD-021`, `AUD-032` |
| **UI, import & localisation** | `F10` fonctionnel ; `ListBox` thème sombre lisibles ; seuils budgétaires avec virgule décimale corrects ; exports rapports CSV/XLSX conservant les sous-catégories ; import bancaire OFX/CSV/QIF tolérant balises vides/débits négatifs/milliers ; `L.cs` (`CurrentCulture`/`CurrentUICulture`) et `FormatBytes` corrigés ; `Strings.en-US.resx` relu et débarrassé de tous les contresens ; suppression des chaînes françaises en dur ; menus morts nettoyés ; `--profile-dir` disponible. | `AUD-025`, `AUD-026`, `AUD-028`, `AUD-037`, `AUD-038`, `AUD-039`, `AUD-043`, `AUD-044`, `AUD-048`, `AUD-052` |
| **Mises à jour & provenance** | `UpdateClient` accepte les releases stables (`prerelease: false`) ; résiduels M49B (`UpdateHost`) durcis ; `Build-MonetaCandidate.ps1` impose un arbre Git propre + `PROVENANCE.json` ; SHA-256 Inno Setup épinglé ; `<VersionPrefix>` synchronisé ; CI `push`/`PR` active. | `AUD-018`, `AUD-033`, `AUD-035` |
| **Qualification & tests** | Suite `dotnet test` (Debug + Release) à 100 % incluant : vraie migration v10/v11→v14, tests `UpdateHost`, tests `BackupLibrary.RunProtected`, et premier socle de tests WPF STA automatisés ; 0 vulnérabilité NuGet ; qualification VM réelle de mise à niveau `0.8.1 → 0.9.0` (hors portée M50, à faire au jalon de publication). | `AUD-010`, `AUD-054` |

### 2.2 Ce qui est INDISPENSABLE avant la `1.0.0 Stable` (cycle `0.9.x Beta`)

1. **Contrat de durabilité du format `.moneta` (schéma gelé 1.0.0)** :
   - Inventaire et consolidation unique de toutes les évolutions de schéma retenues (ex. schéma **15** unique pour toute la 1.0.0 : index `Attachments(transaction_id)`, métadonnées éventuelles de taux déclaré exact / compte exclu du patrimoine / catalogue taux manuels si retenu).
   - **Migration atomique transparente au chemin d’origine** (ordinaire et protégé) avec fichier journal d’intention, récupération déterministe après coupure et **sauvegarde préalable vérifiée conservée ≥ 30 jours** et jusqu’à disponibilité d’une sauvegarde indépendante vérifiée au nouveau format (`AUD-021`).
   - **Continuité d’historique des sauvegardes protégées** après changement de mot de passe, migration et restauration (`BackupFamilyId` stable indépendant du sel PBKDF2).
   - Matrice complète de migration qualifiée depuis toutes les versions publiques représentatives (`v0.4.0`..`v0.9.x` → `1.0.0`) avec injection de pannes à chaque étape `UpgradeVk`.
2. **Qualité produit internationale et accessibilité** :
   - Installateur Inno Setup multilingue (au moins les principales langues des 15 supportées).
   - Relecture linguistique native des 13 langues restantes (au-delà de FR/EN/DE) et suppression des indices de date codés en dur `(jj/mm/aaaa)`.
   - Qualification clavier complète (`Tab`/`Maj+Tab`), lecteur d’écran (Narrateur/NVDA), multi-DPI physique (100/125/150/200 %), impression physique, et poste physique/VM **8 Gio RAM** avec gros dossier protégé (≥ 150–256 Mio) + coupure brutale VM + `Win+L`/veille physique.
3. **Robustesse et cohérence avancée** :
   - Réimportation possible d’une opération bancaire supprimée par erreur (`AUD-050`), correction collision de casse BankPerfect V5 (`AUD-050`), mode confidentialité FX stricte sur dossiers protégés (`AUD-047`), cohérence investissements (`CostMethod` verrouillé, `LatestCurrencyBreakdown`, reverse splits inter-lots, `AUD-040`).
   - Attestations de provenance CI (`actions/attest-build-provenance`), `packages.lock.json`, documentation entièrement alignée (`ARCHITECTURE`, `FILE_FORMATS`, `FUNCTIONAL_PARITY`, `THREAT_MODEL`).

### 2.3 Ce qui peut être amélioré APRÈS la publication `1.0.0` (1.1.x+)

- **Évolution cryptographique `MONETASE v2` avec Argon2id (RFC 9106)** (uniquement avec bibliothèque maintenue et `version = 2` dans l’en-tête, lecture permanente de `v1`).
- **Stockage chiffré paginé / par blocs AES-GCM** (au-delà de 256 Mio) uniquement si le besoin réel des utilisateurs Beta/1.0.0 le démontre (toujours sans adopter SQLCipher sauf justification nouvelle).
- **Indicateurs financiers avancés** : TWR, XIRR, modèles de graphiques chiffrés/investissements.
- **Filtres booléens `OR`/`NOT` et filtres en en-tête de registre**.
- **Brouillons persistés chiffrés sur disque** (survie à une coupure secteur brutale).
- **Import BankPerfect V5 `Extra` et modèles `whoN`** (dès disponibilité de fixtures natives attestées).
- **Signature Authenticode gratuite open-source** (ex. candidature SignPath Foundation une fois le build CI reproductible en place).

### 2.4 Évolutions futures / hors périmètre (confirmé)

- Applications mobiles (iOS/Android), synchronisation cloud, agrégation/connexion bancaire automatique (Open Banking / PSD2), portages macOS/Linux, moteur de plugins tiers exécutables, sauvegarde FTP/e-mail non chiffrée.

---

## 3. Arbitrage synthétique des propositions de fonctionnalités

| Statut | Éléments |
|---|---|
| **Retenus pour `0.9.0 Beta`** | Toutes les corrections bloquantes (`AUD-001` à `AUD-039`, `AUD-043`, `AUD-044`, `AUD-048`, `AUD-052`) · Relecture complète `en-US` + correctifs FR/DE/CJK · Optimisation stockage (`Save`/`Open`/polling backup/pic RAM ≤ 3×) · Tolérance import CSV/QIF/OFX réel · Nettoyage menus morts · `--profile-dir` · `UpdateClient` prêt pour `1.0.0 Stable` + build CI propre. |
| **Reportés à `0.9.x` (pré-`1.0.0`)** | Migration atomique sur place + rétention 30 j + continuité famille backup protégée · Consolidation unique schéma **15** (incluant éventuellement taux déclaré exact / catalogue taux manuels et option simple « Exclure du patrimoine » à la place des comptes virtuels BP) · Bouton simple « Masquer les rapprochées (R) » · Installateur Inno Setup multilingue · Relecture native des 12 autres langues · Qualification matérielle/VM 8 Gio/lecteur d’écran/multi-DPI. |
| **Reportés en post-`1.0.0`** | TWR / XIRR · Filtres booléens `OR`/`NOT` & filtres d’en-tête · Modèles de graphiques pour dossiers protégés & investissements · Persistance disque des brouillons `MONETADR` · `MONETASE v2` (Argon2id) · Import V5 `Extra`/`whoN` (conditionné à fixtures). |
| **Abandonnés ou repensés** | **SQLCipher** (abandonné : coût/risque disproportionné face à l’optimisation de `MONETASE v1`) · **Comptes virtuels BankPerfect stricts** (repensés en simple indicateur Moneta « Exclure du patrimoine ») · **Masquage historique opaque BankPerfect** (repensé en filtre explicite « Masquer les rapprochées ») · **Menus vides `Plugins` et `Internet`** (retirés de la barre principale). |

---

## 4. Ordre des travaux et dépendances

```mermaid
flowchart TD
    M51["M51 : Integrite stockage, concurrence & securite UI"] --> M52["M52 : Exactitude financiere, budgets, prets, FX & imports"]
    M51 --> M54["M54 : Performances stockage & reduction pic RAM protege"]
    M52 --> M53["M53 : Finition UI/UX, DPI, menus propres & localisation EN/FR/DE"]
    M51 --> M55["M55 : Mise a jour 1.0.0, provenance CI & profil isole"]
    M53 --> M56["M56 : Socle de tests WPF STA, migrations v10/v11 & UpdateHost"]
    M54 --> M56
    M55 --> M56
    M56 --> M57["M57 : Qualification finale & publication 0.9.0 Beta"]
    M57 --> M58["M58 : Contrat 1.0.0 - Migration sur place, retention 30j & schema 15"]
    M58 --> M59["M59 : I18n complete, installateur multilingue & a11y/materiel"]
    M59 --> M60["M60 : Qualification RC & publication 1.0.0 Stable"]
```

**Pourquoi cet ordre est optimal :**
1. **M51 d’abord** : on répare immédiatement les pertes de données, crashs, deadlocks et failles de verrouillage/divulgation. Sans base saine de concurrence et d’intégrité, toute autre mission risque de bâtir sur du sable.
2. **M52, M54 et M55 peuvent ensuite avancer séquentiellement ou avec faible couplage** : M52 nettoie toute la logique métier/financière (`Moneta.Core` + imports/exports), M54 attaque les goulots d’étranglement SQLite/RAM (mesurés en `BENCH-1..4`), M55 verrouille le canal de mise à jour (`1.0.0 Stable`), la provenance CI et `--profile-dir`.
3. **M53 (UI/i18n)** passe après M52 afin que les messages d’erreur, les libellés de budgets/prêts et le formatage régional reflètent les comportements financiers corrigés.
4. **M56 (Tests)** consolide l’ensemble avec de vrais tests WPF STA (s’appuyant sur `--profile-dir` de M55), de vraies fixtures v10/v11 et une suite `UpdateHost` automatisée, juste avant le gel et la qualification VM **M57 (Publication 0.9.0 Beta)**.
5. **M58–M60** déploient ensuite sereinement le chantier lourd du contrat permanent 1.0.0 (migration sur place + schéma 15 unique) et les qualifications matérielles/linguistiques complètes sur une Beta déjà stable et utilisée.

---

## 5. Plan de missions détaillé (M51 à M60)

### Phase A — Préparation et publication de **Moneta 0.9.0 Beta** (7 missions)

| Mission | Intitulé & Objectif | IDs Audit couverts | Complexité | Modèle & effort suggérés | Critère de sortie |
|---|---|---|---|---|---|
| **M51** | **Intégrité critique, concurrence & étanchéité sécurité UI**<br>Supprimer toutes les pertes silencieuses, deadlocks, crashs cross-thread et contournements de verrouillage/divulgation. | `AUD-001`, `AUD-002`, `AUD-003`, `AUD-004`, `AUD-005`, `AUD-006`, `AUD-011`, `AUD-015`, `AUD-016`, `AUD-017`, `AUD-023`, `AUD-024`, `AUD-031`, `AUD-034`, `AUD-036`, `AUD-046` | **XL** | **Gemini Neon / Pro (XHigh)**<br>*(concurrence multi-verrous, sécurité RAM/lock, invariants SQLite critiques)* | 100 % des repros `BUG-1..5`, `BUG-9..11` corrigés et couverts par tests de non-régression ; stress-test concurrence sans deadlock ; 0 écriture `settings.json` en mode protégé ; 100 % des exports avertis. |
| **M52** | **Fiabilité financière, prévisions, FX & import bancaire réel**<br>Corriger les budgets custom/annuels, prêts, projections de trésorerie, fuseau UTC FX, parseurs pré-introduction, 3 décimales, sous-catégories export et import OFX/CSV/QIF. | `AUD-007`, `AUD-008`, `AUD-012`, `AUD-013`, `AUD-014`, `AUD-019`, `AUD-020`, `AUD-022`, `AUD-027`, `AUD-030`, `AUD-037`, `AUD-038`, `AUD-039`, `AUD-040` (partiel : `CostMethod` + breakdown), `AUD-041`, `AUD-042`, `AUD-049` | **L** | **Gemini Neon / Pro (High)**<br>*(arithmétique financière, invariants budgets/prêts/FX)* | 100 % des repros `BUG-6..7`, `BUG-12..15` corrigés et couverts par tests ; exports CSV/XLSX conservent les sous-catégories ; relevés OFX 1.x / CSV négatif / milliers importés sans erreur. |
| **M54** | **Performance stockage & maîtrise mémoire protégée**<br>Corriger le polling 60 s des sauvegardes protégées, diviser par ≥ 3 les temps `Open`/`Save` 50k, accélérer `SearchOperations` protégé et ramener le pic RAM `SaveProtected` de `6,34×` à ≤ `2,5–3,0×`. | `AUD-009`, `AUD-021` (volet RAM/perf), `AUD-032`, `AUD-045` | **L** | **Gemini Neon / Pro (XHigh)**<br>*(SQLite interne, streaming mémoire sécurisé, zéro régression d’intégrité)* | `BENCH-1` no-op < 100 ms ; `BENCH-2` search protégé < 150 ms ; `BENCH-3` `Save` 50k < 3 s ; `BENCH-4` pic RAM delta ≤ 3,0× ; `SecurityLab crash` 7/7 + `crash-wal` verts. |
| **M53** | **Finition UI/UX, DPI, menus propres & localisation Beta (EN/FR/DE)**<br>Corriger les crashs `RatesWindow`/`ReportsWindow`/`async void`, `F10`, `ListBox` sombres, DPI `WindowCaption`, `CalculatorWindow`, troncatures, menus morts, `L.cs`, `FormatBytes`, chaînes en dur et relecture complète `en-US`. | `AUD-025`, `AUD-026`, `AUD-028`, `AUD-029`, `AUD-043`, `AUD-044`, `AUD-048`, `AUD-053` | **L** | **Gemini Carbon / Pro (High)** pour code WPF + **Gemini Carbon / Flash (Medium)** pour relecture ciblée `.resx` | 0 contresens anglais dans les écrans clés (vérifié par captures FR/EN/DE clair/sombre) ; `F10` opérationnel ; contraste Dark Mode vérifié ; 0 menu de 1er niveau vide ; `L.cs` utilise `CurrentCulture`/`CurrentUICulture`. |
| **M55** | **Canal de mise à jour `1.0.0`, provenance CI & isolation profil (`--profile-dir`)**<br>Permettre la mise à jour vers `1.0.0 Stable`, durcir `UpdateHost`, exiger un arbre Git propre + `PROVENANCE.json` + SHA-256 Inno Setup + CI `push`/`PR`, ajouter `--profile-dir`. | `AUD-018`, `AUD-033`, `AUD-035` (socle Beta), `AUD-052` | **M** | **Gemini Carbon / Pro (High)**<br>*(chaîne de publication, sécurité `UpdateHost`, CI GitHub Actions)* | `BUG-8` corrigé (`0.9.0 → 1.0.0` stable détectée) ; build sur arbre sale refusé ; workflow CI `push`/`PR` vert ; lancement `--profile-dir` prouvé à 0 octet écrit dans `%LOCALAPPDATA%\Moneta`. |
| **M56** | **Refonte de la qualification automatisée (WPF STA, migrations v10/v11, `UpdateHost`, backups protégés)**<br>Supprimer le faux test v10→v11, intégrer des tests WPF STA dans `dotnet test`, tester `UpdateHost` et `BackupLibrary.RunProtected`, fiabiliser les tests fragiles. | `AUD-010`, `AUD-054` | **L** | **Gemini Carbon / Pro (High)**<br>*(ingénierie de tests, fixtures SQLite historiques, STA WPF)* | `dotnet test` (Debug & Release) exécute de vraies migrations v10/v11→v14, des tests `UpdateHost`, des tests `BackupLibrary.RunProtected`, et des tests WPF STA couvrant tous les bugs critiques M50. |
| **M57** | **Gel, qualification VM Windows réelle & publication `0.9.0 Beta`**<br>Mise à jour cohérente de la doc (`README`, `CHANGELOG`, `FUNCTIONAL_PARITY`, `0.9.0.md`), compilation depuis commit propre tagué, qualification VM réelle (`0.8.1 → 0.9.0`, `UpdateHost`, `ZoneId=3`, désinstallation), publication. | Convergence finale Beta + alignement doc `AUD-055` | **M** | **Gemini Carbon / Pro (High)** | 100 % des critères de la Section 2.1 cochés avec preuves archivées ; binaire compilé depuis le commit exact tagué `v0.9.0` ; déploiement release & sites validés. |

---

### Phase B — Cycle `0.9.x Beta` vers **Moneta 1.0.0 Stable** (3 missions)

| Mission | Intitulé & Objectif | IDs Audit / Périmètre | Complexité | Modèle & effort suggérés | Critère de sortie |
|---|---|---|---|---|---|
| **M58** | **Contrat permanent 1.0.0 : migration atomique sur place, rétention 30 j & schéma 15 gelé**<br>Concevoir et qualifier la machine à états de migration au chemin d’origine (ordinaire et protégé), la rétention vérifiée 30 j + double condition, l’identifiant stable de famille de sauvegarde protégée, et regrouper dans un schéma **15** unique les évolutions retenues (index PJ, taux déclaré exact / catalogue taux manuels, « Exclure du patrimoine », mode confidentialité FX). | `AUD-021` (volet 1.0.0), `AUD-040` (reverse splits), `AUD-047`, `AUD-050`, `AUD-051` | **XL** | **Gemini Neon / Pro (XHigh)**<br>*(architecture durable, reprise sur panne, migrations v1..v14 → v15)* | Migrations v1..v14 → v15 sur place testées avec injection de coupures à chaque étape ; sauvegarde préalable intacte et suivie 30 j ; continuité backup après rotation de mot de passe ; schéma 15 gelé. |
| **M59** | **Internationalisation complète, installateur multilingue & qualification accessibilité/matériel**<br>Installateur Inno Setup multilingue, relecture native des 12 langues restantes, suppression des formats de date codés en dur, audit clavier complet + lecteur d’écran + multi-DPI + impression physique + test 8 Gio RAM / 256 Mio / `Win+L` / coupure VM. | `AUD-028` (12 langues), `AUD-035` (Inno multilingue + lockfiles + attestations CI), `AUD-055` | **L** | **Gemini Carbon (High)** pour installateur/CI/a11y + revue linguistique dédiée | Installateur multilingue qualifié ; 15 langues propres ; attestations GitHub CI actives ; matrice matérielle 8 Gio / multi-DPI / Narrateur / coupure VM validée. |
| **M60** | **Qualification RC & publication `1.0.0 Stable`**<br>Rejeu intégral des migrations `0.4.0..0.9.x → 1.0.0`, test bout-en-bout mise à niveau automatique `0.9.x Beta → 1.0.0 Stable`, gel documentaire complet et publication officielle. | Sortie Stable `1.0.0` | **M** | **Gemini Neon / Pro (High)** | Zéro bug critique/élevé ouvert ; mise à jour auto `0.9.x → 1.0.0` qualifiée en VM ; `1.0.0` publiée comme release stable (`prerelease: false`) depuis un commit propre et attesté. |

---

## 6. Synthèse d’effort estimé

- **Pour atteindre `0.9.0 Beta` (M51 à M57)** : **1 XL + 4 L + 2 M** — concentrés à **100 % sur la fiabilité, la sécurité, la justesse financière, les performances réelles et la qualité perçue**, sans aucune dispersion fonctionnelle.
- **Pour passer de `0.9.0 Beta` à `1.0.0 Stable` (M58 à M60)** : **1 XL + 1 L + 1 M** — concentrés sur la pérennité du format `.moneta`, la migration transparente sur place, la finition internationale/accessibilité et la qualification matérielle finale.
