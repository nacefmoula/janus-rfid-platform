namespace Janus.Domain.Offline;

/// <summary>Capacités de l'application JANUS sur la carte DESFire (ADR-009 §2.1, ADR-010 §5).</summary>
public static class CardLayout
{
    /// <summary>Nombre maximal d'abonnements (fichier 02 « Contrats »).</summary>
    public const int MaxContracts = 4;
    /// <summary>Nombre d'enregistrements du fichier cyclique 04 « Événements ».</summary>
    public const int PassageRecordCapacity = 3;
}

/// <summary>Usage fait de la carte par un passage (contrat de lot v2 : NONE ou CONTRACT).</summary>
public enum PassageUsage
{
    /// <summary>Aucun usage : passage refusé.</summary>
    None = 0,
    /// <summary>Abonnement valable : passage accepté.</summary>
    Contract = 1
}

/// <summary>Issue de l'authentification de la carte par le module de sécurité (étape 1).</summary>
public enum CardAuthenticationStatus
{
    /// <summary>Authentification AES réussie : la carte est authentique et lisible.</summary>
    Authenticated = 0,
    /// <summary>Authentification refusée (clé inconnue, carte clonée, carte d'une autre application).</summary>
    Failed = 1,
    /// <summary>Module de sécurité (SAM) absent ou en panne : incident d'exploitation, pas de fraude.</summary>
    SecureModuleUnavailable = 2
}

/// <summary>Contrôle commun des codes opaques (lignes, sections, profils, produits, équipements).</summary>
internal static class OfflineCodes
{
    public static string Require(string? value, string paramName)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new ArgumentException("Code must not be empty.", paramName);
        return value.Trim();
    }
}
