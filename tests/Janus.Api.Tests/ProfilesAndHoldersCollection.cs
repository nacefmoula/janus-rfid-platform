namespace Janus.Api.Tests;

/// <summary>
/// Les tests du catalogue et des porteurs ne tournent jamais en même temps. Depuis le lot 7.1c, <c>HolderProofs</c>
/// référence <c>Profiles</c> : le <c>TRUNCATE "Profiles" CASCADE</c> de <c>Cat11</c> (propriétaire, transaction annulée)
/// verrouille aussi les tables des porteurs, et un ajout de justificatif concurrent (verrou sur <c>HolderProofs</c>, puis
/// contrôle de clé étrangère sur <c>Profiles</c>) provoque un interblocage PostgreSQL (40P01).
/// Depuis le lot 7.2a, la cascade de <c>Profiles</c>, <c>Holders</c> et <c>HolderProofs</c> atteint aussi <c>Sales</c>,
/// <c>SaleAnomalies</c>, <c>CardHolders</c> et <c>EdgeSettlements</c> (règlement d'une vente au guichet) : les classes qui
/// écrivent ces tables (<c>CounterSaleTests</c>, <c>EdgeBatchReceptionTests</c>, <c>EdgeSettlementTests</c>) rejoignent la
/// collection pour la même raison. Les autres classes ne font que lire ces tables, ou utilisent leur propre base.
/// </summary>
[CollectionDefinition(Name)]
public sealed class ProfilesAndHoldersCollection
{
    /// <summary>Nom de la collection.</summary>
    public const string Name = "Profils et porteurs";
}
