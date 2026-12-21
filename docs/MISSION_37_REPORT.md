# Moneta 0.5.0 Alpha · Qualification de la mission 37

## Candidat et verdict

**Verdict.** Moneta 0.5.0 Alpha est qualifiée pour la distribution Windows 11 x64 dans le périmètre vérifié. La mise à jour depuis la 0.4.0 passe sur les octets publiés. Les essais physiques et les mesures de latence de l’interface restent soumis aux réserves ci-dessous.

Moneta 0.5.0 Alpha a été publiée le 21 décembre 2026 sur GitHub en préversion. Le tag v0.5.0 pointe sur 72ff3371419cddc709703f9c6733023d7465f2f0. Les changements de code du candidat sont dans e75a0ae2eb84f11c8728d137cedb86c9a891fe13. Le point de départ était cbe4b9ffb757b63765620a7b000725dbd976f080. La 0.5.0 introduit le schéma financier 10 et utilise le schéma 6 des préférences. [Release v0.5.0](https://github.com/Roman-Cuisset/Moneta/releases/tag/v0.5.0)

| Élément | Résultat |
| --- | --- |
| Installateur | Moneta-0.5.0-win-x64.exe, 66 388 310 octets |
| SHA-256 | 080678443badb219ff8984273e8ec829c6452464496a9e27aa4e58d4f5f6f5c4 |
| Authenticode Windows | NotSigned |
| Catalogue | moneta-update.json, signature ECDSA P-256 incluse et vérifiée par le client de la 0.4.0 dans un rejeu HTTP |
| Version précédente | Installateur 0.4.0 de 63 949 355 octets, SHA-256 égal à l’empreinte fournie par GitHub |
| Compilation et tests | Debug et Release sans avertissement ni erreur. 827/827 tests dans chaque configuration |

## Optimisation des exports

Le traitement XML d’OFX et de XLSX conserve directement les chaînes valides et répare uniquement les unités UTF-16 interdites par XML. Le test d’interopérabilité couvre les accents, le cyrillique, les caractères supplémentaires et les remplacements. Les montants exportés et la certification financière suivent le contrat existant.

Le banc d’export charge un registre synthétique mono-compte en EUR et vérifie le nombre de lignes exportées. Les durées sont des médianes de trois passages Release avant et trois après. Les mesures initiales sans collecteur et les mesures instrumentées ont coexisté avec d’autres tâches de qualification, dont les tests, le build et Windows Sandbox. Les différences de charge empêchent d’attribuer les variations de latence à la modification.

| Étape | 50 000 avant → après, ms | Allocations 50 000, Mio | 100 000 avant → après, ms | Allocations 100 000, Mio |
| --- | ---: | ---: | ---: | ---: |
| Lecture SQLite et soldes | 906 → 2 492 | 61,3 → 61,6 | 1 763 → 5 766 | 122,6 → 123,0 |
| CSV | 281 → 654 | 39,9 → 40,0 | 163 → 298 | 79,4 → 79,4 |
| XLSX | 1 590 → 3 642 | 276,1 → 229,8 | 1 068 → 2 589 | 556,1 → 462,9 |
| QIF | 246 → 586 | 35,8 → 35,9 | 169 → 487 | 70,4 → 70,4 |
| OFX | 417 → 942 | 185,3 → 14,0 | 491 → 664 | 371,3 → 27,8 |
| PDF | 3 070 → 4 903 | 503,4 → 504,7 | 2 844 → 4 603 | 990,8 → 991,8 |

### Mémoire réelle et CPU

Le collecteur échantillonne la mémoire à 25 ms sur le processus qui conserve aussi le registre et les caches. Les valeurs incluent cette mémoire déjà présente à l’entrée de l’étape. La mémoire privée inclut des pages qui peuvent ne pas résider en RAM. Le relevé avant avec collecteur sert de témoin. Les intervalles après proviennent de trois passages avec collecteur.

| Étape à 100 000 | Résident avant → après, Mio | Privée avant → après, Mio | CPU avant → après, ms |
| --- | ---: | ---: | ---: |
| XLSX | 216 → 196–204 | 188 → 166–174 | 2 688 → 2 406–2 875 |
| OFX | 210 → 201–209 | 180 → 172–180 | 641 → 313–469 |
| PDF | 282 → 275–286 | 253 → 245–257 | 5 141 → 4 516–5 094 |

La réduction des allocations est de 93 % pour OFX et de 17 % pour XLSX à 100 000 lignes. Le PDF atteint environ 1 Gio d’allocations cumulées et jusqu’à 286 Mio résidents après changement. Le profil échantillonné ne fournit pas de justification suffisante pour une réécriture du moteur PDF.

### Registre, enregistrement, sauvegarde

Les deux dossiers de charge répartissent respectivement 50 000 et 100 000 écritures sur trois comptes EUR, BYN et RUB. Chaque passage crée et restaure une sauvegarde, contrôle le registre restauré, ajoute une écriture et vérifie son enregistrement. Trois passages sont utilisés par volume. Les durées sont en secondes.

| Étape | Mission 34, 50 000 / 100 000 | Mission 37, 50 000 / 100 000 |
| --- | ---: | ---: |
| Ouverture SQLite avec contrôles | 25,29 / 27,99 | 17,86 / 25,41 |
| Ouverture et première page modèle | 35,38 / 24,73 | 22,73 / 38,22 |
| Première page SQLite | 0,29 / 0,26 | 0,98 / 0,97 |
| Page suivante du modèle | 0,92 / 0,73 | 0,51 / 0,72 |
| Dernière page SQLite | 0,52 / 0,48 | 1,02 / 2,59 |
| Tri chronologique du modèle | — | 0,49 / 0,64 |
| Recherche textuelle | 0,32 / 0,68 | 3,32 / 2,84 |
| Filtre catégorie | 0,25 / 0,24 | 1,33 / 1,31 |
| Recherche multicompte et filtres combinés | 1,84 / 1,94 | 0,49 / 0,57 |
| Lecture des flux d’un compte pour le rapport | 0,44 / 0,42 | 1,08 / 1,31 |
| Ajout d’une opération au brouillon | — | 0,59 / 0,58 |
| Enregistrement par le service appelé par Ctrl+S | 41,49 / 28,49 | 18,67 / 26,06 |
| Sauvegarde | 28,12 / 32,59 | 19,39 / 33,14 |
| Restauration | 90,36 / 73,06 | 46,65 / 51,92 |

Les journaux de la mission 34 contiennent un passage par taille avec des critères et un corpus différents. Par exemple, sa recherche textuelle retourne zéro ou un résultat et son test d’ajout porte sur 100 opérations. Les résultats combinés de la mission 37 filtrent le texte, la période ou les montants suivant l’étape. Les mesures indiquent le coût du traitement SQLite et du modèle de présentation. Le temps jusqu’au rendu WPF et la latence de frappe ne sont pas chronométrés sur les gros dossiers dans cette campagne. Les contrôles complets d’ouverture, d’enregistrement et de sauvegarde ont été conservés.

### Import BankPerfect

Le banc existant passe à 50 000 écritures et 500 virements. Il valide la provenance, le compte d’écritures et de virements après réouverture, la restauration et le SHA-256 du fichier source. Le temps total atteint 307,5 s contre 136,1 s en mission 34. L’aperçu prend 8,2 s contre 2,4 s. Le maximum résident observé aux frontières des étapes est de 258 Mio contre 287 Mio. Les mesures de la mission 37 comprennent une charge concurrente sur le poste. Le banc ne prévoit pas de corpus BankPerfect à 100 000 écritures.

### Relevés bancaires et rapports

Les tests Release hérités de la mission 35 donnent les temps de lecture et de préparation de l’aperçu. Ils traitent des relevés en mémoire. La validation transactionnelle et le brouillon sont couverts par les tests fonctionnels.

| Import | Volume | Lecture, ms | Aperçu, ms |
| --- | ---: | ---: | ---: |
| CSV | 50 000 | 847 | 239 |
| CSV | 100 000 | 1 087 | 463 |
| QIF | 50 000 | 755 | 435 |
| OFX | 50 000 | 1 572 | 277 |

La génération et le calcul du total d’un rapport natif depuis une source déjà lue prennent 156 ms sur 16 667 flux et 65 ms sur 33 334 flux, médianes de trois passages. Le rapport couvre un compte dans chacun des registres à trois comptes. Les montants de contrôle concordent avec le solde natif moins le solde initial. Les volumes ont été exécutés dans le même processus et la chauffe empêche d’interpréter la différence comme un effet de taille.

### Migration et restauration

Un dossier synthétique produit par les bibliothèques du vrai paquet 0.4.0 a été migré de 9 à 10 avec création et vérification de l’archive de récupération. Les comptes, les soldes, le registre et le SHA-256 de l’original sont identiques avant et après. La restauration de l’archive historique produit un registre de même empreinte. Ce dossier exerce l’écriture native, le solde initial et l’identifiant de compte. La couverture des rapports figés, rapprochements, virements multidevises, coordonnées et erreurs de migration repose sur la suite de tests dédiée.

## Qualification fonctionnelle et Windows

- Les suites couvrent le schéma SQLite 10, les migrations sur copie, le refus des versions incompatibles, les transactions, les contrôles des sauvegardes et de la restauration, les virements avec frais, les rapprochements, les rapports figés, les coordonnées bancaires et la compatibilité des imports et exports. Les tests utilisent des dossiers fictifs.
- La matrice WPF de la mission 34 exerce la saisie rapide, la calculatrice et les sélecteurs multicritères dans les quatre combinaisons FR/EN et clair/sombre.
- La matrice WPF de la mission 35 vérifie les devises, les sources, l’aperçu CSV, le brouillon et son annulation dans les quatre combinaisons.
- La matrice WPF de la mission 36 vérifie le registre et son sélecteur sans dossier, l’export, les coordonnées, l’aperçu A4, les notes Markdown, la progression et Backspace. Elle produit un PDF de contrôle et un XPS de la plage sélectionnée sur un format Letter paysage.
- Microsoft Print to PDF a produit deux pages en A4 portrait et deux en Letter paysage. Les dimensions et le nombre de pages ont été relus dans les PDF. Le pilote a reçu un document de test Windows contenant des caractères français, cyrilliques et des symboles monétaires. L’aperçu Moneta et son paginateur ont été exercés séparément.
- Les 300 cas historiques des listes déroulantes passent. Les largeurs et DPI de ce banc sont simulés dans WPF. Le parcours ciblé de 80 saisies identiques de la mission 36 reste la preuve de référence pour les sélections consécutives.
- L’export prend les données enregistrées. Le dialogue affiche un avertissement spécifique lorsqu’un brouillon existe. Le périmètre et les restrictions des formats sont décrits dans le [contrat des exports](EXPORTS_AND_PRINTING.md).

## Sécurité et distribution

Les sources NuGet consultées n’ont signalé aucun paquet vulnérable parmi les dépendances directes et transitives des dix projets. Le candidat autonome embarque .NET et Windows Desktop 10.0.16. La bibliothèque SQLite fournie annonce 3.55.0. Le poste utilise le SDK 10.0.401. Les notices PDFsharp 6.2.4 (MIT), Open XML SDK 3.5.1 (MIT) et Markdig 1.7.0 (BSD-2-Clause) figurent dans la distribution. [Politique et correctifs .NET](https://dotnet.microsoft.com/en-us/platform/support/policy)

Avant publication, le client de mise à jour issu de la compilation du paquet 0.4.0 authentifie le vrai catalogue 0.5.0, lit les notes et vérifie les métadonnées Windows, la taille et le SHA-256 de l’installateur. Le rejeu couvre le rejet d’un catalogue tronqué, le filtrage d’une publication brouillon, l’absence d’offre pour une version identique, la progression et l’annulation. Le banc utilise le point d’injection HTTP existant et la clé publique de production. L’assistant embarqué de la 0.4.0 répète les contrôles, installe et redémarre la 0.5.0 dans Windows Sandbox. Les préférences et le SHA-256 du dossier fictif sont conservés.

Le badge de téléchargements des README cible l’ensemble des assets GitHub. Les téléchargements de fichiers techniques sont inclus. Un utilisateur peut télécharger plusieurs fichiers. Le README public rend les deux badges et le lien vers le nouvel installateur. Shields a retourné le badge de version v0.5.0 et un compteur de 99 téléchargements au contrôle.

Les cinq fichiers publics ont été téléchargés anonymement et leurs empreintes SHA-256 correspondent toutes aux artefacts locaux. Cette vérification couvre l’installateur, le catalogue avec signature intégrée, le fichier de sommes, les notes et le guide. Le tag 0.4.0 reste accessible comme préversion. [Fichiers publics de la 0.5.0](https://github.com/Roman-Cuisset/Moneta/releases/tag/v0.5.0)

Après publication, une seconde exécution dans Windows Sandbox utilise le vrai index public GitHub et le téléchargement HTTPS du paquet. Le client de distribution 0.4.0 détecte la version, vérifie le catalogue, suit la progression et valide l’installateur. L’assistant embarqué de la 0.4.0 installe les octets téléchargés et redémarre la 0.5.0. La version, les préférences et le SHA-256 du dossier fictif sont contrôlés. L’exécution pilote le client et l’assistant directement. Le rendu Markdown et la progression visuelle sont testés par la matrice WPF. Le premier essai public a expiré pendant l’initialisation du réseau de l’invité. La reprise a attendu une réponse HTTPS de GitHub avant de lancer le client.

## Installateur et site

L’installation propre de la 0.5.0, le raccourci, l’association de fichier, l’ouverture du dossier migré au schéma 10 et la désinstallation avec conservation du dossier sont observés dans un profil Windows Sandbox jetable. Le test utilise les deux installateurs aux empreintes vérifiées. L’installation Moneta personnelle est préservée.

Le site bilingue a été publié depuis a7ebd6772ab2f539f8b3c84b035bac289ae1a84a sur la branche main de moneta-site. Le build Astro produit les 13 pages. Les quatre tests statiques passent. Playwright passe 60 contrôles en local et 60 sur Cloudflare, pour les pages FR/EN à cinq largeurs entre 320 et 1920 px. Les contrôles couvrent le débordement horizontal, les thèmes, les contrastes, les menus et la navigation au clavier. Les six nouvelles captures publiques correspondent aux fichiers validés. Les pages d’accueil, de téléchargement et de nouveautés FR/EN répondent en HTTP 200 avec la version 0.5.0. Les deux pages de téléchargement affichent l’empreinte qualifiée. [Site français](https://moneta-site.pages.dev/fr/) · [Site anglais](https://moneta-site.pages.dev/en/)

## Réserves de qualification

Les essais visuels automatisés ont porté sur les fenêtres réellement rendues sous Windows. Les essais DPI des listes utilisent les dimensions simulées du banc. Snap, la bascule entre plusieurs écrans physiques, les lecteurs d’écran Windows et le comportement SmartScreen lors d’un téléchargement navigateur restent hors des résultats mesurés. Aucun document n’a été envoyé à une imprimante physique. Les banques officielles ont été exercées par leurs fixtures de contrat pendant cette mission.

Les données brutes des passages, résultats TRX, parcours WPF, journaux du pilote PDF et scripts de qualification se trouvent dans le répertoire privé de mission. Seules les images issues des dossiers synthétiques ont rejoint la galerie du dépôt.

## Liens et transmission

[Release v0.5.0](https://github.com/Roman-Cuisset/Moneta/releases/tag/v0.5.0) · [Version publique 0.4.0](https://github.com/Roman-Cuisset/Moneta/releases/tag/v0.4.0) · [Site officiel](https://moneta-site.pages.dev/) · [Notes bilingues de la 0.5.0](releases/0.5.0.md) · [Captures](screenshots/README.md) · [Transmission 0.6.0](VERSION_0_6_0_HANDOFF.md)
