using Janus.Domain.EdgeSync;
using Janus.Domain.Validations;

namespace Janus.Api.Features.EdgeSync;

/// <summary>Analyse d'un événement du contrat de montée v2 vers un <see cref="EdgePassageReport"/> du domaine.</summary>
public static class EdgeBatchEventMapper
{
    /// <summary>Retourne le rapport, ou la raison d'un résultat INVALID.</summary>
    public static bool TryMap(EdgeBatchEvent dto, out EdgePassageReport? report, out string? invalidReason)
    {
        ArgumentNullException.ThrowIfNull(dto);
        report = null;
        invalidReason = Parse(dto, out var parsed) ?? EdgePassageRules.Validate(parsed!);
        if (invalidReason is not null)
            return false;
        report = parsed;
        return true;
    }

    private static string? Parse(EdgeBatchEvent dto, out EdgePassageReport? report)
    {
        report = null;
        // Un événement « en cours » est reconnu avant tout autre contrôle : la borne doit le garder.
        if (string.Equals(dto.Status, EdgeContractCodes.StatusInProgress, StringComparison.Ordinal))
            return EdgeInvalidReasons.InProgress;
        // Contrat v1 (porte-monnaie) : refusé depuis le lot 7.0b, la borne doit être mise à jour.
        if (dto.HasLegacyFields)
            return EdgeInvalidReasons.LegacyFormat;
        if (dto.EventId == Guid.Empty)
            return EdgeInvalidReasons.EventId;
        if (string.IsNullOrWhiteSpace(dto.CardUid))
            return EdgeInvalidReasons.CardUid;
        if (dto.OccurredAt is not { } occurredAt)
            return EdgeInvalidReasons.OccurredAt;
        if (!string.Equals(dto.EventType, EdgeContractCodes.EventType, StringComparison.Ordinal))
            return EdgeInvalidReasons.EventType;
        if (!string.Equals(dto.DecisionSource, EdgeContractCodes.DecisionSourceCard, StringComparison.Ordinal))
            return EdgeInvalidReasons.DecisionSource;
        if (!EdgeContractCodes.TryParseKind(dto.Kind, out var kind)
            || !EdgeContractCodes.TryParseStatus(dto.Status, out var status)
            || !EdgeContractCodes.TryParseDecision(dto.Decision, out var decision)
            || !EdgeContractCodes.TryParseUsage(dto.Usage, out var usage)
            || !EdgeContractCodes.TryParseSectionSource(dto.SectionSource, out var sectionSource)
            || !EdgeContractCodes.TryParseMarkers(dto.Markers, out var markers))
            return EdgeInvalidReasons.UnknownCode;
        if (!EdgeContractCodes.TryParseServiceDay(dto.ServiceDay, out var serviceDay))
            return EdgeInvalidReasons.ServiceDay;

        EdgeCardProof? proof = null;
        var proofParts = (dto.CardTransactionCounter is null ? 0 : 1) + (dto.CardTransactionMac is null ? 0 : 1) + (dto.KeyVersion is null ? 0 : 1);
        if (proofParts == 3)
            proof = new EdgeCardProof(dto.CardTransactionCounter!.Value, dto.CardTransactionMac!.ToUpperInvariant(), dto.KeyVersion!.Value);
        else if (proofParts != 0)
            return EdgeInvalidReasons.Proof;

        report = new EdgePassageReport
        {
            EventId = dto.EventId,
            CardUid = ValidationPolicy.NormalizeCardUid(dto.CardUid),
            OccurredAt = occurredAt,
            Sequence = dto.Sequence,
            Kind = kind,
            Status = status,
            Decision = decision,
            Reason = dto.Reason ?? "",
            Usage = usage,
            ContractIndex = dto.ContractIndex,
            ContractSaleEquipmentId = dto.ContractSaleEquipmentId,
            ContractSaleNumber = dto.ContractSaleNumber,
            ServiceDay = serviceDay,
            CardCounterRead = dto.CardCounterRead,
            LastKnownCardCounter = dto.LastKnownCardCounter,
            Markers = markers,
            ListVersion = dto.ListVersion,
            LineId = dto.LineId ?? "",
            SectionId = dto.SectionId ?? "",
            SectionSource = sectionSource,
            Proof = proof,
            AbortReason = dto.AbortReason,
        };
        return null;
    }
}
