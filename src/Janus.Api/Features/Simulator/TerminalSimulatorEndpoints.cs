using System.Security.Claims;
using Janus.Api.Infrastructure.Persistence;
using Janus.Api.Security;
using Janus.Domain.Accounts;
using Janus.Domain.Cards;
using Janus.Domain.EdgeSync;
using Janus.Domain.Network;
using Janus.Domain.Subscriptions;
using Janus.Edge.Processing;
using Janus.Edge.Upload;
using Microsoft.EntityFrameworkCore;

namespace Janus.Api.Features.Simulator;

/// <summary>Passage d'une carte virtuelle sur la borne de démonstration.</summary>
/// <param name="CardUid">UID de la carte, émise par le guichet de démonstration.</param>
/// <param name="LineId">Ligne de montée (code du référentiel).</param>
/// <param name="SectionId">Section de montée (code du référentiel).</param>
/// <param name="SectionSource">GPS (défaut), DRIVER ou LINE_DEFAULT.</param>
public sealed record SimulatorPassageRequest(string? CardUid, string? LineId, string? SectionId, string? SectionSource);

/// <summary>Signal allumé par la borne.</summary>
/// <param name="Accepted">Vert si vrai, rouge sinon.</param>
/// <param name="Reason">Raison affichée.</param>
public sealed record SimulatorSignalDto(bool Accepted, string Reason);

/// <summary>Vente de l'abonnement utilisé.</summary>
/// <param name="CounterCode">Guichet de la vente.</param>
/// <param name="SaleNumber">Numéro de la vente.</param>
public sealed record SimulatorContractSaleDto(string CounterCode, long SaleNumber);

/// <summary>Réponse de la plateforme pour le passage.</summary>
/// <param name="Result">RECORDED, DUPLICATE, CONFLICT, ANOMALY ou INVALID.</param>
/// <param name="Anomalies">Anomalies relevées.</param>
/// <param name="Reason">Raison d'un INVALID ou d'un CONFLICT.</param>
public sealed record SimulatorUploadDto(string Result, IReadOnlyList<string> Anomalies, string? Reason);

/// <summary>Issue d'un passage sur la borne de démonstration : jamais de montant ni de solde.</summary>
/// <param name="TerminalCode">Borne.</param>
/// <param name="CardUid">Carte.</param>
/// <param name="Decision">ACCEPTED ou REJECTED.</param>
/// <param name="Reason">Raison de la règle en 6 étapes.</param>
/// <param name="Signal">Signal allumé (rouge si l'écriture de la carte a échoué).</param>
/// <param name="ServiceDay">Journée de service du passage.</param>
/// <param name="ContractIndex">Emplacement de l'abonnement utilisé.</param>
/// <param name="ContractSale">Vente de l'abonnement utilisé.</param>
/// <param name="Markers">Marqueurs de la borne.</param>
/// <param name="Sequence">Séquence du passage dans le journal de la borne.</param>
/// <param name="CardTransactionCounter">Compteur de la carte après écriture ; null si la carte n'a pas été écrite.</param>
/// <param name="EquipmentFault">La borne est passée en défaut (journal indisponible).</param>
/// <param name="Upload">Réponse de la plateforme ; null si le passage attend le réseau.</param>
/// <param name="Unsent">Passages pas encore reçus par la plateforme.</param>
public sealed record SimulatorPassageDto(
    string TerminalCode,
    string CardUid,
    string Decision,
    string Reason,
    SimulatorSignalDto Signal,
    string ServiceDay,
    int? ContractIndex,
    SimulatorContractSaleDto? ContractSale,
    IReadOnlyList<string> Markers,
    long? Sequence,
    long? CardTransactionCounter,
    bool EquipmentFault,
    SimulatorUploadDto? Upload,
    int Unsent);

/// <summary>Carte de démonstration proposée au contrôleur.</summary>
/// <param name="CardUid">Carte.</param>
/// <param name="Situation"><c>RUNNING</c>, <c>ENDED</c> ou <c>BLOCKED</c>.</param>
/// <param name="ProductName">Abonnement en cours, ou le dernier.</param>
public sealed record InspectionDemoCard(string CardUid, string Situation, string? ProductName);

/// <summary>
/// Route de la borne de démonstration (lot 7.3a, décision R8) : administrateur seulement, montée dans les mêmes conditions que
/// le guichet de démonstration (Development avec <c>CardSecurity:Mode=Simulation</c>, sinon 404). L'UID de la carte est dans
/// le corps, jamais dans l'URL.
/// </summary>
public static class TerminalSimulatorEndpoints
{
    /// <summary>Enregistre la route si le simulateur est monté.</summary>
    public static IEndpointRouteBuilder MapTerminalSimulatorEndpoints(this IEndpointRouteBuilder endpoints, IHostEnvironment environment, IConfiguration configuration)
    {
        if (!CounterSimulatorServiceCollectionExtensions.IsEnabled(environment, configuration))
            return endpoints;
        endpoints.MapPost("/api/simulator/terminal/passages", PassageAsync)
            .RequireAuthorization(AccountPermissions.TerminalWorkshop)
            .RequireRateLimiting(JanusRateLimitPolicies.Admin);
        endpoints.MapGet("/api/simulator/inspection/cards", InspectionCardsAsync)
            .RequireAuthorization(AccountPermissions.FieldOperate)
            .RequireRateLimiting(JanusRateLimitPolicies.Admin);
        return endpoints;
    }

