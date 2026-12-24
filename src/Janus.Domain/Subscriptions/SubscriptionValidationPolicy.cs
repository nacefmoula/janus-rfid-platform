using System.Collections.Frozen;
using Janus.Domain.Offline;
using Janus.Domain.Validations;

namespace Janus.Domain.Subscriptions;

/// <summary>Origine de la section de montée (ADR-010 §5).</summary>
public enum SectionSource
{
    /// <summary>GPS du calculateur.</summary>
    Gps = 0,
    /// <summary>Saisie au pupitre conducteur.</summary>
    Driver = 1,
    /// <summary>Section de départ de la ligne, faute de mieux : le passage est marqué.</summary>
    LineDefault = 2
}

/// <summary>Contexte d'un passage : heure du véhicule, équipement, ligne et section de montée.</summary>
public sealed record SubscriptionPassageContext
{
    /// <summary>Crée un contexte de passage.</summary>
    public SubscriptionPassageContext(DateTimeOffset occurredAt, string equipmentId, string lineId, string sectionId, SectionSource sectionSource)
    {
        if (!Enum.IsDefined(sectionSource))
            throw new ArgumentOutOfRangeException(nameof(sectionSource), sectionSource, "Unknown section source.");
        OccurredAt = occurredAt;
        EquipmentId = OfflineCodes.Require(equipmentId, nameof(equipmentId));
        LineId = OfflineCodes.Require(lineId, nameof(lineId));
        SectionId = OfflineCodes.Require(sectionId, nameof(sectionId));
        SectionSource = sectionSource;
    }

    /// <summary>Heure du passage selon le véhicule.</summary>
    public DateTimeOffset OccurredAt { get; }
    /// <summary>Code de la borne.</summary>
    public string EquipmentId { get; }
    /// <summary>Ligne de montée.</summary>
    public string LineId { get; }
    /// <summary>Section de montée.</summary>
    public string SectionId { get; }
    /// <summary>Origine de la section.</summary>
    public SectionSource SectionSource { get; }
}

/// <summary>
/// Listes signées appliquées par la borne (ADR-010 §7.2) : oppositions de cartes et d'équipements,
/// calendrier des jours fériés. Aucun solde, aucune action, aucun prix.
/// </summary>
public sealed class SubscriptionLists
{
    private readonly FrozenSet<string> _opposedCards;
    private readonly FrozenSet<string> _opposedEquipments;

    /// <summary>Crée un jeu de listes.</summary>
    public SubscriptionLists(
        long version,
        DateTimeOffset issuedAt,
        IEnumerable<string> opposedCardUids,
        IEnumerable<string> opposedEquipmentIds,
        HolidayCalendar holidays)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(version);
        ArgumentNullException.ThrowIfNull(opposedCardUids);
        ArgumentNullException.ThrowIfNull(opposedEquipmentIds);
        ArgumentNullException.ThrowIfNull(holidays);
        Version = version;
        IssuedAt = issuedAt;
        _opposedCards = opposedCardUids.Select(ValidationPolicy.NormalizeCardUid).ToFrozenSet(StringComparer.Ordinal);
        _opposedEquipments = opposedEquipmentIds.Select(e => OfflineCodes.Require(e, nameof(opposedEquipmentIds))).ToFrozenSet(StringComparer.Ordinal);
        Holidays = holidays;
    }

    /// <summary>Version du paquet.</summary>
    public long Version { get; }
    /// <summary>Date d'émission du paquet.</summary>
    public DateTimeOffset IssuedAt { get; }
    /// <summary>Calendrier des jours fériés.</summary>
    public HolidayCalendar Holidays { get; }

    /// <summary>La carte est-elle en opposition ?</summary>
    public bool IsCardOpposed(string cardUid) => _opposedCards.Contains(ValidationPolicy.NormalizeCardUid(cardUid));

    /// <summary>L'équipement est-il en opposition ?</summary>
    public bool IsEquipmentOpposed(string equipmentId) => _opposedEquipments.Contains(equipmentId);
}

