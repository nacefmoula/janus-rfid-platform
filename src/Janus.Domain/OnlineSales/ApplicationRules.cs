using Janus.Domain.Catalog;

namespace Janus.Domain.OnlineSales;

/// <summary>États d'un dossier (ADR-018 §2.2).</summary>
public static class ApplicationStatuses
{
    /// <summary>En préparation par le voyageur.</summary>
    public const string Draft = "DRAFT";
    /// <summary>Attend la décision d'un agent.</summary>
    public const string Submitted = "SUBMITTED";
    /// <summary>À corriger par le voyageur.</summary>
    public const string ToFix = "TO_FIX";
    /// <summary>Accordé : attend le paiement.</summary>
    public const string Approved = "APPROVED";
    /// <summary>Titre délivré.</summary>
    public const string Issued = "ISSUED";
    /// <summary>Refusé.</summary>
    public const string Rejected = "REJECTED";
    /// <summary>Annulé par le voyageur.</summary>
    public const string Cancelled = "CANCELLED";
    /// <summary>Sans suite.</summary>
    public const string Expired = "EXPIRED";

    /// <summary>Toutes les valeurs.</summary>
    public static IReadOnlyList<string> All { get; } = [Draft, Submitted, ToFix, Approved, Issued, Rejected, Cancelled, Expired];

    /// <summary>États d'un dossier encore ouvert : un seul par personne.</summary>
    public static IReadOnlyList<string> Open { get; } = [Draft, Submitted, ToFix, Approved];

    /// <summary>Le voyageur peut-il changer ce qu'il a déposé ?</summary>
    public static bool IsEditable(string status) => status is Draft or ToFix;

    /// <summary>Le dossier est-il encore ouvert ?</summary>
    public static bool IsOpen(string status) => Open.Contains(status);
}

/// <summary>Motifs d'une correction ou d'un refus : une liste fermée, traduite à l'écran, sans texte libre qui nommerait quelqu'un.</summary>
public static class ApplicationReasons
{
    /// <summary>La photo ne permet pas de reconnaître la personne.</summary>
    public const string PhotoUnusable = "PHOTO_UNUSABLE";
    /// <summary>Document illisible ou coupé.</summary>
    public const string DocumentUnreadable = "DOCUMENT_UNREADABLE";
    /// <summary>Document périmé, ou d'une autre année.</summary>
    public const string DocumentExpired = "DOCUMENT_EXPIRED";
    /// <summary>Ce document ne donne pas droit à ce tarif.</summary>
    public const string WrongDocument = "WRONG_DOCUMENT";
    /// <summary>Le nom ou la date de naissance ne correspond pas.</summary>
    public const string IdentityMismatch = "IDENTITY_MISMATCH";
    /// <summary>La personne a déjà un dossier ou un abonnement.</summary>
    public const string Duplicate = "DUPLICATE";
    /// <summary>Document qui paraît faux.</summary>
    public const string SuspectedForgery = "SUSPECTED_FORGERY";

    /// <summary>Toutes les valeurs.</summary>
    public static IReadOnlyList<string> All { get; } =
        [PhotoUnusable, DocumentUnreadable, DocumentExpired, WrongDocument, IdentityMismatch, Duplicate, SuspectedForgery];
}

/// <summary>Images d'un dossier.</summary>
public static class ApplicationFileKinds
{
    /// <summary>Photo du voyageur.</summary>
    public const string Photo = "PHOTO";
    /// <summary>Justificatif.</summary>
    public const string Proof = "PROOF";
    /// <summary>Toutes les valeurs.</summary>
    public static IReadOnlyList<string> All { get; } = [Photo, Proof];
}

/// <summary>Documents acceptés (ADR-019 §2.1).</summary>
public static class ProofDocumentTypes
{
    /// <summary>Certificat de présence d'un élève.</summary>
    public const string SchoolCertificate = "SCHOOL_CERTIFICATE";
    /// <summary>Attestation d'inscription d'un étudiant.</summary>
    public const string UniversityCertificate = "UNIVERSITY_CERTIFICATE";
    /// <summary>Carte d'étudiant.</summary>
    public const string StudentCard = "STUDENT_CARD";
    /// <summary>Carte de service militaire.</summary>
    public const string MilitaryCard = "MILITARY_CARD";
    /// <summary>Carte de handicap.</summary>
    public const string DisabilityCard = "DISABILITY_CARD";

    /// <summary>Toutes les valeurs.</summary>
    public static IReadOnlyList<string> All { get; } = [SchoolCertificate, UniversityCertificate, StudentCard, MilitaryCard, DisabilityCard];

    /// <summary>Documents qui ouvrent un tarif ; aucun pour le plein tarif.</summary>
    public static IReadOnlyList<string> For(string profileNature) => profileNature switch
    {
        ProfileNatures.School => [SchoolCertificate],
        ProfileNatures.University => [UniversityCertificate, StudentCard],
        ProfileNatures.Free => [MilitaryCard, DisabilityCard],
        _ => []
    };
}

