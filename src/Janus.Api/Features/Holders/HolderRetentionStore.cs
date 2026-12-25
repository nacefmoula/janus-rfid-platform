using Janus.Api.Infrastructure.Persistence;
using Janus.Domain.Accounts;
using Janus.Domain.Holders;
using Janus.Domain.OnlineSales;
using Janus.Domain.Subscriptions;
using Microsoft.EntityFrameworkCore;

namespace Janus.Api.Features.Holders;

/// <summary>Faits de conservation d'un porteur, calculés par <see cref="HolderRetention"/>.</summary>
/// <param name="EndOfPurpose">Fin du but (P1).</param>
/// <param name="Running">Contrats en cours (P5, G9).</param>
public sealed record HolderRetentionState(DateOnly EndOfPurpose, HolderRunningContracts Running);

/// <summary>
/// Accès aux données de conservation des porteurs (lot 7.2c) : verrou du porteur, chargement des faits, effacement commun
/// à la route d'effacement et à la purge, et présélection SQL des porteurs dus. La décision reste à
/// <see cref="HolderRetention"/> : la présélection n'est qu'un filtre, chaque porteur est recalculé sous son verrou.
/// </summary>
internal static class HolderRetentionStore
{
    /// <summary>Champs effacés d'un porteur sans justificatif.</summary>
    private const string IdentityFields = "lastName,firstName,birthDate";
    /// <summary>Champs effacés d'un porteur avec justificatifs.</summary>
    private const string IdentityAndProofFields = "lastName,firstName,birthDate,documentReference,issuer";

    /// <summary>
    /// Lit et verrouille la ligne du porteur (<c>FOR UPDATE</c>), sans composer la requête. Ce mode est en conflit avec le
    /// <c>FOR KEY SHARE</c> d'une vente en cours qui cite le porteur (clé étrangère <c>FK_Sales_Holders_HolderId_OrganizationId</c>
    /// et verrou explicite de la réception) : un effacement ou une purge attend la fin de la vente, puis la voit.
    /// </summary>
    public static async Task<Holder?> LockAsync(JanusDbContext db, int organizationId, long holderId, CancellationToken cancellationToken) =>
        (await db.Holders
            .FromSqlInterpolated($"SELECT * FROM \"Holders\" WHERE \"Id\" = {holderId} AND \"OrganizationId\" = {organizationId} FOR UPDATE")
            .ToListAsync(cancellationToken))
        .SingleOrDefault();