/// <summary>Paramètres de la règle (paquet descendant, ADR-010 §7.2).</summary>
public sealed record SubscriptionRuleSettings
{
    /// <summary>Crée des paramètres.</summary>
    /// <param name="antiPassbackWindow">Fenêtre anti-retour (60 s).</param>
    /// <param name="maxListAge">Âge maximal des listes avant le mode dégradé (24 h).</param>
    /// <param name="serviceDay">Horloge de la journée de service de la société.</param>
    public SubscriptionRuleSettings(TimeSpan antiPassbackWindow, TimeSpan maxListAge, ServiceDayClock serviceDay)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(antiPassbackWindow, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(maxListAge, TimeSpan.Zero);
        ArgumentNullException.ThrowIfNull(serviceDay);
        AntiPassbackWindow = antiPassbackWindow;
        MaxListAge = maxListAge;
        ServiceDay = serviceDay;
    }

    /// <summary>Valeurs par défaut : anti-retour de 60 s, listes de 24 h, <c>Africa/Tunis</c>, fin de journée à 3 h.</summary>
    /// <param name="serviceDay">Journée de service d'une société, si elle est différente.</param>
    public static SubscriptionRuleSettings Default(ServiceDayClock? serviceDay = null) =>
        new(TimeSpan.FromSeconds(60), TimeSpan.FromHours(24), serviceDay ?? ServiceDayClock.Default());

    /// <summary>Fenêtre anti-retour.</summary>
    public TimeSpan AntiPassbackWindow { get; }
    /// <summary>Âge maximal des listes.</summary>
    public TimeSpan MaxListAge { get; }
    /// <summary>Horloge de la journée de service.</summary>
    public ServiceDayClock ServiceDay { get; }
}

/// <summary>Motifs de décision de la règle en 6 étapes (contrat de lot v2, figés par test).</summary>
public static class SubscriptionValidationReasons
{
    /// <summary>Étape 1 : SAM absent.</summary>
    public const string SamUnavailable = "SAM_UNAVAILABLE";
    /// <summary>Étape 1 : authentification de la carte impossible.</summary>
    public const string CardNotAuthenticated = "CARD_NOT_AUTHENTICATED";
    /// <summary>Étape 1 : sceau d'environnement ou de contrat invalide.</summary>
    public const string CardDataInvalid = "CARD_DATA_INVALID";
    /// <summary>Étape 2 : carte en opposition.</summary>
    public const string CardOpposed = "CARD_OPPOSED";
    /// <summary>Étape 2 : équipement en opposition.</summary>
    public const string EquipmentOpposed = "EQUIPMENT_OPPOSED";
    /// <summary>Étape 3 : compteur de la carte qui recule.</summary>
    public const string CardCounterRewind = "CARD_COUNTER_REWIND";
    /// <summary>Étape 4 : carte expirée.</summary>
    public const string CardExpired = "CARD_EXPIRED";
    /// <summary>Étape 5 : passage déjà validé dans la fenêtre anti-retour.</summary>
    public const string AlreadyValidated = "ALREADY_VALIDATED";
    /// <summary>Étape 6 : acceptation, abonnement valable.</summary>
    public const string SubscriptionValid = "SUBSCRIPTION_VALID";
    /// <summary>Étape 6 : aucun abonnement sur la carte.</summary>
    public const string NoSubscription = "NO_SUBSCRIPTION";
    /// <summary>Étape 6 : profil expiré ; la carte n'est pas bloquée.</summary>
    public const string ProfileExpired = "PROFILE_EXPIRED";
    /// <summary>Étape 6 : aucun abonnement en cours ce jour (pas commencé ou terminé).</summary>
    public const string SubscriptionNotInPeriod = "SUBSCRIPTION_NOT_IN_PERIOD";
    /// <summary>Étape 6 : abonnement en cours, mais pas pour cette ligne ou cette section.</summary>
    public const string OutsidePerimeter = "OUTSIDE_PERIMETER";
    /// <summary>Étape 6 : abonnement en cours sur ce périmètre, mais pas ce jour (dimanches et fériés).</summary>
    public const string DayNotCovered = "DAY_NOT_COVERED";
}

