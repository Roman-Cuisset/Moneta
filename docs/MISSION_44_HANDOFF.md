# Moneta 0.7.0 Alpha — Transmission à la mission 44

26 décembre 2026 · État après clôture de la mission 43 (développement fonctionnellement complet, **non publié**).

## Travaux réalisés en M43

- Intégration complète des services M42 dans WPF (`DocumentWorkspace`, `ProtectedSession`, `SessionLedgerProxy`, `WindowsSessionWatcher`).
- Brouillons scellés en RAM (`DraftSnapshot` v1) incluant opérations, ventilations, rapprochements, virements, pièces jointes, saisie rapide incomplète, sélection et historique Undo/Redo complet.
- Nouvelles interfaces harmonisées clair/sombre : `NewDocumentWindow` (choix non protégé / protégé), `PasswordDialog`, `SecurityCenterWindow`, `AttachmentsWindow`, écran verrouillé `MainWindow` avec nettoyage réel des vues.
- Styles globaux WPF `PasswordBox`, `RadioButton` et `RevealToggleButton` (icône œil vectorielle) dans `Themes/Controls.xaml`.
- Sauvegardes et restaurations protégées intégrées dans `MainWindow.Backups.cs` et `BackupHistoryWindow`.
- Correction complète des échéanciers d’emprunt (`ScheduleAmountSeries`, `TermsAt`, `LoanIntegration`) sans migration de schéma SQLite (schéma 12 inchangé).
- Correction typographique `ReleaseNotesDocument` (stack sans-serif + secours CJK).
- Localisation complète de **+131 clés** dans les **15 langues** + correction de la coquille `en-US` `L的original is retained.`.
- Qualification : 904/904 tests Debug & Release (0 erreur, 0 avertissement), 300/300 `DropDownTests`, 7/7 `SecurityLab crash`, 58/58 captures visuelles inspectées, 0 paquet vulnérable.

## Travaux restant obligatoirement pour M44

1. **Audit indépendant de sécurité** : primitives, nonces, clés, métadonnées, permissions, courses de fichiers, gestion mémoire et revue de l’intégration WPF (`ApplyLockedVisualState`, `SessionLedgerProxy`, `AttachmentTempManager`).
2. **Qualification destructrice et sous contrainte** :
   - Volume d’essai réellement saturé proche des limites (256 Mio dossier, 128 Mio pièces, 4 096 pièces, 64 Mio brouillons).
   - Pression mémoire sur VM 8 Gio RAM (dossier 100 000 opérations + pièces volumineuses).
   - Coupure brutale d’une VM de test pendant écriture, sauvegarde, restauration et rotation.
   - Vérification réelle des transitions Windows (verrouillage `Win+L`, veille prolongée, reprise).
   - Recette complète interactive de l’ordre `Modification → Undo → Redo → Verrouillage → Déverrouillage → Ctrl+S → Fermeture → Réouverture`.
3. **Qualification d’installation et de mise à jour** :
   - Installation propre Windows x64, désinstallation propre avec conservation des dossiers.
   - Mise à jour intégrée réelle depuis `0.6.0 Alpha` vers `0.7.0 Alpha` (migration préférences schéma 7 → 8).
   - Migration réelle sur copies synthétiques de dossiers schéma 10 et 11.
4. **Qualification finale et publication** (après GO explicite) :
   - Artefacts signés ECDSA P-256 (`moneta-update.json`), tag `v0.7.0`, release GitHub.
   - Actualisation du site officiel (`moneta-site`, 15 langues).
   - Actualisation de la fiche Moneta sur le site personnel (9 langues).
   - Relecture linguistique humaine si disponible (notamment nouvelles chaînes M43 et langues ajoutées en M38–M41).

Référence complète : [rapport M43](MISSION_43_REPORT.md) · [rapport M42](MISSION_42_REPORT.md).
