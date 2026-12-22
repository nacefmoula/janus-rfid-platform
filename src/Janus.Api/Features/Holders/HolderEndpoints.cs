using System.Security.Claims;
using Janus.Api.Common;
using Janus.Api.Configuration;
using Janus.Api.Features.Network;
using Janus.Api.Infrastructure.Persistence;
using Janus.Api.Security;
using Janus.Domain.Accounts;
using Janus.Domain.Catalog;
using Janus.Domain.Holders;
using Janus.Domain.Network;
using Janus.Domain.Organizations;
using Janus.Domain.Subscriptions;
using Microsoft.EntityFrameworkCore;

namespace Janus.Api.Features.Holders;

/// <summary>
/// Porteurs et justificatifs (lot 7.1c, ADR-010 §2.5). Administrateur uniquement. Données personnelles minimales (D2) ;
/// un justificatif est une référence, jamais une copie (D3) ; motifs en codes fermés (D4) ; effacement irréversible (D5) ;
/// créations idempotentes par <c>requestId</c> (D6). Toute modification d'un porteur verrouille sa ligne
/// (<c>SELECT ... FOR UPDATE</c>) : rectification, ajout de justificatif, retrait et effacement sont sérialisés par porteur.
/// Aucune valeur personnelle n'est écrite dans les journaux applicatifs ni reprise dans un message d'erreur.
/// Lot 7.2c : effacement refusé tant qu'une carte liée a un contrat en cours (G9), dernière journée de conservation dans la
/// fiche et aperçu de la purge (identifiants seulement) ; la purge elle-même est faite par <see cref="HolderRetentionService"/>.
/// </summary>
public static class HolderEndpoints
{
    private const string Base = "/api/organizations/{organizationCode}/holders";