/// <summary>Marqueurs remontés avec un passage, quelle que soit la décision.</summary>
[Flags]
public enum SubscriptionPassageMarkers
{
    /// <summary>Aucun.</summary>
    None = 0,
    /// <summary>Listes plus vieilles que l'âge maximal : mode dégradé.</summary>
    ListsStale = 1,
    /// <summary>Section de montée par défaut de la ligne.</summary>
    SectionDefaulted = 2,
    /// <summary>Compteur de la carte inférieur au dernier connu de la borne.</summary>
    CounterRewind = 4,
    /// <summary>Sceau d'environnement ou de contrat invalide.</summary>
    CardDataInvalid = 8
}

/// <summary>Décision d'un passage et écriture carte associée.</summary>
public sealed record SubscriptionValidationResult
{
    internal SubscriptionValidationResult(
        ValidationDecision decision,
        string reason,
        DateOnly serviceDay,
        SubscriptionContract? contract,
        SubscriptionPassageRecord? newPassageRecord,
        SubscriptionPassageMarkers markers)
    {
        Decision = decision;
        Reason = reason;
        ServiceDay = serviceDay;
        ContractIndex = contract?.Index;
        Sale = contract?.Sale;
        NewPassageRecord = newPassageRecord;
        Markers = markers;
    }

    /// <summary>Décision.</summary>
    public ValidationDecision Decision { get; }
    /// <summary>Motif (<see cref="SubscriptionValidationReasons"/>).</summary>
    public string Reason { get; }
    /// <summary>Journée de service du passage.</summary>
    public DateOnly ServiceDay { get; }
    /// <summary>Emplacement de l'abonnement utilisé, si accepté.</summary>
    public int? ContractIndex { get; }
    /// <summary>Vente de l'abonnement utilisé, si accepté.</summary>
    public SaleReference? Sale { get; }
    /// <summary>Enregistrement à inscrire dans le fichier 04, si accepté.</summary>
    public SubscriptionPassageRecord? NewPassageRecord { get; }
    /// <summary>Marqueurs remontés.</summary>
    public SubscriptionPassageMarkers Markers { get; }
    /// <summary>Le passage est-il accepté ?</summary>
    public bool IsAccepted => Decision == ValidationDecision.Accepted;
    /// <summary>Seul un passage accepté écrit sur la carte (un refus n'écrit rien).</summary>
    public bool RequiresCardWrite => IsAccepted;
}

