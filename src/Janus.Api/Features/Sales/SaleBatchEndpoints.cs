using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Janus.Api.Features.EdgeSync;
using Janus.Api.Infrastructure.Persistence;
using Janus.Api.Security;
using Janus.CardSecurity;
using Janus.Domain;
using Janus.Domain.Cards;
using Janus.Domain.Catalog;
using Janus.Domain.Holders;
using Janus.Domain.Network;
using Janus.Domain.Sales;
using Janus.Domain.Subscriptions;
using Janus.Domain.Terminals;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;

namespace Janus.Api.Features.Sales;

/// <summary>
/// Réception des ventes signées d'un guichet (lot 7.2a, ADR-010 §6, décisions G3, G4, G8 et G13). Chaque vente est
/// vérifiée (forme, signature de la clé du guichet, chaînage) puis enregistrée dans sa propre transaction, sous le verrou
/// consultatif du guichet : une vente bien signée n'est jamais refusée pour une raison métier (l'argent est encaissé), elle
/// est enregistrée avec ses anomalies. Une vente qui écrit la carte entre ensuite dans la suite des compteurs de la carte.
/// </summary>
public static class SaleBatchEndpoints
{
    /// <summary>Classe du verrou consultatif PostgreSQL des journaux de guichet (<c>pg_advisory_xact_lock(classe, guichet)</c>).</summary>
    public const int CounterJournalLockClass = 7201;

    private const string OperationName = "counter_sale";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly FinancialOperationMessages Messages = new(
        Busy: "The counter journal is temporarily locked by a concurrent batch. Please retry the same batch.",
        TransientConflictPersisted: "Temporary transactional conflict persisted after retries. Please retry the same batch.",
        RetriesExhausted: "Unable to record the sale batch after bounded retries. Please retry the same batch.",
        CommitNotPersisted: "A sale of the batch could not be committed. Please retry the same batch.",
        ReconciliationFailed: "A sale commit state is ambiguous and reconciliation failed. Please retry the same batch.");

    /// <summary>Enregistre les routes du guichet.</summary>
    public static IEndpointRouteBuilder MapSaleBatchEndpoints(this IEndpointRouteBuilder endpoints)
    {
        // Pas de limiteur par requête : le coût d'un lot est son nombre de ventes (même limiteur que les bornes).
        endpoints.MapPost("/api/counters/me/sale-batches", ReceiveAsync)
            .RequireAuthorization(JanusPolicies.CounterOnly);
        return endpoints;
    }

    private sealed record CounterContext(int CounterId, string CounterCode, int OrganizationId, string PublicKey, Guid BatchId, DateTimeOffset ReceivedAt, string? SoftwareVersion);

    private sealed record SaleServices(FinancialTransactionRunner Runner, ICentralSecureModule SecureModule, ServiceDayClock Clock, ILogger Logger);

