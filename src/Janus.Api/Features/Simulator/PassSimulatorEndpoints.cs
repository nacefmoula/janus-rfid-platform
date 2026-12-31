using System.Collections.Concurrent;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Janus.Api.Features.Demo;
using Janus.Api.Features.Passes;
using Janus.Api.Infrastructure.Persistence;
using Janus.Api.Security;
using Janus.Domain.Accounts;
using Janus.Domain.Network;
using Janus.Domain.Passes;
using Janus.Domain.Subscriptions;
using Janus.Edge.Processing;
using Janus.Edge.Upload;
using Microsoft.EntityFrameworkCore;

namespace Janus.Api.Features.Simulator;

/// <summary>Voyageur fictif dont le titre peut être présenté à la borne de démonstration.</summary>
/// <param name="PassId">Titre.</param>
/// <param name="DisplayName">Prénom et initiale.</param>
/// <param name="ProductName">Abonnement.</param>
/// <param name="LastServiceDay">Dernière journée.</param>
public sealed record SimulatorPassDto(long PassId, string DisplayName, string ProductName, DateOnly LastServiceDay);

/// <summary>Titre présenté à la borne de démonstration.</summary>
/// <param name="PassId">Titre d'un voyageur fictif.</param>
/// <param name="Presentation">Façon de le présenter (<see cref="PassPresentations"/>).</param>
/// <param name="LineId">Ligne.</param>
/// <param name="SectionId">Section de montée.</param>
public sealed record SimulatorPassRequest(long PassId, string? Presentation, string? LineId, string? SectionId);

/// <summary>Feu de la borne après un code QR.</summary>
/// <param name="Accepted">Vert.</param>
/// <param name="Reason">Raison.</param>
/// <param name="CheckPhoto">Titre papier : la photo est à regarder.</param>
public sealed record SimulatorPassSignalDto(bool Accepted, string Reason, bool CheckPhoto);

/// <summary>Issue d'un code présenté.</summary>
/// <param name="Signal">Feu.</param>
/// <param name="Received">La plateforme a noté le passage ; faux s'il attend le réseau.</param>
/// <param name="Unsent">Réponses en attente dans la borne.</param>
public sealed record SimulatorPassResultDto(SimulatorPassSignalDto Signal, bool Received, int Unsent);

/// <summary>Façons de présenter un titre, bonnes et mauvaises.</summary>
public static class PassPresentations
{
    /// <summary>Le téléphone du voyageur.</summary>
    public const string Phone = "PHONE";
    /// <summary>Sa feuille imprimée.</summary>
    public const string Paper = "PAPER";
    /// <summary>Une capture d'écran vieille de deux minutes.</summary>
    public const string Screenshot = "SCREENSHOT";
    /// <summary>Le titre recopié dans un autre téléphone.</summary>
    public const string Copy = "COPY";
    /// <summary>Un titre dont la date de fin a été changée.</summary>
    public const string Forged = "FORGED";
    /// <summary>Toutes les valeurs.</summary>
    public static IReadOnlyList<string> All { get; } = [Phone, Paper, Screenshot, Copy, Forged];
}

/// <summary>
/// Le téléphone et l'imprimante des voyageurs fictifs (ADR-022). Il remet de vrais titres signés, mais seulement à des voyageurs créés par la
/// démonstration : le téléphone d'une vraie personne ne perd jamais son titre.
/// </summary>
public sealed class DemoPassHolder(IServiceScopeFactory scopeFactory, TimeProvider timeProvider) : IDisposable
{
    /// <summary>Libellé public d'où dérive la clé du téléphone de démonstration : la même après un redémarrage, donc un seul changement de téléphone.</summary>
    private const string PhoneKeyLabel = "JANUS-SIMULATION-ONLY/DEMO-PHONE/v1";
    private static readonly TimeSpan ScreenshotAge = TimeSpan.FromMinutes(2);