/// <summary>
/// Règle de validation en 6 étapes du modèle sans porte-monnaie (ADR-010 §5), évaluée par la borne sur
/// l'image de la carte. Arrêt à la première condition remplie :
/// 1 authentification et sceaux, 2 opposition, 3 compteur qui recule, 4 carte expirée, 5 anti-retour,
/// 6 abonnement valable (sinon refus avec le motif le plus précis).
/// </summary>
/// <remarks>
/// Fonction pure : aucune horloge, aucun état. L'heure est celle du contexte de passage ; la journée de service
/// vient de l'horloge des paramètres. La règle ne calcule aucun tarif : le prix est appliqué au guichet.
/// </remarks>
public static class SubscriptionValidationPolicy
{
    /// <summary>Calcule la décision et l'écriture carte d'un passage.</summary>
    /// <param name="read">Carte présentée.</param>
    /// <param name="passage">Contexte du passage.</param>
    /// <param name="lists">Listes appliquées par la borne.</param>
    /// <param name="settings">Paramètres de la règle.</param>
    /// <param name="lastKnownCardCounter">Dernier compteur connu de la borne pour cette carte, ou null.</param>
    public static SubscriptionValidationResult Decide(
        SubscriptionCardRead read,
        SubscriptionPassageContext passage,
        SubscriptionLists lists,
        SubscriptionRuleSettings settings,
        long? lastKnownCardCounter)
    {
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(passage);
        ArgumentNullException.ThrowIfNull(lists);
        ArgumentNullException.ThrowIfNull(settings);

        var serviceDay = settings.ServiceDay.ServiceDayOf(passage.OccurredAt);
        var flags = SubscriptionPassageMarkers.None;
        if (passage.OccurredAt - lists.IssuedAt > settings.MaxListAge)
            flags |= SubscriptionPassageMarkers.ListsStale;
        if (passage.SectionSource == SectionSource.LineDefault)
            flags |= SubscriptionPassageMarkers.SectionDefaulted;
        // Le compteur qui recule est marqué quel que soit le motif de refus : l'anomalie doit remonter.
        if (read.TransactionCounter is { } counter
            && CardCounterPolicy.Compare(counter, lastKnownCardCounter) == CardCounterCheck.Rewound)
            flags |= SubscriptionPassageMarkers.CounterRewind;

        // 1. Authentification de la carte et vérification des sceaux de données.
        if (read.Status == SubscriptionCardReadStatus.SecureModuleUnavailable)
            return Rejected(SubscriptionValidationReasons.SamUnavailable, serviceDay, flags);
        if (read.Status == SubscriptionCardReadStatus.DataInvalid)
            return Rejected(SubscriptionValidationReasons.CardDataInvalid, serviceDay, flags | SubscriptionPassageMarkers.CardDataInvalid);
        if (read.Status != SubscriptionCardReadStatus.Authenticated || read.Card is not { } card)
            return Rejected(SubscriptionValidationReasons.CardNotAuthenticated, serviceDay, flags);

        // 2. Opposition de la carte ou de l'équipement.
        if (lists.IsCardOpposed(card.CardUid))
            return Rejected(SubscriptionValidationReasons.CardOpposed, serviceDay, flags);
        if (lists.IsEquipmentOpposed(passage.EquipmentId))
            return Rejected(SubscriptionValidationReasons.EquipmentOpposed, serviceDay, flags);

        // 3. Compteur qui recule : carte remise à un état antérieur, son contenu n'est pas fiable.
        if (flags.HasFlag(SubscriptionPassageMarkers.CounterRewind))
            return Rejected(SubscriptionValidationReasons.CardCounterRewind, serviceDay, flags);

        // 4. Carte expirée. Un profil expiré ne bloque pas la carte : il est traité à l'étape 6.
        if (serviceDay > card.CardLastServiceDay)
            return Rejected(SubscriptionValidationReasons.CardExpired, serviceDay, flags);

        // 5. Anti-retour, lu sur la carte : vaut d'une borne à l'autre, dans les deux sens.
        if (card.RecentPassages.Any(p => (passage.OccurredAt - p.OccurredAt).Duration() < settings.AntiPassbackWindow))
            return Rejected(SubscriptionValidationReasons.AlreadyValidated, serviceDay, flags);

        // 6. Abonnement valable : profil, période, périmètre, jour. Sinon, le motif le plus précis.
        return DecideSubscription(card, passage, lists.Holidays, serviceDay, flags);
    }

    private static SubscriptionValidationResult DecideSubscription(
        SubscriptionCardImage card,
        SubscriptionPassageContext passage,
        HolidayCalendar holidays,
        DateOnly serviceDay,
        SubscriptionPassageMarkers flags)
    {
        if (card.Contracts.Count == 0)
            return Rejected(SubscriptionValidationReasons.NoSubscription, serviceDay, flags);
        if (!card.Profile.IsValidOn(serviceDay))
            return Rejected(SubscriptionValidationReasons.ProfileExpired, serviceDay, flags);

        var inPeriod = card.Contracts.Where(c => c.IsInPeriod(serviceDay)).ToArray();
        if (inPeriod.Length == 0)
            return Rejected(SubscriptionValidationReasons.SubscriptionNotInPeriod, serviceDay, flags);

        var inPerimeter = inPeriod.Where(c => c.Perimeter.Covers(passage.LineId, passage.SectionId)).ToArray();
        if (inPerimeter.Length == 0)
            return Rejected(SubscriptionValidationReasons.OutsidePerimeter, serviceDay, flags);

        // Contrats triés par emplacement : le plus petit emplacement valable est retenu.
        var contract = inPerimeter.FirstOrDefault(c => c.CoversDay(serviceDay, holidays));
        if (contract is null)
            return Rejected(SubscriptionValidationReasons.DayNotCovered, serviceDay, flags);

        var record = new SubscriptionPassageRecord(passage.OccurredAt, passage.LineId, passage.SectionId, contract.Index);
        return new SubscriptionValidationResult(ValidationDecision.Accepted, SubscriptionValidationReasons.SubscriptionValid,
            serviceDay, contract, record, flags);
    }

    private static SubscriptionValidationResult Rejected(string reason, DateOnly serviceDay, SubscriptionPassageMarkers flags) =>
        new(ValidationDecision.Rejected, reason, serviceDay, contract: null, newPassageRecord: null, flags);
}
