# Cotations d’investissement

Moneta 0.8.0 Alpha accepte la saisie manuelle et l’import CSV de cours journaliers. Les cours restent dans le dossier. Ils comprennent la devise de l’instrument, la date de cotation, la source, l’heure de marché si connue et l’heure d’ajout ou de correction. Une observation est unique par instrument et jour. Une date sans nouveau cours utilise le dernier cours admissible antérieur avec un signalement d’ancienneté. Une date sans cours admissible laisse la valeur indisponible.

## Format CSV

Utilisez UTF-8, une virgule comme séparateur et un point pour les décimales. Les champs peuvent être entourés de guillemets CSV, par exemple quand la source contient une virgule. Les dates suivent ISO 8601. Le prix est strictement positif, avec au plus douze décimales. `observed_at` est vide ou de la forme `AAAA-MM-JJThh:mm:ss±hh:mm`. La date locale de cette heure doit correspondre au jour de cotation.

```csv
asset_id,date,currency,price,source,observed_at
9ad35a97-e152-43c7-ad9f-6cb403fde36c,2026-12-23,EUR,42.235,"Source fictive, clôture",2026-12-23T17:35:00+01:00
```

Remplacez l’UUID fictif par l’**Identifiant de l’instrument** affiché dans sa fiche et utilisez sa devise de cotation. Un lot peut contenir jusqu’à 50 000 lignes et occuper jusqu’à 16 Mio. Une ligne invalide ou un doublon rejette l’ensemble. Pour remplacer un cours déjà enregistré, utilisez **Modifier**. Le CSV d’export des investissements est un rapport et suit son propre format.

## Fournisseurs examinés

| Source | Accès et décision pour la distribution |
| --- | --- |
| Alpha Vantage | Clé individuelle, quota gratuit et droits distincts pour les offres de marché différé ou temps réel. Les conditions publiques consultées ne couvrent pas directement l’intégration distribuée retenue ici. [Conditions](https://www.alphavantage.co/terms_of_service/) · [Politique de données de marché](https://www.alphavantage.co/realtime_data_policy/) |
| CoinGecko | L’offre Demo demande un compte et une clé. L’attribution et les droits de redistribution dépendent de l’usage et de l’offre. [Inscription Demo](https://support.coingecko.com/articles/9471335603-user-guide-how-to-sign-up-for-coingecko-demo-api-and-generate-an-api-key) · [Licences](https://support.coingecko.com/articles/1043089972-what-are-the-differences-between-commercial-and-custom-licenses) |
| Kraken | L’API publique fournit une profondeur limitée de bougies et une bougie en cours. Les conditions EEE couvrent les données de prix et prévoient une permission pour d’autres usages. [API historique](https://docs.kraken.com/exchange/guides/general/historical-data) · [Conditions EEE](https://assets-cms.kraken.com/files/51n36hrp/facade/e7cb2e6758f56b3eaa044d4b0b8097f2d1252a63.pdf#page=19) |
| FRED | L’API emploie une clé. Les droits des séries tierces et l’attribution se vérifient série par série, et le catalogue ne constitue pas une couverture universelle par instrument. [Conditions API](https://fred.stlouisfed.org/docs/api/terms_of_use.html) · [Conditions des séries](https://fred.stlouisfed.org/legal/terms/) |

Cette version n’active aucun fournisseur automatique de cours d’actifs et ne promet aucune fréquence de publication. Le code définit un contrat de fournisseur prenant un identifiant public, une place éventuelle, une devise et une date. Le service borne la durée, propage l’annulation et vérifie la correspondance et le contenu d’une observation avant de la retourner. Le stockage local des observations est le cache prévu côté dossier. L’adaptateur et la politique de rafraîchissement restent à qualifier si un accord d’usage le permet.

**Compléter les taux** concerne le change historique. Cette commande utilise les [fournisseurs de change existants](OFFICIAL_RATE_PROVIDERS.md). Les fournisseurs de change reçoivent leurs demandes habituelles de publications datées. Les quantités, valeurs de portefeuille, identifiants de dossier et écritures restent locaux.
