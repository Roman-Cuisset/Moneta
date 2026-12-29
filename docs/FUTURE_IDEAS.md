# Moneta — Réserve d'idées futures (`FUTURE_IDEAS`)

> **Statut : laboratoire d'idées hors feuille de route.**
> Aucune proposition figurant dans ce document ne constitue un engagement, une autorisation de développement, une promesse publique ni une échéance.

---

## 1. Statut et règles de gouvernance

- Ce document constitue un **laboratoire d'idées** et une réserve durable d'améliorations potentielles pour l'avenir de Moneta.
- Il est strictement distinct de la [feuille de route vers la v1.0.0](ROADMAP.md). Il ne duplique ni ne remplace aucune mission planifiée (`M54–M60`).
- Le transfert d'une idée vers [ROADMAP.md](ROADMAP.md) exige une **décision explicite du mainteneur**.
- **La priorité actuelle reste la publication d'une version `1.0.0 Stable` fiable**, rapide, sûre et maintenable.
- Aucune estimation présentée ici n'a valeur contractuelle : toutes restent **indicatives**.

### Légende des statuts

| Statut | Signification |
| :--- | :--- |
| `idée` | Piste enregistrée pour mémoire, non instruite. |
| `à étudier` | Piste pertinente méritant une étude technique ou métier ultérieure après la `1.0.0`. |
| `expérimentation` | Prototype exploratoire isolé autorisé (aucune en cours). |
| `validée` | Retenue pour intégration dans `ROADMAP.md` (doit y être transférée explicitement). |
| `reportée` | Volontairement ajournée sans échéance faute de priorité, de prérequis ou de financement. |
| `abandonnée` | Écartée définitivement après évaluation (conservée pour éviter de refaire l'analyse). |

---

## 2. Principes stratégiques permanents

Toute proposition candidate devra rester conforme aux invariants suivants :

- **Développement indépendant :** Moneta est actuellement maintenu par un seul développeur indépendant.
- **Qualité avant volume :** fiabilité, sécurité, exactitude financière et maintenabilité priment toujours sur la quantité de fonctionnalités.
- **Sobriété technique :** préserver une application légère, rapide, réactive et autonome hors ligne.
- **Coût total de possession :** évaluer systématiquement la charge de maintenance à long terme, pas uniquement le coût initial d'implémentation.
- **Soutien financier durable :** aucun service distant ou hébergé coûteux ne sera lancé sans financement durable couvrant son exploitation.
- **Logiciel libre et local :** préserver la gratuité intégrale des fonctionnalités locales et la licence MIT.
- **Zéro compte imposé :** aucune obligation de création de compte en ligne pour utiliser Moneta.
- **Confidentialité par défaut :** aucune transmission implicite, télémétrie financière ni envoi silencieux des dossiers ou pièces jointes.
- **Droit de renoncement :** toute idée peut être reportée indéfiniment ou abandonnée définitivement.

---

## 3. Réserve d'idées fonctionnelles

Référence actuelle utilisée pour distinguer l'existant : **Moneta `0.8.2 Alpha`** (schéma SQLite 14, chiffrement local `MONETASE v1`, 15 langues × 3 158 clés, 154 devises, 32 fournisseurs officiels de taux).

### 3.1. Pilotage, analyse et aide à la décision

#### 1. Tableau de bord financier personnalisable
- **Déjà existant :** tableau de bord financier intégré, 6 graphiques ordinaires (+ 2 investissement), modèles nommés de graphiques pour dossiers ordinaires, cartes de solde et de patrimoine multidevise, filtres multicatégories mémorisés.
- **Amélioration potentielle :** réorganisation libre des cartes/widgets (glisser-déposer, masquage, choix des périodes et des comptes par widget, profils de vue sauvegardés, y compris pour dossiers protégés).
- **Véritable nouveauté :** moteur de disposition modulaire des indicateurs et widgets configurables par l'utilisateur.
- **Statut :** `à étudier` (post-1.0, intégration native légère).

#### 2. Objectifs d'épargne et fonds d'urgence
- **Déjà existant :** comptes multiples (y compris comptes d'épargne distincts), budgets mensuels/annuels/personnalisés avec objectifs de revenus et dépenses, calcul du patrimoine historique.
- **Amélioration potentielle :** suivi de cible de solde par compte ou regroupement de comptes avec jalons et horizon indicatif.
- **Véritable nouveauté :** entité dédiée d'objectif d'épargne (montant cible, date souhaitée, fonds d'urgence exprimé en mois de dépenses courantes calculées sur l'historique réel, progression sans double comptage).
- **Statut :** `à étudier` (nécessiterait une évaluation stricte de l'impact éventuel sur le format figé post-1.0).

#### 3. Simulateur de vie financière et scénarios hypothétiques
- **Déjà existant :** onglet Prévisions (échéances et projections sans écriture dans le registre), simulateur de scénarios isolé (lancé en `0.6.0`), calculateur/simulateur d'emprunts complet avec remboursements anticipés.
- **Amélioration potentielle :** chaînage de plusieurs événements hypothétiques (variation de revenus, achat immobilier, nouvel emprunt, déménagement, épargne programmée, inflation paramétrée) sur un horizon pluriannuel.
- **Véritable nouveauté :** comparaison côte à côte de plusieurs trajectoires (« scénario de référence » vs « scénario A / B ») avec hypothèses explicites, bornes d'incertitude et avertissement non prescriptif.
- **Statut :** `à étudier` (intégration native possible si le moteur reste déterministe et hors schéma financier).

#### 4. Détection et gestion des abonnements récurrents
- **Déjà existant :** échéancier manuel complet (récurrences, rappels, rattrapage sans doublons, création à partir d'une opération existante).
- **Amélioration potentielle :** suggestion de création d'une série d'échéancier à partir d'opérations répétées déjà saisies.
- **Véritable nouveauté :** analyse heuristique déterministe locale identifiant les prélèvements/dépenses périodiques (tiers, périodicité, tolérance de date et de montant), détection des hausses de tarif, récapitulatif annuel et conversion assistée vers l'échéancier.
- **Statut :** `à étudier` (très forte valeur locale, zéro dépendance externe).

#### 5. Détection des dépenses inhabituelles
- **Déjà existant :** filtres et recherche avancée, tableaux comparatifs annuels et alertes de dépassement budgétaire.
- **Amélioration potentielle :** mise en évidence visuelle dans le tableau de bord ou les rapports des écarts notables par rapport aux moyennes historiques.
- **Véritable nouveauté :** algorithme statistique local simple (écart-type, médiane/IQR ou ratio par rapport à la catégorie/tiers sur fenêtre glissante) signalant de manière explicable les montants atypiques ou doublons potentiels, sans faux sentiment de prédiction.
- **Statut :** `à étudier`.

#### 6. Analyse avancée des frais et pertes de change
- **Déjà existant :** frais de virement séparés dans leur devise native, rapport effectif crédit/débit conservé exactement, taux manuel propre à un virement, décomposition FX introduite en `0.6.0` et 32 sources officielles de taux historiques.
- **Amélioration potentielle :** agrégation annuelle par compte, tiers, paire de devises et catégorie des frais bancaires et des écarts entre taux exécuté et taux officiel de référence à la date d'effet.
- **Véritable nouveauté :** vue analytique dédiée mesurant le coût cumulé réel des frais cachés/spreads de change, avec mention explicite de la source officielle utilisée comme référence comparative et des dates manquantes.
- **Statut :** `à étudier` (très forte différenciation pour les utilisateurs multidevises).

#### 7. Analyse du patrimoine neutralisant les fluctuations monétaires
- **Déjà existant :** valorisation historique du patrimoine multidevise au cours applicable à chaque date, décomposition FX basique (`0.6.0`), portefeuilles d'investissement (FIFO / coût moyen pondéré).
- **Amélioration potentielle :** graphique séparant clairement l'évolution organique (épargne nette, revenus − dépenses, apports/retraits) de l'effet de change et de l'effet marché (titres).
- **Véritable nouveauté :** rapport de performance à taux de change constant (choix d'une date de référence FX fixe), permettant de distinguer gain réel et simple mouvement de devise.
- **Statut :** `à étudier`.

#### 8. Assistant financier intelligent (algorithmes déterministes locaux)
- **Déjà existant :** règles locales de catégorisation automatique stables entre langues, alertes budgétaires, calculateurs d'emprunt et de prévision.
- **Amélioration potentielle :** consolidation de ces règles dans un panneau de constats synthétiques expliqués (écarts budgétaires, abonnements augmentés, échéances proches, frais FX, solde projeté).
- **Véritable nouveauté :** moteur de règles explicables 100 % déterministe, local et vérifiable (chaque constat cite exactement les opérations sources et le calcul appliqué), sans modèle probabiliste ni réseau.
- **Statut :** `à étudier` (privilégié avant toute IA générative).

#### 9. Intelligence artificielle locale facultative
- **Déjà existant :** aucune IA intégrée.
- **Amélioration potentielle :** aucune base préexistante.
- **Véritable nouveauté :** couche optionnelle d'exécution locale (catégorisation assistée, requêtes en langage naturel traduites en filtres vérifiables, résumés non prescriptifs) reposant sur des modèles locaux légers téléchargés à la demande, sans envoi de données hors du poste.
- **Réserves majeures :** poids des modèles (centaines de Mo à plusieurs Go), consommation RAM/GPU/CPU, risque d'hallucination inacceptable sur des calculs financiers (tout calcul doit rester exécuté par le moteur déterministe exact).
- **Statut :** `idée` (uniquement en extension facultative lourde).

#### 10. Reconnaissance OCR des factures et relevés
- **Déjà existant :** pièces jointes internes stockées et chiffrées dans le dossier `.moneta` (schéma 12+, empreintes vérifiées).
- **Amélioration potentielle :** pré-remplissage manuel assisté de la saisie à partir d'un justificatif déjà joint.
- **Véritable nouveauté :** extraction locale de date, montant, devise et tiers depuis une image ou un PDF scanné, avec aperçu obligatoire de validation humaine et score de confiance explicite.
- **Statut :** `idée` (candidat naturel à une extension facultative téléchargée à la demande).

### 3.2. Importation universelle et automatisation locale

#### 11. Import bancaire universel intelligent (`CSV`, `Excel`, `OFX`, `QIF`, `MT940`, `CAMT.053`, `PDF`)
- **Déjà existant :** import et aperçu qualifiés pour `CSV`, `QIF` et `OFX` (depuis `0.5.0`, relevés bancaires et cartes), plus import natif BankPerfect V5 EUR borné. Export `XLSX` et `PDF` existants (pas d'import `XLSX`, `MT940`, `CAMT.053` ni `PDF`).
- **Amélioration potentielle :** amélioration de la détection d'encodages, séparateurs, colonnes multidevises et aperçu unifié des formats déjà supportés.
- **Véritable nouveauté :** parseurs dédiés et sécurisés pour **Excel (`.xlsx`)**, **`MT940`**, **`CAMT.053` (ISO 20022 XML)** et, à part (complexité/fiabilité très supérieure), extraction structurée de **`PDF` natifs** (distincte de l'OCR).
- **Statut :** `à étudier` (prioriser `CAMT.053`, `MT940` et `XLSX` avant le `PDF`).

#### 12. Profils d'importation réutilisables
- **Déjà existant :** assistants d'importation guidés pour `CSV`, `QIF` et `OFX`.
- **Amélioration potentielle :** mémorisation complète des correspondances de colonnes, encodage, format de date, séparateur décimal, signe débit/crédit, inversion de sens et règles de nettoyage par compte ou par banque.
- **Véritable nouveauté :** format de profil déclaratif versionné (JSON strict sans script ni code exécutable), exportable/importable localement et testable sur fichier d'exemple.
- **Statut :** `à étudier` (excellent ratio valeur / complexité, 100 % local).

#### 13. Bibliothèque communautaire de profils sans données personnelles
- **Déjà existant :** aucun dépôt ou catalogue de profils.
- **Amélioration potentielle :** prolongement direct des profils d'importation réutilisables (#12).
- **Véritable nouveauté :** catalogue public modéré (ex. dépôt Git statique versionné, sans backend) de profils déclaratifs vérifiés par banque et par format, strictement dépourvus de données personnelles et de code exécutable.
- **Statut :** `idée` (dépendant de #12 ; attention à la charge de modération communautaire).

#### 14. Détection des doublons et rapprochement des virements internes
- **Déjà existant :** arbitrage des doublons déjà présent dans le contrat d'import `CSV`/`QIF`/`OFX` (`0.5.0`), détection de références de virement ambiguës en V5, et conversion manuelle d'une ligne NP en virement (`33A`).
- **Amélioration potentielle :** score de similarité plus fin (date tolérée ±N jours, libellé normalisé, références bancaires, gestion des écritures différées) et fusion/liaison explicite sans suppression silencieuse.
- **Véritable nouveauté :** suggestion automatique de rapprochement entre deux opérations importées dans des comptes différents (même montant ou paire multidevise cohérente à date proche) pour proposer la création d'un virement lié unique avec frais éventuels.
- **Statut :** `à étudier` (très forte valeur quotidienne lors des imports).

#### 15. Surveillance facultative d'un dossier local d'importation
- **Déjà existant :** aucun watcher de dossier d'import.
- **Amélioration potentielle :** raccourci d'ouverture rapide du dernier dossier utilisé.
- **Véritable nouveauté :** surveillance strictement optionnelle (désactivée par défaut, sans service système en arrière-plan) d'un répertoire local choisi par l'utilisateur pour notifier la présence d'un nouveau relevé et ouvrir l'aperçu d'importation — **jamais d'importation silencieuse ni de suppression automatique du fichier source**.
- **Statut :** `idée`.

### 3.3. Continuité, mobilité et portabilité

#### 16. Moneta Cloud facultatif (sauvegardes chiffrées côté client, historique et restauration)
- **Déjà existant :** sauvegardes locales versionnées et restaurables, sauvegardes protégées authentifiées (`MONETASE v1`, `AES-256-GCM`), choix d'un dossier de destination externe (compatible avec une synchronisation externe gérée par l'utilisateur).
- **Amélioration potentielle :** guide d'usage sûr avec un stockage cloud tiers (WebDAV/S3/dossier synchronisé) en chiffrant systématiquement côté client.
- **Véritable nouveauté :** service cloud optionnel *zero-knowledge* (chiffrement intégral côté client, gestion d'historique/rétention, restauration vérifiée) proposé uniquement s'il existe un modèle de financement durable.
- **Statut :** `reportée` (coût récurrent serveur, support, obligations juridiques/RGPD ; hors périmètre `1.0.0`).

#### 17. Synchronisation entre appareils
- **Déjà existant :** format `.moneta` autonome, mécanismes de détection de conflits externes et verrous SQLite locaux (mono-poste).
- **Amélioration potentielle :** protocole documenté de transfert manuel sûr et de comparaison de révisions entre deux copies.
- **Véritable nouveauté :** réplication/fusion automatique multi-appareils (gestion déterministe des conflits sur opérations, suppressions logiques, virements liés, pièces jointes, rapprochements et schémas — problématique CRDT / journal d'événements signés).
- **Statut :** `reportée` (complexité architecturale et risque d'intégrité financière très élevés pour un mainteneur unique).

#### 18. Application mobile complémentaire
- **Déjà existant :** aucune application mobile ; client Windows 11 x64 uniquement.
- **Amélioration potentielle :** aucune base mobile existante (la logique métier `Moneta.Core` est découplée de WPF, ce qui facilite théoriquement une réutilisation partielle).
- **Véritable nouveauté :** compagnon mobile (consultation des soldes/budgets, saisie rapide de dépenses et photo de justificatifs) nécessitant un modèle de synchronisation sécurisé (#17) et une maintenance multi-plateforme (Android/iOS, stores, signatures, mises à jour).
- **Statut :** `reportée` (dépend de #17 et d'une capacité de maintenance élargie).

#### 19. Étude multiplateforme Linux et macOS
- **Déjà existant :** `Moneta.Core`, `Moneta.Infrastructure` et `Moneta.Updates` ciblent `.NET 10` ; l'interface `Moneta.App` est construite en **WPF** (exclusivement Windows).
- **Amélioration potentielle :** préservation stricte du découplage entre noyau métier et couche UI WPF afin de ne pas bloquer une portabilité future.
- **Véritable nouveauté :** étude de faisabilité d'une interface alternative (ex. Avalonia ou autre framework cross-plateforme) ou d'un cœur partagé, avec packaging, chiffrement/trousseau système, polices, accessibilité, mise à jour et qualification dédiée sur Linux et macOS.
- **Statut :** `reportée` (coût de qualification et de support triplé tant que la version Windows `1.0.0 Stable` n'est pas stabilisée).

---

## 4. Architecture modulaire et extensions facultatives

À terme (et **non conçue ni implémentée à ce stade**), une architecture **`Moneta Core` + extensions officielles facultatives** pourra être évaluée pour concilier richesse fonctionnelle et sobriété.

### Principes directeurs

- **Noyau léger autonome :** `Moneta Core` reste pleinement fonctionnel, rapide et complet pour la gestion financière quotidienne sans installer la moindre extension.
- **Intégration native ciblée :** les fonctionnalités essentielles, légères et sans lourdes dépendances (ex. profils d'importation déclaratifs, détection locale des abonnements, analyse FX déterministe) restent candidates à une intégration native.
- **Composants lourds à la demande :** les modules volumineux ou spécialisés ne sont téléchargés que sur action explicite de l'utilisateur.
- **Cycle de vie complet :** gestionnaire permettant d'installer, activer, désactiver, mettre à jour et supprimer chaque extension.
- **Transparence de volume et d'impact :** affichage préalable des tailles de téléchargement et d'installation, et mesure systématique de l'impact (disque, RAM, CPU, temps de démarrage).
- **Chargement différé et zéro démon inutile :** aucun service permanent en arrière-plan ni chargement au démarrage si l'extension n'est pas sollicitée.
- **Chaîne de confiance et sécurité :**
  - Extensions **officielles signées** cryptographiquement (vérification d'intégrité et de compatibilité de version).
  - **Permissions minimales et explicites** déclarées avant activation (accès réseau, accès disque hors dossier, etc.).
  - **Isolation** des composants sensibles ou tiers (parseurs externes, moteurs d'inférence).
  - **Aucun accès implicite aux clés de chiffrement** ni aux secrets du dossier protégé.
- **Réversibilité garantie :** la désactivation ou la désinstallation d'une extension n'entraîne **aucune perte de données financières**.

### Candidats naturels aux extensions facultatives

- **Reconnaissance OCR** (moteur natif et données de langues volumineux).
- **Intelligence artificielle locale** (runtime d'inférence et poids de modèles).
- **Moneta Cloud** (client réseau distant optionnel, absent de l'installation de base).
- **Connecteurs bancaires éventuels** (si les conditions de la section 5 étaient un jour réunies).

---

## 5. Connexion bancaire

- La **connexion bancaire automatique est reportée sans échéance**.
- Aucune connexion directe aux sites ou API propriétaires des banques (scraping, identifiants bancaires stockés, contournement de sécurité) n'est envisagée.
- Une intégration via un **agrégateur agréé** (type DSP2 / Open Banking) ne pourrait être étudiée qu'à deux conditions cumulatives :
  1. Existence d'un **financement durable ou d'un sponsor** couvrant les frais récurrents, les audits et le support.
  2. Vérification préalable des conditions **réglementaires, contractuelles, géographiques et de sécurité** (licences, agréments, absence de conservation non nécessaire des données, révocation explicite).
- Dans l'intervalle, la stratégie officielle consiste à **privilégier les imports locaux intelligents, gratuits, souverains et indépendants** (`CSV`, `QIF`, `OFX`, puis éventuellement `CAMT.053`, `MT940`, `XLSX`, profils réutilisables et rapprochement assisté).

---

## 6. Matrice indicative d'évaluation des idées

Toutes les estimations ci-dessous sont **indicatives** et pourront être révisées lors d'études dédiées.

| # | Idée | Valeur utilisateur | Différenciation | Complexité estimée | Maintenance long terme | Dépendances externes | Coût récurrent | Risques sécurité / confidentialité | Impact perf. | Cible d'intégration | Statut |
| ---: | :--- | :--- | :--- | :--- | :--- | :--- | :--- | :--- | :--- | :--- | :--- |
| 1 | Tableau de bord personnalisable | Élevée | Moyenne | Moyenne | Moyenne | Aucune | Aucun | Faible | Faible | Native | `à étudier` |
| 2 | Objectifs d'épargne / fonds d'urgence | Élevée | Moyenne | Faible–Moyenne | Faible | Aucune | Aucun | Faible | Faible | Native | `à étudier` |
| 3 | Simulateur de vie / scénarios | Élevée | Forte | Moyenne–Élevée | Moyenne | Aucune | Aucun | Faible (hors conseil prescriptif) | Faible–Moyenne | Native | `à étudier` |
| 4 | Détection des abonnements récurrents | Très élevée | Forte | Moyenne | Faible | Aucune | Aucun | Faible (100 % local) | Faible | Native | `à étudier` |
| 5 | Détection des dépenses inhabituelles | Moyenne–Élevée | Moyenne | Faible–Moyenne | Faible | Aucune | Aucun | Faible (100 % local) | Faible | Native | `à étudier` |
| 6 | Analyse frais & pertes de change | Très élevée (multi-devises) | Très forte | Moyenne | Moyenne | Sources FX déjà intégrées | Aucun | Faible | Faible | Native | `à étudier` |
| 7 | Patrimoine à change constant | Élevée (multi-devises) | Très forte | Moyenne | Faible–Moyenne | Sources FX déjà intégrées | Aucun | Faible | Faible | Native | `à étudier` |
| 8 | Assistant déterministe local | Élevée | Forte | Moyenne | Moyenne | Aucune | Aucun | Très faible (explicable) | Faible | Native | `à étudier` |
| 9 | IA locale facultative | Incertaine–Élevée | Forte | Très élevée | Très élevée | Runtime & modèles locaux | Aucun (hors hébergement modèles) | Moyen (fiabilité / hallucinations) | Très élevé (RAM/CPU/disque) | Extension facultative | `idée` |
| 10 | OCR factures et relevés | Élevée | Forte | Élevée | Élevée | Moteur OCR + données langues | Aucun | Moyen (exposition temporaire justificatifs) | Élevé (disque/CPU) | Extension facultative | `idée` |
| 11 | Import universel (`XLSX`/`MT940`/`CAMT.053`/`PDF`) | Très élevée | Très forte | Élevée (PDF très élevée) | Élevée (variantes banques) | Bibliothèques parseurs strictes | Aucun | Moyen (parseurs fichiers non fiables) | Faible–Moyen | Native (`MT940`/`CAMT`/`XLSX`) / Ext. (`PDF`) | `à étudier` |
| 12 | Profils d'importation réutilisables | Très élevée | Forte | Faible–Moyenne | Faible | Aucune | Aucun | Faible (JSON déclaratif sans code) | Très faible | Native | `à étudier` |
| 13 | Bibliothèque communautaire de profils | Moyenne–Élevée | Forte | Moyenne | Élevée (modération) | Dépôt statique public | Très faible (hébergement statique) | Moyen (rejet strict PII / données perso) | Très faible | Native (lecture/import) | `idée` |
| 14 | Doublons & rapprochement virements internes | Très élevée | Forte | Moyenne | Moyenne | Aucune | Aucun | Faible (validation humaine requise) | Faible | Native | `à étudier` |
| 15 | Surveillance dossier local d'import | Moyenne | Faible–Moyenne | Faible–Moyenne | Faible | Aucune (`FileSystemWatcher`) | Aucun | Faible–Moyen (consentement explicite) | Faible (si inactif par défaut) | Native (option) | `idée` |
| 16 | Moneta Cloud chiffré client | Élevée | Moyenne–Forte | Très élevée | Très élevée | Infra cloud, stockage, auth | Élevé (serveur, stockage, légal) | Élevé (crypto client, disponibilité, RGPD) | Faible–Moyen | Extension facultative | `reportée` |
| 17 | Synchronisation multi-appareils | Très élevée | Forte | Très élevée | Très élevée | Service relais / stockage | Moyen–Élevé | Très élevé (conflits financiers, intégrité) | Moyen | Extension facultative | `reportée` |
| 18 | Application mobile complémentaire | Élevée | Moyenne | Très élevée | Très élevée | SDK mobiles, stores | Élevé (comptes dev, tests appareils) | Élevé (vol appareil, biométrie, sync) | N/A (projet distinct) | Projet compagnon distinct | `reportée` |
| 19 | Multiplateforme Linux / macOS | Moyenne–Élevée | Moyenne–Forte | Très élevée | Très élevée | Framework UI cross-plateforme | Moyen (CI/signatures macOS) | Moyen (trousseaux, sandboxing, packaging) | Variable | Refonte UI dédiée (cœur réutilisé) | `reportée` |