    private static async Task<IResult> ReceiveAsync(
        HttpContext http,
        ClaimsPrincipal user,
        JanusDbContext db,
        FinancialTransactionRunner runner,
        ICentralSecureModule secureModule,
        EdgeEventRateLimiter limiter,
        EdgeSettlementService settlement,
        ServiceDayClock clock,
        TimeProvider timeProvider,
        ILoggerFactory loggerFactory)
    {
        // L'identité du guichet vient uniquement du jeton (jamais du corps JSON).
        var counterCode = user.Identity?.Name;
        if (counterCode is null || JanusClaims.GetOrganizationId(user) is not int organizationId)
            return Results.Json(new { error = "unauthorized", message = "Counter identity is incomplete." }, statusCode: StatusCodes.Status401Unauthorized);
        var counter = await db.Terminals.AsNoTracking()
            .Where(t => t.Code == counterCode && t.OrganizationId == organizationId && t.EquipmentType == EquipmentTypes.Counter)
            .Select(t => new { t.Id, t.JournalPublicKey })
            .SingleOrDefaultAsync(http.RequestAborted);
        if (counter?.JournalPublicKey is null)
            return Results.Json(new { error = "unauthorized", message = "Counter identity is incomplete." }, statusCode: StatusCodes.Status401Unauthorized);

        var body = await ReadBodyAsync(http, http.RequestAborted);
        if (body is null)
            return TooLarge();
        SaleBatchRequest? request;
        try
        {
            request = JsonSerializer.Deserialize<SaleBatchRequest>(body, Json);
        }
        catch (JsonException)
        {
            return Results.BadRequest(new { error = "invalid_json", message = "The batch is not valid JSON for the sale batch contract." });
        }
        if (request is null || request.BatchId == Guid.Empty || request.Sales is null || request.Sales.Any(s => s is null))
            return Results.BadRequest(new { error = "invalid_batch", message = "batchId and a list of sales are required." });
        if (request.Sales.Count == 0)
            return Results.BadRequest(new { error = "empty_batch", message = "A batch carries at least one sale." });
        if (request.Sales.Count > SaleBatchLimits.MaxSales)
            return TooLarge();
        if (!secureModule.IsAvailable)
            return Results.Json(new { error = "card_security_unavailable", message = "No card sealing keys are configured: card writes cannot be verified." },
                statusCode: StatusCodes.Status503ServiceUnavailable);

        var contentHash = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(request.Sales, Json)));
        var stored = await db.SaleBatches.AsNoTracking()
            .SingleOrDefaultAsync(b => b.CounterId == counter.Id && b.BatchId == request.BatchId, http.RequestAborted);
        if (stored is not null)
            return Replay(stored, contentHash, timeProvider);

        if (!limiter.TryAcquire(counterCode, request.Sales.Count, out var retryAfter))
        {
            http.Response.Headers.RetryAfter = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
            return Results.Json(new { error = "rate_limited", message = "Too many sales for this counter. Retry the same batch later." },
                statusCode: StatusCodes.Status429TooManyRequests);
        }

        var context = new CounterContext(counter.Id, counterCode, organizationId, counter.JournalPublicKey, request.BatchId, timeProvider.GetUtcNow(),
            ShortText.ReadOrNull(request.SoftwareVersion, JanusSchemaLimits.SoftwareVersionMaxLength));
        var services = new SaleServices(runner, secureModule, clock, loggerFactory.CreateLogger(typeof(SaleBatchEndpoints)));
        var sales = request.Sales!;
        var results = new SaleResultDto[sales.Count];
        var touchedCards = new SortedSet<int>();

        // Traitement par numéro de vente croissant (chaînage), réponse dans l'ordre de la requête.
        foreach (var index in Enumerable.Range(0, sales.Count).OrderBy(i => sales[i]!.SaleNumber).ThenBy(i => i))
        {
            var dto = sales[index]!;
            var line = ToLine(dto, counterCode);
            var malformed = SaleJournalFormat.Validate(line);
            var canonical = malformed is null ? SaleJournalFormat.Canonical(line) : null;
            if (canonical is { Length: > SaleJournalFormat.MaxLineLength })
                malformed = "line";
            if (malformed is not null)
            {
                results[index] = await RefuseAsync(db, context, dto, SaleAnomalyTypes.Malformed, malformed);
                SaleMetrics.RecordSale(line.Type, SaleResults.Invalid);
                continue;
            }
            if (!SaleJournalFormat.VerifySignature(context.PublicKey, canonical!, dto.Signature))
            {
                results[index] = await RefuseAsync(db, context, dto, SaleAnomalyTypes.SignatureInvalid, "signature");
                SaleMetrics.RecordSale(line.Type, SaleResults.Invalid);
                continue;
            }

            var response = await RecordSaleAsync(services, context, line, canonical!, dto.Signature!);
            // Erreur transactionnelle (503) : les ventes déjà enregistrées le restent, le guichet rejoue le même lot.
            if (response is not SaleOutcome outcome)
                return response;
            results[index] = outcome.Result;
            if (outcome.NewlyRecorded)
            {
                SaleMetrics.RecordAmount(line.Type, line.AmountMillimes);
                if (outcome.SettleCardId is { } cardId)
                    touchedCards.Add(cardId);
            }
            SaleMetrics.RecordSale(line.Type, outcome.Result.Result);
        }

        var batchResponse = await StoreBatchAsync(db, context, contentHash, results, timeProvider);
        // G13 : les écritures carte des ventes rejoignent la suite des compteurs ; un échec est repris par la tâche périodique.
        foreach (var cardId in touchedCards)
            await settlement.SettleCardAsync(cardId);
        return batchResponse;
    }

    private static SaleJournalLine ToLine(SaleLineDto dto, string counterCode) => new()
    {
        CounterCode = counterCode,
        SaleNumber = dto.SaleNumber,
        PreviousHash = dto.PreviousHash ?? "",
        // Le journal est à la milliseconde : la ligne canonique et la vente enregistrée gardent la même heure.
        SoldAt = DateTimeOffset.FromUnixTimeMilliseconds(dto.SoldAt?.ToUnixTimeMilliseconds() ?? 0),
        Type = dto.Type ?? "",
        CardUid = dto.CardUid ?? "",
        HolderId = dto.HolderId,
        ProofId = dto.ProofId,
        ProfileCode = dto.ProfileCode,
        ProfileLastServiceDay = dto.ProfileLastServiceDay,
        CardLastServiceDay = dto.CardLastServiceDay,
        ProductCode = dto.ProductCode,
        ContractIndex = dto.ContractIndex,
        FirstServiceDay = dto.FirstServiceDay,
        LastServiceDay = dto.LastServiceDay,
        OriginalSaleCounterCode = dto.OriginalSaleCounterCode,
        OriginalSaleNumber = dto.OriginalSaleNumber,
        ReplacedCardUid = dto.ReplacedCardUid,
        AmountMillimes = dto.AmountMillimes,
        GridVersion = dto.GridVersion,
        CardCounter = dto.CardCounter,
        CardSeal = dto.CardSeal,
        KeyVersion = dto.KeyVersion,
    };

    // Vente refusée avant toute lecture (forme, signature) : seule l'anomalie est écrite, sans donnée de la vente au-delà
    // de son numéro et de sa carte (bornés et sans donnée personnelle).
    private static async Task<SaleResultDto> RefuseAsync(JanusDbContext db, CounterContext context, SaleLineDto dto, string type, string reason)
    {
        var cardUid = dto.CardUid is { Length: > 0 and <= JanusSchemaLimits.CardUidMaxLength } uid && SaleJournalFormat.IsValidCardUid(uid) ? uid : null;
        db.SaleAnomalies.Add(new SaleAnomaly
        {
            OrganizationId = context.OrganizationId,
            CounterId = context.CounterId,
            Type = type,
            SaleNumber = dto.SaleNumber,
            CardUid = cardUid,
            Detail = Invariant($"field={reason}"),
            DetectedAt = context.ReceivedAt,
        });
        await db.SaveChangesAsync();
        return new SaleResultDto(dto.SaleNumber, SaleResults.Invalid, [type], reason);
    }

    private static async Task<IResult> RecordSaleAsync(SaleServices services, CounterContext context, SaleJournalLine line, string canonical, string signature)
    {
        var lineHash = SaleJournalFormat.Hash(canonical);
        var sealStatus = CheckCardSeal(services.SecureModule, line);
        return await services.Runner.ExecuteAsync(new FinancialOperation
        {
            Name = OperationName,
            CorrelationKey = Invariant($"counter={context.CounterCode}, sale={line.SaleNumber}"),
            Messages = Messages,
            FindCommittedAsync = db => FindExistingAsync(db, context, line, lineHash, asDuplicate: true),
            ExecuteAsync = (db, attempt) =>
            {
                // Émission ou lien concurrents sur la même carte depuis deux guichets : la seconde tentative relit sous verrou.
                attempt.RetryOnceOnUniqueViolation = true;
                return ExecuteAsync(db, services, context, new LineToRecord(line, canonical, lineHash, signature, sealStatus));
            },
            ReconcileAmbiguousCommitAsync = (db, _) => FindExistingAsync(db, context, line, lineHash, asDuplicate: false),
        });
    }

    private sealed record LineToRecord(SaleJournalLine Line, string Canonical, string LineHash, string Signature, string SealStatus);

    private static async Task<FinancialStep> ExecuteAsync(JanusDbContext db, SaleServices services, CounterContext context, LineToRecord record)
    {
        var line = record.Line;
        // Un journal se traite vente après vente : deux lots du même guichet reçus en même temps sont sérialisés.
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({CounterJournalLockClass}, {context.CounterId})");

        var existing = await db.Sales.AsNoTracking()
            .Where(s => s.CounterId == context.CounterId && s.SaleNumber == line.SaleNumber)
            .Select(s => new { s.Id, s.LineHash })
            .SingleOrDefaultAsync();
        if (existing is not null)
        {
            if (string.Equals(existing.LineHash, record.LineHash, StringComparison.Ordinal))
                return FinancialStep.Abort((await FindExistingAsync(db, context, line, record.LineHash, asDuplicate: true))!);
            // Le guichet a signé deux ventes différentes sous le même numéro : incident, rien n'est enregistré.
            services.Logger.LogWarning("Counter sale number conflict: counter={CounterCode}, sale={SaleNumber}", context.CounterCode, line.SaleNumber);
            AddAnomaly(db, context, line, null, SaleAnomalyTypes.NumberConflict, Invariant($"storedHash={existing.LineHash[..16]}, receivedHash={record.LineHash[..16]}"));
            return Commit(line, SaleResults.Conflict, [SaleAnomalyTypes.NumberConflict], "sale_number_conflict");
        }

        var neighbors = await db.Sales.AsNoTracking()
            .Where(s => s.CounterId == context.CounterId && (s.SaleNumber == line.SaleNumber - 1 || s.SaleNumber == line.SaleNumber + 1))
            .Select(s => new { s.SaleNumber, s.LineHash, s.PreviousHash })
            .ToListAsync();
        var highestBelow = await db.Sales.AsNoTracking()
            .Where(s => s.CounterId == context.CounterId && s.SaleNumber < line.SaleNumber)
            .MaxAsync(s => (long?)s.SaleNumber) ?? 0;
        var chain = SaleSequenceRules.Evaluate(line, record.LineHash,
            neighbors.SingleOrDefault(n => n.SaleNumber == line.SaleNumber - 1)?.LineHash, highestBelow,
            neighbors.SingleOrDefault(n => n.SaleNumber == line.SaleNumber + 1)?.PreviousHash);
        if (chain.Status == SaleChainStatus.Broken)
            return Refuse(db, context, line, SaleAnomalyTypes.ChainBroken, chain.Reason!);

        // Références : toute carte, carte remplacée, porteur ou justificatif cité appartient à l'organisation du guichet.
        var card = await db.Cards.AsNoTracking().Where(c => c.Uid == line.CardUid).Select(c => new { c.Id, c.OrganizationId }).SingleOrDefaultAsync();
        var replaced = line.ReplacedCardUid is null ? null
            : await db.Cards.AsNoTracking().Where(c => c.Uid == line.ReplacedCardUid).Select(c => new { c.Id, c.OrganizationId, c.Status }).SingleOrDefaultAsync();
        var holder = line.HolderId is not { } holderId ? null
            : await db.Holders.AsNoTracking().Where(h => h.Id == holderId).Select(h => new { h.OrganizationId }).SingleOrDefaultAsync();
        var proof = line.ProofId is not { } proofId ? null : await db.HolderProofs.AsNoTracking().SingleOrDefaultAsync(p => p.Id == proofId);
        var foreign = card is not null && card.OrganizationId != context.OrganizationId ? "cardUid"
            : replaced is not null && replaced.OrganizationId != context.OrganizationId ? "replacedCardUid"
            : line.HolderId is not null && holder?.OrganizationId != context.OrganizationId ? "holderId"
            : line.ProofId is not null && proof?.OrganizationId != context.OrganizationId ? "proofId"
            : null;
        if (foreign is not null)
            return Refuse(db, context, line, SaleAnomalyTypes.OtherOrganization, foreign);

        // Verrou de la carte : deux guichets qui écrivent la même carte (emplacement, lien) sont sérialisés. Une
        // reconstitution verrouille aussi la carte de sa vente d'origine (lot 7.2b-2, H12) : deux reconstitutions de la même
        // vente sont sérialisées et la seconde est relevée (SALE_ALREADY_RECONSTITUTED). Ordre croissant : pas d'interblocage.
        var originalCardId = line.Type != SaleTypes.Reconstitution ? null
            : await db.Sales.AsNoTracking()
                .Where(s => s.OrganizationId == context.OrganizationId && s.CounterCode == line.OriginalSaleCounterCode && s.SaleNumber == line.OriginalSaleNumber)
                .Select(s => s.CardId).SingleOrDefaultAsync();
        int[] locked = [.. new[] { card?.Id, originalCardId }.OfType<int>().Distinct().Order()];
        if (locked.Length > 0)
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM \"Cards\" WHERE \"Id\" = ANY({locked}) ORDER BY \"Id\" FOR NO KEY UPDATE");

        // Lot 7.2c (P7) : verrou partagé des porteurs que la vente cite ou dont elle touche une carte liée, pris avant de lire
        // s'ils sont effacés. Il est en conflit avec le FOR UPDATE d'un effacement ou d'une purge : la vente attend la purge
        // et voit le porteur effacé, ou la purge attend la vente et recalcule la fin du but avec elle. Sans ce verrou, seul
        // le FOR KEY SHARE de la clé étrangère, pris à l'insertion, protégerait la vente, après sa lecture.
        int[] linkedCards = [.. new[] { card?.Id, replaced?.Id }.OfType<int>()];
        var linkedHolders = linkedCards.Length == 0 ? []
            : await db.CardHolders.AsNoTracking().Where(l => linkedCards.Contains(l.CardId)).Select(l => l.HolderId).ToListAsync();
        long[] heldHolders = [.. new[] { line.HolderId, proof?.HolderId }.OfType<long>().Concat(linkedHolders).Distinct().Order()];
        if (heldHolders.Length > 0)
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT 1 FROM \"Holders\" WHERE \"Id\" = ANY({heldHolders}) AND \"OrganizationId\" = {context.OrganizationId} ORDER BY \"Id\" FOR KEY SHARE");

        var saleDay = services.Clock.ServiceDayOf(line.SoldAt);
        var facts = await LoadFactsAsync(db, context, line, saleDay, chain, record.SealStatus, card?.Id, replaced is null ? null : (replaced.Id, replaced.Status), proof);
        var inspection = SaleInspector.Inspect(line, facts);

        var cardId = card?.Id;
        if (cardId is null && line.Type == SaleTypes.CardIssue)
        {
            // Émission : la carte est créée à solde 0, sans écriture au journal du porte-monnaie (SUM des écritures = 0).
            var issued = new TransitCard
            {
                OrganizationId = context.OrganizationId,
                Uid = line.CardUid,
                Status = CardStatus.Active,
                Label = Invariant($"Guichet {context.CounterCode} vente {line.SaleNumber}"),
                BalanceMillimes = 0,
            };
            db.Cards.Add(issued);
            await db.SaveChangesAsync();
            cardId = issued.Id;
        }

        var originalId = line.Type == SaleTypes.Reconstitution && facts.Original is not null
            ? await db.Sales.AsNoTracking()
                .Where(s => s.OrganizationId == context.OrganizationId && s.CounterCode == line.OriginalSaleCounterCode && s.SaleNumber == line.OriginalSaleNumber)
                .Select(s => (long?)s.Id).SingleOrDefaultAsync()
            : null;
        var result = inspection.Findings.Count == 0 ? SaleResults.Recorded : SaleResults.Anomaly;
        var sale = ToSale(context, record, saleDay, cardId, originalId, result);
        db.Sales.Add(sale);
        await db.SaveChangesAsync();

        if (inspection.HolderToLink is { } link && cardId is { } linkedCard)
            db.CardHolders.Add(new CardHolder { OrganizationId = context.OrganizationId, CardId = linkedCard, HolderId = link, SaleId = sale.Id, LinkedAt = context.ReceivedAt });
        foreach (var finding in inspection.Findings)
            AddAnomaly(db, context, line, sale.Id, finding.Type, finding.Detail);

        var settleCardId = cardId is not null && record.SealStatus == SaleCardSealStatuses.Valid ? cardId : null;
        var outcome = new SaleOutcome(new SaleResultDto(line.SaleNumber, result, [.. inspection.Findings.Select(f => f.Type)]), NewlyRecorded: true, settleCardId);
        return FinancialStep.Commit(() => outcome);
    }

    private static async Task<SaleFacts> LoadFactsAsync(
        JanusDbContext db, CounterContext context, SaleJournalLine line, DateOnly saleDay, SaleChainVerdict chain, string sealStatus,
        int? cardId, (int Id, CardStatus Status)? replaced, HolderProof? proof)
    {
        var organizationId = context.OrganizationId;
        SaleProfileFact? profile = null;
        if (line.ProfileCode is not null)
        {
            var row = await db.Profiles.AsNoTracking().Where(p => p.OrganizationId == organizationId && p.Code == line.ProfileCode)
                .Select(p => new { p.Id, p.Nature }).SingleOrDefaultAsync();
            if (row is not null)
            {
                var versions = await db.ProfileVersions.AsNoTracking().Where(v => v.ProfileId == row.Id && v.EffectiveFrom <= saleDay).ToListAsync();
                var inEffect = VersionSchedule.InEffect(versions, saleDay);
                var endOfYear = inEffect is { EndOfYearMonth: { } month, EndOfYearDay: { } day } ? new EndOfYear(month, day) : (EndOfYear?)null;
                profile = new SaleProfileFact(row.Id, row.Nature, inEffect?.Status == ProfileStatuses.Active, endOfYear);
            }
        }

        var product = line.ProductCode is null ? null
            : await db.Products.AsNoTracking().Where(p => p.OrganizationId == organizationId && p.Code == line.ProductCode)
                .Select(p => new { p.Id, p.DurationDays }).SingleOrDefaultAsync();

        SaleGridFact? grid = null;
        var grids = await db.PriceGrids.AsNoTracking().Where(g => g.OrganizationId == organizationId && g.EffectiveFrom <= saleDay).ToListAsync();
        if (VersionSchedule.InEffect(grids, saleDay) is { } gridInEffect)
        {
            int? price = profile is null || product is null ? null
                : await db.PriceGridEntries.AsNoTracking()
                    .Where(e => e.PriceGridId == gridInEffect.Id && e.ProductId == product.Id && e.ProfileId == profile.Id)
                    .Select(e => (int?)e.PriceMillimes).SingleOrDefaultAsync();
            grid = new SaleGridFact(gridInEffect.Version, gridInEffect.NewCardFeeMillimes, price);
        }

        SaleProofFact? proofFact = null;
        if (proof is not null)
        {
            var withdrawal = await db.HolderProofWithdrawals.AsNoTracking().SingleOrDefaultAsync(w => w.ProofId == proof.Id);
            var erased = await db.Holders.AsNoTracking().Where(h => h.Id == proof.HolderId).Select(h => h.ErasedAt != null).SingleAsync();
            var justifies = profile is not null && HolderProofRules.Justifies(proof, profile.Id, withdrawal, erased, saleDay);
            proofFact = new SaleProofFact(proof.HolderId, justifies, proof.LastValidDay);
        }

        long? linkedHolder = cardId is null ? null
            : await db.CardHolders.AsNoTracking().Where(l => l.CardId == cardId).Select(l => (long?)l.HolderId).SingleOrDefaultAsync();
        long? replacedHolder = replaced is not { } r ? null
            : await db.CardHolders.AsNoTracking().Where(l => l.CardId == r.Id).Select(l => (long?)l.HolderId).SingleOrDefaultAsync();
        // Lot 7.2b-2 (H12) : la carte remplacée doit être déclarée perdue ou volée ; la carte de la vente remplace celle que
        // cite sa vente d'émission reçue (la première, si la carte a été émise deux fois).
        var replacedDeclared = replaced is { } declaredCard && await db.CardLossDeclarations.AsNoTracking().AnyAsync(d => d.CardId == declaredCard.Id);
        var cardReplaces = cardId is null ? null
            : await db.Sales.AsNoTracking().Where(s => s.CardId == cardId && s.Type == SaleTypes.CardIssue)
                .OrderBy(s => s.Id).Select(s => s.ReplacedCardUid).FirstOrDefaultAsync();
        var contracts = cardId is null ? []
            : await db.Sales.AsNoTracking()
                .Where(s => s.CardId == cardId && s.ContractIndex != null && s.LastServiceDay != null)
                .Select(s => new CardContractSlot(s.ContractIndex!.Value, s.LastServiceDay!.Value))
                .ToListAsync();
        var cardState = cardId is { } soldCard && line.Type is SaleTypes.Subscription or SaleTypes.ProfileRenewal
            ? await CardStateAtAsync(db, organizationId, soldCard, line.CardUid, line.SoldAt)
            : CardBlockStates.Usable;
        var original = line.Type != SaleTypes.Reconstitution ? null
            : await db.Sales.AsNoTracking()
                .Where(s => s.OrganizationId == organizationId && s.CounterCode == line.OriginalSaleCounterCode && s.SaleNumber == line.OriginalSaleNumber
                    && s.ProductCode != null && s.LastServiceDay != null)
                .Select(s => new SaleOriginalFact(s.ProductCode!, s.LastServiceDay!.Value, s.CardUid,
                    db.Sales.Any(r => r.OrganizationId == organizationId && r.OriginalSaleId == s.Id)))
                .SingleOrDefaultAsync();

        return new SaleFacts
        {
            SaleDay = saleDay,
            Chain = chain,
            CardSealStatus = sealStatus,
            CardKnown = cardId is not null,
            LinkedHolderId = linkedHolder,
            ReplacedCardKnown = replaced is not null,
            ReplacedCardDeclared = replacedDeclared,
            CardReplacesUid = cardReplaces,
            ReplacedCardHolderId = replacedHolder,
            Profile = profile,
            ProductDurationDays = product?.DurationDays,
            Grid = grid,
            Proof = proofFact,
            CardContracts = contracts,
            Original = original,
            CardStateAtSale = cardState,
        };
    }

    /// <summary>
    /// État de la carte à un instant (guichet guidé 1b-1) : sa déclaration de perte ou de vol, et ses changements de statut
    /// écrits à cet instant ou avant (<see cref="CardBlockRules.StateAt"/>). Aussi lu par la route <c>card-checks</c>.
    /// </summary>
    internal static async Task<string> CardStateAtAsync(JanusDbContext db, int organizationId, int cardId, string cardUid, DateTimeOffset instant)
    {
        var declaration = await db.CardLossDeclarations.AsNoTracking()
            .Where(d => d.CardId == cardId && d.OrganizationId == organizationId)
            .Select(d => new CardLossFact(d.Reason, d.DeclaredAt))
            .SingleOrDefaultAsync();
        var revoked = CardStatus.Revoked.ToString();
        // Seul le dernier changement écrit avant l'instant compte : une ligne suffit.
        var last = await db.CardAuditLogs.AsNoTracking()
            .Where(a => a.CardUid == cardUid && a.OrganizationId == organizationId && a.CreatedAt <= instant)
            .OrderByDescending(a => a.CreatedAt).ThenByDescending(a => a.Id)
            .Select(a => new CardStatusChange(a.CreatedAt, a.Id, a.NewStatus == revoked))
            .FirstOrDefaultAsync();
        return CardBlockRules.StateAt(instant, last is null ? [] : [last], declaration);
    }

    // Le sceau couvre le code du guichet qui a écrit la carte : la plateforme y met le guichet authentifié.
    private static string CheckCardSeal(ICentralSecureModule secureModule, SaleJournalLine line)
    {
        if (!SaleTypes.WritesCard(line.Type))
            return SaleCardSealStatuses.Absent;
        var write = new SealedCardWrite(line.SoldAt, line.CounterCode, line.CardCounter!.Value, line.SaleNumber, line.ContractIndex);
        return secureModule.VerifyCardWriteSeal(line.CardUid, write, (byte)line.KeyVersion!.Value, line.CardSeal!)
            ? SaleCardSealStatuses.Valid
            : SaleCardSealStatuses.Invalid;
    }

    private static Sale ToSale(CounterContext context, LineToRecord record, DateOnly saleDay, int? cardId, long? originalId, string result)
    {
        var line = record.Line;
        return new Sale
        {
            OrganizationId = context.OrganizationId,
            CounterId = context.CounterId,
            CounterCode = context.CounterCode,
            BatchId = context.BatchId,
            SaleNumber = line.SaleNumber,
            Type = line.Type,
            SoldAt = line.SoldAt,
            ServiceDay = saleDay,
            CardUid = line.CardUid,
            CardId = cardId,
            HolderId = line.HolderId,
            ProofId = line.ProofId,
            ProfileCode = line.ProfileCode,
            ProfileLastServiceDay = line.ProfileLastServiceDay,
            CardLastServiceDay = line.CardLastServiceDay,
            ProductCode = line.ProductCode,
            ContractIndex = (short?)line.ContractIndex,
            FirstServiceDay = line.FirstServiceDay,
            LastServiceDay = line.LastServiceDay,
            OriginalSaleCounterCode = line.OriginalSaleCounterCode,
            OriginalSaleNumber = line.OriginalSaleNumber,
            OriginalSaleId = originalId,
            ReplacedCardUid = line.ReplacedCardUid,
            AmountMillimes = line.AmountMillimes,
            GridVersion = line.GridVersion,
            CardCounter = line.CardCounter,
            CardSeal = line.CardSeal,
            KeyVersion = line.KeyVersion,
            CardSealStatus = record.SealStatus,
            PreviousHash = line.PreviousHash,
            LineHash = record.LineHash,
            Line = record.Canonical,
            Signature = record.Signature,
            ReceivedAt = context.ReceivedAt,
            Result = result,
        };
    }

    private static void AddAnomaly(JanusDbContext db, CounterContext context, SaleJournalLine line, long? saleId, string type, string? detail) =>
        db.SaleAnomalies.Add(new SaleAnomaly
        {
            OrganizationId = context.OrganizationId,
            CounterId = context.CounterId,
            Type = type,
            SaleId = saleId,
            SaleNumber = line.SaleNumber,
            CardUid = line.CardUid,
            Detail = detail is { Length: > JanusSchemaLimits.EdgeAnomalyDetailMaxLength } ? detail[..JanusSchemaLimits.EdgeAnomalyDetailMaxLength] : detail,
            DetectedAt = context.ReceivedAt,
        });

    // Refus après lecture (chaîne rompue, autre organisation) : l'anomalie est engagée, la vente n'est pas enregistrée.
    private static FinancialStep Refuse(JanusDbContext db, CounterContext context, SaleJournalLine line, string type, string reason)
    {
        AddAnomaly(db, context, line, null, type, Invariant($"field={reason}"));
        return Commit(line, SaleResults.Invalid, [type], reason);
    }

    private static FinancialStep Commit(SaleJournalLine line, string result, IReadOnlyList<string> anomalies, string reason)
    {
        var outcome = new SaleOutcome(new SaleResultDto(line.SaleNumber, result, anomalies, reason), NewlyRecorded: false, null);
        return FinancialStep.Commit(() => outcome);
    }

    private static async Task<IResult?> FindExistingAsync(JanusDbContext db, CounterContext context, SaleJournalLine line, string lineHash, bool asDuplicate)
    {
        var sale = await db.Sales.AsNoTracking()
            .Where(s => s.CounterId == context.CounterId && s.SaleNumber == line.SaleNumber)
            .Select(s => new { s.Id, s.LineHash, s.Result, s.CardId, s.CardSealStatus })
            .SingleOrDefaultAsync();
        // Ligne différente sous le même numéro : traitée sous verrou par ExecuteAsync (conflit et anomalie).
        if (sale is null || !string.Equals(sale.LineHash, lineHash, StringComparison.Ordinal))
            return null;
        var anomalies = await db.SaleAnomalies.AsNoTracking().Where(a => a.SaleId == sale.Id).OrderBy(a => a.Id).Select(a => a.Type).ToListAsync();
        // Après un commit ambigu, la vente vient d'être enregistrée par cette requête : résultat d'origine.
        var settleCardId = !asDuplicate && sale.CardSealStatus == SaleCardSealStatuses.Valid ? sale.CardId : null;
        return new SaleOutcome(new SaleResultDto(line.SaleNumber, asDuplicate ? SaleResults.Duplicate : sale.Result, anomalies), NewlyRecorded: !asDuplicate, settleCardId);
    }

    private static async Task<IResult> StoreBatchAsync(JanusDbContext db, CounterContext context, string contentHash, SaleResultDto[] results, TimeProvider timeProvider)
    {
        db.ChangeTracker.Clear();
        db.SaleBatches.Add(new SaleBatch
        {
            OrganizationId = context.OrganizationId,
            CounterId = context.CounterId,
            BatchId = context.BatchId,
            ContentHash = contentHash,
            SaleCount = results.Length,
            ResultsJson = JsonSerializer.Serialize(results, Json),
            ReceivedAt = context.ReceivedAt,
            SoftwareVersion = context.SoftwareVersion,
        });
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (string.Equals(PostgresErrors.TryGetSqlState(ex), PostgresErrors.UniqueViolation, StringComparison.Ordinal))
        {
            // Le même lot reçu deux fois en parallèle : la première réponse enregistrée fait foi.
            db.ChangeTracker.Clear();
            var winner = await db.SaleBatches.AsNoTracking().SingleAsync(b => b.CounterId == context.CounterId && b.BatchId == context.BatchId);
            return Replay(winner, contentHash, timeProvider);
        }
        return Results.Ok(new SaleBatchResponse(context.BatchId, Replayed: false, timeProvider.GetUtcNow(), results));
    }

    private static IResult Replay(SaleBatch stored, string contentHash, TimeProvider timeProvider)
    {
        if (!string.Equals(stored.ContentHash, contentHash, StringComparison.Ordinal))
            return Results.Conflict(new { error = "batch_conflict", message = "batchId already used with a different content." });
        var results = JsonSerializer.Deserialize<SaleResultDto[]>(stored.ResultsJson, Json) ?? [];
        return Results.Ok(new SaleBatchResponse(stored.BatchId, Replayed: true, timeProvider.GetUtcNow(), results));
    }

    // Lecture bornée du corps : null au-delà de 256 Kio (413), sans dépendre du serveur HTTP.
    private static async Task<byte[]?> ReadBodyAsync(HttpContext http, CancellationToken cancellationToken)
    {
        if (http.Request.ContentLength > SaleBatchLimits.MaxBodyBytes)
            return null;
        if (http.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } sizeFeature)
            sizeFeature.MaxRequestBodySize = SaleBatchLimits.MaxBodyBytes;
        using var buffer = new MemoryStream();
        var chunk = new byte[16 * 1024];
        int read;
        while ((read = await http.Request.Body.ReadAsync(chunk, cancellationToken)) > 0)
        {
            if (buffer.Length + read > SaleBatchLimits.MaxBodyBytes)
                return null;
            await buffer.WriteAsync(chunk.AsMemory(0, read), cancellationToken);
        }
        return buffer.ToArray();
    }

    private static IResult TooLarge() => Results.Json(
        new { error = "batch_too_large", message = Invariant($"A batch carries at most {SaleBatchLimits.MaxSales} sales and {SaleBatchLimits.MaxBodyBytes} bytes.") },
        statusCode: StatusCodes.Status413PayloadTooLarge);

    private static string Invariant(FormattableString value) => value.ToString(CultureInfo.InvariantCulture);

    /// <summary>Résultat typé transporté par <see cref="FinancialTransactionRunner"/> ; agrégé dans la réponse du lot.</summary>
    private sealed record SaleOutcome(SaleResultDto Result, bool NewlyRecorded, int? SettleCardId) : IResult
    {
        public Task ExecuteAsync(HttpContext httpContext) =>
            throw new InvalidOperationException("A sale outcome is aggregated into the batch response, never written alone.");
    }
}

