namespace Janus.Domain.Terminals;

/// <summary>
/// Types d'équipement enrôlé (lot 7.2a, ADR-010 §6.1, décision G2). Le type est fixé à l'enrôlement et ne change jamais
/// (trigger d'identité) : une borne n'appelle jamais une route de guichet, un guichet jamais une route de borne (403).
/// Valeurs contractuelles (contrainte <c>CK_Terminals_EquipmentType</c>).
/// </summary>
public static class EquipmentTypes
{
    /// <summary>Borne de validation embarquée.</summary>
    public const string Terminal = "TERMINAL";
    /// <summary>Guichet de vente : il signe chaque vente avec sa clé de journal.</summary>
    public const string Counter = "COUNTER";

    /// <summary>Toutes les valeurs.</summary>
    public static IReadOnlyList<string> All { get; } = [Terminal, Counter];

    /// <summary>Normalise un type saisi (TERMINAL par défaut) ; null s'il est inconnu.</summary>
    public static string? Normalize(string? type) => (type?.Trim().ToUpperInvariant() ?? Terminal) switch
    {
        Terminal => Terminal,
        Counter => Counter,
        _ => null
    };
}