    /// <summary>Charge les faits du porteur et calcule sa fin du but et ses contrats en cours la journée <paramref name="today"/>.</summary>
    public static async Task<HolderRetentionState> LoadAsync(JanusDbContext db, Holder holder, ServiceDayClock clock, DateOnly today, CancellationToken cancellationToken)
    {
        var organizationId = holder.OrganizationId;
        var cardIds = await db.CardHolders.AsNoTracking()
            .Where(l => l.HolderId == holder.Id && l.OrganizationId == organizationId)
            .Select(l => l.CardId)
            .ToListAsync(cancellationToken);
        var declared = cardIds.Count == 0 ? []
            : await db.CardLossDeclarations.AsNoTracking().Where(d => cardIds.Contains(d.CardId)).Select(d => d.CardId).ToListAsync(cancellationToken);
        var sales = await db.Sales.AsNoTracking()
            .Where(s => s.OrganizationId == organizationId && (s.HolderId == holder.Id || (s.CardId != null && cardIds.Contains(s.CardId.Value))))
            .Select(s => new { s.CardId, s.ServiceDay, s.ContractIndex, s.LastServiceDay, s.ProfileLastServiceDay })
            .ToListAsync(cancellationToken);
        var proofs = await (
                from p in db.HolderProofs.AsNoTracking()
                where p.HolderId == holder.Id && p.OrganizationId == organizationId
                join w in db.HolderProofWithdrawals.AsNoTracking() on p.Id equals w.ProofId into withdrawals
                from w in withdrawals.DefaultIfEmpty()
                select new HolderProofRetentionFact(p.LastValidDay, w == null ? null : w.WithdrawnOn))
            .ToListAsync(cancellationToken);

        // Vente en ligne (ADR-018) : un dossier vaut sa date, un titre numérique vaut un contrat.
        var passes = await db.DigitalPasses.AsNoTracking().Where(p => p.HolderId == holder.Id && p.OrganizationId == organizationId)
            .Select(p => new { p.SoldOn, p.LastServiceDay, Blocked = p.BlockedAt != null }).ToListAsync(cancellationToken);
        var applications = await db.SubscriptionApplications.AsNoTracking().Where(a => a.HolderId == holder.Id && a.OrganizationId == organizationId)
            .Select(a => a.CreatedAt).ToListAsync(cancellationToken);

        var endOfPurpose = HolderRetention.EndOfPurpose(
            clock.ServiceDayOf(holder.CreatedAt),
            [
                .. sales.Select(s => new HolderSaleFact(s.ServiceDay, s.LastServiceDay, s.ProfileLastServiceDay)),
                .. passes.Select(p => new HolderSaleFact(p.SoldOn, p.LastServiceDay, null)),
                .. applications.Select(at => new HolderSaleFact(clock.ServiceDayOf(at), null, null))
            ],
            proofs);
        // Contrats des cartes liées seulement : une vente qui cite le porteur sur une carte d'un autre porteur ne lui donne pas de contrat.
        var contracts = sales
            .Where(s => s.CardId is { } cardId && cardIds.Contains(cardId) && s.ContractIndex is not null && s.LastServiceDay is not null)
            .Select(s => new HolderContractFact(declared.Contains(s.CardId!.Value), s.LastServiceDay!.Value))
            .Concat(passes.Select(p => new HolderContractFact(p.Blocked, p.LastServiceDay)));
        return new HolderRetentionState(endOfPurpose, HolderRetention.RunningContracts(contracts, today));
    }

