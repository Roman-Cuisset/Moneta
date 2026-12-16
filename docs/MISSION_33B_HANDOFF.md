# Moneta · reprise de la 0.4.0 Alpha après la mission 33A

## Point de départ

Reprendre la branche `main` de Roman-Cuisset/Moneta. Vérifier `git status -sb`, `git log -3 --oneline` et `git ls-remote origin refs/heads/main`. Les travaux 33A suivent la mission 32 (`472a0a3`, `c554d99`). La dernière Alpha publiée reste la 0.3.0. Aucun changement de version de distribution, de site ou de tag dans cette mission. La qualification de publication relève de la mission 34.

Solution C# .NET 10, WPF, SQLite, Windows. L’interface localise ses chaînes via `src/Moneta.Localization/Resources/Strings{,.en-US}.resx`. Pour les visuels, réutiliser les ressources WPF de Moneta. Les documents [parité](FUNCTIONAL_PARITY.md) et [menus](UI_MENU_MAP.md) distinguent manuel BankPerfect, fichiers historiques et comportements constatés. Aucun emprunt de ressources propriétaires.

## Parcours disponibles

| Entrée du registre | Périmètre |
| --- | --- |
| Ctrl+C, Ctrl+X, Ctrl+V et menu Dupliquer | Presse-papiers interne au dossier et duplication. La coupe reste sans effet avant collage. Déplacement direct par le menu. Même devise native obligatoire. |
| Ctrl+M et Ctrl+R | Modifier ou remplacer un champ descriptif sur la sélection visible, aperçu avant application. Le remplacement est littéral et ignore la casse. Changer la catégorie retire la sous-catégorie, indiqué dans l’aperçu. |
| F2 | Saisies successives dans la fenêtre existante, récapitulatif final et publication d’un lot. Annuler la série abandonne le lot. |
| F6 | Ventiler sur des catégories existantes. Valeurs positives ou pourcentages, arrondi au plus proche avec demi-unité éloignée de zéro. La dernière part peut reprendre le reste exact affiché. Retirer puis ajouter pour corriger. |
| Opérations et contexte | Convertir une opération non pointée en virement lié avec frais facultatifs. Ajouter à l’échéancier depuis une ligne simple. |
| Opérations | Créer, appliquer à la date du jour ou retirer un modèle du compte courant. |
| Ctrl+E | Échéance simple ou de virement. Option par plan pour proposer un lot de brouillons à l’ouverture. Aucun enregistrement sans Ctrl+S. |

Les raccourcis du registre ne capturent pas ceux des champs de texte. La sélection multiple et la suppression confirmée existaient déjà. La suppression étend une jambe au virement entier. Les autres actions de lot refusent les jambes et les frais. La sélection reste bornée à la page affichée (100 lignes). Les raccourcis de presse-papiers sont des choix Moneta. Ctrl+D reste réservé à la conversion de devises historique.

## Où intervenir

- `src/Moneta.App/MainWindow.xaml`, `MainWindow.Advanced.cs`, `AdvancedWindow.cs`, `TransactionWindow.xaml.cs`, `TransferWindow.xaml.cs` et `ScheduleEditorWindow.xaml[.cs]` contiennent les commandes, les dialogues et les contrôles de devise. `DocumentWorkspace` pilote l’enregistrement.
- Dans `src/Moneta.Core/Presentation`, lire d’abord `MainViewModel.Advanced.cs`, `.References.cs`, `.Automatic.cs`, `.Scheduling.cs`, `.Transfers.cs` et `.History.cs`. Valider avant de publier, préparer les pages et les soldes via `PublishLedgerChanges`. Les actions utilisent des différences de collections. L’historique de brouillon s’arrête à la sauvegarde, au changement de dossier ou aux frontières protégées. Respecter les limites mémoire du [journal](UNDO_REDO.md).
- `FinancialDocument`, `Allocation`, `FinancialReports` et `Scheduling` définissent les données. Dans `src/Moneta.Infrastructure/Storage`, suivre `MonetaFile.cs`, `MonetaFile.Allocations.cs`, `.References.cs`, `.Ledger.cs`, `.Search.cs`, `.ReportReads.cs`, `.Scheduling.cs` et `MonetaBackup.cs`. Les sauvegardes et migrations sont décrites dans [FILE_FORMATS](FILE_FORMATS.md).
- Les essais 33A sont dans `tests/Moneta.Tests/AdvancedTests.cs` (classe partielle FinancialReportsTests) et `tests/Moneta.DropDownTests/AdvancedMatrix.cs`.

