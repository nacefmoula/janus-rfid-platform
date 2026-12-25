using System.Security.Claims;
using Janus.Api.Features.Network;
using Janus.Api.Infrastructure.Persistence;
using Janus.Api.Security;
using Janus.Domain.Accounts;
using Janus.Domain.Catalog;
using Janus.Domain.Holders;
using Janus.Domain.OnlineSales;
using Janus.Domain.Organizations;
using Janus.Domain.Subscriptions;
using Microsoft.EntityFrameworkCore;

namespace Janus.Api.Features.OnlineSales;

/// <summary>
/// Dossiers en ligne vus par un agent (ADR-018 et ADR-019) : il regarde la photo et le document, puis accorde, demande une correction
/// ou refuse. Chaque image ouverte laisse une trace.
/// </summary>
public static class ApplicationReviewEndpoints
{
    private const int MaxItems = 100;
    private const string Approve = "APPROVE";
    private const string Fix = "FIX";
    private const string Reject = "REJECT";

    /// <summary>Enregistre les routes.</summary>
    public static IEndpointRouteBuilder MapApplicationReviewEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/organizations/{organizationCode}/applications").RequireAuthorization(AccountPermissions.HoldersManage).RequireRateLimiting(JanusRateLimitPolicies.Admin);
        group.MapGet("/", ListAsync);
        group.MapGet("/{applicationId:long}", GetAsync);
        group.MapGet("/{applicationId:long}/files/{fileId:long}", FileAsync);
        group.MapPost("/{applicationId:long}/decision", DecideAsync);
        group.MapPost("/{applicationId:long}/payments/{paymentId:long}/refund", RefundAsync);
        return endpoints;
    }

    private static async Task<IResult> ListAsync(string organizationCode, string? status, bool? toRefund, long? beforeId, JanusDbContext db, CancellationToken cancellationToken)
    {
        if (status is not null && !ApplicationStatuses.All.Contains(status))
            return Results.BadRequest(new { error = "invalid_status", message = $"status must be one of: {string.Join(", ", ApplicationStatuses.All)}." });
        var (organization, error) = await ReferentialTransaction.FindOrganizationAsync(db, organizationCode, cancellationToken);
        if (organization is null)
            return error!;
        var query = db.SubscriptionApplications.AsNoTracking().Where(a => a.OrganizationId == organization.Id && (status == null ? a.Status != ApplicationStatuses.Draft : a.Status == status)
            && (toRefund != true || db.OnlinePayments.Any(p => p.ApplicationId == a.Id && p.Status == PaymentStatuses.ToRefund)));
        // Les demandes en attente se traitent dans l'ordre d'arrivée ; le reste se relit du plus récent au plus ancien.
        query = status == ApplicationStatuses.Submitted ? query.OrderBy(a => a.SubmittedAt) : query.Where(a => beforeId == null || a.Id < beforeId).OrderByDescending(a => a.Id);
        var rows = await query.Take(MaxItems)
            .Join(db.Holders, a => a.HolderId, h => h.Id, (a, h) => new { Application = a, h.LastName, h.FirstName })
            .Join(db.Products, x => x.Application.ProductId, p => p.Id, (x, p) => new { x.Application, x.LastName, x.FirstName, Product = p.Name })
            .Join(db.Profiles, x => x.Application.ProfileId, p => p.Id, (x, p) => new
            {
                x.Application, x.LastName, x.FirstName, x.Product, p.Nature,
                Profile = db.ProfileVersions.Where(v => v.ProfileId == p.Id).OrderByDescending(v => v.Version).Select(v => v.Name).First(),
                Verdict = db.ApplicationFiles.Where(f => f.ApplicationId == x.Application.Id && f.Kind == ApplicationFileKinds.Photo && f.Content != null).OrderByDescending(f => f.Id).Select(f => f.Verdict).FirstOrDefault()
            })
            .ToListAsync(cancellationToken);
        var waiting = await db.SubscriptionApplications.CountAsync(a => a.OrganizationId == organization.Id && a.Status == ApplicationStatuses.Submitted, cancellationToken);
        var refunds = await db.OnlinePayments.CountAsync(p => p.OrganizationId == organization.Id && p.Status == PaymentStatuses.ToRefund, cancellationToken);
        return Results.Ok(new
        {
            waiting,
            toRefund = refunds,
            items = rows.Select(r => new ApplicationListItem(r.Application.Id, r.Application.Status, r.LastName ?? "", r.FirstName ?? "", r.Profile, r.Nature, r.Product,
                r.Application.SubmittedAt, r.Application.CreatedAt, r.Application.DecidedBy, r.Verdict))
        });
    }

    private static async Task<IResult> GetAsync(string organizationCode, long applicationId, JanusDbContext db, TimeProvider timeProvider, ServiceDayClock clock, CancellationToken cancellationToken)
    {
        var (organization, error) = await ReferentialTransaction.FindOrganizationAsync(db, organizationCode, cancellationToken);
        if (organization is null)
            return error!;
        return await db.SubscriptionApplications.AsNoTracking().SingleOrDefaultAsync(a => a.Id == applicationId && a.OrganizationId == organization.Id, cancellationToken) is { } application
            ? Results.Ok(await ReviewAsync(db, application, timeProvider, clock, cancellationToken))
            : NotFound();
    }

    private static async Task<IResult> FileAsync(
        string organizationCode, long applicationId, long fileId, HttpContext http, ClaimsPrincipal user, JanusDbContext db, FileProtector protector, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        var (organization, error) = await ReferentialTransaction.FindOrganizationAsync(db, organizationCode, cancellationToken);
        if (organization is null)
            return error!;
        var file = await db.ApplicationFiles.AsNoTracking().SingleOrDefaultAsync(f => f.Id == fileId && f.ApplicationId == applicationId && f.OrganizationId == organization.Id && f.Content != null, cancellationToken);
        if (file is not null)
        {
            // La trace est écrite avant l'image : une image vue a toujours la sienne.
            var application = await db.SubscriptionApplications.AsNoTracking().SingleAsync(a => a.Id == applicationId, cancellationToken);
            ApplicationStore.Log(db, application, ApplicationEventTypes.FileViewed, ReferentialTransaction.ActorOf(user), timeProvider.GetUtcNow(), file.DocumentType ?? file.Kind);
            await db.SaveChangesAsync(cancellationToken);
        }
        return TravellerApplicationEndpoints.Image(http, protector, file);
    }

    private static async Task<IResult> DecideAsync(
        string organizationCode, long applicationId, ApplicationDecision? decision, ClaimsPrincipal user, JanusDbContext db, IConfiguration configuration,
        TimeProvider timeProvider, ServiceDayClock clock, CancellationToken cancellationToken)
    {
        if (decision?.Action is not (Approve or Fix or Reject))
            return Results.BadRequest(new { error = "invalid_action", message = "action must be APPROVE, FIX or REJECT." });
        if (decision.Action != Approve && !ApplicationReasons.All.Contains(decision.Reason ?? ""))
            return Results.BadRequest(new { error = "invalid_reason", message = $"reason must be one of: {string.Join(", ", ApplicationReasons.All)}." });
        var (organization, error) = await ReferentialTransaction.FindOrganizationAsync(db, organizationCode, cancellationToken);
        if (organization is null)
            return error!;
        if (organization.Status == OrganizationStatus.Suspended)
            return Results.Conflict(new { error = "organization_suspended", message = "A suspended organization decides nothing." });
        var actor = ReferentialTransaction.ActorOf(user);

        return await OnlineTransaction.RunAsync(db, configuration, async () =>
        {
            var application = await ApplicationStore.LockAsync(db, applicationId, cancellationToken);
            if (application is null || application.OrganizationId != organization.Id)
                return NotFound();
            // Un accord se retire tant que rien n'est payé : un faux document découvert après coup.
            if (application.Status != ApplicationStatuses.Submitted && !(decision.Action == Reject && application.Status == ApplicationStatuses.Approved))
                return Results.Conflict(new { error = "application_not_waiting", message = "This application does not wait for a decision." });
            var now = timeProvider.GetUtcNow();
            switch (decision.Action)
            {
                case Fix:
                    application.Status = ApplicationStatuses.ToFix;
                    (application.DecisionReason, application.DecidedAt, application.DecidedBy) = (decision.Reason, now, actor);
                    ApplicationStore.Log(db, application, ApplicationEventTypes.FixRequested, actor, now, decision.Reason);
                    // Une photo à refaire ne doit pas repartir telle quelle.
                    if (decision.Reason == ApplicationReasons.PhotoUnusable)
                        await ApplicationStore.EraseFilesAsync(db, application.Id, now, cancellationToken, ApplicationFileKinds.Photo);
                    break;
                case Reject:
                    await ApplicationStore.CloseAsync(db, application, ApplicationStatuses.Rejected, ApplicationEventTypes.Rejected, actor, now, cancellationToken, decision.Reason);
                    break;
                default:
                    if (await ApproveAsync(db, application, decision, clock.ServiceDayOf(now), actor, now, cancellationToken) is { } refusal)
                        return refusal;
                    break;
            }
            await db.SaveChangesAsync(cancellationToken);
            return Results.Ok(await ReviewAsync(db, application, timeProvider, clock, cancellationToken));
        }, cancellationToken);
    }

    /// <summary>Note qu'un agent a rendu l'argent chez le prestataire. Janus ne rembourse pas lui-même : il garde qui l'a fait, et quand.</summary>
    private static async Task<IResult> RefundAsync(
        string organizationCode, long applicationId, long paymentId, ClaimsPrincipal user, JanusDbContext db, IConfiguration configuration, TimeProvider timeProvider, ServiceDayClock clock, CancellationToken cancellationToken)
    {
        var (organization, error) = await ReferentialTransaction.FindOrganizationAsync(db, organizationCode, cancellationToken);
        if (organization is null)
            return error!;
        return await OnlineTransaction.RunAsync(db, configuration, async () =>
        {
            var application = await ApplicationStore.LockAsync(db, applicationId, cancellationToken);
            if (application is null || application.OrganizationId != organization.Id)
                return NotFound();
            if (await db.OnlinePayments.SingleOrDefaultAsync(p => p.Id == paymentId && p.ApplicationId == applicationId, cancellationToken) is not { Status: PaymentStatuses.ToRefund } payment)
                return Results.Conflict(new { error = "payment_not_to_refund", message = "This payment is not waiting for a refund." });
            var (now, actor) = (timeProvider.GetUtcNow(), ReferentialTransaction.ActorOf(user));
            (payment.Status, payment.RefundedAt, payment.RefundedBy) = (PaymentStatuses.Refunded, now, actor);
            ApplicationStore.Log(db, application, ApplicationEventTypes.Refunded, actor, now);
            await db.SaveChangesAsync(cancellationToken);
            return Results.Ok(await ReviewAsync(db, application, timeProvider, clock, cancellationToken));
        }, cancellationToken);
    }

    private static async Task<IResult?> ApproveAsync(
        JanusDbContext db, SubscriptionApplication application, ApplicationDecision decision, DateOnly today, string actor, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (await OnlineCatalog.ReadAsync(db, application.OrganizationId, today, cancellationToken) is not { } catalog
            || catalog.Profiles.FirstOrDefault(p => p.Id == application.ProfileId) is not { } profile)
            return NotSold();
        if (profile.Nature != ProfileNatures.Civil)
        {
            // Même règle et même trace qu'au guichet : une référence, jamais une copie.
            var (valid, refusal) = HolderProofRules.Validate(profile.Nature, profile.EndOfYear, decision.DocumentReference, decision.Issuer, decision.ValidUntil, today);
            if (valid is null)
                return Results.BadRequest(new { error = refusal!.Code, message = refusal.Message });
            var proof = new HolderProof
            {
                OrganizationId = application.OrganizationId, HolderId = application.HolderId, RequestId = Guid.NewGuid(), ProfileId = profile.Id, DocumentReference = valid.DocumentReference,
                Issuer = valid.Issuer, VerifiedOn = valid.VerifiedOn, LastValidDay = valid.LastValidDay, CreatedBy = actor, CreatedAt = now
            };
            db.HolderProofs.Add(proof);
            await db.SaveChangesAsync(cancellationToken);
            db.HolderAuditLogs.Add(new HolderAuditLog
            {
                OrganizationId = application.OrganizationId, HolderId = application.HolderId, Action = HolderAuditActions.ProofAdded, ProofId = proof.Id, CreatedBy = actor, CreatedAt = now
            });
            application.ProofId = proof.Id;
        }
        return await ApplicationStore.ApproveAsync(db, application, catalog, today, actor, now, cancellationToken) ? null : NotSold();
    }

    private static async Task<ApplicationReview> ReviewAsync(JanusDbContext db, SubscriptionApplication application, TimeProvider timeProvider, ServiceDayClock clock, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var view = await ApplicationStore.ViewAsync(db, application, clock.ServiceDayOf(now), now, cancellationToken);
        var holder = await db.Holders.AsNoTracking().SingleAsync(h => h.Id == application.HolderId, cancellationToken);
        var same = holder.IsErased ? 0 : await db.Holders.CountAsync(h => h.OrganizationId == holder.OrganizationId && h.Id != holder.Id && h.BirthDate == holder.BirthDate
#pragma warning disable CA1304, CA1311, CA1862 // Comparaison faite par PostgreSQL : la culture de .NET n'y change rien.
            && h.LastName!.ToLower() == holder.LastName!.ToLower() && h.FirstName!.ToLower() == holder.FirstName!.ToLower(), cancellationToken);
#pragma warning restore CA1304, CA1311, CA1862
        var payments = await db.OnlinePayments.AsNoTracking().Where(p => p.ApplicationId == application.Id).OrderBy(p => p.Id)
            .Select(p => new PaymentView(p.Id, p.Status, p.AmountMillimes, p.Provider, p.ProviderPaymentId, p.Method, p.CreatedAt, p.SettledAt, p.RefundedAt, p.RefundedBy)).ToListAsync(cancellationToken);
        var events = await db.ApplicationEvents.AsNoTracking().Where(e => e.ApplicationId == application.Id).OrderBy(e => e.Id)
            .Select(e => new ApplicationEventView(e.Type, e.Detail, e.Actor, e.At)).ToListAsync(cancellationToken);
        return new ApplicationReview(view, holder.Id, holder.LastName ?? "", holder.FirstName ?? "", holder.BirthDate ?? default, same, view.ProfileNature == ProfileNatures.Free, payments, events);
    }

    private static IResult NotFound() => Results.NotFound(new { error = "application_not_found" });

    private static IResult NotSold() => Results.Conflict(new { error = "not_sold", message = "This subscription is no longer sold at this fare, or the fare ends before its first day." });
}