    private readonly ConcurrentDictionary<(long PassId, string Kind), IssuedTicket> _tickets = new();
    private readonly ECDsa _phone = ECDsa.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, D = SHA256.HashData(Encoding.UTF8.GetBytes(PhoneKeyLabel)) });
    private readonly ECDsa _otherPhone = ECDsa.Create(ECCurve.NamedCurves.nistP256);

    /// <summary>Texte du code, présenté de cette façon ; null si ce titre n'est pas celui d'un voyageur fictif en cours.</summary>
    public async Task<string?> CodeAsync(int organizationId, long passId, string presentation, CancellationToken cancellationToken)
    {
        var kind = presentation == PassPresentations.Paper ? PassKinds.Paper : PassKinds.Mobile;
        if (await TicketAsync(organizationId, passId, kind, cancellationToken) is not { } ticket)
            return null;
        var now = timeProvider.GetUtcNow();
        return presentation switch
        {
            PassPresentations.Paper => ticket,
            PassPresentations.Screenshot => PassInspection.Present(ticket, now - ScreenshotAge, _phone),
            PassPresentations.Copy => PassInspection.Present(ticket, now, _otherPhone),
            PassPresentations.Forged => PassInspection.Present(Extend(ticket), now, _phone),
            _ => PassInspection.Present(ticket, now, _phone)
        };
    }

    private async Task<string?> TicketAsync(int organizationId, long passId, string kind, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<JanusDbContext>();
        var issuer = scope.ServiceProvider.GetRequiredService<PassIssuer>();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (!await Fictitious(db, organizationId).AnyAsync(p => p.Id == passId, cancellationToken) || await issuer.LockAsync(passId, cancellationToken) is not { } pass)
            return null;
        // Remis une fois, puis gardé : chaque impression annulerait la feuille d'avant et allongerait la liste des titres bloqués.
        if (_tickets.TryGetValue((passId, kind), out var known) && known.ExpiresAt > now.AddMinutes(5) && await InUseAsync(db, known.Ticket, cancellationToken))
            return known.Ticket;
        var issued = kind == PassKinds.Paper
            ? await issuer.ToPaperAsync(pass, DemoActivitySeeder.Actor, now, cancellationToken)
            : await issuer.ToPhoneAsync(pass, PassKeys.ExportPoint(_phone), DemoActivitySeeder.Actor, now, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        if (issued is null)
            return null;
        _tickets[(passId, kind)] = issued;
        return issued.Ticket;
    }

    private static Task<bool> InUseAsync(JanusDbContext db, string ticket, CancellationToken cancellationToken)
    {
        var code = ticket.Split(PassTicketFormat.Separator)[2];
        return db.PassCredentials.AnyAsync(c => c.Code == code && c.RevokedAt == null, cancellationToken);
    }

    /// <summary>Titres créés par la démonstration.</summary>
    internal static IQueryable<DigitalPass> Fictitious(JanusDbContext db, int organizationId) =>
        db.DigitalPasses.Where(p => p.OrganizationId == organizationId && db.Holders.Any(h => h.Id == p.HolderId && h.CreatedBy == DemoActivitySeeder.Actor));

    // La fin repoussée d'un an, sans la clé du serveur pour signer.
    private static string Extend(string ticket)
    {
        var fields = ticket.Split(PassTicketFormat.Separator);
        fields[8] = $"{int.Parse(fields[8][..4], System.Globalization.CultureInfo.InvariantCulture) + 1}{fields[8][4..]}";
        return string.Join(PassTicketFormat.Separator, fields);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _phone.Dispose();
        _otherPhone.Dispose();
    }
}

/// <summary>Codes QR devant la borne de démonstration, aux mêmes conditions que ses cartes.</summary>
public static class PassSimulatorEndpoints
{
    private const int Shown = 6;

