using System.Globalization;
using System.Security.Cryptography;
using Janus.Domain.Catalog;
using Janus.Domain.Holders;
using Janus.Domain.Network;
using Janus.Domain.Organizations;
using Janus.Domain.Subscriptions;

namespace Janus.Domain.Passes;

/// <summary>Support d'un titre numérique.</summary>
public static class PassKinds
{
    /// <summary>Téléphone : le code change toutes les quinze secondes.</summary>
    public const string Mobile = "MOBILE";
    /// <summary>Papier : le code ne change pas, la photo protège.</summary>
    public const string Paper = "PAPER";
    /// <summary>Toutes les valeurs.</summary>
    public static IReadOnlyList<string> All { get; } = [Mobile, Paper];
}

/// <summary>Titre signé par le serveur, tel que le porte un code QR (ADR-017 §2.1).</summary>
public sealed record PassTicket
{
    /// <summary>Société.</summary>
    public required string OrganizationCode { get; init; }
    /// <summary>Identifiant du support : c'est lui qu'on bloque.</summary>
    public required string CredentialCode { get; init; }
    /// <summary>Numéro du titre.</summary>
    public required long PassId { get; init; }
    /// <summary>Support (<see cref="PassKinds"/>).</summary>
    public required string Kind { get; init; }
    /// <summary>Famille du tarif (<see cref="ProfileNatures"/>).</summary>
    public required string ProfileNature { get; init; }
    /// <summary>Jours couverts (<see cref="ProductVariants"/>).</summary>
    public required string Variant { get; init; }
    /// <summary>Première journée de service.</summary>
    public required DateOnly FirstServiceDay { get; init; }
    /// <summary>Dernière journée de service.</summary>
    public required DateOnly LastServiceDay { get; init; }
    /// <summary>Fin de validité du support.</summary>
    public required DateTimeOffset ExpiresAt { get; init; }
    /// <summary>Prénom et initiale du nom.</summary>
    public required string DisplayName { get; init; }
    /// <summary>Année de naissance.</summary>
    public required int BirthYear { get; init; }
    /// <summary>Périmètre (<see cref="PassPerimeter"/>).</summary>
    public required string Perimeter { get; init; }
    /// <summary>Clé publique du téléphone ; vide pour le papier.</summary>
    public string DeviceKey { get; init; } = "";
}

/// <summary>Texte d'un titre : écriture, signature et lecture.</summary>
public static class PassTicketFormat
{
    /// <summary>Version du format.</summary>
    public const string Prefix = "JP1";
    /// <summary>Séparateur, interdit dans chaque champ.</summary>
    public const char Separator = '|';
    /// <summary>Longueur maximale d'un code lu : au-delà, il n'est même pas découpé.</summary>
    public const int MaxLength = 900;
    /// <summary>Longueur de l'identifiant d'un support (12 octets tirés au hasard, en base64url).</summary>
    public const int CredentialCodeLength = 16;
    /// <summary>Longueur maximale du nom affiché.</summary>
    public const int DisplayNameMaxLength = 24;

    private const string DayFormat = "yyyyMMdd";
    internal const int FieldCount = 15;

    /// <summary>
    /// Partie d'un code qui ne change pas quand le téléphone le renouvelle : deux lectures du même support se reconnaissent à elle. Rien
    /// n'est vérifié.
    /// </summary>
    public static string SupportOf(string code)
    {
        ArgumentNullException.ThrowIfNull(code);
        return string.Join(Separator, code.Split(Separator).Take(FieldCount));
    }

