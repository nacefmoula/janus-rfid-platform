using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Janus.Api.Infrastructure.Persistence;
using Janus.Api.Observability;
using Janus.Api.Security;
using Janus.CardSecurity;
using Janus.Domain;
using Janus.Domain.EdgeSync;
using Janus.Domain.Validations;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;

namespace Janus.Api.Features.EdgeSync;

/// <summary>
/// Réception des lots de passages remontés par les bornes (lot 6A.1, ADR-009 §4.1 ; contrat v2 au lot 7.0b,
/// ADR-010 §7.1). La plateforme ne rejoue pas la décision de la borne : elle enregistre chaque passage, vérifie
/// le sceau de transaction v2 de la carte avec le code de la borne authentifiée, recalcule la journée de service
/// et marque les anomalies. La suite des compteurs des cartes touchées est ensuite réglée, sans argent
/// (<see cref="EdgeSettlementService"/>).
/// </summary>
public static class EdgeBatchEndpoints
{
    private const string OperationName = "edge_event";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly FinancialOperationMessages Messages = new(
        Busy: "Edge batch resource is temporarily locked by a concurrent operation. Please retry the same batch.",
        TransientConflictPersisted: "Temporary transactional conflict persisted after retries. Please retry the same batch.",
        RetriesExhausted: "Unable to record the edge batch after bounded retries. Please retry the same batch.",
        CommitNotPersisted: "An event of the batch could not be committed. Please retry the same batch.",
        ReconciliationFailed: "An event commit state is ambiguous and reconciliation failed. Please retry the same batch.");

    /// <summary>Enregistre la route.</summary>
    public static IEndpointRouteBuilder MapEdgeBatchEndpoints(this IEndpointRouteBuilder endpoints)
    {
        // Pas de limiteur par requête : le coût d'un lot est son nombre d'événements (EdgeEventRateLimiter).
        endpoints.MapPost("/api/terminals/me/validation-batches", ReceiveAsync)
            .RequireAuthorization(JanusPolicies.TerminalOnly);
        return endpoints;
    }

    private sealed record EdgeBatchServices(
        FinancialTransactionRunner Runner,
        JanusTransactionCommitHook CommitHook,
        ICentralSecureModule SecureModule,
        EdgeSyncSettings Settings,
        ILogger Logger);

