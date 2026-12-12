using System.Security.Cryptography;
using Janus.Api.Security;
using Janus.Domain.Sales;
using Janus.Domain.Subscriptions;
using Janus.Edge.Counter;
using Janus.Edge.Hardware;
using Janus.Edge.Simulated;

namespace Janus.Api.Features.Simulator;

/// <summary>Émission d'une carte virtuelle au guichet de démonstration.</summary>
public sealed record SimulatorIssueRequest(string? CardUid, string? ProfileCode, DateOnly? CardLastServiceDay, long? HolderId, long? ProofId, DateOnly? ProofLastValidDay);

/// <summary>Devis ou vente d'un abonnement sur une carte virtuelle.</summary>
public sealed record SimulatorSubscriptionRequest(string? CardUid, string? ProductCode, DateOnly? FirstServiceDay, int? ExpectedAmountMillimes, DateOnly? ExpectedLastServiceDay);

/// <summary>Renouvellement du profil d'une carte virtuelle.</summary>
public sealed record SimulatorRenewalRequest(string? CardUid, string? ProfileCode, long? HolderId, long? ProofId, DateOnly? ProofLastValidDay);

/// <summary>Passage de remplacement d'une carte déclarée perdue ou volée (H19).</summary>
public sealed record SimulatorReplacementRequest(string? LostCardUid, string? NewCardUid, long? HolderId, long? ProofId, DateOnly? ProofLastValidDay);

/// <summary>Bascule réseau du guichet de démonstration.</summary>
public sealed record SimulatorNetworkRequest(bool Online);

/// <summary>Ligne du journal du guichet de démonstration (la ligne canonique et sa signature se vérifient avec la clé publique).</summary>
public sealed record SimulatorJournalEntryDto(
    long SaleNumber, string Type, string Status, string Upload, string? UploadResult, string CardUid, int AmountMillimes,
    string Canonical, string LineHash, string Signature, string? AbandonReason);

/// <summary>Issue d'une opération du guichet de démonstration.</summary>
public sealed record SimulatorOutcomeDto(bool Succeeded, string? Refusal, bool EquipmentFault, SimulatorJournalEntryDto? Sale);

/// <summary>
/// Routes du guichet de démonstration (lot 7.2b-2, décisions H16 à H19) : administrateur seulement, montées en Development
/// avec <c>CardSecurity:Mode=Simulation</c> seulement (sinon 404). Aucun UID de carte dans une URL, sauf sous
/// <c>/api/simulator/cards/{uid}/</c>, déjà masqué dans les journaux d'accès du proxy.
/// </summary>
public static class CounterSimulatorEndpoints
{
    /// <summary>Enregistre les routes si le simulateur est monté.</summary>
    public static IEndpointRouteBuilder MapCounterSimulatorEndpoints(this IEndpointRouteBuilder endpoints, IHostEnvironment environment, IConfiguration configuration)
    {
        if (!CounterSimulatorServiceCollectionExtensions.IsEnabled(environment, configuration))
            return endpoints;
        var group = endpoints.MapGroup("/api/simulator")
            .RequireAuthorization(JanusPolicies.AdminOnly)
            .RequireRateLimiting(JanusRateLimitPolicies.Admin);
        group.MapPost("/counter/cards", IssueAsync);
        group.MapGet("/cards/{uid}/image", ImageAsync);
        group.MapPost("/counter/quotes", QuoteAsync);
        group.MapPost("/counter/sales", SellAsync);
        group.MapPost("/counter/profile-renewals", RenewAsync);
        group.MapPost("/counter/replacements", ReplaceAsync);
        group.MapPut("/counter/network", NetworkAsync);
        group.MapPost("/counter/sync", SyncAsync);
        group.MapGet("/counter/journal", JournalAsync);
        return endpoints;
    }

