using System.Globalization;
using System.Text.RegularExpressions;

namespace Janus.Domain.Accounting;

/// <summary>Règles de saisie de la comptabilité.</summary>
public static partial class AccountingRules
{
    /// <summary>Longueur maximale d'un numéro de compte.</summary>
    public const int AccountMaxLength = 12;
    /// <summary>Taux de TVA maximal, en pour mille.</summary>
    public const int MaxVatPermille = 300;
    /// <summary>Longueur maximale d'une explication.</summary>
    public const int NoteMaxLength = 300;
    /// <summary>Plus grand montant accepté dans une saisie, en millimes : un milliard de dinars.</summary>
    public const long MaxMillimes = 1_000_000_000_000;

    /// <summary>Numéros de compte et TVA proposés à une société neuve. La société les remplace par les siens.</summary>
    public static AccountingSettings Defaults(int organizationId) => new()
    {
        OrganizationId = organizationId,
        Version = 0,
        CashAccount = "541",
        BankAccount = "532",
        CardAccount = "531",
        SalesAccount = "706",
        DeferredAccount = "472",
        VatAccount = "4367",
        DifferenceAccount = "636",
        VatPermille = 70,
        Reason = "Valeurs proposées",
        CreatedBy = "JANUS"
    };

    /// <summary>Indique qu'un numéro de compte est valable : 2 à 12 chiffres.</summary>
    public static bool IsAccount(string? account) => account is not null && AccountPattern().IsMatch(account);

    /// <summary>
    /// Lit un mois <c>yyyy-MM</c>, de 2000 à 2199 : son premier jour. Au-delà, les calculs sur le mois d'avant ou d'après sortiraient
    /// du calendrier.
    /// </summary>
    public static bool TryParseMonth(string? text, out DateOnly month) =>
        DateOnly.TryParseExact(text, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out month) && month.Year is >= 2000 and < 2200;

    /// <summary>Dernier jour d'un mois.</summary>
    public static DateOnly EndOf(DateOnly month) => month.AddMonths(1).AddDays(-1);

    [GeneratedRegex(@"\A[0-9]{2,12}\z", RegexOptions.CultureInvariant)]
    private static partial Regex AccountPattern();
}
