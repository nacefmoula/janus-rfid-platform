namespace Janus.Domain.Accounts;

/// <summary>
/// Rôles d'un compte nominatif (ADR-011). Un compte a un seul rôle, fixé à sa création : changer de métier, c'est changer
/// de compte. Valeurs contractuelles (contrainte <c>CK_Accounts_Role</c>).
/// </summary>
public static class AccountRoles
{
    /// <summary>Responsable d'exploitation de la société.</summary>
    public const string Manager = "MANAGER";
    /// <summary>Agent de guichet.</summary>
    public const string CounterClerk = "COUNTER_CLERK";
    /// <summary>Contrôleur à bord.</summary>
    public const string Inspector = "INSPECTOR";
    /// <summary>Comptable.</summary>
    public const string Accountant = "ACCOUNTANT";
    /// <summary>Voyageur, lié à une fiche client.</summary>
    public const string Traveller = "TRAVELLER";
    /// <summary>Administrateur de la plateforme : il gère les sociétés et ne lit aucune donnée d'exploitation.</summary>
    public const string Platform = "PLATFORM";

    /// <summary>Toutes les valeurs.</summary>
    public static IReadOnlyList<string> All { get; } = [Manager, CounterClerk, Inspector, Accountant, Traveller, Platform];

    /// <summary>Rôles des agents d'une société (jamais le voyageur ni la plateforme).</summary>
    public static IReadOnlyList<string> Staff { get; } = [Manager, CounterClerk, Inspector, Accountant];

    /// <summary>Rôles qui doivent activer un second facteur : ils voient des montants ou donnent des accès.</summary>
    public static IReadOnlyList<string> SecondFactorRequired { get; } = [Manager, Accountant, Platform];

    /// <summary>Normalise un rôle saisi ; null s'il est inconnu.</summary>
    public static string? Normalize(string? role)
    {
        var normalized = role?.Trim().ToUpperInvariant();
        return normalized is not null && All.Contains(normalized) ? normalized : null;
    }

    /// <summary>
    /// Rôles qu'un créateur peut donner. La plateforme ne crée que des responsables (elle n'a pas accès aux données d'une
    /// société) ; un responsable crée les agents de sa société ; les autres rôles ne créent aucun compte.
    /// </summary>
    public static IReadOnlyList<string> CreatableBy(string creatorRole) => creatorRole switch
    {
        Platform => [Manager],
        Manager => Staff,
        _ => []
    };
}