    private static Task<IResult> IssueAsync(SimulatorIssueRequest? request, DevelopmentCounterSimulator simulator, ServiceDayClock clock, TimeProvider time, CancellationToken ct)
    {
        if (request?.ProfileCode is not { Length: > 0 } profileCode)
            return Task.FromResult(Bad("invalid_profile_code", "profileCode is required."));
        if (ProofOf(request.HolderId, request.ProofId, request.ProofLastValidDay, out var proof) is { } proofError)
            return Task.FromResult(proofError);
        var uid = request.CardUid is null ? NewUid() : Normalize(request.CardUid);
        if (uid is null)
            return Task.FromResult(Bad("invalid_card_uid", "cardUid must be 4 to 10 bytes in hexadecimal."));
        return GuardAsync(simulator, async state =>
        {
            if (state.Personalizer.Issued.Count >= DevelopmentCounterSimulator.MaxCards)
                return Results.Conflict(new { error = "simulator_full", message = $"The simulator holds at most {DevelopmentCounterSimulator.MaxCards} virtual cards; restart the API to empty it." });
            var catalog = await state.CatalogAsync(ct);
            var outcome = state.Service.IssueCard(new CardIssueRequest
            {
                CardUid = uid,
                ProfileCode = profileCode.Trim().ToUpperInvariant(),
                CardLastServiceDay = request.CardLastServiceDay ?? clock.ServiceDayOf(time.GetUtcNow()).AddYears(5),
                Proof = proof,
                HolderId = request.HolderId,
            }, catalog);
            return Results.Ok(new { cardUid = uid, outcome = ToDto(outcome) });
        }, ct);
    }

    private static Task<IResult> ImageAsync(string uid, DevelopmentCounterSimulator simulator, CancellationToken ct)
    {
        var normalized = Normalize(uid);
        if (normalized is null)
            return Task.FromResult(Bad("invalid_card_uid", "Valid card UID is required."));
        return GuardAsync(simulator, state =>
        {
            if (state.Card(normalized) is not { } card)
                return Task.FromResult(NotInSimulator());
            var environment = card.Environment;
            return Task.FromResult(Results.Ok(new
            {
                cardUid = card.Uid,
                keyVersion = card.KeyVersion,
                transactionCounter = card.TransactionCounter,
                cardLastServiceDay = environment.CardLastServiceDay,
                profile = new { environment.Profile.ProfileCode, environment.Profile.LastServiceDay },
                contracts = card.Contracts.Select(c => new
                {
                    c.Contract.Index, c.Contract.ProductCode, c.Contract.FirstServiceDay, c.Contract.LastServiceDay,
                    saleCounterCode = c.Contract.Sale.EquipmentId, saleNumber = c.Contract.Sale.SaleNumber,
                }),
                recentPassages = card.RecentPassages.Count,
            }));
        }, ct);
    }

    private static Task<IResult> QuoteAsync(SimulatorSubscriptionRequest? request, DevelopmentCounterSimulator simulator, CancellationToken ct)
    {
        if (request?.ProductCode is not { Length: > 0 } product || Normalize(request.CardUid) is not { } uid)
            return Task.FromResult(Bad("invalid_request", "cardUid and productCode are required."));
        return WithCardAsync(simulator, uid, async (state, catalog) =>
            Results.Ok(state.Service.QuoteSubscription(new SubscriptionRequest(product.Trim().ToUpperInvariant(), request.FirstServiceDay), catalog)), ct);
    }

    private static Task<IResult> SellAsync(SimulatorSubscriptionRequest? request, DevelopmentCounterSimulator simulator, CancellationToken ct)
    {
        if (request?.ProductCode is not { Length: > 0 } product || Normalize(request.CardUid) is not { } uid
            || request.ExpectedAmountMillimes is not { } amount || request.ExpectedLastServiceDay is not { } last)
            return Task.FromResult(Bad("invalid_request", "cardUid, productCode, expectedAmountMillimes and expectedLastServiceDay (from the quote) are required."));
        return WithCardAsync(simulator, uid, async (state, catalog) =>
            Results.Ok(ToDto(state.Service.SellSubscription(new SubscriptionRequest(product.Trim().ToUpperInvariant(), request.FirstServiceDay), catalog, amount, last))), ct);
    }

