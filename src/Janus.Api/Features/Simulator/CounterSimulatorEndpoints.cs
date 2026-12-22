using System.Security.Cryptography;
using Janus.Api.Security;
using Janus.Domain.Accounts;
using Janus.Domain.Sales;
using Janus.Domain.Subscriptions;
using Janus.Edge.Counter;
using Janus.Edge.Hardware;
using Janus.Edge.Simulated;

namespace Janus.Api.Features.Simulator;

/// <summary>Émission d'une carte virtuelle au guichet de démonstration.</summary>
public sealed record SimulatorIssueRequest(Guid? RequestId, string? CardUid, string? ProfileCode, DateOnly? CardLastServiceDay, long? HolderId, long? ProofId, DateOnly? ProofLastValidDay);

/// <summary>Devis ou vente d'un abonnement sur une carte virtuelle (<c>RequestId</c> : obligatoire pour la vente, ignoré par le devis).</summary>
public sealed record SimulatorSubscriptionRequest(Guid? RequestId, string? CardUid, string? ProductCode, DateOnly? FirstServiceDay, int? ExpectedAmountMillimes, DateOnly? ExpectedLastServiceDay);

/// <summary>Renouvellement du profil d'une carte virtuelle.</summary>
public sealed record SimulatorRenewalRequest(Guid? RequestId, string? CardUid, string? ProfileCode, long? HolderId, long? ProofId, DateOnly? ProofLastValidDay);

/// <summary>Passage de remplacement d'une carte déclarée perdue ou volée (H19).</summary>
public sealed record SimulatorReplacementRequest(string? LostCardUid, string? NewCardUid, long? HolderId, long? ProofId, DateOnly? ProofLastValidDay);

/// <summary>État d'une carte lu par le guichet de démonstration (guichet guidé 1b-1) : l'UID est dans le corps.</summary>
public sealed record SimulatorCardCheckRequest(string? CardUid);

/// <summary>Bascule réseau du guichet de démonstration.</summary>
public sealed record SimulatorNetworkRequest(bool Online);

/// <summary>Ligne du journal du guichet de démonstration (la ligne canonique et sa signature se vérifient avec la clé publique).</summary>
public sealed record SimulatorJournalEntryDto(
    long SaleNumber, string Type, string Status, string Upload, string? UploadResult, string CardUid, int AmountMillimes,
    string Canonical, string LineHash, string Signature, string? AbandonReason);

/// <summary>Issue d'une opération du guichet de démonstration (<c>Duplicate</c> : demande renvoyée, vente déjà faite).</summary>
public sealed record SimulatorOutcomeDto(bool Succeeded, string? Refusal, bool EquipmentFault, SimulatorJournalEntryDto? Sale, bool Duplicate = false);

