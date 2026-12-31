using System.Security.Cryptography;
using Janus.Domain.EdgeSync;
using Janus.Domain.Passes;
using Janus.Domain.Subscriptions;
using Janus.Edge.Hardware;
using Janus.Edge.Processing;
using Janus.Edge.Upload;

namespace Janus.Edge.Terminal;

/// <summary>Une panne ou un refus, dit à la personne qui est devant la borne : ce qui se passe, et quoi faire.</summary>
internal static class Problem
{
    public const string NotEnrolled = "Borne sans identité : lancez « janus-terminal enroll ».";
    public const string Unreachable = "Plateforme injoignable : la borne continue et enverra ses passages plus tard.";
    public const string DiskRefuses = "Le disque de la borne refuse d'écrire : vérifiez la place libre et son état.";
    public const string ListsLate = "Les listes n'arrivent pas : la borne garde les siennes et les redemande.";
    public const string IncompleteAnswer = "La plateforme n'a pas répondu pour tous les passages : ils sont gardés et repartiront.";
    public const string CodeReaderDown = "Lecteur de codes QR injoignable : vérifiez qu'il est branché.";
    public const string ClockGap = "L'horloge de la borne s'écarte de celle de la plateforme : réglez l'heure, sinon des titres sur téléphone seront refusés.";
    private const string LateClock = "L'horloge de la borne retarde : réglez l'heure.";

    /// <summary>Phrase pour une panne.</summary>
    public static string Of(Exception exception) => exception switch
    {
        EdgePlatformUnavailableException when IsCertificateRefused(exception) =>
            "Le certificat du serveur n'est pas reconnu : vérifiez Terminal:ServerAuthority (fichier server-ca.crt) et le nom dans Terminal:Platform.",
        EdgePlatformUnavailableException => Unreachable,
        EdgePlatformException refused => Of(refused),
        WrongKeyException wrong => $"Cette clé est celle de {wrong.Owner}, pas de {wrong.Expected}. Elle vient de servir : demandez-en une nouvelle pour chacune des deux dans « Équipements ».",
        SignedListsException refused => Of(refused.Refusal),
        JournalUnavailableException { InnerException.Message: { } cause } when cause.Contains("locked", StringComparison.Ordinal) => "La borne tourne déjà avec ce dossier de données.",
        JournalUnavailableException when exception.Message.Contains("belongs to another", StringComparison.Ordinal) => WrongFolder,
        JournalUnavailableException when exception.Message.Contains("damaged", StringComparison.Ordinal) => "Le journal de la borne est abîmé. Gardez le fichier terminal.db : il peut contenir des passages pas encore envoyés.",
        JournalUnavailableException => DiskRefuses,
        CardReaderUnavailableException { Connected.Count: 0 } => "Aucun lecteur branché.",
        CardReaderUnavailableException { Connected: { } names, Wanted: var wanted } => $"Aucun lecteur ne s'appelle « {wanted} ». Lecteurs branchés : {string.Join(", ", names)}.",
        CardReaderUnavailableException => "Lecteur injoignable : vérifiez qu'il est branché et que le service pcscd tourne.",
        CryptographicException when exception.Message.Contains("belongs to another", StringComparison.Ordinal) => WrongFolder,
        CryptographicException => "L'identité de la borne est illisible : refaites la mise en service (« janus-terminal enroll --replace »).",
        IOException or UnauthorizedAccessException => $"{DiskRefuses} ({exception.Message})",
        _ => $"Panne imprévue : {exception.Message}",
    };

    /// <summary>Phrase pour des listes refusées.</summary>
    public static string Of(SignedListsRefusal refusal) => refusal switch
    {
        SignedListsRefusal.Clock => LateClock,
        SignedListsRefusal.Organization => "Terminal:Organization n'est pas la société de cette borne.",
        SignedListsRefusal.Signature => "Les listes reçues sont signées par une autre clé : la borne redemande ses identifiants.",
        SignedListsRefusal.Older => "Les listes reçues sont plus anciennes que celles en service : vérifiez l'heure du serveur.",
        _ => "Les listes reçues sont illisibles.",
    };