    private static Task<IResult> RenewAsync(SimulatorRenewalRequest? request, DevelopmentCounterSimulator simulator, CancellationToken ct)
    {
        if (request?.ProfileCode is not { Length: > 0 } profile || Normalize(request.CardUid) is not { } uid)
            return Task.FromResult(Bad("invalid_request", "cardUid and profileCode are required."));
        if (ProofOf(request.HolderId, request.ProofId, request.ProofLastValidDay, out var proof) is { } proofError)
            return Task.FromResult(proofError);
        return WithCardAsync(simulator, uid, async (state, catalog) =>
            Results.Ok(ToDto(state.Service.RenewProfile(new ProfileRenewalRequest(profile.Trim().ToUpperInvariant(), proof, request.HolderId), catalog))), ct);
    }

    // H19 : plan lu à la plateforme (vraie route du guichet), émission de la carte de remplacement, puis reconstitutions et
    // frais avec des numéros consécutifs.
    private static Task<IResult> ReplaceAsync(SimulatorReplacementRequest? request, DevelopmentCounterSimulator simulator, CancellationToken ct)
    {
        if (Normalize(request?.LostCardUid) is not { } lost)
            return Task.FromResult(Bad("invalid_request", "lostCardUid is required."));
        if (ProofOf(request!.HolderId, request.ProofId, request.ProofLastValidDay, out var proof) is { } proofError)
            return Task.FromResult(proofError);
        var newUid = request.NewCardUid is null ? NewUid() : Normalize(request.NewCardUid);
        if (newUid is null)
            return Task.FromResult(Bad("invalid_card_uid", "newCardUid must be 4 to 10 bytes in hexadecimal."));
        return GuardAsync(simulator, async state =>
        {
            if (state.Personalizer.Issued.Count >= DevelopmentCounterSimulator.MaxCards)
                return Results.Conflict(new { error = "simulator_full", message = $"The simulator holds at most {DevelopmentCounterSimulator.MaxCards} virtual cards; restart the API to empty it." });
            var plan = await state.Platform.GetReplacementPlanAsync(lost, ct);
            if (plan is null)
                return Results.NotFound(new { error = "replacement_plan_not_found", message = "No card of the organization is declared lost or stolen under this UID." });
            var catalog = await state.CatalogAsync(ct);
            var outcomes = new List<SimulatorOutcomeDto>();
            var issue = state.Service.IssueReplacementCard(plan, newUid, catalog, proof);
            outcomes.Add(ToDto(issue));
            if (issue.Succeeded)
            {
                state.Reader.Present(state.Card(newUid)!);
                try
                {
                    outcomes.AddRange(state.Service.CompleteReplacement(plan, catalog).Select(ToDto));
                }
                finally
                {
                    state.Reader.RemoveCard();
                }
            }
            return Results.Ok(new { newCardUid = newUid, unreceivedContracts = plan.UnreceivedContracts, outcomes });
        }, ct);
    }

    private static Task<IResult> NetworkAsync(SimulatorNetworkRequest? request, DevelopmentCounterSimulator simulator, CancellationToken ct)
    {
        if (request is null)
            return Task.FromResult(Bad("invalid_request", "online is required."));
        return GuardAsync(simulator, state =>
        {
            state.Platform.Offline = !request.Online;
            return Task.FromResult(Results.Ok(new { online = !state.Platform.Offline }));
        }, ct);
    }

    private static Task<IResult> SyncAsync(DevelopmentCounterSimulator simulator, CancellationToken ct) =>
        GuardAsync(simulator, async state =>
        {
            var report = await state.Uploader.SyncAsync(ct);
            return Results.Ok(new { status = report.Status.ToString(), accepted = report.Accepted, unsent = state.Uploader.Unsent.Count });
        }, ct);