## Invariants et limites

1. Les soldes incluent le solde initial et une écriture native par mouvement. Les parts ne sont pas des écritures. En recherche, retourner le parent une fois. En rapport, substituer les parts au parent, avec identité composée de l’UUID et du rang. Les virements internes sont exclus des flux de dépenses et les frais restent séparés. Les rapports convertissent chaque flux séparément, ce qui peut introduire un écart d’arrondi avec une conversion globale. Les 50 000 flux maximum incluent les parts.
2. Le schéma 9 ajoute la table stricte `Allocations`. Migrer 1 à 8 sur copie avec sauvegarde préalable. Ne jamais ouvrir la copie v9 avec une ancienne Alpha. Contrôler à la relecture SQL les rangs, parents, totaux et liens. Conserver les rapports figés et les décisions historiques tels quels.
3. Déplacement et conversion créent de nouvelles identités. Une source déjà enregistrée devient une ligne supprimée conservée pour l’historique. Une source en brouillon est retirée. La conversion reprend date, sens, compte et montant source. L’interface prévient de la perte du tiers, de la catégorie et du moyen de paiement. La contrepartie étrangère exige son montant natif explicite. Le rapport des deux montants est figé hors frais. Refuser les lignes rapprochées, les comptes archivés, les brouillons de rapprochement et les liens protégés. Déplacement et conversion exigent NP. Pour convertir ou programmer une ligne ventilée, retirer d’abord sa ventilation.
4. Le traitement automatique se limite aux 100 premières échéances dues des séries activées. Vérifier la liste, publier en bloc, conserver le curseur et la décision dans la même transaction. Une occurrence incompatible bloque le lot. Les modèles sont des plans suspendus, hors calendrier. Les montants des virements automatiques sont fixes. Pour un change variable, utiliser la confirmation manuelle.
5. Pour les référentiels, appeler `RenameReference`, `MergeReference`, `DeleteReference` avec `ReferenceKind` et UUID. Une sous-catégorie est une catégorie avec parent. Une fusion exige le même parent et une source sans enfant. Traiter les feuilles en premier. Les références des écritures hors page, des parts, des budgets et des conditions actives sont prises en compte. Les références des opérations supprimées, archivées ou rapprochées bloquent une modification. La suppression ou fusion est également refusée si un instantané de rapprochement, même rouvert, conserve cet UUID. Ne pas modifier directement les listes du document. La couche SQL vérifie les retraits explicites et les clés étrangères. L’interface devra expliquer les blocages et le coût possible des très grosses réaffectations.
6. Les filtres, colonnes et séries de graphiques sont des préférences d’affichage. Ne jamais y faire dépendre la comptabilité ni réécrire un rapport figé. Les agrégations multidevises restent soumises à la [politique de change](CURRENCIES_AND_SETTINGS.md). Une valeur non convertible ne vaut pas zéro.

## Mission 33B à planifier avec DeepSeek

- Construire les interfaces des catégories, sous-catégories, tiers et modes de paiement. Prévoir un aperçu des usages et des protections. Réutiliser les services ci-dessus et les validations de `FinancialRules`.
- Compléter le relevé multicomptes, les filtres enregistrés, les colonnes personnalisables et les champs supplémentaires. Examiner `LedgerSearch`, `MainWindow.Search.cs`, `MainWindow.RegisterAppearance.cs` et `SettingsStore.cs`.
- Dans **Totaux → Graphiques**, rendre sélectionnable chaque série ou catégorie. Prévoir une sélection personnalisée, **Tout sélectionner**, **Tout désélectionner**, une actualisation immédiate et un état vide lisible. Mémoriser par dossier et type de vue avec des identifiants stables, gérer renommages, suppressions et nouvelles séries. Distinguer le total général du total affiché si ce dernier est proposé. Examiner `ReportsWindow` et `ReportPlots.cs`.
- Prévoir calculatrice intégrée et indépendante, bloc-notes, numérotation des chèques, inventaire des commandes encore grisées (`UnavailableMenuItem`) et finitions secondaires FR/EN clair/sombre. Garder la protection par mot de passe pour la 0.7.0.
- Mission 34 pour les campagnes physiques, la qualification générale et une éventuelle publication expressément autorisée. Aucune campagne physique supplémentaire effectuée en 33A.

