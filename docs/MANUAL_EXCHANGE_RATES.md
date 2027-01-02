# Taux manuel d’un virement

Dans un virement multidevise, choisissez les deux comptes, saisissez le débit et vérifiez la date du change. **Saisir un taux manuel…** ouvre la saisie dans le sens de la devise débitée vers la devise créditée. Renseignez le montant en devise créditée pour une unité de devise débitée. Moneta demande un taux strictement positif et un montant crédité représentable dans la précision de la devise. La prévisualisation montre le sens direct, l’inverse et le montant crédité après arrondi au pair.

Après confirmation, la fenêtre renseigne le crédit, la source **Taux manuel** et mémorise le **taux déclaré** saisi par l’utilisateur (`Transfers.declared_rate`, introduit au **schéma SQLite 15** en Mission 58). La validation prépare les deux mouvements liés dans le brouillon, puis **Ctrl+S** les enregistre.

## Distinction stricte : taux déclaré, taux effectif, arrondi et frais (M58)

- **Montants natifs faisant foi :** les montants débités et crédités stockés dans `Transactions` demeurent l’unique vérité comptable ; aucun recalcul rétroactif n’est jamais effectué sur les virements existants (les virements historiques v5–v14 conservent `declared_rate = NULL`).
- **Taux déclaré (`Transfers.declared_rate`) :** valeur décimale canonique strictement positive saisie par l’utilisateur (interdite en même devise). Elle est effacée si l’utilisateur modifie manuellement les montants après coup afin de ne jamais afficher un taux déclaré contredit par la saisie.
- **Taux effectif :** rapport exact `crédit / débit` hors frais dérivé des deux montants enregistrés.
- **Écart d’arrondi monétaire :** différence affichée entre `crédit réel` et `débit × taux déclaré` lorsqu’un taux déclaré est présent.
- **Frais séparés :** comptabilisés dans leur propre jambe de frais sans altérer ni le taux déclaré ni le taux effectif principal.
- **Source et date du taux :** conservées explicitement (`rate_source`, `exchange_date`) indépendamment du cache officiel.

L’estimation officielle en cache conserve sa propre ligne, sa source et sa date d’effet. L’application du taux manuel est explicite et le cours officiel reste en cache. Si la cotation officielle manque, l’estimation reste indisponible. La date respecte les dates d’introduction connues de `CurrencyHistory`. Les autres écritures et les valorisations continuent d’utiliser leurs données et règles historiques.

La saisie s’applique au crédit déduit d’un débit. Lors de la conversion d’une écriture créditrice existante en virement, le crédit historique reste la donnée imposée par ce parcours. Un catalogue autonome de cotations manuelles réutilisables reste hors périmètre 1.0.0.
