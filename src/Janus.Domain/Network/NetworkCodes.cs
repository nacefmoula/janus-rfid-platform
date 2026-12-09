namespace Janus.Domain.Network;

/// <summary>
/// Format des codes de ligne et de section (ADR-010 §2.2, lot 7.1a) : 1 à 16 caractères, majuscules ASCII, chiffres et
/// tirets, commençant par une lettre ou un chiffre (« 3 », « 264 », « S01 »). Le même format est imposé en base par des
/// contraintes CHECK. Un code est l'identité stable d'une ligne ou d'une section : il ne change jamais et n'est jamais
/// donné à une autre ligne ou à une autre section.
/// </summary>
public static class NetworkCodes
{
    /// <summary>Expression régulière PostgreSQL équivalente, utilisée par les contraintes CHECK.</summary>
    public const string SqlPattern = "^[A-Z0-9][A-Z0-9-]{0,15}$";

    /// <summary>Normalise un code saisi (espaces retirés, majuscules invariantes) ; null si vide.</summary>
    public static string? Normalize(string? code) =>
        string.IsNullOrWhiteSpace(code) ? null : code.Trim().ToUpperInvariant();

    /// <summary>Indique si un code normalisé est valide.</summary>
    public static bool IsValid(string? code)
    {
        if (code is null || code.Length == 0 || code.Length > JanusSchemaLimits.NetworkCodeMaxLength)
            return false;
        if (!IsUpperAlphanumeric(code[0]))
            return false;
        return code.All(c => IsUpperAlphanumeric(c) || c == '-');
    }

    /// <summary>Normalise un nom lisible (espaces de bord retirés) ; null s'il est vide, trop long ou contient un caractère de contrôle.</summary>
    public static string? NormalizeName(string? name)
    {
        var trimmed = name?.Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed.Length > JanusSchemaLimits.NetworkNameMaxLength || trimmed.Any(char.IsControl))
            return null;
        return trimmed;
    }

    private static bool IsUpperAlphanumeric(char c) => c is (>= 'A' and <= 'Z') or (>= '0' and <= '9');
}