    private static async Task<IResult> ReceiveAsync(
        HttpContext http,
        ClaimsPrincipal user,
        JanusDbContext db,
        FinancialTransactionRunner runner,
        JanusTransactionCommitHook commitHook,
        ICentralSecureModule secureModule,
        EdgeSyncSettings settings,
        EdgeEventRateLimiter limiter,
        EdgeSettlementService settlement,
        TimeProvider timeProvider,
        ILoggerFactory loggerFactory)
    {
        // L'identité de la borne vient uniquement du jeton (jamais du corps JSON).
        var terminalId = user.Identity?.Name ?? user.FindFirstValue(ClaimTypes.NameIdentifier);
        if (terminalId is null || JanusClaims.GetOrganizationId(user) is not int organizationId)
            return Results.Json(new { error = "unauthorized", message = "Terminal identity is incomplete." }, statusCode: StatusCodes.Status401Unauthorized);

        var body = await ReadBodyAsync(http, http.RequestAborted);
        if (body is null)
            return TooLarge();
        EdgeBatchRequest? request;
        try
        {
            request = JsonSerializer.Deserialize<EdgeBatchRequest>(body, Json);
        }
        catch (JsonException)
        {
            return Results.BadRequest(new { error = "invalid_json", message = "The batch is not valid JSON for the batch contract." });
        }
        if (request is null || request.BatchId == Guid.Empty || request.Events is null || request.Events.Any(e => e is null))
            return Results.BadRequest(new { error = "invalid_batch", message = "batchId and a list of events are required." });
        if (request.Events.Count == 0)
            return Results.BadRequest(new { error = "empty_batch", message = "A batch carries at least one event." });
        if (request.Events.Count > EdgeBatchLimits.MaxEvents)
            return TooLarge();
        if (!secureModule.IsAvailable)
            return Results.Json(new { error = "card_security_unavailable", message = "No card sealing keys are configured: card proofs cannot be verified." },
                statusCode: StatusCodes.Status503ServiceUnavailable);

        var contentHash = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(request.Events, Json)));
        var stored = await db.EdgeBatches.AsNoTracking()
            .SingleOrDefaultAsync(b => b.TerminalId == terminalId && b.BatchId == request.BatchId, http.RequestAborted);
        if (stored is not null)
            return Replay(stored, contentHash, body, timeProvider);

        if (!limiter.TryAcquire(terminalId, request.Events.Count, out var retryAfter))
        {
            http.Response.Headers.RetryAfter = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
            return Results.Json(new { error = "rate_limited", message = "Too many events for this terminal. Retry the same batch later." },
                statusCode: StatusCodes.Status429TooManyRequests);
        }

        var services = new EdgeBatchServices(runner, commitHook, secureModule, settings, loggerFactory.CreateLogger(typeof(EdgeBatchEndpoints)));
        var receivedAt = timeProvider.GetUtcNow();
        var lastSequence = await db.EdgePassages.AsNoTracking().Where(p => p.TerminalId == terminalId).MaxAsync(p => (long?)p.Sequence, http.RequestAborted);
        var events = request.Events;
        var results = new EdgeEventResult[events.Count];
        var recorded = new List<EdgeEventResult>();

        // Traitement dans l'ordre de la séquence de la borne, réponse dans l'ordre de la requête.
        foreach (var index in Enumerable.Range(0, events.Count).OrderBy(i => events[i].Sequence).ThenBy(i => i))
        {
            var dto = events[index];
            if (!EdgeBatchEventMapper.TryMap(dto, out var report, out var invalidReason))
            {
                results[index] = new EdgeEventResult(dto.EventId, dto.Sequence, EdgeEventResults.Invalid, [], invalidReason);
                continue;
            }

            var context = new EventContext(terminalId, organizationId, request.BatchId, request.ClockOffsetMs, receivedAt, lastSequence);
            var response = await RecordEventAsync(services, context, report!);
            // Erreur transactionnelle (503) : les événements déjà enregistrés le restent, la borne rejoue le même lot.
            if (response is not EventOutcome outcome)
                return response;
            results[index] = outcome.Result;
            if (outcome.NewlyRecorded)
            {
                recorded.Add(outcome.Result);
                lastSequence = Math.Max(lastSequence ?? 0, report!.Sequence);
            }
        }

        RecordMetrics(results, recorded);
        var batchResponse = await StoreBatchAsync(db, new StoredBatchKey(terminalId, organizationId, request.BatchId, contentHash, body, ShortText.ReadOrNull(request.EdgeSoftwareVersion, JanusSchemaLimits.SoftwareVersionMaxLength)), results, receivedAt, timeProvider);
        // Lot 6A.2 (S1) : règlement des cartes touchées, après l'enregistrement. Il ne change pas la réponse et
        // ne fait jamais échouer le lot (déjà enregistré) : la tâche périodique reprend un règlement interrompu.
        if (recorded.Count > 0)
            await settlement.SettleBatchAsync(terminalId, request.BatchId);
        return batchResponse;
    }

    private sealed record EventContext(string TerminalId, int OrganizationId, Guid BatchId, long? ClockOffsetMs, DateTimeOffset ReceivedAt, long? LastSequence);

    private static async Task<IResult> RecordEventAsync(EdgeBatchServices services, EventContext context, EdgePassageReport report)
    {
        var payloadHash = ValidationPayloadFingerprint.Compute(report.EventId, report.CardUid, report.OccurredAt, EdgeContractCodes.EventType);
        var decisionHash = EdgeDecisionFingerprint.Compute(report);
        var macStatus = CheckMac(services.SecureModule, context.TerminalId, report);

        return await services.Runner.ExecuteAsync(new FinancialOperation
        {
            Name = OperationName,
            CorrelationKey = $"terminal={context.TerminalId}, eventId={report.EventId}",
            Messages = Messages,
            // Une DbUpdateException avant COMMIT peut masquer la violation d'unicité (TerminalId, EventId) d'un concurrent.
            IsIdempotencyRace = static (ex, sqlState) =>
                string.Equals(sqlState, PostgresErrors.UniqueViolation, StringComparison.Ordinal) || ex is DbUpdateException,
            FindCommittedAsync = db => FindExistingAsync(db, services.Logger, context.TerminalId, report, payloadHash, decisionHash, asDuplicate: true),
            ExecuteAsync = async (db, _) =>
            {
                // LOT-5A : seule une carte de l'organisation de la borne est connue ; une autre est inconnue, sans fuite d'existence.
                var cardId = await db.Cards.AsNoTracking()
                    .Where(c => c.Uid == report.CardUid && c.OrganizationId == context.OrganizationId)
                    .Select(c => (int?)c.Id)
                    .SingleOrDefaultAsync();
                // Lot 7.2b-2 (H13) : heure de la déclaration de perte ou de vol de la carte, pour OPPOSED_AT_EVENT_TIME.
                var declaredAt = cardId is not { } knownCard ? null
                    : await db.CardLossDeclarations.AsNoTracking().Where(d => d.CardId == knownCard).Select(d => (DateTimeOffset?)d.DeclaredAt).SingleOrDefaultAsync();
                var inspection = EdgePassageRules.Inspect(report,
                    new EdgeInspectionContext(context.ReceivedAt, context.ClockOffsetMs, macStatus, cardId is not null, context.LastSequence, declaredAt),
                    services.Settings);

                var aborted = report.Kind == EdgeEventKind.CardWriteAborted;
                var validation = new ValidationEvent
                {
                    OrganizationId = context.OrganizationId,
                    TerminalId = context.TerminalId,
                    EventId = report.EventId,
                    CardUid = report.CardUid,
                    PayloadHash = payloadHash,
                    EventType = EdgeContractCodes.EventType,
                    Decision = aborted ? ValidationDecision.Rejected : report.Decision,
                    Reason = aborted ? EdgeContractCodes.CardWriteAbortedReason : report.Reason,
                    OccurredAt = report.OccurredAt.ToUniversalTime(),
                    ReceivedAt = context.ReceivedAt,
                };
                db.Validations.Add(validation);
                await db.SaveChangesAsync();

                var passage = ToPassage(report, context, validation.Id, cardId, decisionHash, macStatus, inspection);
                db.EdgePassages.Add(passage);
                await db.SaveChangesAsync();

                foreach (var type in inspection.Anomalies)
                {
                    db.EdgeAnomalies.Add(new EdgeAnomaly
                    {
                        OrganizationId = context.OrganizationId,
                        Type = type,
                        TerminalId = context.TerminalId,
                        EdgePassageId = passage.Id,
                        EventId = report.EventId,
                        CardUid = report.CardUid,
                        Detail = Detail(type, report, context, inspection),
                        DetectedAt = context.ReceivedAt,
                    });
                }

                var result = new EdgeEventResult(report.EventId, report.Sequence, passage.Result, inspection.Anomalies);
                return FinancialStep.Commit(() => new EventOutcome(result, NewlyRecorded: true));
            },
            // Lu au moment du COMMIT : le point d'injection de panne peut être armé par un test à tout moment.
            AfterCommitAsync = () => services.CommitHook.OnAfterValidationDatabaseCommitAsync is { } hook
                ? hook(context.TerminalId, report.EventId, CancellationToken.None)
                : Task.CompletedTask,
            ReconcileAmbiguousCommitAsync = (db, _) =>
                FindExistingAsync(db, services.Logger, context.TerminalId, report, payloadHash, decisionHash, asDuplicate: false),
        });
    }

    // Le sceau couvre le code de la borne qui a écrit la carte : la plateforme y met la borne authentifiée.
    // Une borne qui remonte le passage d'une autre obtient donc un sceau invalide.
    private static EdgeMacStatus CheckMac(ICentralSecureModule secureModule, string terminalId, EdgePassageReport report)
    {
        if (report.Proof is not { } proof)
            return EdgeMacStatus.Absent;
        // Une écriture confirmée est un passage accepté : abonnement et vente sont présents (contrôle de forme).
        var sealedPassage = new SealedPassage(report.OccurredAt, terminalId, proof.TransactionCounter, report.ContractIndex!.Value,
            report.ContractSaleEquipmentId!, report.ContractSaleNumber!.Value, report.LineId, report.SectionId);
        return secureModule.VerifyTransactionSeal(report.CardUid, sealedPassage, proof.KeyVersion, proof.TransactionMac)
            ? EdgeMacStatus.Valid
            : EdgeMacStatus.Invalid;
    }

    private static async Task<IResult?> FindExistingAsync(
        JanusDbContext db, ILogger logger, string terminalId, EdgePassageReport report, string payloadHash, string decisionHash, bool asDuplicate)
    {
        var validation = await db.Validations.AsNoTracking()
            .Where(v => v.TerminalId == terminalId && v.EventId == report.EventId)
            .Select(v => new { v.Id, v.PayloadHash })
            .SingleOrDefaultAsync();
        if (validation is null)
            return null;

        var passage = await db.EdgePassages.AsNoTracking()
            .Where(p => p.ValidationId == validation.Id)
            .Select(p => new { p.Id, p.DecisionHash, p.Result })
            .SingleOrDefaultAsync();
        var conflict = passage is null ? "event_id_used_online"
            : !string.Equals(validation.PayloadHash, payloadHash, StringComparison.Ordinal) ? "payload_mismatch"
            : !string.Equals(passage.DecisionHash, decisionHash, StringComparison.Ordinal) ? "decision_mismatch"
            : null;
        if (conflict is not null)
        {
            // Incident de sécurité : un même événement remonté avec un autre contenu ou une autre décision.
            logger.LogWarning("Edge event conflict: terminal={TerminalId}, eventId={EventId}, reason={Reason}", terminalId, report.EventId, conflict);
            return new EventOutcome(new EdgeEventResult(report.EventId, report.Sequence, EdgeEventResults.Conflict, [], conflict), NewlyRecorded: false);
        }

        var anomalies = await db.EdgeAnomalies.AsNoTracking()
            .Where(a => a.EdgePassageId == passage!.Id)
            .OrderBy(a => a.Id)
            .Select(a => a.Type)
            .ToListAsync();
        // Après un commit ambigu, l'événement vient d'être enregistré par cette requête : résultat d'origine.
        var result = asDuplicate ? EdgeEventResults.Duplicate : passage!.Result;
        return new EventOutcome(new EdgeEventResult(report.EventId, report.Sequence, result, anomalies), NewlyRecorded: !asDuplicate);
    }

    private static EdgePassage ToPassage(
        EdgePassageReport report, EventContext context, long validationId, int? cardId, string decisionHash, EdgeMacStatus macStatus, EdgeInspection inspection) => new()
        {
            FormatVersion = EdgePassageFormats.V2,
            OrganizationId = context.OrganizationId,
            ValidationId = validationId,
            TerminalId = context.TerminalId,
            EventId = report.EventId,
            BatchId = context.BatchId,
            Sequence = report.Sequence,
            Kind = EdgeContractCodes.Format(report.Kind),
            Status = EdgeContractCodes.Format(report.Status),
            CardId = cardId,
            CardUid = report.CardUid,
            DecisionHash = decisionHash,
            EdgeDecision = EdgeContractCodes.Format(report.Decision),
            EdgeReason = report.Reason,
            Usage = EdgeContractCodes.Format(report.Usage),
            ContractIndex = report.ContractIndex,
            ContractSaleEquipmentId = report.ContractSaleEquipmentId,
            ContractSaleNumber = report.ContractSaleNumber,
            CardCounterRead = report.CardCounterRead,
            LastKnownCardCounter = report.LastKnownCardCounter,
            CardTransactionCounter = report.Proof?.TransactionCounter,
            TransactionMac = report.Proof?.TransactionMac,
            KeyVersion = report.Proof?.KeyVersion,
            Markers = (int)report.Markers,
            ListVersion = report.ListVersion,
            LineId = report.LineId,
            SectionId = report.SectionId,
            SectionSource = EdgeContractCodes.Format(report.SectionSource),
            ServiceDay = inspection.ServiceDay,
            ReportedServiceDay = report.ServiceDay,
            AbortReason = report.AbortReason,
            MacStatus = EdgeMacStatusCodes.Format(macStatus),
            OccurredAt = report.OccurredAt.ToUniversalTime(),
            CorrectedOccurredAt = inspection.CorrectedOccurredAt?.ToUniversalTime(),
            ClockOffsetMs = context.ClockOffsetMs,
            ReceivedAt = context.ReceivedAt,
            Result = inspection.Anomalies.Count == 0 ? EdgeEventResults.Recorded : EdgeEventResults.Anomaly,
        };

    private static string? Detail(string type, EdgePassageReport report, EventContext context, EdgeInspection inspection) => type switch
    {
        EdgeAnomalyTypes.CardMacInvalid => Invariant($"keyVersion={report.Proof?.KeyVersion}, counter={report.Proof?.TransactionCounter}"),
        EdgeAnomalyTypes.CardCounterRewind => Invariant($"detectedBy=terminal, counterRead={report.CardCounterRead}, lastKnown={report.LastKnownCardCounter}"),
        EdgeAnomalyTypes.ClockSkew => Invariant($"occurredAt={report.OccurredAt.ToUniversalTime():O}, corrected={inspection.CorrectedOccurredAt?.ToUniversalTime():O}, clockOffsetMs={context.ClockOffsetMs}"),
        EdgeAnomalyTypes.StaleEvent => Invariant($"occurredAt={report.OccurredAt.ToUniversalTime():O}, receivedAt={context.ReceivedAt.ToUniversalTime():O}"),
        EdgeAnomalyTypes.TerminalSequenceGap => Invariant($"previousSequence={context.LastSequence}, sequence={report.Sequence}"),
        EdgeAnomalyTypes.ListsStale => Invariant($"listVersion={report.ListVersion}"),
        EdgeAnomalyTypes.CardDataInvalid => Invariant($"reason={report.Reason}, counterRead={report.CardCounterRead}"),
        EdgeAnomalyTypes.ServiceDayMismatch => Invariant($"reported={EdgeContractCodes.Format(report.ServiceDay)}, platform={EdgeContractCodes.Format(inspection.ServiceDay)}, occurredAt={report.OccurredAt.ToUniversalTime():O}"),
        EdgeAnomalyTypes.SectionDefaulted => Invariant($"lineId={report.LineId}, sectionId={report.SectionId}"),
        EdgeAnomalyTypes.OpposedAtEventTime => Invariant($"occurredAt={(inspection.CorrectedOccurredAt ?? report.OccurredAt).ToUniversalTime():O}"),
        _ => null,
    };

    private static string Invariant(FormattableString value) => value.ToString(CultureInfo.InvariantCulture);

    private sealed record StoredBatchKey(string TerminalId, int OrganizationId, Guid BatchId, string ContentHash, byte[] Body, string? SoftwareVersion);

    private static async Task<IResult> StoreBatchAsync(
        JanusDbContext db, StoredBatchKey key, EdgeEventResult[] results, DateTimeOffset receivedAt, TimeProvider timeProvider)
    {
        var (terminalId, organizationId, batchId, contentHash, body, softwareVersion) = key;
        db.EdgeBatches.Add(new EdgeBatch
        {
            OrganizationId = organizationId,
            TerminalId = terminalId,
            BatchId = batchId,
            ContentHash = contentHash,
            EventCount = results.Length,
            ResultsJson = JsonSerializer.Serialize(results, Json),
            ReceivedAt = receivedAt,
            SoftwareVersion = softwareVersion,
        });
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (string.Equals(PostgresErrors.TryGetSqlState(ex), PostgresErrors.UniqueViolation, StringComparison.Ordinal))
        {
            // Le même lot reçu deux fois en parallèle : la première réponse enregistrée fait foi.
            db.ChangeTracker.Clear();
            var winner = await db.EdgeBatches.AsNoTracking().SingleAsync(b => b.TerminalId == terminalId && b.BatchId == batchId);
            return Replay(winner, contentHash, body, timeProvider);
        }
        return Results.Ok(new EdgeBatchResponse(batchId, Replayed: false, timeProvider.GetUtcNow(), results));
    }

    private static IResult Replay(EdgeBatch stored, string contentHash, byte[] body, TimeProvider timeProvider)
    {
        // Un lot v1 enregistré avant le lot 7.0b garde son empreinte v1 : son rejeu rend les résultats d'origine.
        if (!string.Equals(stored.ContentHash, contentHash, StringComparison.Ordinal)
            && !string.Equals(stored.ContentHash, LegacyContentHash(body), StringComparison.Ordinal))
            return Results.Conflict(new { error = "batch_conflict", message = "batchId already used with a different content." });
        var results = JsonSerializer.Deserialize<EdgeEventResult[]>(stored.ResultsJson, Json) ?? [];
        return Results.Ok(new EdgeBatchResponse(stored.BatchId, Replayed: true, timeProvider.GetUtcNow(), results));
    }

    /// <summary>Empreinte de contenu d'un lot selon le contrat v1 figé (<see cref="LegacyEdgeBatchEventV1"/>), ou null.</summary>
    internal static string? LegacyContentHash(byte[] body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                return null;
            // Même lecture que le désérialiseur du lot (noms de propriétés insensibles à la casse).
            var events = document.RootElement.EnumerateObject()
                .FirstOrDefault(p => string.Equals(p.Name, "events", StringComparison.OrdinalIgnoreCase)).Value;
            if (events.ValueKind != JsonValueKind.Array)
                return null;
            var legacy = events.Deserialize<List<LegacyEdgeBatchEventV1>>(Json);
            return legacy is null ? null : Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(legacy, Json)));
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static void RecordMetrics(EdgeEventResult[] results, List<EdgeEventResult> recorded)
    {
        foreach (var result in results)
            EdgeSyncMetrics.RecordEvent(result.Result);
        foreach (var type in recorded.SelectMany(r => r.Anomalies))
            EdgeSyncMetrics.RecordAnomaly(type);
    }

    // Lecture bornée du corps : null au-delà de 256 Kio (413), sans dépendre du serveur HTTP.
    private static async Task<byte[]?> ReadBodyAsync(HttpContext http, CancellationToken cancellationToken)
    {
        if (http.Request.ContentLength > EdgeBatchLimits.MaxBodyBytes)
            return null;
        if (http.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } sizeFeature)
            sizeFeature.MaxRequestBodySize = EdgeBatchLimits.MaxBodyBytes;
        using var buffer = new MemoryStream();
        var chunk = new byte[16 * 1024];
        int read;
        while ((read = await http.Request.Body.ReadAsync(chunk, cancellationToken)) > 0)
        {
            if (buffer.Length + read > EdgeBatchLimits.MaxBodyBytes)
                return null;
            await buffer.WriteAsync(chunk.AsMemory(0, read), cancellationToken);
        }
        return buffer.ToArray();
    }

    private static IResult TooLarge() => Results.Json(
        new { error = "batch_too_large", message = Invariant($"A batch carries at most {EdgeBatchLimits.MaxEvents} events and {EdgeBatchLimits.MaxBodyBytes} bytes.") },
        statusCode: StatusCodes.Status413PayloadTooLarge);

    /// <summary>
    /// Résultat typé d'un événement, transporté par <see cref="FinancialTransactionRunner"/> (qui rend un
    /// <see cref="IResult"/>). Jamais écrit tel quel dans une réponse HTTP : seules les erreurs du runner le sont.
    /// </summary>
    private sealed record EventOutcome(EdgeEventResult Result, bool NewlyRecorded) : IResult
    {
        public Task ExecuteAsync(HttpContext httpContext) =>
            throw new InvalidOperationException("An edge event outcome is aggregated into the batch response, never written alone.");
    }
}

