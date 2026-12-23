using Janus.Domain.EdgeSync;
using Janus.Edge.Hardware;

namespace Janus.Edge.Upload;

/// <summary>
/// Événement du contrat de montée v2 (ADR-010 §7.1), tel que la borne l'envoie à
/// <c>POST /api/terminals/me/validation-batches</c> : aucun montant, aucun solde, aucune action.
/// </summary>
/// <param name="EventId">Identifiant d'idempotence.</param>
/// <param name="CardUid">UID de la carte.</param>
/// <param name="OccurredAt">Heure du passage selon le véhicule.</param>
/// <param name="EventType">Toujours TRANSPORT_VALIDATION.</param>
/// <param name="DecisionSource">Toujours CARD.</param>
/// <param name="Sequence">Séquence du journal de la borne.</param>
/// <param name="Kind">VALIDATION ou CARD_WRITE_ABORTED.</param>
/// <param name="Status">FINAL, CONFIRMED ou ABORTED.</param>
/// <param name="Decision">ACCEPTED ou REJECTED.</param>
/// <param name="Reason">Raison de la règle en 6 étapes.</param>
/// <param name="Usage">CONTRACT si accepté, NONE sinon.</param>
/// <param name="ContractIndex">Emplacement de l'abonnement utilisé.</param>
/// <param name="ContractSaleEquipmentId">Guichet de la vente de l'abonnement utilisé.</param>
/// <param name="ContractSaleNumber">Numéro de la vente de l'abonnement utilisé.</param>
/// <param name="ServiceDay">Journée de service calculée par la borne, aaaa-mm-jj.</param>
/// <param name="CardCounterRead">Compteur lu sur la carte avant écriture.</param>
/// <param name="LastKnownCardCounter">Dernier compteur connu de la borne pour cette carte.</param>
/// <param name="CardTransactionCounter">Compteur de la carte après écriture (preuve).</param>
/// <param name="CardTransactionMac">Sceau de transaction v2 de la carte (preuve).</param>
/// <param name="KeyVersion">Version de la clé de sceau.</param>
/// <param name="Markers">Marqueurs de la borne.</param>
/// <param name="ListVersion">Version des listes au moment du passage.</param>
/// <param name="LineId">Ligne de montée.</param>
/// <param name="SectionId">Section de montée.</param>
/// <param name="SectionSource">GPS, DRIVER ou LINE_DEFAULT.</param>
/// <param name="AbortReason">Raison de l'abandon de l'écriture carte.</param>
public sealed record EdgeBatchEventBody(
    Guid EventId,
    string CardUid,
    DateTimeOffset OccurredAt,
    string EventType,
    string DecisionSource,
    long Sequence,
    string Kind,
    string Status,
    string Decision,
    string Reason,
    string Usage,
    int? ContractIndex,
    string? ContractSaleEquipmentId,
    long? ContractSaleNumber,
    string ServiceDay,
    long? CardCounterRead,
    long? LastKnownCardCounter,
    long? CardTransactionCounter,
    string? CardTransactionMac,
    byte? KeyVersion,
    IReadOnlyList<string> Markers,
    long ListVersion,
    string LineId,
    string SectionId,
    string SectionSource,
    string? AbortReason);

/// <summary>Écriture des événements du journal de la borne au format du contrat v2 (lot 7.3a ; la file d'envoi est <see cref="EdgeUploader"/>).</summary>
public static class EdgeBatchEvents
{
    /// <summary>Événement du contrat v2 pour une entrée terminée du journal.</summary>
    /// <exception cref="InvalidOperationException">Entrée encore « en cours » : la borne la garde jusqu'à sa confirmation ou son abandon.</exception>
    public static EdgeBatchEventBody ToEvent(EdgeJournalEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var status = entry.Status switch
        {
            EdgeJournalStatus.Final => EdgeEventStatus.Final,
            EdgeJournalStatus.Confirmed => EdgeEventStatus.Confirmed,
            EdgeJournalStatus.Aborted => EdgeEventStatus.Aborted,
            _ => throw new InvalidOperationException($"Journal entry {entry.Sequence} is still in progress: it is not sent."),
        };
        var kind = entry.EventType == EdgeJournalEventType.CardWriteAborted ? EdgeEventKind.CardWriteAborted : EdgeEventKind.Validation;
        return new EdgeBatchEventBody(
            entry.EventId,
            entry.CardUid,
            entry.OccurredAt,
            EdgeContractCodes.EventType,
            EdgeContractCodes.DecisionSourceCard,
            entry.Sequence,
            EdgeContractCodes.Format(kind),
            EdgeContractCodes.Format(status),
            EdgeContractCodes.Format(entry.Decision),
            entry.Reason,
            EdgeContractCodes.Format(entry.Usage),
            entry.ContractIndex,
            entry.ContractSale?.EquipmentId,
            entry.ContractSale?.SaleNumber,
            EdgeContractCodes.Format(entry.ServiceDay),
            entry.CardTransactionCounter,
            entry.LastKnownCardCounter,
            entry.Proof?.TransactionCounter,
            entry.Proof?.TransactionMac,
            entry.Proof?.KeyVersion,
            EdgeContractCodes.Format(entry.Markers),
            entry.ListVersion,
            entry.LineId,
            entry.SectionId,
            EdgeContractCodes.Format(entry.SectionSource),
            entry.AbortReason);
    }
}
