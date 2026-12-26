# Transmission vers la mission 47

La base de développement 0.8.0 Alpha utilise le schéma SQLite 13. Les définitions de champs et leurs valeurs appartiennent au dossier. Leur identité est indépendante de leur libellé. Les valeurs d’opération sont enregistrées dans la même transaction que l’écriture. Les modèles de tiers utilisent leur catalogue existant et restent inactifs dans le calendrier.

Pour les travaux de portefeuille, conserver les transactions comptables, les positions, les prix d’acquisition et les valorisations comme données distinctes. Les champs supplémentaires ne constituent pas un registre de positions. Les expressions de M46 n’écrivent que leurs champs numériques dans la devise native de l’opération.

Réutiliser la migration sur copie, la sauvegarde, le test de restauration et la validation des dossiers protégés avant toute nouvelle évolution du schéma. [Rapport M46](MISSION_46_REPORT.md) · [Format](FILE_FORMATS.md)

Les cas BankPerfect restant ouverts demandent une preuve dédiée sur un dossier synthétique. Relever un `whoN` créé par la version native avec montant, mode et catégorie explicites, un Extra utilisateur distinct des UID internes, puis le comportement des comptes virtuels dans les soldes, relevés et rapports. Relever le déclenchement et le périmètre exacts du masquage des opérations.