/// <summary>Métriques de la réception des lots, à cardinalité bornée (aucun UID, code de borne ni eventId).</summary>
public static class EdgeSyncMetrics
{
    private static readonly System.Diagnostics.Metrics.Counter<long> EventsTotal = JanusMetrics.Meter.CreateCounter<long>(
        "janus_edge_batch_events_total", unit: "{event}", description: "Événements de lots remontés par les bornes, par résultat");

    private static readonly System.Diagnostics.Metrics.Counter<long> AnomaliesTotal = JanusMetrics.Meter.CreateCounter<long>(
        "janus_edge_anomalies_total", unit: "{anomaly}", description: "Anomalies détectées sur les passages remontés, par type");

    /// <summary>
    /// Fait exister chaque série à zéro dès le démarrage : sans cela, la première carte falsifiée ferait apparaître une série déjà à 1,
    /// et aucune alerte sur une augmentation ne la verrait.
    /// </summary>
    public static void Publish()
    {
        foreach (var type in EdgeAnomalyTypes.All)
            AnomaliesTotal.Add(0, new KeyValuePair<string, object?>("type", type));
        foreach (var result in new[] { EdgeEventResults.Recorded, EdgeEventResults.Duplicate, EdgeEventResults.Conflict, EdgeEventResults.Anomaly, EdgeEventResults.Invalid })
            EventsTotal.Add(0, new KeyValuePair<string, object?>("result", result));
    }

    /// <summary>Compte un résultat d'événement (label result : valeur de <see cref="EdgeEventResults"/>).</summary>
    public static void RecordEvent(string result) => EventsTotal.Add(1, new KeyValuePair<string, object?>("result", result));

    /// <summary>Compte une anomalie (label type : valeur de <see cref="EdgeAnomalyTypes"/>).</summary>
    public static void RecordAnomaly(string type) => AnomaliesTotal.Add(1, new KeyValuePair<string, object?>("type", type));

    private static readonly System.Diagnostics.Metrics.Counter<long> SettlementsTotal = JanusMetrics.Meter.CreateCounter<long>(
        "janus_edge_settlements_total", unit: "{settlement}", description: "Règlements des écritures carte (suite des compteurs), par résultat");

    /// <summary>Compte un règlement (label outcome : valeur de <see cref="EdgeSettlementOutcomes"/>).</summary>
    public static void RecordSettlement(string outcome) => SettlementsTotal.Add(1, new KeyValuePair<string, object?>("outcome", outcome));
}
