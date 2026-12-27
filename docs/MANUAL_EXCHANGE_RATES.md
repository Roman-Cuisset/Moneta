# Taux manuel d’un virement

Dans un virement multidevise, choisissez les deux comptes, saisissez le débit et vérifiez la date du change. **Saisir un taux manuel…** ouvre la saisie dans le sens de la devise débitée vers la devise créditée. Renseignez le montant en devise créditée pour une unité de devise débitée. Moneta demande un taux strictement positif et un montant crédité représentable dans la précision de la devise. La prévisualisation montre le sens direct, l’inverse et le montant crédité après arrondi au pair.

Après confirmation, la fenêtre renseigne le crédit et la source **Taux manuel**. La validation prépare les deux mouvements liés dans le brouillon, puis **Ctrl+S** les enregistre. La consultation du virement montre sa date de change, la source déclarée, les montants et le rapport effectif. Ce rapport est déterminé par les montants natifs enregistrés et peut différer du taux saisi avant arrondi. Une modification ou une suppression passe par les commandes protégées du virement. Un virement rapproché reste en consultation.

L’estimation officielle en cache conserve sa propre ligne, sa source et sa date d’effet. L’application du taux manuel est explicite et le cours officiel reste en cache. Si la cotation officielle manque, l’estimation reste indisponible. La date respecte les dates d’introduction connues de `CurrencyHistory`. Les autres écritures et les valorisations continuent d’utiliser leurs données et règles historiques.

La saisie s’applique au crédit déduit d’un débit. Lors de la conversion d’une écriture créditrice existante en virement, le crédit historique reste la donnée imposée par ce parcours. Un historique autonome de cotations manuelles réutilisables et la conservation séparée de la valeur exacte du taux avant arrondi restent ouverts.