    /// <summary>Enregistre les routes de la fonctionnalité.</summary>
    public static IEndpointRouteBuilder MapHolderEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost(Base, CreateAsync).RequireAuthorization(AccountPermissions.HoldersManage).RequireRateLimiting(JanusRateLimitPolicies.Admin);
        endpoints.MapPost(Base + "/search", SearchAsync).RequireAuthorization(AccountPermissions.HoldersManage).RequireRateLimiting(JanusRateLimitPolicies.Admin);
        endpoints.MapGet(Base + "/{holderId:long}", GetAsync).RequireAuthorization(AccountPermissions.HoldersManage).RequireRateLimiting(JanusRateLimitPolicies.Admin);
        endpoints.MapPut(Base + "/{holderId:long}/identity", RectifyAsync).RequireAuthorization(AccountPermissions.HoldersManage).RequireRateLimiting(JanusRateLimitPolicies.Admin);
        endpoints.MapPost(Base + "/{holderId:long}/proofs", AddProofAsync).RequireAuthorization(AccountPermissions.HoldersManage).RequireRateLimiting(JanusRateLimitPolicies.Admin);
        endpoints.MapPost(Base + "/{holderId:long}/proofs/{proofId:long}/withdrawal", WithdrawProofAsync).RequireAuthorization(AccountPermissions.HoldersManage).RequireRateLimiting(JanusRateLimitPolicies.Admin);
        endpoints.MapPost(Base + "/{holderId:long}/erasure", EraseAsync).RequireAuthorization(AccountPermissions.HoldersErase).RequireRateLimiting(JanusRateLimitPolicies.Admin);
        endpoints.MapGet(Base + "/purge-preview", PurgePreviewAsync).RequireAuthorization(AccountPermissions.HoldersErase).RequireRateLimiting(JanusRateLimitPolicies.Admin);
        endpoints.MapGet(Base + "/{holderId:long}/audit", AuditAsync).RequireAuthorization(AccountPermissions.HoldersErase).RequireRateLimiting(JanusRateLimitPolicies.Admin);
        return endpoints;
    }

    // ------------------------------------------------------------------ écritures

    private static async Task<IResult> CreateAsync(
        string organizationCode,
        HolderCreateRequest request,
        ClaimsPrincipal user,
        JanusDbContext db,
        IConfiguration configuration,
        TimeProvider timeProvider,
        ServiceDayClock clock,
        HolderRetentionSettings retention,
        CancellationToken cancellationToken)
    {
        if (request.RequestId is not { } requestId || requestId == Guid.Empty)
            return InvalidRequestId();
        var now = timeProvider.GetUtcNow();
        var (identity, refusal) = HolderIdentityRules.Validate(request.LastName, request.FirstName, request.BirthDate, clock.ServiceDayOf(now));
        if (refusal is not null)
            return Refused(refusal);
        var actor = ReferentialTransaction.ActorOf(user);

        return await ReferentialTransaction.RunAsync(db, configuration, organizationCode, async organization =>
        {
            var existing = await db.Holders.AsNoTracking()
                .SingleOrDefaultAsync(h => h.OrganizationId == organization.Id && h.RequestId == requestId, cancellationToken);
            if (existing is not null)
            {
                if (existing.IsErased)
                    return HolderErased();
                return HolderIdentityRules.ChangedFields(existing, identity!).Count == 0
                    ? Results.Ok(await ToDtoAsync(db, organization, existing, clock.ServiceDayOf(now), retention, clock, cancellationToken))
                    : RequestIdConflict();
            }

            var holder = new Holder
            {
                OrganizationId = organization.Id,
                RequestId = requestId,
                LastName = identity!.LastName,
                FirstName = identity.FirstName,
                BirthDate = identity.BirthDate,
                IdentityRevision = 1,
                CreatedBy = actor,
                CreatedAt = now
            };
            db.Holders.Add(holder);
            await db.SaveChangesAsync(cancellationToken);
            AddAudit(db, holder, HolderAuditActions.Created, null, null, null, actor, now);
            await db.SaveChangesAsync(cancellationToken);
            return Results.Created($"/api/organizations/{organization.Code}/holders/{holder.Id}",
                await ToDtoAsync(db, organization, holder, clock.ServiceDayOf(now), retention, clock, cancellationToken));
        }, cancellationToken, uniqueViolation: RequestInProgress, serializeOrganization: false);
    }

    private static async Task<IResult> RectifyAsync(
        string organizationCode,
        long holderId,
        HolderIdentityRequest request,
        ClaimsPrincipal user,
        JanusDbContext db,
        IConfiguration configuration,
        TimeProvider timeProvider,
        ServiceDayClock clock,
        HolderRetentionSettings retention,
        CancellationToken cancellationToken)
    {
        if (request.ExpectedRevision is not { } expectedRevision || expectedRevision < 1)
            return Results.BadRequest(new { error = "invalid_expected_revision", message = "expectedRevision (the revision read by the client, from 1) is required." });
        var reasonCode = HolderReasonCodes.Normalize(request.ReasonCode);
        if (reasonCode is null)
            return InvalidReasonCode();
        var now = timeProvider.GetUtcNow();
        var today = clock.ServiceDayOf(now);
        var (identity, refusal) = HolderIdentityRules.Validate(request.LastName, request.FirstName, request.BirthDate, today);
        if (refusal is not null)
            return Refused(refusal);
        var actor = ReferentialTransaction.ActorOf(user);

        return await ReferentialTransaction.RunAsync(db, configuration, organizationCode, async organization =>
        {
            var holder = await HolderRetentionStore.LockAsync(db, organization.Id, holderId, cancellationToken);
            if (holder is null)
                return HolderNotFound();
            if (holder.IsErased)
                return HolderErased();
            if (holder.IdentityRevision != expectedRevision)
                return Results.Conflict(new { error = "stale_holder", message = "The holder changed since expectedRevision: read it again.", currentRevision = holder.IdentityRevision });

            var changed = HolderIdentityRules.ChangedFields(holder, identity!);
            if (changed.Count == 0)
                return Results.BadRequest(new { error = "no_change", message = "The identity is unchanged." });

            holder.LastName = identity!.LastName;
            holder.FirstName = identity.FirstName;
            holder.BirthDate = identity.BirthDate;
            holder.IdentityRevision++;
            AddAudit(db, holder, HolderAuditActions.Rectified, reasonCode, string.Join(',', changed), null, actor, now);
            await db.SaveChangesAsync(cancellationToken);
            return Results.Ok(await ToDtoAsync(db, organization, holder, today, retention, clock, cancellationToken));
        }, cancellationToken, serializeOrganization: false);
    }

    private static async Task<IResult> AddProofAsync(
        string organizationCode,
        long holderId,
        HolderProofRequest request,
        ClaimsPrincipal user,
        JanusDbContext db,
        IConfiguration configuration,
        TimeProvider timeProvider,
        ServiceDayClock clock,
        CancellationToken cancellationToken)
    {
        if (request.RequestId is not { } requestId || requestId == Guid.Empty)
            return InvalidRequestId();
        var profileCode = NetworkCodes.Normalize(request.ProfileCode);
        if (!NetworkCodes.IsValid(profileCode))
            return Results.BadRequest(new { error = "invalid_profile_code", message = "profileCode is required (1 to 16 characters: A-Z, 0-9 and '-')." });
        var now = timeProvider.GetUtcNow();
        var today = clock.ServiceDayOf(now);
        var actor = ReferentialTransaction.ActorOf(user);

        return await ReferentialTransaction.RunAsync(db, configuration, organizationCode, async organization =>
        {
            var holder = await HolderRetentionStore.LockAsync(db, organization.Id, holderId, cancellationToken);
            if (holder is null)
                return HolderNotFound();
            if (holder.IsErased)
                return HolderErased();

            var profile = await db.Profiles.AsNoTracking()
                .SingleOrDefaultAsync(p => p.OrganizationId == organization.Id && p.Code == profileCode, cancellationToken);
            if (profile is null)
                return Results.BadRequest(new { error = "profile_not_found", message = "Unknown profile code." });

            var existing = await db.HolderProofs.AsNoTracking()
                .SingleOrDefaultAsync(p => p.OrganizationId == organization.Id && p.RequestId == requestId, cancellationToken);
            if (existing is not null)
                return IsSameProof(existing, holder, profile, request)
                    ? Results.Ok(await ProofDtoAsync(db, existing, today, cancellationToken))
                    : RequestIdConflict();

            var versions = await db.ProfileVersions.AsNoTracking().Where(v => v.ProfileId == profile.Id).ToListAsync(cancellationToken);
            var inEffect = VersionSchedule.InEffect(versions, today);
            if (inEffect is null || inEffect.Status != ProfileStatuses.Active)
                return Results.BadRequest(new { error = "profile_inactive", message = "The profile is not active today." });
            EndOfYear? endOfYear = inEffect.EndOfYearMonth is { } month && inEffect.EndOfYearDay is { } day ? new EndOfYear(month, day) : null;

            var (valid, refusal) = HolderProofRules.Validate(profile.Nature, endOfYear, request.DocumentReference, request.Issuer, request.ValidUntil, today);
            if (refusal is not null)
                return Refused(refusal);

            var proof = new HolderProof
            {
                OrganizationId = organization.Id,
                HolderId = holder.Id,
                RequestId = requestId,
                ProfileId = profile.Id,
                DocumentReference = valid!.DocumentReference,
                Issuer = valid.Issuer,
                VerifiedOn = valid.VerifiedOn,
                LastValidDay = valid.LastValidDay,
                CreatedBy = actor,
                CreatedAt = now
            };
            db.HolderProofs.Add(proof);
            await db.SaveChangesAsync(cancellationToken);
            AddAudit(db, holder, HolderAuditActions.ProofAdded, null, null, proof.Id, actor, now);
            await db.SaveChangesAsync(cancellationToken);
            return Results.Created($"/api/organizations/{organization.Code}/holders/{holder.Id}", await ProofDtoAsync(db, proof, today, cancellationToken));
        }, cancellationToken, uniqueViolation: RequestInProgress, serializeOrganization: false);
    }

    private static async Task<IResult> WithdrawProofAsync(
        string organizationCode,
        long holderId,
        long proofId,
        HolderReasonRequest request,
        ClaimsPrincipal user,
        JanusDbContext db,
        IConfiguration configuration,
        TimeProvider timeProvider,
        ServiceDayClock clock,
        CancellationToken cancellationToken)
    {
        var reasonCode = HolderReasonCodes.Normalize(request.ReasonCode);
        if (reasonCode is null)
            return InvalidReasonCode();
        var now = timeProvider.GetUtcNow();
        var today = clock.ServiceDayOf(now);
        var actor = ReferentialTransaction.ActorOf(user);

        return await ReferentialTransaction.RunAsync(db, configuration, organizationCode, async organization =>
        {
            var holder = await HolderRetentionStore.LockAsync(db, organization.Id, holderId, cancellationToken);
            if (holder is null)
                return HolderNotFound();
            if (holder.IsErased)
                return HolderErased();
            var proof = await db.HolderProofs.AsNoTracking()
                .SingleOrDefaultAsync(p => p.Id == proofId && p.HolderId == holder.Id && p.OrganizationId == organization.Id, cancellationToken);
            if (proof is null)
                return Results.NotFound(new { error = "proof_not_found" });
            if (await db.HolderProofWithdrawals.AnyAsync(w => w.ProofId == proof.Id, cancellationToken))
                return AlreadyWithdrawn();

            db.HolderProofWithdrawals.Add(new HolderProofWithdrawal
            {
                OrganizationId = organization.Id,
                ProofId = proof.Id,
                WithdrawnOn = today,
                ReasonCode = reasonCode,
                CreatedBy = actor,
                CreatedAt = now
            });
            AddAudit(db, holder, HolderAuditActions.ProofWithdrawn, reasonCode, null, proof.Id, actor, now);
            await db.SaveChangesAsync(cancellationToken);
            return Results.Created($"/api/organizations/{organization.Code}/holders/{holder.Id}", await ProofDtoAsync(db, proof, today, cancellationToken));
        }, cancellationToken, uniqueViolation: constraint => constraint == "IX_HolderProofWithdrawals_ProofId" ? AlreadyWithdrawn() : null, serializeOrganization: false);
    }

    private static async Task<IResult> EraseAsync(
        string organizationCode,
        long holderId,
        HolderReasonRequest request,
        ClaimsPrincipal user,
        JanusDbContext db,
        IConfiguration configuration,
        TimeProvider timeProvider,
        ServiceDayClock clock,
        HolderRetentionSettings retention,
        CancellationToken cancellationToken)
    {
        var reasonCode = HolderReasonCodes.Normalize(request.ReasonCode);
        if (reasonCode is null)
            return InvalidReasonCode();
        var now = timeProvider.GetUtcNow();
        var today = clock.ServiceDayOf(now);
        var actor = ReferentialTransaction.ActorOf(user);

        return await ReferentialTransaction.RunAsync(db, configuration, organizationCode, async organization =>
        {
            var holder = await HolderRetentionStore.LockAsync(db, organization.Id, holderId, cancellationToken);
            if (holder is null)
                return HolderNotFound();
            if (holder.IsErased)
                return HolderErased();

            // G9 (lot 7.2c, P5) : refusé tant qu'une carte liée non déclarée a un contrat en cours, quel que soit le motif.
            // Calculé sous le verrou du porteur : une vente en cours qui le cite (ou cite une carte liée) est attendue.
            var state = await HolderRetentionStore.LoadAsync(db, holder, clock, today, cancellationToken);
            if (state.Running.Count > 0)
                return Results.Conflict(new
                {
                    error = "holder_has_running_contracts",
                    message = "A card linked to this holder has a running contract: erasure is possible after its last day. Rectify the identity if it is wrong.",
                    runningContracts = state.Running.Count,
                    lastServiceDay = state.Running.LastServiceDay
                });

            await HolderRetentionStore.EraseAsync(db, holder, reasonCode, actor, now, cancellationToken);
            return Results.Ok(await ToDtoAsync(db, organization, holder, today, retention, clock, cancellationToken));
        }, cancellationToken, serializeOrganization: false);
    }

    // ------------------------------------------------------------------ lectures

    /// <summary>
    /// Recherche par préfixe du nom (et date de naissance) : en POST, le nom voyage dans le corps et jamais dans l'URL, que
    /// les journaux d'accès (API, proxy) enregistrent. Seules <c>page</c> et <c>pageSize</c> restent dans la chaîne de requête.
    /// </summary>
    private static async Task<IResult> SearchAsync(
        string organizationCode,
        HolderSearchRequest request,
        HttpContext http,
        JanusDbContext db,
        CancellationToken cancellationToken)
    {
        var prefix = HolderIdentityRules.NormalizeSearchPrefix(request.LastName);
        if (prefix is null)
            return Results.BadRequest(new { error = "invalid_search", message = $"lastName is required: at least {HolderIdentityRules.MinSearchPrefixLength} characters of a name." });
        DateOnly? birth = null;
        if (request.BirthDate is not null)
        {
            if (!ReferentialTransaction.TryParseDay(request.BirthDate, out var parsed))
                return Results.BadRequest(new { error = "invalid_birth_date", message = "birthDate must be yyyy-MM-dd." });
            birth = parsed;
        }
        var (organization, error) = await ReferentialTransaction.FindOrganizationAsync(db, organizationCode, cancellationToken);
        if (organization is null)
            return error!;

        var paging = PageRequest.FromQuery(http.Request.Query);
        // Expression traduite en SQL (lower("LastName") LIKE 'préfixe%', index IX_Holders_OrganizationId_LastNameLower) :
        // la culture .NET ne s'applique pas, et le préfixe ne contient aucun joker (règles d'un nom).
#pragma warning disable CA1304, CA1311, CA1862
        var query = db.Holders.AsNoTracking()
            .Where(h => h.OrganizationId == organization.Id && h.ErasedAt == null && h.LastName!.ToLower().StartsWith(prefix));
#pragma warning restore CA1304, CA1311, CA1862
        if (birth is { } day)
            query = query.Where(h => h.BirthDate == day);
        var total = await query.CountAsync(cancellationToken);
        var items = await query
            .OrderBy(h => h.LastName).ThenBy(h => h.FirstName).ThenBy(h => h.Id)
            .Skip(paging.Offset).Take(paging.PageSize)
            .Select(h => new HolderSummaryDto(h.Id, h.LastName!, h.FirstName!, h.BirthDate!.Value, h.IdentityRevision))
            .ToListAsync(cancellationToken);
        return Results.Ok(paging.ToResult(items, total));
    }

    private static async Task<IResult> GetAsync(
        string organizationCode,
        long holderId,
        JanusDbContext db,
        TimeProvider timeProvider,
        ServiceDayClock clock,
        HolderRetentionSettings retention,
        CancellationToken cancellationToken)
    {
        var (organization, error) = await ReferentialTransaction.FindOrganizationAsync(db, organizationCode, cancellationToken);
        if (organization is null)
            return error!;
        var holder = await db.Holders.AsNoTracking().SingleOrDefaultAsync(h => h.Id == holderId && h.OrganizationId == organization.Id, cancellationToken);
        return holder is null
            ? HolderNotFound()
            : Results.Ok(await ToDtoAsync(db, organization, holder, clock.ServiceDayOf(timeProvider.GetUtcNow()), retention, clock, cancellationToken));
    }

    private static async Task<IResult> AuditAsync(
        string organizationCode,
        long holderId,
        HttpContext http,
        JanusDbContext db,
        CancellationToken cancellationToken)
    {
        var (organization, error) = await ReferentialTransaction.FindOrganizationAsync(db, organizationCode, cancellationToken);
        if (organization is null)
            return error!;
        if (!await db.Holders.AnyAsync(h => h.Id == holderId && h.OrganizationId == organization.Id, cancellationToken))
            return HolderNotFound();

        var paging = PageRequest.FromQuery(http.Request.Query);
        var query = db.HolderAuditLogs.AsNoTracking().Where(a => a.HolderId == holderId && a.OrganizationId == organization.Id);
        var total = await query.CountAsync(cancellationToken);
        var rows = await query.OrderByDescending(a => a.Id).Skip(paging.Offset).Take(paging.PageSize).ToListAsync(cancellationToken);
        var items = rows.Select(a => new HolderAuditDto(a.Id, a.Action, a.ReasonCode,
            a.ChangedFields is null ? [] : a.ChangedFields.Split(','), a.ProofId, a.CreatedBy, a.CreatedAt)).ToList();
        return Results.Ok(paging.ToResult(items, total));
    }

    /// <summary>
    /// Aperçu de la purge (lot 7.2c, P8) : nombre de porteurs dus et identifiants que le prochain passage purgerait. Des
    /// identifiants seulement, jamais de noms : « voir avant de purger ».
    /// </summary>
    private static async Task<IResult> PurgePreviewAsync(
        string organizationCode,
        JanusDbContext db,
        HolderRetentionService retention,
        CancellationToken cancellationToken)
    {
        var (organization, error) = await ReferentialTransaction.FindOrganizationAsync(db, organizationCode, cancellationToken);
        if (organization is null)
            return error!;
        return Results.Ok(await retention.PreviewAsync(db, organization.Id, organization.Code, cancellationToken));
    }

    // ------------------------------------------------------------------ outils

    private static bool IsSameProof(HolderProof existing, Holder holder, Profile profile, HolderProofRequest request)
    {
        if (existing.HolderId != holder.Id || existing.ProfileId != profile.Id)
            return false;
        if (existing.DocumentReference != HolderProofRules.NormalizeReference(request.DocumentReference))
            return false;
        var (issuer, issuerValid) = HolderProofRules.NormalizeIssuer(request.Issuer);
        if (!issuerValid || existing.Issuer != issuer)
            return false;
        return profile.Nature == ProfileNatures.Free ? request.ValidUntil == existing.LastValidDay : request.ValidUntil is null;
    }

    private static void AddAudit(JanusDbContext db, Holder holder, string action, string? reasonCode, string? changedFields, long? proofId, string actor, DateTimeOffset now) =>
        db.HolderAuditLogs.Add(new HolderAuditLog
        {
            OrganizationId = holder.OrganizationId,
            HolderId = holder.Id,
            Action = action,
            ReasonCode = reasonCode,
            ChangedFields = changedFields,
            ProofId = proofId,
            CreatedBy = actor,
            CreatedAt = now
        });

    private static async Task<HolderDto> ToDtoAsync(
        JanusDbContext db, Organization organization, Holder holder, DateOnly today, HolderRetentionSettings retention, ServiceDayClock clock, CancellationToken cancellationToken)
    {
        var proofs = await ProofDtosAsync(db, db.HolderProofs.AsNoTracking().Where(p => p.HolderId == holder.Id && p.OrganizationId == organization.Id), today, cancellationToken);
        // Lot 7.2c (P8) : dernière journée de conservation, pour informer le porteur ; aucune pour un porteur effacé.
        DateOnly? retentionEndsOn = holder.IsErased ? null
            : HolderRetention.RetentionEndsOn((await HolderRetentionStore.LoadAsync(db, holder, clock, today, cancellationToken)).EndOfPurpose, retention.RetentionDays);
        return new HolderDto(holder.Id, organization.Code, holder.IsErased, holder.LastName, holder.FirstName, holder.BirthDate,
            holder.IdentityRevision, holder.CreatedBy, holder.CreatedAt, holder.ErasedAt, retentionEndsOn, proofs);
    }

    private static async Task<HolderProofDto> ProofDtoAsync(JanusDbContext db, HolderProof proof, DateOnly today, CancellationToken cancellationToken) =>
        (await ProofDtosAsync(db, db.HolderProofs.AsNoTracking().Where(p => p.Id == proof.Id), today, cancellationToken)).Single();

    private static async Task<IReadOnlyList<HolderProofDto>> ProofDtosAsync(JanusDbContext db, IQueryable<HolderProof> proofs, DateOnly today, CancellationToken cancellationToken)
    {
        var rows = await (
            from p in proofs
            join profile in db.Profiles.AsNoTracking() on new { Id = p.ProfileId, p.OrganizationId } equals new { profile.Id, profile.OrganizationId }
            join w in db.HolderProofWithdrawals.AsNoTracking() on p.Id equals w.ProofId into withdrawals
            from w in withdrawals.DefaultIfEmpty()
            orderby p.Id
            select new { Proof = p, profile.Code, profile.Nature, Withdrawal = w })
            .ToListAsync(cancellationToken);
        return rows.Select(r => new HolderProofDto(r.Proof.Id, r.Code, r.Nature, r.Proof.DocumentReference, r.Proof.Issuer, r.Proof.VerifiedOn,
                r.Proof.LastValidDay, HolderProofRules.StatusOn(r.Proof, r.Withdrawal, today), r.Withdrawal?.WithdrawnOn, r.Withdrawal?.ReasonCode,
                r.Proof.CreatedBy, r.Proof.CreatedAt))
            .ToList();
    }

    private static IResult Refused(HolderRefusal refusal) => Results.BadRequest(new { error = refusal.Code, message = refusal.Message });

    private static IResult InvalidRequestId() =>
        Results.BadRequest(new { error = "invalid_request_id", message = "requestId (a non-empty UUID chosen by the client) is required." });

    private static IResult InvalidReasonCode() =>
        Results.BadRequest(new { error = "invalid_reason_code", message = "reasonCode must be one of: " + string.Join(", ", HolderReasonCodes.All) + "." });

    private static IResult HolderNotFound() => Results.NotFound(new { error = "holder_not_found" });

    private static IResult HolderErased() =>
        Results.Conflict(new { error = "holder_erased", message = "This holder was erased: the identity cannot change and no proof can be added." });

    private static IResult RequestIdConflict() =>
        Results.Conflict(new { error = "request_id_conflict", message = "This requestId was already used with different content." });

    private static IResult AlreadyWithdrawn() =>
        Results.Conflict(new { error = "already_withdrawn", message = "This proof was already withdrawn." });

    private static IResult? RequestInProgress(string? constraint) =>
        constraint is "IX_Holders_OrganizationId_RequestId" or "IX_HolderProofs_OrganizationId_RequestId"
            ? Results.Conflict(new { error = "request_in_progress", message = "The same requestId is being processed: retry to read the result." })
            : null;
}