/// <summary>Métriques des ventes (G17) : labels bornés (type, résultat), jamais de guichet, de carte ni de numéro de vente.</summary>
public static class SaleMetrics
{
    private static readonly System.Diagnostics.Metrics.Counter<long> SalesTotal = Observability.JanusMetrics.Meter.CreateCounter<long>(
        "janus_sales_total", unit: "{sale}", description: "Ventes reçues des guichets, par type et par résultat");

    private static readonly System.Diagnostics.Metrics.Counter<long> AmountTotal = Observability.JanusMetrics.Meter.CreateCounter<long>(
        "janus_sale_amount_millimes_total", unit: "{millime}", description: "Montant des ventes enregistrées, par type, en millimes");

    /// <summary>Compte une vente traitée.</summary>
    public static void RecordSale(string type, string outcome) => SalesTotal.Add(1,
        new KeyValuePair<string, object?>("type", SaleTypes.All.Contains(type) ? type : SaleTypes.Unknown),
        new KeyValuePair<string, object?>("outcome", SaleResults.All.Contains(outcome) ? outcome : SaleResults.Invalid));

    /// <summary>Ajoute le montant d'une vente nouvellement enregistrée.</summary>
    public static void RecordAmount(string type, int amountMillimes)
    {
        if (SaleTypes.All.Contains(type))
            AmountTotal.Add(amountMillimes, new KeyValuePair<string, object?>("type", type));
    }
}