    /// <summary>Tire l'identifiant d'un nouveau support.</summary>
    public static string NewCredentialCode() => System.Buffers.Text.Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(12));

    /// <summary>Prénom et initiale du nom : de quoi reconnaître la personne, sans dire son nom à qui lit le code.</summary>
    public static string DisplayNameOf(HolderIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(identity);
        var first = identity.FirstName.Length > DisplayNameMaxLength - 3 ? identity.FirstName[..(DisplayNameMaxLength - 3)].TrimEnd() : identity.FirstName;
        return $"{first} {identity.LastName[..1]}.";
    }

    /// <summary>Écrit et signe un titre.</summary>
    /// <exception cref="ArgumentException">Champ impossible à écrire.</exception>
    public static string Sign(PassTicket ticket, ECDsa key)
    {
        ArgumentNullException.ThrowIfNull(ticket);
        string[] fields =
        [
            Prefix, ticket.OrganizationCode, ticket.CredentialCode, ticket.PassId.ToString(CultureInfo.InvariantCulture), KindCode(ticket.Kind),
            NatureCode(ticket.ProfileNature), VariantCode(ticket.Variant), Day(ticket.FirstServiceDay), Day(ticket.LastServiceDay),
            ticket.ExpiresAt.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture), ticket.DisplayName,
            ticket.BirthYear.ToString(CultureInfo.InvariantCulture), ticket.Perimeter, ticket.DeviceKey
        ];
        if (fields.Any(f => f.Contains(Separator, StringComparison.Ordinal)))
            throw new ArgumentException("A field contains the separator.", nameof(ticket));
        var text = string.Join(Separator, fields);
        return $"{text}{Separator}{PassKeys.Sign(text, key)}";
    }

    /// <summary>
    /// Lit un titre signé. La forme est vérifiée champ par champ ; la signature est rendue à part, avec le texte qu'elle couvre.
    /// Null pour tout autre texte.
    /// </summary>
    public static (PassTicket Ticket, string SignedText, string Signature)? Read(IReadOnlyList<string> fields)
    {
        ArgumentNullException.ThrowIfNull(fields);
        if (fields.Count != FieldCount || fields[0] != Prefix || !OrganizationCodes.IsValidOrganizationCode(fields[1])
            || fields[2].Length != CredentialCodeLength || !long.TryParse(fields[3], NumberStyles.None, CultureInfo.InvariantCulture, out var id)
            || KindOf(fields[4]) is not { } kind || NatureOf(fields[5]) is not { } nature || VariantOf(fields[6]) is not { } variant
            || !TryDay(fields[7], out var first) || !TryDay(fields[8], out var last)
            || !TrySeconds(fields[9], out var expires)
            || fields[10].Length is 0 or > DisplayNameMaxLength || !int.TryParse(fields[11], NumberStyles.None, CultureInfo.InvariantCulture, out var year)
            || !PassPerimeter.IsValid(fields[12]) || fields[13].Length != (kind == PassKinds.Mobile ? PassKeys.PointLength : 0))
            return null;
        return (new PassTicket
        {
            OrganizationCode = fields[1], CredentialCode = fields[2], PassId = id, Kind = kind, ProfileNature = nature, Variant = variant,
            FirstServiceDay = first, LastServiceDay = last, ExpiresAt = expires, DisplayName = fields[10], BirthYear = year, Perimeter = fields[12], DeviceKey = fields[13]
        }, string.Join(Separator, fields.Take(FieldCount - 1)), fields[FieldCount - 1]);
    }

    /// <summary>Lit un nombre de secondes depuis 1970, dans des bornes où une addition ne déborde pas.</summary>
    internal static bool TrySeconds(string text, out DateTimeOffset at)
    {
        at = default;
        if (!long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds) || seconds > 9_999_999_999)
            return false;
        at = DateTimeOffset.FromUnixTimeSeconds(seconds);
        return true;
    }

    private static string Day(DateOnly day) => day.ToString(DayFormat, CultureInfo.InvariantCulture);

    private static bool TryDay(string text, out DateOnly day) => DateOnly.TryParseExact(text, DayFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out day);

    private static string KindCode(string kind) => kind == PassKinds.Mobile ? "M" : "P";

    private static string? KindOf(string code) => code switch { "M" => PassKinds.Mobile, "P" => PassKinds.Paper, _ => null };

    private static string NatureCode(string nature) => nature switch
    {
        ProfileNatures.Civil => "C",
        ProfileNatures.School => "S",
        ProfileNatures.University => "U",
        ProfileNatures.Free => "F",
        _ => throw new ArgumentOutOfRangeException(nameof(nature), nature, "Unknown profile nature.")
    };

    private static string? NatureOf(string code) => code switch
    {
        "C" => ProfileNatures.Civil,
        "S" => ProfileNatures.School,
        "U" => ProfileNatures.University,
        "F" => ProfileNatures.Free,
        _ => null
    };

    private static string VariantCode(string variant) => variant == ProductVariants.AllDays ? "A" : "H";

    private static string? VariantOf(string code) => code switch { "A" => ProductVariants.AllDays, "H" => ProductVariants.SundaysAndHolidays, _ => null };
}

/// <summary>Périmètre écrit dans un code : <c>*</c> pour tout le réseau, sinon <c>LIGNE:SECTION,SECTION;LIGNE:SECTION</c>.</summary>
public static class PassPerimeter
{
    /// <summary>Tout le réseau.</summary>
    public const string WholeNetwork = "*";
    /// <summary>Longueur maximale : au-delà, le code serait trop dense pour un téléphone ordinaire, et le produit ne se vend qu'au guichet.</summary>
    public const int MaxLength = 160;

    /// <summary>Écrit un périmètre ; null s'il est trop long pour un code.</summary>
    public static string? Write(SubscriptionPerimeter perimeter)
    {
        ArgumentNullException.ThrowIfNull(perimeter);
        if (perimeter.WholeNetwork)
            return WholeNetwork;
        var text = string.Join(';', perimeter.Lines.Select(l => $"{l.LineId}:{string.Join(',', l.SectionIds)}"));
        return text.Length > MaxLength ? null : text;
    }

    /// <summary>Indique que le texte est un périmètre.</summary>
    public static bool IsValid(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text == WholeNetwork
            || (text.Length is > 0 and <= MaxLength && text.Split(';').All(l => l.Split(':') is [var line, var sections]
                && NetworkCodes.IsValid(line) && sections.Split(',').All(s => NetworkCodes.IsValid(s))));
    }

    /// <summary>Le périmètre couvre-t-il cette ligne et cette section ?</summary>
    public static bool Covers(string text, string lineCode, string sectionCode)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text == WholeNetwork
            || text.Split(';').Any(l => l.Split(':') is [var line, var sections] && line == lineCode && sections.Split(',').Contains(sectionCode, StringComparer.Ordinal));
    }
}
