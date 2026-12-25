using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Janus.Api.Features.Cards;
using Janus.Api.Features.Network;
using Janus.Api.Features.Passages;
using Janus.Api.Features.Sales;
using Janus.Api.Infrastructure.Persistence;
using Janus.Api.Security;
using Janus.Domain;
using Janus.Domain.Accounts;
using Janus.Domain.Cards;
using Janus.Domain.Field;
using Janus.Domain.Network;
using Janus.Domain.Passes;
using Janus.Domain.Sales;
using Janus.Domain.Subscriptions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Net.Http.Headers;

namespace Janus.Api.Features.Field;

/// <summary>
/// Contrôle à bord. La décision est celle d'une borne (<see cref="SubscriptionValidationPolicy"/>), sur le contenu de la carte connu
/// du serveur et sans écrire la carte : l'anti-retour ne s'applique donc pas. La société vient du compte, jamais de la demande.
/// </summary>
public static class InspectionEndpoints
{
    /// <summary>Contrôles et messages rendus au plus.</summary>
    public const int MaxItems = 200;
    private const string Device = "CONTROLE";
    private static readonly TimeSpan MessageAge = TimeSpan.FromDays(30);
    /// <summary>
    /// Le dernier passage aide à reconnaître une carte prêtée. Montré au-delà, il permettrait de suivre une personne avec son seul
    /// numéro : il reste limité à la ligne contrôlée, à deux heures, et aux premiers contrôles de cette carte dans la journée.
    /// </summary>
    private static readonly TimeSpan PassageAge = TimeSpan.FromHours(2);
    private const int PassageChecksPerCard = 3;

