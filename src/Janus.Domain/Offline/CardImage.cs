using Janus.Domain.Validations;

namespace Janus.Domain.Offline;

/// <summary>Capacités de l'application JANUS sur la carte DESFire (ADR-009 §2.1).</summary>
public static class CardLayout
{
    /// <summary>Nombre maximal de titres (fichier 02 « Contrats »).</summary>
    public const int MaxContracts = 4;
    /// <summary>Nombre d'enregistrements du fichier cyclique 04 « Événements ».</summary>
    public const int PassageRecordCapacity = 3;
}

/// <summary>Usage fait de la carte par un passage.</summary>
public enum PassageUsage
{
    /// <summary>Aucun usage : passage refusé.</summary>
    None = 0,
    /// <summary>Titre valable pour la zone de montée, sans débit.</summary>
    Contract = 1,
    /// <summary>Correspondance gratuite dans la fenêtre, sans débit.</summary>
    Transfer = 2,
    /// <summary>Débit du porte-monnaie.</summary>
    Wallet = 3
}

/// <summary>Titre inscrit sur la carte (fichier 02). Seuls les abonnements à période et zones existent en v1.</summary>
public sealed record CardContract
{
    /// <summary>Crée un titre.</summary>
    /// <param name="index">Emplacement dans le fichier 02, de 0 à <see cref="CardLayout.MaxContracts"/> − 1.</param>
    /// <param name="validFrom">Début de validité (inclus).</param>
    /// <param name="validUntil">Fin de validité (exclue), strictement après le début.</param>
    /// <param name="zoneIds">Zones couvertes, au moins une.</param>
    public CardContract(int index, DateTimeOffset validFrom, DateTimeOffset validUntil, IEnumerable<string> zoneIds)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, CardLayout.MaxContracts);
        if (validUntil <= validFrom)
            throw new ArgumentException("A contract must end strictly after it starts.", nameof(validUntil));
        ArgumentNullException.ThrowIfNull(zoneIds);
        var zones = zoneIds.Select(z => OfflineCodes.Require(z, nameof(zoneIds))).ToHashSet(StringComparer.Ordinal);
        if (zones.Count == 0)
            throw new ArgumentException("A contract must cover at least one zone.", nameof(zoneIds));

        Index = index;
        ValidFrom = validFrom;
        ValidUntil = validUntil;
        ZoneIds = zones;
    }

    /// <summary>Emplacement dans le fichier 02.</summary>
    public int Index { get; }
    /// <summary>Début de validité (inclus).</summary>
    public DateTimeOffset ValidFrom { get; }
    /// <summary>Fin de validité (exclue).</summary>
    public DateTimeOffset ValidUntil { get; }
    /// <summary>Zones couvertes.</summary>
    public IReadOnlySet<string> ZoneIds { get; }

    /// <summary>Le titre couvre-t-il cette zone à cet instant ?</summary>
    public bool Covers(string zoneId, DateTimeOffset at) =>
        at >= ValidFrom && at < ValidUntil && ZoneIds.Contains(zoneId);
}

/// <summary>Passage accepté inscrit sur la carte (fichier 04). La carte n'inscrit jamais un refus.</summary>
public sealed record CardPassageRecord
{
    /// <summary>Crée un enregistrement de passage.</summary>
    /// <param name="occurredAt">Heure du passage selon la borne qui l'a écrit.</param>
    /// <param name="lineId">Ligne de montée.</param>
    /// <param name="usage">Usage du passage ; jamais <see cref="PassageUsage.None"/>.</param>
    public CardPassageRecord(DateTimeOffset occurredAt, string lineId, PassageUsage usage)
    {
        if (usage is PassageUsage.None || !Enum.IsDefined(usage))
            throw new ArgumentOutOfRangeException(nameof(usage), usage, "Only accepted passages are written on the card.");
        OccurredAt = occurredAt;
        LineId = OfflineCodes.Require(lineId, nameof(lineId));
        Usage = usage;
    }

    /// <summary>Heure du passage selon la borne qui l'a écrit.</summary>
    public DateTimeOffset OccurredAt { get; }
    /// <summary>Ligne de montée.</summary>
    public string LineId { get; }
    /// <summary>Usage du passage.</summary>
    public PassageUsage Usage { get; }
}

