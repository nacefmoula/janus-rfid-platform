namespace Janus.Api.Tests;

/// <summary>
/// Les tests du catalogue et des porteurs ne tournent jamais en même temps. Depuis le lot 7.1c, <c>HolderProofs</c>
/// référence <c>Profiles</c> : le <c>TRUNCATE "Profiles" CASCADE</c> de <c>Cat11</c> (propriétaire, transaction annulée)
/// verrouille aussi les tables des porteurs, et un ajout de justificatif concurrent (verrou sur <c>HolderProofs</c>, puis
/// contrôle de clé étrangère sur <c>Profiles</c>) provoque un interblocage PostgreSQL (40P01).
/// </summary>
[CollectionDefinition(Name)]
public sealed class ProfilesAndHoldersCollection
{
    /// <summary>Nom de la collection.</summary>
    public const string Name = "Profils et porteurs";
}
