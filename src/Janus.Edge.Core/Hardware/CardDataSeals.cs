using Janus.CardSecurity;
using Janus.Domain.Subscriptions;

namespace Janus.Edge.Hardware;

/// <summary>
/// Correspondance entre le modèle d'abonnement et les données scellées des fichiers 01 et 02 (ADR-010 §5).
/// Le guichet scelle avec la clé maître des sceaux de données ; le SAM de la borne vérifie avec la même clé.
/// </summary>
public static class CardDataSeals
{
    /// <summary>Données scellées du fichier 01.</summary>
    public static SealedEnvironment ToSealed(DateOnly cardLastServiceDay, CardProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return new SealedEnvironment(cardLastServiceDay, profile.ProfileCode, profile.LastServiceDay);
    }

    /// <summary>Données scellées d'un abonnement du fichier 02.</summary>
    public static SealedContract ToSealed(SubscriptionContract contract)
    {
        ArgumentNullException.ThrowIfNull(contract);
        return new SealedContract(
            contract.Index,
            contract.ProductCode,
            contract.FirstServiceDay,
            contract.LastServiceDay,
            contract.Perimeter.WholeNetwork,
            [.. contract.Perimeter.Lines.Select(l => new SealedLine(l.LineId, l.SectionIds))],
            (byte)contract.Variant,
            contract.Sale.EquipmentId,
            contract.Sale.SaleNumber);
    }

    /// <summary>Scelle le fichier 01 avec la clé de données de la carte (guichet, personnalisation).</summary>
    public static string SealEnvironment(ReadOnlySpan<byte> dataSealMasterKey, string cardUid, DateOnly cardLastServiceDay, CardProfile profile) =>
        Convert.ToHexString(JanusCardSeals.ComputeEnvironmentSeal(
            JanusCardKeys.DeriveCardKey(dataSealMasterKey, cardUid), cardUid, ToSealed(cardLastServiceDay, profile)));

    /// <summary>Scelle un abonnement avec la clé de données de la carte (guichet, personnalisation).</summary>
    public static string SealContract(ReadOnlySpan<byte> dataSealMasterKey, string cardUid, SubscriptionContract contract) =>
        Convert.ToHexString(JanusCardSeals.ComputeContractSeal(
            JanusCardKeys.DeriveCardKey(dataSealMasterKey, cardUid), cardUid, ToSealed(contract)));

    /// <summary>Vérifie tous les sceaux de données lus sur la carte.</summary>
    public static bool Verify(ReadOnlySpan<byte> dataSealMasterKey, string cardUid, CardReadout readout)
    {
        ArgumentNullException.ThrowIfNull(readout);
        if (!JanusCardSeals.VerifyEnvironmentSeal(dataSealMasterKey, cardUid,
                ToSealed(readout.Environment.CardLastServiceDay, readout.Environment.Profile), readout.Environment.Seal))
            return false;
        foreach (var file in readout.Contracts)
        {
            if (!JanusCardSeals.VerifyContractSeal(dataSealMasterKey, cardUid, ToSealed(file.Contract), file.Seal))
                return false;
        }
        return true;
    }
}
