namespace Janus.Domain.Terminals;

/// <summary>Décision sur les identifiants présentés par un équipement dont le jeton est connu.</summary>
public enum EquipmentCredentialDecision
{
    /// <summary>Tous les droits de l'équipement.</summary>
    Allowed,
    /// <summary>Le jeton seul ne permet que de demander un certificat.</summary>
    CertificateRequestOnly,
    /// <summary>Un identifiant plus récent a remplacé celui-ci.</summary>
    Superseded,
    /// <summary>Le jeton va avec un certificat, et aucun n'est présenté.</summary>
    CertificateMissing,
    /// <summary>Le certificat présenté n'est pas celui de ce jeton : un autre équipement, ou un ancien certificat.</summary>
    CertificateUnknown,
    /// <summary>Le certificat est expiré.</summary>
    CertificateExpired
}

/// <summary>
/// Règle des identifiants d'un équipement (ADR-012). Le jeton et le certificat vont ensemble : voler un seul des deux ne sert à
/// rien. De nouveaux identifiants laissent un court délai aux précédents, pour qu'une réponse perdue ne coupe pas l'équipement ;
/// une remise à zéro par un responsable, elle, coupe tout de suite.
/// </summary>
public static class EquipmentCredentialPolicy
{
    /// <summary>Délai laissé à des identifiants complets après leur remplacement.</summary>
    public static readonly TimeSpan RenewalOverlap = TimeSpan.FromHours(24);

    /// <summary>Délai laissé à un jeton sans certificat après l'émission du premier certificat : le temps d'un nouvel essai.</summary>
    public static readonly TimeSpan EnrollmentOverlap = TimeSpan.FromMinutes(10);

    /// <summary>Évalue les identifiants présentés à l'instant <paramref name="now"/>.</summary>
    /// <param name="used">Identifiants du jeton présenté ; null pour le jeton de l'enrôlement.</param>
    /// <param name="all">Tous les identifiants émis à cet équipement après son enrôlement.</param>
    /// <param name="presentedThumbprint">Empreinte du certificat prouvé pendant la connexion TLS ; null sans certificat.</param>
    /// <param name="certificateRequired">Un équipement doit avoir un certificat pour travailler.</param>
    /// <param name="now">Instant de la demande.</param>
    public static EquipmentCredentialDecision Evaluate(
        EquipmentCredential? used,
        IReadOnlyCollection<EquipmentCredential> all,
        string? presentedThumbprint,
        bool certificateRequired,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(all);
        var later = all.Where(c => used is null || c.Id > used.Id).OrderBy(c => c.Id).ToList();
        var overlap = used?.CertificateThumbprint is null ? EnrollmentOverlap : RenewalOverlap;
        if (later.Count > 0 && (now >= later[0].IssuedAt + overlap || later.Exists(c => c.Kind == EquipmentCredentialKinds.Reset)))
            return EquipmentCredentialDecision.Superseded;

        if (used?.CertificateThumbprint is not { } expected)
        {
            if (presentedThumbprint is not null)
                return EquipmentCredentialDecision.CertificateUnknown;
            return certificateRequired || later.Count > 0 ? EquipmentCredentialDecision.CertificateRequestOnly : EquipmentCredentialDecision.Allowed;
        }

        if (presentedThumbprint is null)
            return EquipmentCredentialDecision.CertificateMissing;
        if (!string.Equals(presentedThumbprint, expected, StringComparison.Ordinal))
            return EquipmentCredentialDecision.CertificateUnknown;
        return now >= used.CertificateExpiresAt ? EquipmentCredentialDecision.CertificateExpired : EquipmentCredentialDecision.Allowed;
    }

    /// <summary>Raison bornée (métriques, code d'erreur 401) associée à un refus ; null si une demande est possible.</summary>
    public static string? ToFailureReason(EquipmentCredentialDecision decision) => decision switch
    {
        EquipmentCredentialDecision.Superseded => "superseded_token",
        EquipmentCredentialDecision.CertificateMissing => "client_certificate_missing",
        EquipmentCredentialDecision.CertificateUnknown => "client_certificate_unknown",
        EquipmentCredentialDecision.CertificateExpired => "client_certificate_expired",
        _ => null
    };
}
