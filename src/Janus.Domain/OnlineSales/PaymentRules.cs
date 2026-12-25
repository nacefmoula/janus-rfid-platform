namespace Janus.Domain.OnlineSales;

/// <summary>Prestataires de paiement (ADR-018, décision 9).</summary>
public static class PaymentProviders
{
    /// <summary>Simulateur, en développement seulement : aucun argent.</summary>
    public const string Simulated = "SIMULATED";
    /// <summary>Flouci.</summary>
    public const string Flouci = "FLOUCI";
    /// <summary>Toutes les valeurs.</summary>
    public static IReadOnlyList<string> All { get; } = [Simulated, Flouci];
}

/// <summary>États d'un paiement.</summary>
public static class PaymentStatuses
{
    /// <summary>Page ouverte, sans réponse définitive.</summary>
    public const string Pending = "PENDING";
    /// <summary>Payé, et le titre est délivré.</summary>
    public const string Paid = "PAID";
    /// <summary>Refusé ou abandonné.</summary>
    public const string Failed = "FAILED";
    /// <summary>Payé sans titre à délivrer : à rembourser.</summary>
    public const string ToRefund = "TO_REFUND";
    /// <summary>Toutes les valeurs.</summary>
    public static IReadOnlyList<string> All { get; } = [Pending, Paid, Failed, ToRefund];
}

/// <summary>Moyens de paiement, tels que le prestataire les annonce.</summary>
public static class OnlinePaymentMethods
{
    /// <summary>Carte bancaire ou postale.</summary>
    public const string Card = "CARD";
    /// <summary>Application de paiement mobile, dont D17.</summary>
    public const string Mobile = "MOBILE";
    /// <summary>Portefeuille du prestataire.</summary>
    public const string Wallet = "WALLET";
    /// <summary>Non précisé.</summary>
    public const string Unknown = "UNKNOWN";
    /// <summary>Toutes les valeurs.</summary>
    public static IReadOnlyList<string> All { get; } = [Card, Mobile, Wallet, Unknown];
}

/// <summary>Réponse d'un prestataire à « où en est ce paiement ? ».</summary>
/// <param name="Status">En attente, payé ou échoué.</param>
/// <param name="AmountMillimes">Montant réellement payé.</param>
/// <param name="Method">Moyen.</param>
public sealed record ProviderAnswer(string Status, int AmountMillimes, string Method);

/// <summary>Suite à donner à la réponse d'un prestataire.</summary>
public static class PaymentRules
{
    /// <summary>
    /// État final du paiement. Il n'est « payé » que si le montant est exactement celui demandé et si le dossier attend encore son
    /// paiement ; tout autre argent reçu est à rembourser.
    /// </summary>
    public static string Settle(ProviderAnswer answer, int expectedMillimes, string applicationStatus)
    {
        ArgumentNullException.ThrowIfNull(answer);
        return answer.Status switch
        {
            PaymentStatuses.Paid when answer.AmountMillimes == expectedMillimes && applicationStatus == ApplicationStatuses.Approved => PaymentStatuses.Paid,
            PaymentStatuses.Paid => PaymentStatuses.ToRefund,
            PaymentStatuses.Failed => PaymentStatuses.Failed,
            _ => PaymentStatuses.Pending
        };
    }
}