/// <summary>Événements du journal d'un dossier.</summary>
public static class ApplicationEventTypes
{
    /// <summary>Dossier ouvert.</summary>
    public const string Created = "CREATED";
    /// <summary>Choix modifié par le voyageur.</summary>
    public const string Changed = "CHANGED";
    /// <summary>Photo analysée ; l'avis est dans le détail.</summary>
    public const string PhotoChecked = "PHOTO_CHECKED";
    /// <summary>Photo du titre précédent reprise au guichet.</summary>
    public const string PhotoReused = "PHOTO_REUSED";
    /// <summary>Justificatif déposé.</summary>
    public const string ProofAdded = "PROOF_ADDED";
    /// <summary>Justificatif retiré par le voyageur.</summary>
    public const string ProofRemoved = "PROOF_REMOVED";
    /// <summary>Envoyé à la société.</summary>
    public const string Submitted = "SUBMITTED";
    /// <summary>Image ouverte par un agent.</summary>
    public const string FileViewed = "FILE_VIEWED";
    /// <summary>Accordé.</summary>
    public const string Approved = "APPROVED";
    /// <summary>Correction demandée.</summary>
    public const string FixRequested = "FIX_REQUESTED";
    /// <summary>Refusé.</summary>
    public const string Rejected = "REJECTED";
    /// <summary>Annulé par le voyageur.</summary>
    public const string Cancelled = "CANCELLED";
    /// <summary>Paiement reçu.</summary>
    public const string Paid = "PAID";
    /// <summary>Paiement reçu en trop.</summary>
    public const string RefundNeeded = "REFUND_NEEDED";
    /// <summary>Paiement remboursé par un agent.</summary>
    public const string Refunded = "REFUNDED";
    /// <summary>Titre délivré.</summary>
    public const string Issued = "ISSUED";
    /// <summary>Fermé sans suite.</summary>
    public const string Expired = "EXPIRED";
    /// <summary>Titre bloqué par un agent.</summary>
    public const string PassBlocked = "PASS_BLOCKED";
    /// <summary>Titre papier imprimé.</summary>
    public const string PaperPrinted = "PAPER_PRINTED";

    /// <summary>Toutes les valeurs.</summary>
    public static IReadOnlyList<string> All { get; } =
    [
        Created, Changed, PhotoChecked, PhotoReused, ProofAdded, ProofRemoved, Submitted, FileViewed, Approved, FixRequested, Rejected, Cancelled, Paid, RefundNeeded, Refunded, Issued,
        Expired, PassBlocked, PaperPrinted
    ];
}

/// <summary>Règles d'un dossier (ADR-018, ADR-019).</summary>
public static class ApplicationRules
{
    /// <summary>Acteur d'un accord sans agent.</summary>
    public const string AutomaticActor = "SYSTEM";
    /// <summary>Âge de la majorité : avant, un parent ou un tuteur donne son accord.</summary>
    public const int AdultAge = 18;
    /// <summary>Justificatifs au plus : recto, verso, et une page de plus.</summary>
    public const int MaxProofs = 3;
    /// <summary>Photos analysées au plus en un jour.</summary>
    public const int MaxPhotosPerDay = 10;
    /// <summary>Images de document envoyées au plus en un jour, même retirées ensuite.</summary>
    public const int MaxProofsPerDay = 20;
    /// <summary>Un dossier sans suite se ferme après ce délai, compté depuis sa dernière étape.</summary>
    public static readonly TimeSpan OpenFor = TimeSpan.FromDays(30);
    /// <summary>Une inscription sans aucun dossier s'efface après ce délai.</summary>
    public static readonly TimeSpan UnusedSignUpKept = TimeSpan.FromDays(7);
    /// <summary>Au guichet, la photo du titre précédent se reprend tant qu'elle n'est pas plus ancienne.</summary>
    public static readonly TimeSpan PhotoReusableFor = TimeSpan.FromDays(730);
    /// <summary>La photo reste ce temps après la fin du titre.</summary>
    public const int PhotoKeptDays = 30;

    /// <summary>
    /// Fermeture d'un dossier sans suite : trente jours après l'ouverture, l'envoi ou la décision. Un agent lent ne fait pas perdre son
    /// dossier au voyageur.
    /// </summary>
    public static DateTimeOffset ExpiresAt(DateTimeOffset createdAt, DateTimeOffset? submittedAt, DateTimeOffset? decidedAt) =>
        new[] { createdAt, submittedAt ?? createdAt, decidedAt ?? createdAt }.Max() + OpenFor;

    /// <summary>La personne est-elle mineure ce jour-là ?</summary>
    public static bool IsMinor(DateOnly birthDate, DateOnly today) => birthDate.AddYears(AdultAge) > today;

    /// <summary>Ce qui manque pour envoyer le dossier ; null s'il est complet.</summary>
    /// <param name="profileNature">Famille du tarif.</param>
    /// <param name="photoVerdict">Avis sur la photo présente ; null sans photo.</param>
    /// <param name="proofCount">Justificatifs présents.</param>
    /// <param name="minor">Personne mineure.</param>
    /// <param name="guardianName">Nom du parent ou du tuteur.</param>
    public static string? MissingPart(string profileNature, string? photoVerdict, int proofCount, bool minor, string? guardianName) =>
        photoVerdict is null or PhotoVerdicts.Refused ? "photo_required"
        : ProofDocumentTypes.For(profileNature).Count > 0 && proofCount == 0 ? "proof_required"
        : minor && string.IsNullOrEmpty(guardianName) ? "guardian_required"
        : null;

    /// <summary>
    /// Un dossier complet passe-t-il sans agent (ADR-018, décision 2) ? Seulement le plein tarif d'un adulte, avec une photo que
    /// l'analyse accepte sans réserve.
    /// </summary>
    public static bool IsAutomatic(string profileNature, string photoVerdict, bool minor) =>
        profileNature == ProfileNatures.Civil && photoVerdict == PhotoVerdicts.Accepted && !minor;
}