    private static Task<IResult> JournalAsync(DevelopmentCounterSimulator simulator, CancellationToken ct) =>
        GuardAsync(simulator, state => Task.FromResult(Results.Ok(new
        {
            counterCode = state.Service.CounterCode,
            journalPublicKey = state.Sam.JournalPublicKey,
            online = !state.Platform.Offline,
            origin = new { state.Journal.Origin.SaleNumber, state.Journal.Origin.LineHash },
            stopped = state.Uploader.IsStopped,
            unsent = state.Uploader.Unsent.Count,
            cards = state.Personalizer.Issued.Count,
            entries = state.Journal.Entries.Select(ToEntryDto),
        })), ct);

    // ------------------------------------------------------------------ outils

    private static Task<IResult> WithCardAsync(DevelopmentCounterSimulator simulator, string uid, Func<DevelopmentCounterSimulator.State, CounterCatalog, Task<IResult>> operation, CancellationToken ct) =>
        GuardAsync(simulator, async state =>
        {
            if (state.Card(uid) is not { } card)
                return NotInSimulator();
            var catalog = await state.CatalogAsync(ct);
            state.Reader.Present(card);
            try
            {
                return await operation(state, catalog);
            }
            finally
            {
                state.Reader.RemoveCard();
            }
        }, ct);

    private static async Task<IResult> GuardAsync(DevelopmentCounterSimulator simulator, Func<DevelopmentCounterSimulator.State, Task<IResult>> operation, CancellationToken ct)
    {
        try
        {
            return await simulator.RunAsync(operation, ct);
        }
        catch (CounterSimulatorUnavailableException ex)
        {
            return Results.Json(new { error = "counter_simulator_unavailable", message = ex.Message }, statusCode: StatusCodes.Status503ServiceUnavailable);
        }
        catch (CounterPlatformUnavailableException)
        {
            return Results.Json(new { error = "platform_unreachable", message = "The demo counter is offline or the platform did not answer." }, statusCode: StatusCodes.Status503ServiceUnavailable);
        }
        catch (CounterPlatformException ex)
        {
            return Results.Json(new { error = "platform_refused", message = ex.Message, status = ex.StatusCode, platformError = ex.Error }, statusCode: StatusCodes.Status502BadGateway);
        }
    }

    private static IResult? ProofOf(long? holderId, long? proofId, DateOnly? lastValidDay, out CounterProof? proof)
    {
        proof = null;
        if (proofId is null)
            return holderId is <= 0 ? Bad("invalid_holder_id", "holderId must be positive.") : null;
        if (holderId is not > 0 || proofId is not > 0)
            return Bad("invalid_proof", "A proof needs a positive holderId and proofId.");
        proof = new CounterProof(holderId.Value, proofId.Value, lastValidDay);
        return null;
    }

    private static SimulatorOutcomeDto ToDto(CounterSaleOutcome outcome) =>
        new(outcome.Succeeded, outcome.Refusal, outcome.EquipmentFault, outcome.Entry is { } entry ? ToEntryDto(entry) : null);

    private static SimulatorJournalEntryDto ToEntryDto(CounterJournalEntry e) =>
        new(e.Line.SaleNumber, e.Line.Type, e.Status.ToString(), e.Upload.ToString(), e.UploadResult, e.Line.CardUid, e.Line.AmountMillimes,
            e.Canonical, e.LineHash, e.Signature, e.AbandonReason);

    // UID simulé de 7 octets (comme une DESFire EV3), toujours scellable.
    private static string NewUid() => "04" + Convert.ToHexString(RandomNumberGenerator.GetBytes(6));

    private static string? Normalize(string? uid)
    {
        var normalized = uid?.Trim().ToUpperInvariant();
        return Domain.EdgeSync.EdgePassageRules.IsSealableCardUid(normalized) ? normalized : null;
    }

    private static IResult Bad(string error, string message) => Results.BadRequest(new { error, message });

    private static IResult NotInSimulator() =>
        Results.NotFound(new { error = "card_not_in_simulator", message = "This card was not issued by the demo counter since the API started." });
}