    /// <summary>Quelques cartes de démonstration à contrôler, une par situation : aucun lecteur n'est branché au téléphone du contrôleur.</summary>
    private static async Task<IResult> InspectionCardsAsync(ClaimsPrincipal user, JanusDbContext db, ServiceDayClock clock, TimeProvider time, CancellationToken ct)
    {
        if (JanusClaims.GetOrganizationId(user) is not { } organizationId)
            return Results.Ok(Array.Empty<InspectionDemoCard>());
        var today = clock.ServiceDayOf(time.GetUtcNow());
        var usable = db.Cards.AsNoTracking().Where(c => c.OrganizationId == organizationId && c.Status == CardStatus.Active);
        var subscriptions = db.Sales.AsNoTracking().Where(s => s.OrganizationId == organizationId && s.ProductCode != null && s.LastServiceDay != null && usable.Any(c => c.Id == s.CardId));
        var products = await db.Products.AsNoTracking().Where(p => p.OrganizationId == organizationId).ToDictionaryAsync(p => p.Code, p => p.Name, ct);
        var running = await subscriptions.Where(s => s.FirstServiceDay <= today && s.LastServiceDay >= today)
            .GroupBy(s => s.ProductCode!).Select(g => new { Code = g.Key, Uid = g.OrderByDescending(s => s.Id).First().CardUid }).ToListAsync(ct);
        var ended = await subscriptions.Where(s => s.LastServiceDay < today && !subscriptions.Any(o => o.CardId == s.CardId && o.LastServiceDay >= today))
            .OrderByDescending(s => s.Id).Take(1).Select(s => new { Code = s.ProductCode!, Uid = s.CardUid }).ToListAsync(ct);
        var blocked = await db.Cards.AsNoTracking().Where(c => c.OrganizationId == organizationId && c.Status == CardStatus.Revoked)
            .OrderByDescending(c => c.Id).Take(1).Select(c => c.Uid).ToListAsync(ct);
        return Results.Ok(running.OrderBy(c => c.Code, StringComparer.Ordinal).Take(6).Select(c => new InspectionDemoCard(c.Uid, "RUNNING", products.GetValueOrDefault(c.Code)))
            .Concat(ended.Select(c => new InspectionDemoCard(c.Uid, "ENDED", products.GetValueOrDefault(c.Code))))
            .Concat(blocked.Select(uid => new InspectionDemoCard(uid, "BLOCKED", null))));
    }

    private static async Task<IResult> PassageAsync(SimulatorPassageRequest? request, DevelopmentTerminalSimulator terminal, CancellationToken ct)
    {
        var uid = request?.CardUid?.Trim().ToUpperInvariant();
        if (!EdgePassageRules.IsSealableCardUid(uid))
            return Bad("invalid_card_uid", "cardUid must be 4 to 10 bytes in hexadecimal.");
        var line = NetworkCodes.Normalize(request!.LineId);
        var section = NetworkCodes.Normalize(request.SectionId);
        if (!NetworkCodes.IsValid(line) || !NetworkCodes.IsValid(section))
            return Bad("invalid_boarding", "lineId and sectionId must be network codes (1 to 16 letters, digits or '-', starting with a letter or a digit).");
        var source = SectionSource.Gps;
        if (request.SectionSource is { } sourceCode && !EdgeContractCodes.TryParseSectionSource(sourceCode.Trim().ToUpperInvariant(), out source))
            return Bad("invalid_section_source", "sectionSource must be GPS, DRIVER or LINE_DEFAULT.");

        TerminalTapResult? tap;
        try
        {
            tap = await terminal.TapAsync(uid!, new BoardingRequest(line!, section!, source), ct);
        }
        catch (TerminalSimulatorUnavailableException ex)
        {
            return Results.Json(new { error = "terminal_simulator_unavailable", message = ex.Message }, statusCode: StatusCodes.Status503ServiceUnavailable);
        }
        catch (CounterSimulatorUnavailableException ex)
        {
            return Results.Json(new { error = "counter_simulator_unavailable", message = ex.Message }, statusCode: StatusCodes.Status503ServiceUnavailable);
        }
        catch (EdgePlatformException ex)
        {
            return Results.Json(new { error = "platform_refused", message = ex.Message, status = ex.StatusCode, platformError = ex.Error }, statusCode: StatusCodes.Status502BadGateway);
        }
        if (tap is null)
            return Results.NotFound(new { error = "card_not_in_simulator", message = "This card was not issued by the demo counter since the API started." });
        return Results.Ok(ToDto(uid!, tap));
    }

    private static SimulatorPassageDto ToDto(string uid, TerminalTapResult tap)
    {
        var decision = tap.Outcome.Decision;
        return new SimulatorPassageDto(
            DevelopmentTerminalSimulator.TerminalCode,
            uid,
            EdgeContractCodes.Format(decision.Decision),
            decision.Reason,
            new SimulatorSignalDto(tap.Outcome.Signal.Accepted, tap.Outcome.Signal.Reason),
            EdgeContractCodes.Format(decision.ServiceDay),
            decision.ContractIndex,
            decision.Sale is { } sale ? new SimulatorContractSaleDto(sale.EquipmentId, sale.SaleNumber) : null,
            EdgeContractCodes.Format(decision.Markers),
            tap.Outcome.JournalSequence,
            tap.Outcome.Proof?.TransactionCounter,
            tap.Outcome.EquipmentFault,
            tap.Upload is { } upload ? new SimulatorUploadDto(upload.Result, upload.Anomalies, upload.Reason) : null,
            tap.Unsent);
    }

    private static IResult Bad(string error, string message) => Results.BadRequest(new { error, message });
}
