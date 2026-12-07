using System.Collections.Frozen;
using Janus.Domain.Validations;

namespace Janus.Domain.Offline;

/// <summary>Action de recharge en attente d'inscription sur une carte (ADR-009 §2.4). Porte un montant, jamais un solde.</summary>
public sealed record PendingRechargeAction
{
    /// <summary>Crée une action.</summary>
    /// <param name="cardUid">UID de la carte, normalisé à la construction.</param>
    /// <param name="number">Numéro strictement positif, croissant par carte.</param>
    /// <param name="amountMillimes">Montant à créditer, strictement positif.</param>
    public PendingRechargeAction(string cardUid, long number, int amountMillimes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cardUid);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(number);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(amountMillimes);
        CardUid = ValidationPolicy.NormalizeCardUid(cardUid);
        Number = number;
        AmountMillimes = amountMillimes;
    }

    /// <summary>UID normalisé.</summary>
    public string CardUid { get; }
    /// <summary>Numéro de l'action pour cette carte.</summary>
    public long Number { get; }
    /// <summary>Montant à créditer en millimes.</summary>
    public int AmountMillimes { get; }
}

/// <summary>
/// Contenu décisionnel du paquet descendant appliqué par la borne (ADR-009 §4.2) :
/// oppositions de cartes et d'équipements, actions de recharge en attente.
/// </summary>
public sealed class EdgeLists
{
    private readonly FrozenSet<string> _opposedCards;
    private readonly FrozenSet<string> _opposedEquipments;
    private readonly FrozenDictionary<string, PendingRechargeAction[]> _actionsByCard;

    /// <summary>Crée un jeu de listes.</summary>
    /// <param name="version">Version du paquet.</param>
    /// <param name="issuedAt">Date d'émission par la plateforme (sert au mode dégradé).</param>
    /// <param name="opposedCardUids">UID des cartes en opposition.</param>
    /// <param name="opposedEquipmentIds">Identifiants des équipements en opposition.</param>
    /// <param name="pendingActions">Actions en attente ; un numéro n'apparaît qu'une fois par carte.</param>
    public EdgeLists(
        long version,
        DateTimeOffset issuedAt,
        IEnumerable<string> opposedCardUids,
        IEnumerable<string> opposedEquipmentIds,
        IEnumerable<PendingRechargeAction> pendingActions)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(version);
        ArgumentNullException.ThrowIfNull(opposedCardUids);
        ArgumentNullException.ThrowIfNull(opposedEquipmentIds);
        ArgumentNullException.ThrowIfNull(pendingActions);

        Version = version;
        IssuedAt = issuedAt;
        _opposedCards = opposedCardUids.Select(ValidationPolicy.NormalizeCardUid).ToFrozenSet(StringComparer.Ordinal);
        _opposedEquipments = opposedEquipmentIds.Select(e => OfflineCodes.Require(e, nameof(opposedEquipmentIds))).ToFrozenSet(StringComparer.Ordinal);

        var grouped = new Dictionary<string, PendingRechargeAction[]>(StringComparer.Ordinal);
        foreach (var group in pendingActions.GroupBy(a => a.CardUid, StringComparer.Ordinal))
        {
            var ordered = group.OrderBy(a => a.Number).ToArray();
            if (ordered.Select(a => a.Number).Distinct().Count() != ordered.Length)
                throw new ArgumentException("Duplicate action number for a card.", nameof(pendingActions));
            grouped[group.Key] = ordered;
        }
        _actionsByCard = grouped.ToFrozenDictionary(StringComparer.Ordinal);
    }

    /// <summary>Version du paquet appliqué.</summary>
    public long Version { get; }
    /// <summary>Date d'émission par la plateforme.</summary>
    public DateTimeOffset IssuedAt { get; }

    /// <summary>La carte est-elle en opposition ?</summary>
    public bool IsCardOpposed(string cardUid) => _opposedCards.Contains(ValidationPolicy.NormalizeCardUid(cardUid));

    /// <summary>L'équipement est-il en opposition ?</summary>
    public bool IsEquipmentOpposed(string equipmentId) => _opposedEquipments.Contains(equipmentId);

    /// <summary>Actions en attente pour cette carte, par numéro croissant.</summary>
    public IReadOnlyList<PendingRechargeAction> PendingActionsFor(string cardUid) =>
        _actionsByCard.TryGetValue(ValidationPolicy.NormalizeCardUid(cardUid), out var actions) ? actions : [];
}