## Reproduction sous PowerShell

Utiliser le SDK 10.0.401 et uniquement des dossiers synthétiques. Restaurer les dépendances une fois sur une machine neuve avec `dotnet restore Moneta.slnx`.

```powershell
foreach ($configuration in 'Debug','Release') {
    dotnet build Moneta.slnx -c $configuration --no-restore -m:1 -nr:false -p:UseSharedCompilation=false
    if ($LASTEXITCODE) { throw 'Build' }
    dotnet test Moneta.slnx -c $configuration --no-build --no-restore -m:1 --logger "trx;LogFileName=$configuration.trx" --results-directory private/mission-33a
    if ($LASTEXITCODE) { throw 'Tests' }
}
$env:MONETA_BP_TEST_LOAD = '50000'
try {
    dotnet test tests/Moneta.Tests -c Release --no-build --no-restore --filter FullyQualifiedName~BankPerfectLoadTests --logger "console;verbosity=detailed"
} finally {
    Remove-Item Env:MONETA_BP_TEST_LOAD
}
foreach ($configuration in 'Debug','Release') {
    dotnet run --project tests/Moneta.DropDownTests -c $configuration --no-build -- --advanced private/mission-33a/captures
}
```

## Qualification sur données synthétiques

Le code et les tests 33A sont dans `0ea953059b7e7948ecfb01e83a3420394003acd2`. Résultats finaux du 16 décembre 2026 sous Windows 11 avec .NET 10.0.401.

| Vérification | Debug | Release |
| --- | --- | --- |
| Compilation de la solution | 0 erreur, 0 avertissement | 0 erreur, 0 avertissement |
| MSTest | 775/775, 0 ignoré, 2 min 24 s | 775/775, 0 ignoré, 1 min 51 s |
| Rendus WPF synthétiques | 12/12 | 12/12 |

Les dix nouveaux cas couvrent notamment l’arrondi, le rapport figé après retrait des parts, la restauration, les deux types de conversion, le déplacement, les échéances en fin de mois, les doublons, les références historiques, le refus sur R, la migration 8 → 9 et le rollback d’une ventilation invalide après écriture SQL. La vérification des versions futures emploie désormais la version courante plus un. Les résultats locaux finaux sont dans `private/mission-33a/final-Debug.trx` et `final-Release.trx`.

Le cas Release `BankPerfectLoadTests.SyntheticRegisterRoundTripsAtSelectedVolume` a été exécuté avec 50 000 écritures, dont 500 virements liés. Il vérifie l’empreinte de la source, la provenance, les compteurs après réouverture et le cycle de sauvegarde et restauration. Mesure unique sous charge, aperçu 1,09 s, import contrôlé avec aperçu 111,84 s, dont sauvegarde 18,88 s et restauration 29,37 s. Le fichier cible occupe 50 270 208 octets. Ce protocole ne mesure pas la latence de la fenêtre WPF. Le passage à 50 000 a précédé les derniers contrôles de références historiques et la correction du test de format futur. Les suites finales utilisent le volume par défaut du test.

Le pilote WPF Windows a rendu Ventilation, Remplacement et Échéance dans les deux langues et les deux thèmes. Il vérifie aussi la présence du texte remplacé dans l’aperçu. Les captures de données fictives restent locales dans `private/mission-33a/captures`. Les gestes physiques, lecteurs d’écran, variations réelles de résolution et de DPI et les parcours d’installation restent hors de cette campagne. Aucun nouveau contrôle réseau des fournisseurs n’est revendiqué.