    /// <summary>Nom d'une raison de la borne, comme sur le site.</summary>
    public static string ReasonName(string reason) => reason switch
    {
        SubscriptionValidationReasons.SubscriptionValid => "Abonnement valable",
        SubscriptionValidationReasons.OutsidePerimeter => "Ligne non comprise",
        SubscriptionValidationReasons.SubscriptionNotInPeriod => "Abonnement hors dates",
        SubscriptionValidationReasons.AlreadyValidated => "Déjà validée",
        SubscriptionValidationReasons.CardOpposed => "Carte bloquée",
        SubscriptionValidationReasons.EquipmentOpposed => "Équipement bloqué",
        SubscriptionValidationReasons.ProfileExpired => "Profil expiré",
        SubscriptionValidationReasons.NoSubscription => "Sans abonnement",
        SubscriptionValidationReasons.DayNotCovered => "Jour non compris",
        SubscriptionValidationReasons.CardExpired => "Carte expirée",
        SubscriptionValidationReasons.CardNotAuthenticated => "Carte non reconnue",
        SubscriptionValidationReasons.CardDataInvalid => "Carte illisible",
        SubscriptionValidationReasons.CardCounterRewind => "Copie de carte possible",
        SubscriptionValidationReasons.SamUnavailable => "Module de sécurité absent",
        PassReasons.Valid => "Titre valable",
        PassReasons.Unreadable => "Ce n'est pas un titre",
        PassReasons.OtherOrganization => "Titre d'une autre société",
        PassReasons.Forged => "Titre faux",
        PassReasons.Blocked => "Titre bloqué",
        PassReasons.CredentialExpired => "Titre à renouveler dans l'application",
        PassReasons.WrongDevice => "Code d'un autre téléphone",
        PassReasons.Stale => "Code trop ancien",
        PassReasons.NotStarted => "Abonnement pas commencé",
        PassReasons.Expired => "Abonnement fini",
        PassReasons.PlaceNotCovered => "Ligne ou section non comprise",
        PassPassageReasons.AlreadyUsed => "Titre déjà validé dans ce bus",
        EdgeSignalReasons.CardWriteAborted => "Carte retirée trop tôt",
        EdgeSignalReasons.JournalUnavailable => "Disque de la borne en panne",
        EdgeSignalReasons.TerminalNotReady => "Borne pas encore prête",
        _ => "Panne de la borne",
    };

    private const string WrongFolder = "Le dossier de données appartient à une autre borne : vérifiez Terminal:Code et Terminal:DataDirectory.";

    private static string Of(EdgePlatformException refused) => refused.Error switch
    {
        "superseded_token" => "Cette borne a reçu une nouvelle clé : lancez « janus-terminal enroll --replace » avec elle.",
        "revoked_token" or "terminal_already_revoked" => "Borne révoquée dans « Équipements ».",
        "expired_token" or "client_certificate_expired" => "L'identité de la borne a expiré : demandez une nouvelle clé dans « Équipements », puis « janus-terminal enroll --replace ».",
        "organization_suspended" => "La société de cette borne est suspendue sur la plateforme.",
        "client_certificate_missing" or "client_certificate_unknown" => "La plateforme n'a pas reçu le bon certificat de cette borne : vérifiez le port (8444, ou 4444 en local).",
        "unreadable_answer" => "La plateforme a répondu une page illisible : entretien en cours, ou mauvaise adresse.",
        "too_many_renewals" => "Trop de demandes d'identifiants en une heure : recommencez dans une heure, ou tout de suite avec une nouvelle clé.",
        _ when refused.StatusCode == 404 => "Cette adresse n'est pas l'entrée des équipements : vérifiez le port (8444, ou 4444 en local).",
        var error => $"La plateforme refuse cette borne ({refused.StatusCode}, {error ?? "sans raison"}).",
    };

    private static bool IsCertificateRefused(Exception exception)
    {
        for (var cause = exception; cause is not null; cause = cause.InnerException)
        {
            if (cause is System.Security.Authentication.AuthenticationException && cause.Message.Contains("remote certificate", StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }
}