/// <summary>
/// Routes du guichet de démonstration (lot 7.2b-2, décisions H16 à H19) : administrateur seulement, montées en Development
/// avec <c>CardSecurity:Mode=Simulation</c> seulement (sinon 404). Aucun UID de carte dans une URL, sauf sous
/// <c>/api/simulator/cards/{uid}/</c>, déjà masqué dans les journaux d'accès du proxy. Émission, vente et renouvellement
/// exigent un <c>requestId</c> : un navigateur peut renvoyer seul une demande dont la connexion est coupée.
/// </summary>
public static class CounterSimulatorEndpoints
{
    /// <summary>Enregistre les routes si le simulateur est monté.</summary>
    public static IEndpointRouteBuilder MapCounterSimulatorEndpoints(this IEndpointRouteBuilder endpoints, IHostEnvironment environment, IConfiguration configuration)
    {
        if (!CounterSimulatorServiceCollectionExtensions.IsEnabled(environment, configuration))
            return endpoints;
        var group = endpoints.MapGroup("/api/simulator")
            .RequireAuthorization(AccountPermissions.CounterOperate)
            .RequireRateLimiting(JanusRateLimitPolicies.Admin);
        group.MapPost("/counter/cards", IssueAsync);
        group.MapGet("/cards/{uid}/image", ImageAsync);
        group.MapPost("/counter/card-checks", CardCheckAsync);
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
        if (InvalidRequestId(request.RequestId) is { } idError)
            return Task.FromResult(idError);
        // Sans UID choisi par le client, la demande le garde vide : un renvoi la reconnaît et rend la carte déjà émise.
        var code = profileCode.Trim().ToUpperInvariant();
        var demand = request with { CardUid = request.CardUid is null ? null : uid, ProfileCode = code };
        return GuardAsync(simulator, async state =>
        {
            if (Replay(state, demand, demand.RequestId!.Value) is { } replay)
                return replay;
            if (state.Personalizer.Issued.Count >= DevelopmentCounterSimulator.MaxCards)
                return Results.Conflict(new { error = "simulator_full", message = $"The simulator holds at most {DevelopmentCounterSimulator.MaxCards} virtual cards; restart the API to empty it." });
            var catalog = await state.CatalogAsync(ct);
            var outcome = state.Service.IssueCard(new CardIssueRequest
            {
                CardUid = uid,
                ProfileCode = code,
                CardLastServiceDay = request.CardLastServiceDay ?? clock.ServiceDayOf(time.GetUtcNow()).AddYears(5),
                Proof = proof,
                HolderId = request.HolderId,
            }, catalog);
            return Complete(state, demand, demand.RequestId!.Value, uid, outcome);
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

    // Guichet guidé 1b-1 : état de la carte présentée, lu par le logiciel du guichet à la plateforme. Hors réseau, checked
    // vaut false et l'écran le dit. Une carte inconnue de la plateforme (émise ici, pas encore envoyée) n'a pas d'état.
    private static Task<IResult> CardCheckAsync(SimulatorCardCheckRequest? request, DevelopmentCounterSimulator simulator, CancellationToken ct)
    {
        if (Normalize(request?.CardUid) is not { } uid)
            return Task.FromResult(Bad("invalid_card_uid", "cardUid must be 4 to 10 bytes in hexadecimal."));
        return GuardAsync(simulator, async state =>
        {
            var check = await CounterCardGuard.CheckAsync(state.Platform, state.Service, uid, ct);
            return Results.Ok(new { cardUid = uid, state = check.State, @checked = check.Checked, replacementOf = check.ReplacementOf, replacementIncomplete = check.ReplacementIncomplete });
        }, ct);
    }

    private static Task<IResult> QuoteAsync(SimulatorSubscriptionRequest? request, DevelopmentCounterSimulator simulator, CancellationToken ct)
    {
        if (request?.ProductCode is not { Length: > 0 } product || Normalize(request.CardUid) is not { } uid)
            return Task.FromResult(Bad("invalid_request", "cardUid and productCode are required."));
        return WithCardAsync(simulator, uid, async (state, catalog) =>
            CounterCardGuard.SubscriptionRefusal(await CounterCardGuard.CheckAsync(state.Platform, state.Service, uid, ct)) is { } refusal
                ? Results.Ok(new CounterQuote { Refusal = refusal })
                : Results.Ok(state.Service.QuoteSubscription(new SubscriptionRequest(product.Trim().ToUpperInvariant(), request.FirstServiceDay), catalog)), ct);
    }

    private static Task<IResult> SellAsync(SimulatorSubscriptionRequest? request, DevelopmentCounterSimulator simulator, CancellationToken ct)
    {
        if (request?.ProductCode is not { Length: > 0 } product || Normalize(request.CardUid) is not { } uid
            || request.ExpectedAmountMillimes is not { } amount || request.ExpectedLastServiceDay is not { } last)
            return Task.FromResult(Bad("invalid_request", "cardUid, productCode, expectedAmountMillimes and expectedLastServiceDay (from the quote) are required."));
        if (InvalidRequestId(request.RequestId) is { } idError)
            return Task.FromResult(idError);
        var demand = request with { CardUid = uid, ProductCode = product.Trim().ToUpperInvariant() };
        return OnceWithCardAsync(simulator, demand, demand.RequestId!.Value, uid, CounterCardGuard.SubscriptionRefusal, (state, catalog) =>
            state.Service.SellSubscription(new SubscriptionRequest(demand.ProductCode, demand.FirstServiceDay), catalog, amount, last), ct);
    }

    private static Task<IResult> RenewAsync(SimulatorRenewalRequest? request, DevelopmentCounterSimulator simulator, CancellationToken ct)
    {
        if (request?.ProfileCode is not { Length: > 0 } profile || Normalize(request.CardUid) is not { } uid)
            return Task.FromResult(Bad("invalid_request", "cardUid and profileCode are required."));
        if (ProofOf(request.HolderId, request.ProofId, request.ProofLastValidDay, out var proof) is { } proofError)
            return Task.FromResult(proofError);
        if (InvalidRequestId(request.RequestId) is { } idError)
            return Task.FromResult(idError);
        var demand = request with { CardUid = uid, ProfileCode = profile.Trim().ToUpperInvariant() };
        return OnceWithCardAsync(simulator, demand, demand.RequestId!.Value, uid, CounterCardGuard.RenewalRefusal, (state, catalog) =>
            state.Service.RenewProfile(new ProfileRenewalRequest(demand.ProfileCode, proof, demand.HolderId), catalog), ct);
    }

    // H19 : plan lu à la plateforme (vraie route du guichet), émission de la carte de remplacement, puis reconstitutions et
    // frais avec des numéros consécutifs. Une carte perdue n'a qu'une carte de remplacement : si elle existe déjà, le passage
    // reprend avec elle et ne fait que ce qui manque. La carte perdue suffit donc à rendre la demande idempotente, sans requestId.
    private static Task<IResult> ReplaceAsync(SimulatorReplacementRequest? request, DevelopmentCounterSimulator simulator, CancellationToken ct)
    {
        if (Normalize(request?.LostCardUid) is not { } lost)
            return Task.FromResult(Bad("invalid_request", "lostCardUid is required."));
        if (ProofOf(request!.HolderId, request.ProofId, request.ProofLastValidDay, out var proof) is { } proofError)
            return Task.FromResult(proofError);
        var requested = Normalize(request.NewCardUid);
        if (request.NewCardUid is not null && requested is null)
            return Task.FromResult(Bad("invalid_card_uid", "newCardUid must be 4 to 10 bytes in hexadecimal."));
        return GuardAsync(simulator, async state =>
        {
            var plan = await state.Platform.GetReplacementPlanAsync(lost, ct);
            if (plan is null)
                return Results.NotFound(new { error = "replacement_plan_not_found", message = "No card of the organization is declared lost or stolen under this UID." });
            if (IssuedReplacement(state, plan, lost) is { } issued)
                return await ResumeReplacementAsync(state, plan, issued, requested, ct);

            if (state.Personalizer.Issued.Count >= DevelopmentCounterSimulator.MaxCards)
                return Results.Conflict(new { error = "simulator_full", message = $"The simulator holds at most {DevelopmentCounterSimulator.MaxCards} virtual cards; restart the API to empty it." });
            var catalog = await state.CatalogAsync(ct);
            var newUid = requested ?? NewUid();
            var issue = state.Service.IssueReplacementCard(plan, newUid, catalog, proof);
            return issue.Succeeded
                ? Replacement(plan, newUid, resumed: false, [issue, .. CompleteReplacement(state, plan, state.Card(newUid)!, catalog)])
                : Replacement(plan, newCardUid: null, resumed: false, [issue]);
        }, ct);
    }

    // Carte de remplacement déjà émise : connue de la plateforme, ou vendue ici et pas encore envoyée.
    private static string? IssuedReplacement(DevelopmentCounterSimulator.State state, CounterReplacementPlan plan, string lost) =>
        plan.ReplacementCardUid
        ?? state.Journal.Entries.FirstOrDefault(e => e.Status == CounterJournalStatus.Confirmed
            && e.Line.Type == SaleTypes.CardIssue && e.Line.ReplacedCardUid == lost)?.Line.CardUid;

    private static async Task<IResult> ResumeReplacementAsync(DevelopmentCounterSimulator.State state, CounterReplacementPlan plan, string issued, string? requested, CancellationToken ct)
    {
        if (requested is not null && requested != issued)
            return Results.Conflict(new { error = "replacement_card_mismatch", message = "The lost card was already replaced by another card.", newCardUid = issued });
        // Tout est déjà reçu par la plateforme : rien à écrire, donc ni carte ni catalogue nécessaires.
        if (plan.Contracts.Count == 0 && plan.NewCardFeeCharged)
            return Replacement(plan, issued, resumed: true, []);
        if (state.Card(issued) is not { } card)
            return NotInSimulator();
        return Replacement(plan, issued, resumed: true, CompleteReplacement(state, plan, card, await state.CatalogAsync(ct)));
    }

    private static IReadOnlyList<CounterSaleOutcome> CompleteReplacement(DevelopmentCounterSimulator.State state, CounterReplacementPlan plan, VirtualDesfireCard card, CounterCatalog catalog)
    {
        state.Reader.Present(card);
        try
        {
            return state.Service.CompleteReplacement(plan, catalog);
        }
        finally
        {
            state.Reader.RemoveCard();
        }
    }

    private static IResult Replacement(CounterReplacementPlan plan, string? newCardUid, bool resumed, IReadOnlyList<CounterSaleOutcome> outcomes) =>
        Results.Ok(new { newCardUid, resumed, unreceivedContracts = plan.UnreceivedContracts, outcomes = outcomes.Select(ToDto) });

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
            startedAt = state.StartedAt,
            journalPublicKey = state.Sam.JournalPublicKey,
            online = !state.Platform.Offline,
            origin = new { state.Journal.Origin.SaleNumber, state.Journal.Origin.LineHash },
            stopped = state.Uploader.IsStopped,
            unsent = state.Uploader.Unsent.Count,
            cards = state.Personalizer.Issued.Count,
            entries = state.Journal.Entries.Select(ToEntryDto),
        })), ct);

    // ------------------------------------------------------------------ outils

    // Demande déjà aboutie : même contenu, la vente d'origine (sans réseau, catalogue ni carte) ; autre contenu, 409.
    // Toujours sous le verrou du guichet : deux envois simultanés ne peuvent pas vendre tous les deux.
    private static IResult? Replay(DevelopmentCounterSimulator.State state, object demand, Guid requestId)
    {
        if (!state.Completed.TryGetValue(requestId, out var done))
            return null;
        if (!done.Request.Equals(demand))
            return Results.Conflict(new { error = "request_id_conflict", message = "This requestId was already used with different content." });
        var entry = state.Journal.Entries.Single(e => e.Sequence == done.Outcome.Entry!.Sequence); // état d'envoi actuel
        return Respond(demand, done.CardUid, ToDto(done.Outcome with { Entry = entry }) with { Duplicate = true });
    }

    private static IResult Complete(DevelopmentCounterSimulator.State state, object demand, Guid requestId, string uid, CounterSaleOutcome outcome)
    {
        if (outcome.Succeeded)
            state.Completed.Add(requestId, new DevelopmentCounterSimulator.CompletedOperation(demand, uid, outcome));
        return Respond(demand, uid, ToDto(outcome));
    }

    private static IResult Respond(object demand, string uid, SimulatorOutcomeDto outcome) =>
        demand is SimulatorIssueRequest ? Results.Ok(new { cardUid = uid, outcome }) : Results.Ok(outcome);

    // Guichet guidé (1b-1, 1b-2) : la carte est contrôlée avant toute écriture, après la recherche d'une demande déjà aboutie.
    private static Task<IResult> OnceWithCardAsync(DevelopmentCounterSimulator simulator, object demand, Guid requestId, string uid,
        Func<CounterCardCheck, string?> refusalFor, Func<DevelopmentCounterSimulator.State, CounterCatalog, CounterSaleOutcome> operation, CancellationToken ct) =>
        WithCardAsync(simulator, uid, async (state, catalog) =>
                refusalFor(await CounterCardGuard.CheckAsync(state.Platform, state.Service, uid, ct)) is { } refusal
                    ? Respond(demand, uid, new SimulatorOutcomeDto(false, refusal, false, null))
                    : Complete(state, demand, requestId, uid, operation(state, catalog)), ct,
            state => Replay(state, demand, requestId));

    private static Task<IResult> WithCardAsync(DevelopmentCounterSimulator simulator, string uid, Func<DevelopmentCounterSimulator.State, CounterCatalog, Task<IResult>> operation, CancellationToken ct,
        Func<DevelopmentCounterSimulator.State, IResult?>? before = null) =>
        GuardAsync(simulator, async state =>
        {
            if (before?.Invoke(state) is { } known)
                return known;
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

    private static IResult? InvalidRequestId(Guid? requestId) =>
        requestId is null || requestId == Guid.Empty
            ? Bad("invalid_request_id", "requestId (a non-empty UUID chosen by the client) is required.")
            : null;

    private static IResult Bad(string error, string message) => Results.BadRequest(new { error, message });

    private static IResult NotInSimulator() =>
        Results.NotFound(new { error = "card_not_in_simulator", message = "This card was not issued by the demo counter since the API started." });
}