    /// <summary>Enregistre les routes si le simulateur est monté.</summary>
    public static IEndpointRouteBuilder MapPassSimulatorEndpoints(this IEndpointRouteBuilder endpoints, IHostEnvironment environment, IConfiguration configuration)
    {
        if (!CounterSimulatorServiceCollectionExtensions.IsEnabled(environment, configuration))
            return endpoints;
        var group = endpoints.MapGroup("/api/simulator/terminal").RequireAuthorization(AccountPermissions.TerminalWorkshop).RequireRateLimiting(JanusRateLimitPolicies.Admin);
        group.MapGet("/passes", ListAsync);
        group.MapPost("/pass-passages", PresentAsync);
        return endpoints;
    }

    private static async Task<IResult> ListAsync(ClaimsPrincipal user, JanusDbContext db, ServiceDayClock clock, TimeProvider time, CancellationToken cancellationToken)
    {
        if (JanusClaims.GetOrganizationId(user) is not { } organizationId)
            return Results.Ok(Array.Empty<SimulatorPassDto>());
        var today = clock.ServiceDayOf(time.GetUtcNow());
        var passes = await DemoPassHolder.Fictitious(db, organizationId).AsNoTracking().Where(p => p.BlockedAt == null && p.FirstServiceDay <= today && p.LastServiceDay > today)
            .OrderByDescending(p => p.LastServiceDay).ThenBy(p => p.Id).Take(Shown)
            .Select(p => new { p.Id, p.ProductCode, p.LastServiceDay, db.Holders.Single(h => h.Id == p.HolderId).FirstName, db.Holders.Single(h => h.Id == p.HolderId).LastName })
            .ToListAsync(cancellationToken);
        var products = await db.Products.AsNoTracking().Where(p => p.OrganizationId == organizationId).ToDictionaryAsync(p => p.Code, p => p.Name, cancellationToken);
        return Results.Ok(passes.Select(p => new SimulatorPassDto(p.Id, $"{p.FirstName} {p.LastName![..1]}.", products.GetValueOrDefault(p.ProductCode, p.ProductCode), p.LastServiceDay)));
    }

    private static async Task<IResult> PresentAsync(SimulatorPassRequest? request, ClaimsPrincipal user, DemoPassHolder holder, DevelopmentTerminalSimulator terminal, CancellationToken cancellationToken)
    {
        if (request?.Presentation is not { } presentation || !PassPresentations.All.Contains(presentation))
            return Results.BadRequest(new { error = "invalid_presentation", message = $"presentation must be one of {string.Join(", ", PassPresentations.All)}." });
        var line = NetworkCodes.Normalize(request.LineId);
        var section = NetworkCodes.Normalize(request.SectionId);
        if (!NetworkCodes.IsValid(line) || !NetworkCodes.IsValid(section))
            return Results.BadRequest(new { error = "invalid_boarding", message = "lineId and sectionId must be network codes." });
        if (JanusClaims.GetOrganizationId(user) is not { } organizationId || await holder.CodeAsync(organizationId, request.PassId, presentation, cancellationToken) is not { } code)
            return Results.NotFound(new { error = "pass_not_in_simulator", message = "This pass does not belong to a demo traveller." });
        try
        {
            var (outcome, received, unsent) = await terminal.ScanAsync(code, new BoardingRequest(line!, section!, SectionSource.Gps), cancellationToken);
            return Results.Ok(new SimulatorPassResultDto(new SimulatorPassSignalDto(outcome.Signal.Accepted, outcome.Signal.Reason, outcome.Signal.CheckPhoto), received, unsent));
        }
        catch (TerminalSimulatorUnavailableException ex)
        {
            return Results.Json(new { error = "terminal_simulator_unavailable", message = ex.Message }, statusCode: StatusCodes.Status503ServiceUnavailable);
        }
        catch (EdgePlatformException ex)
        {
            return Results.Json(new { error = "platform_refused", message = ex.Message, status = ex.StatusCode, platformError = ex.Error }, statusCode: StatusCodes.Status502BadGateway);
        }
    }
}