    /// <summary>
    /// Efface le porteur verrouillé (D5) : identité, puis référence et émetteur de chaque justificatif, et une ligne d'audit
    /// sans valeur. Commun à l'effacement manuel et à la purge (acteur <see cref="HolderRetention.SystemActor"/>, motif
    /// <see cref="HolderReasonCodes.PurposeEnded"/>). Le lien carte-porteur et les ventes ne changent pas (P4).
    /// </summary>
    public static async Task EraseAsync(JanusDbContext db, Holder holder, string reasonCode, string actor, DateTimeOffset now, CancellationToken cancellationToken)
    {
        // Le porteur d'abord : le trigger des justificatifs n'accepte leur effacement que pour un porteur effacé.
        holder.LastName = null;
        holder.FirstName = null;
        holder.BirthDate = null;
        holder.ErasedAt = now;
        holder.ErasedBy = actor;
        holder.IdentityRevision++;
        await db.SaveChangesAsync(cancellationToken);

        var proofs = await db.HolderProofs.Where(p => p.HolderId == holder.Id && p.OrganizationId == holder.OrganizationId).ToListAsync(cancellationToken);
        foreach (var proof in proofs)
        {
            proof.DocumentReference = null;
            proof.Issuer = null;
        }
        // Ses dossiers en ligne se ferment, sans image ni nom de tuteur ; ses titres ne se présentent plus.
        await db.ApplicationFiles.Where(f => f.Content != null && db.SubscriptionApplications.Any(a => a.Id == f.ApplicationId && a.HolderId == holder.Id))
            .ExecuteUpdateAsync(f => f.SetProperty(x => x.Content, (byte[]?)null).SetProperty(x => x.ErasedAt, now), cancellationToken);
        await db.SubscriptionApplications.Where(a => a.HolderId == holder.Id && a.GuardianName != null)
            .ExecuteUpdateAsync(a => a.SetProperty(x => x.GuardianName, (string?)null), cancellationToken);
        await db.SubscriptionApplications.Where(a => a.HolderId == holder.Id && ApplicationStatuses.Open.Contains(a.Status))
            .ExecuteUpdateAsync(a => a.SetProperty(x => x.Status, ApplicationStatuses.Cancelled), cancellationToken);
        await db.PassCredentials.Where(c => c.RevokedAt == null && db.DigitalPasses.Any(p => p.Id == c.PassId && p.HolderId == holder.Id))
            .ExecuteUpdateAsync(c => c.SetProperty(x => x.RevokedAt, now), cancellationToken);
        // Son accès voyageur se ferme avec son dossier : le compte reste, désactivé, sans session ouverte.
        await db.Accounts.Where(a => a.HolderId == holder.Id && a.Status == AccountStatus.Active)
            .ExecuteUpdateAsync(a => a.SetProperty(x => x.Status, AccountStatus.Disabled), cancellationToken);
        await db.AccountSessions.Where(s => s.RevokedAt == null && db.Accounts.Any(a => a.Id == s.AccountId && a.HolderId == holder.Id))
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.RevokedAt, now).SetProperty(x => x.EndReason, SessionEndReasons.AccountDisabled), cancellationToken);
        db.HolderAuditLogs.Add(new HolderAuditLog
        {
            OrganizationId = holder.OrganizationId,
            HolderId = holder.Id,
            Action = HolderAuditActions.Erased,
            ReasonCode = reasonCode,
            ChangedFields = proofs.Count == 0 ? IdentityFields : IdentityAndProofFields,
            CreatedBy = actor,
            CreatedAt = now
        });
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// Présélection SQL des porteurs non effacés dont la fin du but est strictement avant <paramref name="cutoff"/>
    /// (<see cref="HolderRetention.PurgeCutoff"/>) : mêmes sources que <see cref="HolderRetention.EndOfPurpose"/>
    /// (création, ventes du porteur ou de ses cartes, contrats, fins de profil, justificatifs et retraits), sans la fin de
    /// vie des cartes. <c>GREATEST</c> et <c>LEAST</c> ignorent les valeurs nulles. Une organisation nulle couvre toutes
    /// les organisations (tâche) ; la création est comparée au début de la journée limite, ce qui équivaut à « journée de
    /// création avant la limite ».
    /// </summary>
    public static IQueryable<long> DueCandidates(JanusDbContext db, int? organizationId, DateOnly cutoff, DateTimeOffset cutoffStart) =>
        db.Database.SqlQuery<long>($"""
            SELECT h."Id" AS "Value"
            FROM "Holders" h
            WHERE h."ErasedAt" IS NULL
              AND ({organizationId}::integer IS NULL OR h."OrganizationId" = {organizationId}::integer)
              AND h."CreatedAt" < {cutoffStart}
              AND NOT EXISTS (
                  SELECT 1 FROM "HolderProofs" p
                  LEFT JOIN "HolderProofWithdrawals" w ON w."ProofId" = p."Id"
                  WHERE p."HolderId" = h."Id" AND p."OrganizationId" = h."OrganizationId"
                    AND LEAST(p."LastValidDay", w."WithdrawnOn") >= {cutoff})
              AND NOT EXISTS (
                  SELECT 1 FROM "Sales" s
                  WHERE s."OrganizationId" = h."OrganizationId"
                    AND (s."HolderId" = h."Id"
                         OR s."CardId" IN (SELECT l."CardId" FROM "CardHolders" l WHERE l."HolderId" = h."Id" AND l."OrganizationId" = h."OrganizationId"))
                    AND GREATEST(s."ServiceDay", s."LastServiceDay", s."ProfileLastServiceDay") >= {cutoff})
              AND NOT EXISTS (
                  SELECT 1 FROM "DigitalPasses" d
                  WHERE d."HolderId" = h."Id" AND d."OrganizationId" = h."OrganizationId" AND GREATEST(d."SoldOn", d."LastServiceDay") >= {cutoff})
              AND NOT EXISTS (
                  SELECT 1 FROM "SubscriptionApplications" a
                  WHERE a."HolderId" = h."Id" AND a."OrganizationId" = h."OrganizationId" AND a."CreatedAt" >= {cutoffStart})
            """);
}
