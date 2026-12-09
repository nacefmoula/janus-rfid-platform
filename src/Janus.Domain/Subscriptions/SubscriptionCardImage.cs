using Janus.Domain.Offline;
using Janus.Domain.Validations;

namespace Janus.Domain.Subscriptions;

/// <summary>
/// Passage accepté inscrit sur la carte (fichier 04, ADR-010 §5). La carte n'inscrit jamais un refus.
/// </summary>
public sealed record SubscriptionPassageRecord
{
    /// <summary>Crée un enregistrement de passage.</summary>
    /// <param name="occurredAt">Heure du passage selon la borne qui l'a écrit.</param>
    /// <param name="lineId">Ligne de montée.</param>
    /// <param name="sectionId">Section de montée.</param>
    /// <param name="contractIndex">Emplacement de l'abonnement utilisé.</param>
    public SubscriptionPassageRecord(DateTimeOffset occurredAt, string lineId, string sectionId, int contractIndex)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(contractIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(contractIndex, CardLayout.MaxContracts);
        OccurredAt = occurredAt;
        LineId = OfflineCodes.Require(lineId, nameof(lineId));
        SectionId = OfflineCodes.Require(sectionId, nameof(sectionId));
        ContractIndex = contractIndex;
    }

    /// <summary>Heure du passage selon la borne qui l'a écrit.</summary>
    public DateTimeOffset OccurredAt { get; }
    /// <summary>Ligne de montée.</summary>
    public string LineId { get; }
    /// <summary>Section de montée.</summary>
    public string SectionId { get; }
    /// <summary>Emplacement de l'abonnement utilisé.</summary>
    public int ContractIndex { get; }
}

/// <summary>
/// Image de la carte lue et authentifiée par la borne, modèle sans porte-monnaie (ADR-010 §2.1 et §5) :
/// environnement et profil (fichier 01), abonnements (02), derniers passages (04). Les fichiers 03
/// (porte-monnaie) et 05 (dernière action) n'existent plus.
/// </summary>
public sealed record SubscriptionCardImage
{
    /// <summary>Crée une image de carte.</summary>
    /// <param name="cardUid">UID, normalisé à la construction.</param>
    /// <param name="cardLastServiceDay">Dernière journée de service de la carte.</param>
    /// <param name="profile">Profil du porteur.</param>
    /// <param name="contracts">Abonnements, au plus <see cref="CardLayout.MaxContracts"/>, emplacements distincts.</param>
    /// <param name="recentPassages">Derniers passages, au plus <see cref="CardLayout.PassageRecordCapacity"/>.</param>
    public SubscriptionCardImage(
        string cardUid,
        DateOnly cardLastServiceDay,
        CardProfile profile,
        IEnumerable<SubscriptionContract> contracts,
        IEnumerable<SubscriptionPassageRecord> recentPassages)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cardUid);
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(contracts);
        ArgumentNullException.ThrowIfNull(recentPassages);

        var contractList = contracts.OrderBy(c => c.Index).ToArray();
        if (contractList.Length > CardLayout.MaxContracts)
            throw new ArgumentException($"A card holds at most {CardLayout.MaxContracts} contracts.", nameof(contracts));
        if (contractList.Select(c => c.Index).Distinct().Count() != contractList.Length)
            throw new ArgumentException("Contract slots must be distinct.", nameof(contracts));
        var passageList = recentPassages.ToArray();
        if (passageList.Length > CardLayout.PassageRecordCapacity)
            throw new ArgumentException($"A card holds at most {CardLayout.PassageRecordCapacity} passage records.", nameof(recentPassages));

        CardUid = ValidationPolicy.NormalizeCardUid(cardUid);
        CardLastServiceDay = cardLastServiceDay;
        Profile = profile;
        Contracts = contractList;
        RecentPassages = passageList;
    }

    /// <summary>UID normalisé.</summary>
    public string CardUid { get; }
    /// <summary>Dernière journée de service de la carte.</summary>
    public DateOnly CardLastServiceDay { get; }
    /// <summary>Profil du porteur.</summary>
    public CardProfile Profile { get; }
    /// <summary>Abonnements, par emplacement croissant.</summary>
    public IReadOnlyList<SubscriptionContract> Contracts { get; }
    /// <summary>Derniers passages acceptés inscrits sur la carte.</summary>
    public IReadOnlyList<SubscriptionPassageRecord> RecentPassages { get; }
}

/// <summary>Issue de la lecture d'une carte par la borne.</summary>
public enum SubscriptionCardReadStatus
{
    /// <summary>Carte authentifiée, données de la carte vérifiées.</summary>
    Authenticated = 0,
    /// <summary>Authentification AES refusée (carte inconnue, clonée sans les clés).</summary>
    AuthenticationFailed = 1,
    /// <summary>SAM absent ou en panne.</summary>
    SecureModuleUnavailable = 2,
    /// <summary>
    /// Carte authentifiée, mais un sceau d'environnement ou de contrat est invalide : donnée modifiée
    /// sans les clés, ou copiée depuis une autre carte (ADR-010 §5, étape 1).
    /// </summary>
    DataInvalid = 3
}

/// <summary>Carte présentée : issue de l'authentification et de la vérification des sceaux, image et compteur.</summary>
public sealed record SubscriptionCardRead
{
    private SubscriptionCardRead(SubscriptionCardReadStatus status, string? cardUid, SubscriptionCardImage? card, long? transactionCounter)
    {
        Status = status;
        CardUid = cardUid;
        Card = card;
        TransactionCounter = transactionCounter;
    }

    /// <summary>Issue de la lecture.</summary>
    public SubscriptionCardReadStatus Status { get; }
    /// <summary>UID de la carte, connu dès qu'elle est authentifiée (même avec des données invalides).</summary>
    public string? CardUid { get; }
    /// <summary>Image vérifiée, seulement si <see cref="SubscriptionCardReadStatus.Authenticated"/>.</summary>
    public SubscriptionCardImage? Card { get; }
    /// <summary>Compteur de transactions lu, dès que la carte est authentifiée.</summary>
    public long? TransactionCounter { get; }

    /// <summary>Carte authentifiée et données vérifiées.</summary>
    public static SubscriptionCardRead Authenticated(SubscriptionCardImage card, long transactionCounter)
    {
        ArgumentNullException.ThrowIfNull(card);
        ArgumentOutOfRangeException.ThrowIfNegative(transactionCounter);
        return new(SubscriptionCardReadStatus.Authenticated, card.CardUid, card, transactionCounter);
    }

    /// <summary>Carte authentifiée dont un sceau de données est invalide.</summary>
    public static SubscriptionCardRead DataInvalid(string cardUid, long transactionCounter)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(transactionCounter);
        return new(SubscriptionCardReadStatus.DataInvalid, ValidationPolicy.NormalizeCardUid(cardUid), card: null, transactionCounter);
    }

    /// <summary>Authentification refusée.</summary>
    public static SubscriptionCardRead AuthenticationFailed() => new(SubscriptionCardReadStatus.AuthenticationFailed, null, null, null);

    /// <summary>SAM absent.</summary>
    public static SubscriptionCardRead SecureModuleUnavailable() => new(SubscriptionCardReadStatus.SecureModuleUnavailable, null, null, null);
}
