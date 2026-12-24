using Janus.CardSecurity;
using Janus.Domain.Subscriptions;
using Janus.Domain.Validations;
using Janus.Edge.Hardware;

namespace Janus.Edge.Simulated;

/// <summary>
/// Contenu d'une carte virtuelle, sceaux compris, pour la garder sur un disque ou la passer d'un programme à l'autre. Il ne porte
/// aucune clé : celles de la simulation se retrouvent à partir de l'UID.
/// </summary>
public sealed record VirtualCardFile
{
    /// <summary>UID.</summary>
    public required string Uid { get; init; }
    /// <summary>Compteur de transactions.</summary>
    public required long TransactionCounter { get; init; }
    /// <summary>Dernière journée de service de la carte.</summary>
    public required DateOnly CardLastServiceDay { get; init; }
    /// <summary>Code du profil.</summary>
    public required string ProfileCode { get; init; }
    /// <summary>Fin des droits du profil, ou null.</summary>
    public DateOnly? ProfileLastServiceDay { get; init; }
    /// <summary>Sceau d'environnement.</summary>
    public required string EnvironmentSeal { get; init; }
    /// <summary>Abonnements scellés.</summary>
    public IReadOnlyList<VirtualContractFile> Contracts { get; init; } = [];
    /// <summary>Derniers passages, du plus ancien au plus récent.</summary>
    public IReadOnlyList<VirtualPassageFile> Passages { get; init; } = [];
}

/// <summary>Un abonnement et son sceau.</summary>
/// <param name="Index">Emplacement.</param>
/// <param name="ProductCode">Produit.</param>
/// <param name="FirstServiceDay">Première journée.</param>
/// <param name="LastServiceDay">Dernière journée.</param>
/// <param name="Lines">Sections par ligne ; vide pour tout le réseau.</param>
/// <param name="SundaysAndHolidays">Valable seulement les dimanches et jours fériés.</param>
/// <param name="SaleEquipmentId">Guichet de la vente.</param>
/// <param name="SaleNumber">Numéro de la vente.</param>
/// <param name="Seal">Sceau de contrat.</param>
public sealed record VirtualContractFile(
    int Index, string ProductCode, DateOnly FirstServiceDay, DateOnly LastServiceDay, IReadOnlyDictionary<string, IReadOnlyList<string>> Lines,
    bool SundaysAndHolidays, string SaleEquipmentId, long SaleNumber, string Seal);

/// <summary>Un passage inscrit sur la carte.</summary>
/// <param name="OccurredAt">Heure.</param>
/// <param name="LineId">Ligne.</param>
/// <param name="SectionId">Section.</param>
/// <param name="ContractIndex">Emplacement de l'abonnement utilisé.</param>
public sealed record VirtualPassageFile(DateTimeOffset OccurredAt, string LineId, string SectionId, int ContractIndex);

/// <summary>Passage d'une carte virtuelle à son fichier, et retour.</summary>
public static class VirtualCardFiles
{
    /// <summary>Contenu actuel de la carte.</summary>
    public static VirtualCardFile ToFile(this VirtualDesfireCard card)
    {
        ArgumentNullException.ThrowIfNull(card);
        return new VirtualCardFile
        {
            Uid = card.Uid,
            TransactionCounter = card.TransactionCounter,
            CardLastServiceDay = card.Environment.CardLastServiceDay,
            ProfileCode = card.Environment.Profile.ProfileCode,
            ProfileLastServiceDay = card.Environment.Profile.LastServiceDay,
            EnvironmentSeal = card.Environment.Seal,
            Contracts = [.. card.Contracts.Select(c => new VirtualContractFile(
                c.Contract.Index, c.Contract.ProductCode, c.Contract.FirstServiceDay, c.Contract.LastServiceDay,
                c.Contract.Perimeter.Lines.ToDictionary(l => l.LineId, l => l.SectionIds, StringComparer.Ordinal),
                c.Contract.Variant == SubscriptionVariant.SundaysAndHolidays, c.Contract.Sale.EquipmentId, c.Contract.Sale.SaleNumber, c.Seal))],
            Passages = [.. card.RecentPassages.Select(p => new VirtualPassageFile(p.OccurredAt, p.LineId, p.SectionId, p.ContractIndex))],
        };
    }

    /// <summary>
    /// Recrée la carte. Les sceaux sont repris tels quels : un fichier modifié à la main donne une carte que la borne refuse, comme une
    /// vraie carte réécrite sans la clé.
    /// </summary>
    /// <exception cref="ArgumentException">Contenu impossible pour une carte.</exception>
    public static VirtualDesfireCard Restore(SimulationKeySet keys, VirtualCardFile file)
    {
        ArgumentNullException.ThrowIfNull(keys);
        ArgumentNullException.ThrowIfNull(file);
        ArgumentOutOfRangeException.ThrowIfNegative(file.TransactionCounter);
        var uid = ValidationPolicy.NormalizeCardUid(file.Uid);
        var card = new VirtualDesfireCard(uid,
            JanusCardKeys.DeriveCardKey(keys.AuthMasterKey(), uid),
            JanusCardKeys.DeriveCardKey(keys.MacMasterKey(), uid),
            keys.KeyVersion,
            new CardEnvironmentFile(file.CardLastServiceDay, new CardProfile(file.ProfileCode, file.ProfileLastServiceDay), file.EnvironmentSeal));
        foreach (var c in file.Contracts)
        {
            var perimeter = c.Lines is { Count: > 0 }
                ? SubscriptionPerimeter.ForLines(c.Lines.Select(l => new LineSections(l.Key, l.Value)))
                : SubscriptionPerimeter.Network;
            card.WriteContractFile(new CardContractFile(
                new SubscriptionContract(c.Index, c.ProductCode, c.FirstServiceDay, c.LastServiceDay, perimeter,
                    c.SundaysAndHolidays ? SubscriptionVariant.SundaysAndHolidays : SubscriptionVariant.AllDays, new SaleReference(c.SaleEquipmentId, c.SaleNumber)),
                c.Seal));
        }
        card.Resume(file.TransactionCounter, file.Passages.Select(p => new SubscriptionPassageRecord(p.OccurredAt, p.LineId, p.SectionId, p.ContractIndex)));
        return card;
    }
}
