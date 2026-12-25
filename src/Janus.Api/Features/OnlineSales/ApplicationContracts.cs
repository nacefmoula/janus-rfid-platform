namespace Janus.Api.Features.OnlineSales;

/// <summary>Inscription en ligne.</summary>
/// <param name="RequestId">Clé d'idempotence générée par le site.</param>
/// <param name="LastName">Nom, comme sur la carte d'identité.</param>
/// <param name="FirstName">Prénom.</param>
/// <param name="BirthDate">Date de naissance.</param>
/// <param name="Password">Mot de passe choisi.</param>
public sealed record SignUpRequest(Guid RequestId, string? LastName, string? FirstName, DateOnly? BirthDate, string? Password)
{
    /// <summary>Ne jamais écrire le mot de passe dans un journal.</summary>
    public override string ToString() => nameof(SignUpRequest);
}

/// <summary>Choix d'un abonnement.</summary>
/// <param name="RequestId">Clé d'idempotence générée par le site.</param>
/// <param name="ProductCode">Produit.</param>
/// <param name="ProfileCode">Tarif.</param>
/// <param name="FirstServiceDay">Premier jour souhaité.</param>
/// <param name="GuardianName">Parent ou tuteur qui donne son accord, pour un mineur.</param>
/// <param name="Consent">La personne accepte l'usage de sa photo et de ses documents, décrit à l'écran.</param>
public sealed record ApplicationRequest(Guid RequestId, string? ProductCode, string? ProfileCode, DateOnly? FirstServiceDay, string? GuardianName, bool Consent);

/// <summary>Photo d'un dossier.</summary>
public sealed record PhotoView(long Id, string Verdict, IReadOnlyList<string> Issues);

/// <summary>Justificatif d'un dossier.</summary>
/// <param name="Erased">L'image est effacée : la décision est prise.</param>
public sealed record ProofView(long Id, string DocumentType, DateTimeOffset CreatedAt, bool Erased);

/// <summary>Dossier vu par son voyageur.</summary>
/// <param name="FirstServiceDay">Premier jour réel : le jour souhaité, ou aujourd'hui s'il est passé.</param>
/// <param name="LastServiceDay">Dernier jour réel, montré avant de payer.</param>
/// <param name="ShortenedByProfile">La fin du tarif réduit raccourcit l'abonnement.</param>
/// <param name="Missing">Ce qui manque pour envoyer le dossier ; null s'il est complet.</param>
/// <param name="PhotosLeft">Essais de photo restants aujourd'hui.</param>
public sealed record ApplicationView(
    long Id, string Status, string ProductCode, string ProductName, string? ProductArabicName, string ProfileCode, string ProfileName, string? ProfileArabicName, string ProfileNature,
    DateOnly RequestedFirstDay, DateOnly? FirstServiceDay, DateOnly? LastServiceDay, bool ShortenedByProfile, int PriceMillimes, bool Minor, string? GuardianName,
    IReadOnlyList<string> DocumentTypes, PhotoView? Photo, IReadOnlyList<ProofView> Proofs, string? Missing, string? DecisionReason, int PhotosLeft,
    string? PaymentStatus, DateTimeOffset ExpiresAt, long? PassId);

/// <summary>Résultat de l'analyse d'une photo, avec le dossier mis à jour.</summary>
public sealed record PhotoUploadResult(string Verdict, IReadOnlyList<string> Issues, ApplicationView Application);

/// <summary>Page de paiement à ouvrir.</summary>
public sealed record PaymentStart(string PaymentUrl);

/// <summary>Dossier dans la liste d'un agent.</summary>
public sealed record ApplicationListItem(
    long Id, string Status, string LastName, string FirstName, string ProfileName, string ProfileNature, string ProductName, DateTimeOffset? SubmittedAt, DateTimeOffset CreatedAt,
    string? DecidedBy, string? PhotoVerdict);

/// <summary>Ligne du journal d'un dossier.</summary>
public sealed record ApplicationEventView(string Type, string? Detail, string Actor, DateTimeOffset At);

/// <summary>Paiement vu par un agent.</summary>
public sealed record PaymentView(long Id, string Status, int AmountMillimes, string Provider, string ProviderPaymentId, string? Method, DateTimeOffset CreatedAt, DateTimeOffset? SettledAt, DateTimeOffset? RefundedAt, string? RefundedBy);

/// <summary>Dossier vu par un agent.</summary>
/// <param name="SameIdentity">Autres clients qui ont le même nom et la même date de naissance.</param>
/// <param name="NeedsValidUntil">Le document a une date de fin à recopier.</param>
public sealed record ApplicationReview(
    ApplicationView Application, long HolderId, string LastName, string FirstName, DateOnly BirthDate, int SameIdentity, bool NeedsValidUntil,
    IReadOnlyList<PaymentView> Payments, IReadOnlyList<ApplicationEventView> Events);

/// <summary>Décision d'un agent.</summary>
/// <param name="Action"><c>APPROVE</c>, <c>FIX</c> ou <c>REJECT</c>.</param>
/// <param name="Reason">Motif d'une correction ou d'un refus.</param>
/// <param name="DocumentReference">Référence lue sur le document, pour accorder un tarif réduit.</param>
/// <param name="Issuer">Émetteur du document.</param>
/// <param name="ValidUntil">Fin du document, pour une gratuité.</param>
public sealed record ApplicationDecision(string? Action, string? Reason, string? DocumentReference, string? Issuer, DateOnly? ValidUntil);