    /// <summary>Enregistre les routes.</summary>
    public static IEndpointRouteBuilder MapInspectionEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/inspection").RequireAuthorization(AccountPermissions.FieldOperate).RequireRateLimiting(JanusRateLimitPolicies.Admin);
        group.MapPost("/checks", CheckAsync);
        group.MapGet("/checks", DayAsync);
        group.MapPost("/reports", ReportAsync);
        group.MapGet("/messages", MessagesAsync);
        group.MapGet("/blocked-cards", BlockedCardsAsync);
        group.MapGet("/network", NetworkAsync);
        return endpoints;
    }

    private static async Task<IResult> CheckAsync(
        InspectionCheckRequest? request, ClaimsPrincipal user, JanusDbContext db, TimeProvider timeProvider, ServiceDayClock clock, CancellationToken cancellationToken)
    {
        if (Identity(user) is not var (organizationId, accountId))
            return Forbidden();
        if (request is null || request.RequestId == Guid.Empty)
            return Invalid("invalid_request_id", "A client-generated requestId (UUID) is required.");
        var uid = CardLossEndpoints.NormalizeUid(request.CardUid);
        if (uid is null || !SaleJournalFormat.IsValidCardUid(uid))
            return Invalid("invalid_card_uid", "cardUid is required.");
        if (request.Source is not null && !InspectionSources.All.Contains(request.Source))
            return Invalid("invalid_source", $"source must be one of: {string.Join(", ", InspectionSources.All)}.");
        // Un renvoi d'abord : le contrôle déjà reçu garde son heure et son lieu, même si la ligne a changé entre-temps.
        var check = await db.InspectionChecks.AsNoTracking().SingleOrDefaultAsync(c => c.AccountId == accountId && c.RequestId == request.RequestId, cancellationToken);
        if (check is not null && (check.CardUid != uid || check.LineCode != NetworkCodes.Normalize(request.LineCode) || check.SectionCode != NetworkCodes.Normalize(request.SectionCode)))
            return RequestConflict();
        var received = timeProvider.GetUtcNow();
        if ((check is null ? FieldTime.Resolve(request.OccurredAt, received) : check.CheckedAt) is not { } now)
            return InvalidTime();
        var today = clock.ServiceDayOf(now);
        var (line, section) = (check?.LineCode ?? "", check?.SectionCode ?? "");
        if (check is null)
        {
            var (place, placeError) = await FindPlaceAsync(db, organizationId, request.LineCode, request.SectionCode, today, cancellationToken);
            if (placeError is not null)
                return placeError;
            (line, section) = place!.Value;
        }

        var deferred = check is null ? request.Deferred || now != received : check.ReceivedAt is not null;
        var decision = await DecideAsync(db, organizationId, uid, line, section, now, deferred, cancellationToken);
        if (check is null)
        {
            (check, _) = await db.InsertOrFindAsync(new InspectionCheck
            {
                OrganizationId = organizationId, RequestId = request.RequestId, AccountId = accountId, CheckedAt = now, ServiceDay = today,
                LineCode = line, SectionCode = section, CardUid = uid, Accepted = decision.Accepted, Reason = decision.Reason,
                ReceivedAt = deferred ? received : null, Source = request.Source
            }, () => db.InspectionChecks.AsNoTracking().SingleOrDefaultAsync(c => c.AccountId == accountId && c.RequestId == request.RequestId, CancellationToken.None));
        }
        var passage = deferred || await db.InspectionChecks.CountAsync(c => c.AccountId == accountId && c.ServiceDay == today && c.CardUid == uid, cancellationToken) > PassageChecksPerCard
            ? null : decision.LastPassage;
        return Results.Ok(new InspectionCheckResponse(check.Id, check.CheckedAt, uid, line, section, check.Accepted, check.Reason,
            decision.ProductName, decision.LastServiceDay, decision.ProfileName, decision.ProfileNature, passage));
    }

    private sealed record Decision(bool Accepted, string Reason, string? ProductName = null, DateOnly? LastServiceDay = null, string? ProfileName = null, string? ProfileNature = null, InspectionPassage? LastPassage = null);

    private static async Task<Decision> DecideAsync(
        JanusDbContext db, int organizationId, string uid, string line, string section, DateTimeOffset now, bool deferred, CancellationToken cancellationToken)
    {
        var cardId = await db.Cards.AsNoTracking().Where(c => c.Uid == uid && c.OrganizationId == organizationId).Select(c => (int?)c.Id).SingleOrDefaultAsync(cancellationToken);
        // Une carte inconnue ou d'une autre société donne la même réponse : son existence n'est pas révélée.
        if (cardId is not { } id)
            return new Decision(false, SubscriptionValidationReasons.CardNotAuthenticated);
        var settings = SubscriptionRuleSettings.Default();
        // Contrôle envoyé plus tard : un titre acheté depuis ne le rend pas valable. En direct, l'horloge d'un guichet peut avancer.
        var contents = await CardContents.ReadAsync(db, organizationId, uid, cancellationToken, soldUntil: deferred ? now : null);
        var state = await SaleBatchEndpoints.CardStateAtAsync(db, organizationId, id, uid, now);
        var holidays = HolidaySchedule.ToCalendar(await db.PublicHolidayEvents.AsNoTracking().Where(h => h.OrganizationId == organizationId).OrderBy(h => h.Id).ToListAsync(cancellationToken));
        var result = SubscriptionValidationPolicy.Decide(
            SubscriptionCardRead.Authenticated(contents.Image, 0),
            new SubscriptionPassageContext(now, Device, line, section, SectionSource.Driver),
            new SubscriptionLists(0, now, state == CardBlockStates.Usable ? [] : [uid], [], holidays),
            settings, lastKnownCardCounter: null);

        var today = settings.ServiceDay.ServiceDayOf(now);
        var profile = contents.ProfileCode is null ? null : await db.ProfileVersions.AsNoTracking()
            .Where(v => v.OrganizationId == organizationId && v.EffectiveFrom <= today)
            .Join(db.Profiles.Where(p => p.Code == contents.ProfileCode), v => v.ProfileId, p => p.Id, (v, p) => new { v.Version, v.Name, p.Nature })
            .OrderByDescending(v => v.Version).FirstOrDefaultAsync(cancellationToken);
        var recent = now - PassageAge;
        var passage = deferred ? null : await db.EdgePassages.AsNoTracking().Accepted()
            .Where(p => p.OrganizationId == organizationId && p.CardId == id && p.ServiceDay == today && p.LineId == line && (p.CorrectedOccurredAt ?? p.OccurredAt) >= recent)
            .OrderByDescending(p => p.CorrectedOccurredAt ?? p.OccurredAt)
            .Select(p => new InspectionPassage(p.CorrectedOccurredAt ?? p.OccurredAt, p.LineId, p.SectionId!))
            .FirstOrDefaultAsync(cancellationToken);
        // Le titre retenu, ou à défaut celui qui va le plus loin : il explique le refus au contrôleur.
        var contract = contents.Contracts.FirstOrDefault(c => c.Slot == result.ContractIndex) ?? contents.Contracts.MaxBy(c => c.LastServiceDay);
        return new Decision(result.IsAccepted, result.Reason, contract?.ProductName, contract?.LastServiceDay, profile?.Name, profile?.Nature, passage);
    }

    private static async Task<IResult> DayAsync(ClaimsPrincipal user, JanusDbContext db, TimeProvider timeProvider, ServiceDayClock clock, CancellationToken cancellationToken)
    {
        if (Identity(user) is not var (organizationId, accountId))
            return Forbidden();
        var today = clock.ServiceDayOf(timeProvider.GetUtcNow());
        var checks = db.InspectionChecks.AsNoTracking().Where(c => c.OrganizationId == organizationId && c.AccountId == accountId && c.ServiceDay == today);
        var items = await checks.OrderByDescending(c => c.Id).Take(MaxItems)
            .Select(c => new InspectionCheckView(c.Id, c.CheckedAt, c.CardUid.Substring(c.CardUid.Length > 4 ? c.CardUid.Length - 4 : 0), c.LineCode, c.SectionCode, c.Accepted, c.Reason,
                db.FieldReports.Any(r => r.CheckId == c.Id)))
            .ToListAsync(cancellationToken);
        var passes = db.PassChecks.AsNoTracking().Where(c => c.OrganizationId == organizationId && c.AccountId == accountId && c.ServiceDay == today);
        items.AddRange(await passes.OrderByDescending(c => c.Id).Take(MaxItems)
            .Select(c => new InspectionCheckView(c.Id, c.CheckedAt, "", c.LineCode, c.SectionCode, c.Reason == PassReasons.Valid, c.Reason, db.FieldReports.Any(r => r.PassCheckId == c.Id), c.PassId ?? 0))
            .ToListAsync(cancellationToken));
        var reports = await db.FieldReports.CountAsync(r => r.AccountId == accountId && r.ServiceDay == today, cancellationToken);
        return Results.Ok(new InspectionDayResponse(today, await checks.CountAsync(cancellationToken) + await passes.CountAsync(cancellationToken),
            await checks.CountAsync(c => c.Accepted, cancellationToken) + await passes.CountAsync(c => c.Reason == PassReasons.Valid, cancellationToken),
            reports, [.. items.OrderByDescending(i => i.CheckedAt).Take(MaxItems)]));
    }

    private static async Task<IResult> ReportAsync(
        FieldReportRequest? request, ClaimsPrincipal user, JanusDbContext db, TimeProvider timeProvider, ServiceDayClock clock, CancellationToken cancellationToken)
    {
        if (Identity(user) is not var (organizationId, accountId))
            return Forbidden();
        if (request is null || request.RequestId == Guid.Empty)
            return Invalid("invalid_request_id", "A client-generated requestId (UUID) is required.");
        if (FieldReportKinds.CategoryOf(request.Kind) is not { } category)
            return Invalid("invalid_kind", $"kind must be one of: {string.Join(", ", FieldReportKinds.All)}.");
        if (!ShortText.TryRead(request.Note, FieldReport.NoteMaxLength, out var note) || (request.Kind == FieldReportKinds.Other && note is null))
            return Invalid("invalid_note", $"note has at most {FieldReport.NoteMaxLength} characters and is required for {FieldReportKinds.Other}.");
        var received = timeProvider.GetUtcNow();
        if (FieldTime.Resolve(request.OccurredAt, received) is not { } now)
            return InvalidTime();
        var today = clock.ServiceDayOf(now);

        string line;
        string? section;
        if (category == FieldReportCategories.Offence)
        {
            // Un constat reprend la ligne et la section de son contrôle, qui doit être celui du même contrôleur.
            var check = await ReportedCheckAsync(db, request, accountId, cancellationToken);
            if (check is null)
                return Results.NotFound(new { error = "check_not_found", message = "An offence is reported from one of your own checks." });
            if (check.Accepted && FieldReportKinds.DeniesTheCard(request.Kind!))
                return Results.Conflict(new { error = "check_was_accepted", message = "The server found this card valid: this report would be wrong." });
            if (!FieldTime.CanFollow(check.CheckedAt, now))
                return InvalidTime();
            (line, section) = (check.LineCode, check.SectionCode);
        }
        else
        {
            if (request.CheckId is not null || request.PassCheckId is not null)
                return Invalid("invalid_kind", "An incident has no check.");
            var (place, error) = await FindPlaceAsync(db, organizationId, request.LineCode, request.SectionCode, today, cancellationToken, sectionRequired: false);
            if (error is not null)
                return error;
            (line, section) = (place!.Value.Line, place.Value.Section.Length == 0 ? null : place.Value.Section);
        }

        if (category == FieldReportCategories.Offence && await db.FieldReports.AnyAsync(r => r.CheckId == request.CheckId && r.PassCheckId == request.PassCheckId && r.RequestId != request.RequestId, cancellationToken))
            return Results.Conflict(new { error = "check_already_reported", message = "This check already has its report." });
        var (report, created) = await db.InsertOrFindAsync(new FieldReport
        {
            OrganizationId = organizationId, RequestId = request.RequestId, AccountId = accountId, CheckId = request.CheckId, PassCheckId = request.PassCheckId, Category = category, Kind = request.Kind!,
            LineCode = line, SectionCode = section, Note = note, ServiceDay = today, ReportedAt = now, ReceivedAt = request.Deferred || now != received ? received : null, CreatedBy = ReferentialTransaction.ActorOf(user)
        }, () => db.FieldReports.AsNoTracking().SingleOrDefaultAsync(r => r.AccountId == accountId && r.RequestId == request.RequestId, CancellationToken.None));
        if (!created && (report.Kind != request.Kind || report.CheckId != request.CheckId || report.PassCheckId != request.PassCheckId || report.Note != note))
            return RequestConflict();
        var view = new FieldReportView(report.Id, report.Category, report.Kind, report.LineCode, report.SectionCode, report.Note, report.ReportedAt, report.ReceivedAt, report.CreatedBy, null);
        return created ? Results.Json(view, statusCode: StatusCodes.Status201Created) : Results.Ok(view);
    }

    private sealed record ReportedCheck(string LineCode, string SectionCode, DateTimeOffset CheckedAt, bool Accepted);

    /// <summary>Contrôle dont part un constat : celui d'une carte ou celui d'un titre, jamais les deux.</summary>
    private static async Task<ReportedCheck?> ReportedCheckAsync(JanusDbContext db, FieldReportRequest request, long accountId, CancellationToken cancellationToken) => request switch
    {
        { CheckId: { } card, PassCheckId: null } => await db.InspectionChecks.AsNoTracking().Where(c => c.Id == card && c.AccountId == accountId)
            .Select(c => new ReportedCheck(c.LineCode, c.SectionCode, c.CheckedAt, c.Accepted)).SingleOrDefaultAsync(cancellationToken),
        { CheckId: null, PassCheckId: { } pass } => await db.PassChecks.AsNoTracking().Where(c => c.Id == pass && c.AccountId == accountId)
            .Select(c => new ReportedCheck(c.LineCode, c.SectionCode, c.CheckedAt, c.Reason == PassReasons.Valid)).SingleOrDefaultAsync(cancellationToken),
        _ => null
    };

    private static async Task<IResult> MessagesAsync(ClaimsPrincipal user, JanusDbContext db, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        if (Identity(user) is not var (organizationId, _))
            return Forbidden();
        var since = timeProvider.GetUtcNow() - MessageAge;
        return Results.Ok(await FieldEndpoints.Views(db, db.FieldMessages.AsNoTracking()
            .Where(m => m.OrganizationId == organizationId && m.CreatedAt >= since)
            .OrderByDescending(m => m.Id).Take(MaxItems)).ToListAsync(cancellationToken));
    }

    /// <summary>Ligne et section du réseau en vigueur ; section vide si elle est facultative et absente.</summary>
    internal static async Task<((string Line, string Section)? Place, IResult? Error)> FindPlaceAsync(
        JanusDbContext db, int organizationId, string? lineCode, string? sectionCode, DateOnly today, CancellationToken cancellationToken, bool sectionRequired = true)
    {
        var line = NetworkCodes.Normalize(lineCode);
        if (!NetworkCodes.IsValid(line))
            return (null, Invalid("invalid_line_code", "Invalid line code."));
        var versions = await db.NetworkLineVersions.AsNoTracking().Include(v => v.Sections)
            .Where(v => v.OrganizationId == organizationId && v.EffectiveFrom <= today && db.NetworkLines.Any(l => l.Id == v.LineId && l.Code == line))
            .ToListAsync(cancellationToken);
        if (VersionSchedule.InEffect(versions, today) is not { Status: LineStatuses.Active } version)
            return (null, Results.NotFound(new { error = "line_not_found", message = "This line is not in service today." }));
        var section = NetworkCodes.Normalize(sectionCode);
        if (string.IsNullOrEmpty(section) && !sectionRequired)
            return ((line!, ""), null);
        return version.Sections.Any(s => s.Code == section)
            ? ((line!, section!), null)
            : (null, Invalid("invalid_section_code", "This line has no such section."));
    }

    private static (int OrganizationId, long AccountId)? Identity(ClaimsPrincipal user) =>
        JanusClaims.GetOrganizationId(user) is { } organizationId && JanusClaims.GetAccountId(user) is { } accountId ? (organizationId, accountId) : null;

    /// <summary>
    /// Cartes bloquées de la société, pour un contrôle sans réseau : des numéros seulement, ni nom ni titre. L'étiquette évite de
    /// renvoyer une liste que le téléphone a déjà.
    /// </summary>
    private static async Task<IResult> BlockedCardsAsync(HttpContext http, ClaimsPrincipal user, JanusDbContext db, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        if (Identity(user) is not var (organizationId, _))
            return Forbidden();
        var cards = await db.Cards.AsNoTracking().Where(c => c.OrganizationId == organizationId && c.Status == CardStatus.Revoked)
            .OrderBy(c => c.Uid).Select(c => c.Uid).ToListAsync(cancellationToken);
        var tag = $"\"{Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(string.Join('\n', cards))))}\"";
        http.Response.Headers.ETag = tag;
        http.Response.Headers.CacheControl = "private, no-cache";
        // nginx compresse la liste et rend l'étiquette « faible » (W/) : la comparaison ignore ce préfixe (RFC 9110, §13.1.2).
        return http.Request.GetTypedHeaders().IfNoneMatch.Any(known => known.Compare(new EntityTagHeaderValue(tag), useStrongComparison: false))
            ? Results.StatusCode(StatusCodes.Status304NotModified)
            : Results.Ok(new BlockedCardsResponse(timeProvider.GetUtcNow(), cards));
    }

    /// <summary>Lignes et arrêts du jour : l'application du contrôleur n'a besoin ni du code de sa société, ni des versions futures.</summary>
    private static async Task<IResult> NetworkAsync(ClaimsPrincipal user, JanusDbContext db, TimeProvider timeProvider, ServiceDayClock clock, CancellationToken cancellationToken) =>
        Identity(user) is var (organizationId, _)
            ? Results.Ok(await ServiceNetwork.ReadAsync(db, organizationId, clock.ServiceDayOf(timeProvider.GetUtcNow()), cancellationToken))
            : Forbidden();

    internal static IResult InvalidTime() =>
        Invalid("invalid_occurred_at", $"occurredAt must be within the last {FieldTime.MaxAge.TotalHours:0} hours, and not in the future.");

    private static IResult Invalid(string error, string message) => Results.BadRequest(new { error, message });

    private static IResult RequestConflict() =>
        Results.Conflict(new { error = "request_id_conflict", message = "This requestId was already used with different content." });

    private static IResult Forbidden() =>
        Results.Json(new { error = "account_required", message = "This action needs a named account." }, statusCode: StatusCodes.Status403Forbidden);
}