/// <summary>
/// Image de la carte lue et authentifiée par la borne (ADR-009 §2.3) : environnement (fichier 01),
/// titres (02), porte-monnaie (03), derniers passages (04) et dernière action appliquée (05).
/// </summary>
public sealed record CardImage
{
    /// <summary>Crée une image de carte.</summary>
    /// <param name="cardUid">UID de la carte, normalisé à la construction.</param>
    /// <param name="profileCode">Code du profil tarifaire (opaque, défini par la grille).</param>
    /// <param name="cardExpiresAt">Fin de validité de la carte (exclue).</param>
    /// <param name="profileExpiresAt">Fin de validité du profil (exclue), ou null s'il n'expire pas.</param>
    /// <param name="contracts">Titres, au plus <see cref="CardLayout.MaxContracts"/>, emplacements distincts.</param>
    /// <param name="walletMillimes">Solde du porte-monnaie, jamais négatif.</param>
    /// <param name="recentPassages">Derniers passages, au plus <see cref="CardLayout.PassageRecordCapacity"/>.</param>
    /// <param name="lastAppliedActionNumber">Numéro de la dernière action appliquée (0 si aucune).</param>
    public CardImage(
        string cardUid,
        string profileCode,
        DateTimeOffset cardExpiresAt,
        DateTimeOffset? profileExpiresAt,
        IEnumerable<CardContract> contracts,
        int walletMillimes,
        IEnumerable<CardPassageRecord> recentPassages,
        long lastAppliedActionNumber)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cardUid);
        ArgumentNullException.ThrowIfNull(contracts);
        ArgumentNullException.ThrowIfNull(recentPassages);
        ArgumentOutOfRangeException.ThrowIfNegative(walletMillimes);
        ArgumentOutOfRangeException.ThrowIfNegative(lastAppliedActionNumber);

        var contractList = contracts.OrderBy(c => c.Index).ToArray();
        if (contractList.Length > CardLayout.MaxContracts)
            throw new ArgumentException($"A card holds at most {CardLayout.MaxContracts} contracts.", nameof(contracts));
        if (contractList.Select(c => c.Index).Distinct().Count() != contractList.Length)
            throw new ArgumentException("Contract slots must be distinct.", nameof(contracts));
        var passageList = recentPassages.ToArray();
        if (passageList.Length > CardLayout.PassageRecordCapacity)
            throw new ArgumentException($"A card holds at most {CardLayout.PassageRecordCapacity} passage records.", nameof(recentPassages));

        CardUid = ValidationPolicy.NormalizeCardUid(cardUid);
        ProfileCode = OfflineCodes.Require(profileCode, nameof(profileCode));
        CardExpiresAt = cardExpiresAt;
        ProfileExpiresAt = profileExpiresAt;
        Contracts = contractList;
        WalletMillimes = walletMillimes;
        RecentPassages = passageList;
        LastAppliedActionNumber = lastAppliedActionNumber;
    }

    /// <summary>UID normalisé.</summary>
    public string CardUid { get; }
    /// <summary>Code du profil tarifaire.</summary>
    public string ProfileCode { get; }
    /// <summary>Fin de validité de la carte (exclue).</summary>
    public DateTimeOffset CardExpiresAt { get; }
    /// <summary>Fin de validité du profil (exclue), ou null.</summary>
    public DateTimeOffset? ProfileExpiresAt { get; }
    /// <summary>Titres, par emplacement croissant.</summary>
    public IReadOnlyList<CardContract> Contracts { get; }
    /// <summary>Solde du porte-monnaie en millimes.</summary>
    public int WalletMillimes { get; }
    /// <summary>Derniers passages acceptés inscrits sur la carte.</summary>
    public IReadOnlyList<CardPassageRecord> RecentPassages { get; }
    /// <summary>Numéro de la dernière action de recharge appliquée (fichier 05).</summary>
    public long LastAppliedActionNumber { get; }
}

/// <summary>Contrôle commun des codes opaques (zones, lignes, profils, équipements).</summary>
internal static class OfflineCodes
{
    public static string Require(string? value, string paramName)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new ArgumentException("Code must not be empty.", paramName);
        return value.Trim();
    }
}
