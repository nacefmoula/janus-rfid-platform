using Janus.Api.Features.Network;
using Janus.Api.Infrastructure.Persistence;
using Janus.Domain.Catalog;
using Janus.Domain.Holders;
using Janus.Domain.OnlineSales;
using Janus.Domain.Passes;
using Janus.Domain.Sales;
using Janus.Domain.Subscriptions;
using Microsoft.EntityFrameworkCore;

namespace Janus.Api.Features.OnlineSales;

/// <summary>Lectures et écritures communes aux routes des dossiers. L'appelant tient la transaction et le verrou du dossier.</summary>
internal static class ApplicationStore
{
    /// <summary>Dossier verrouillé jusqu'à la fin de la transaction ; null s'il n'existe pas.</summary>
    public static async Task<SubscriptionApplication?> LockAsync(JanusDbContext db, long applicationId, CancellationToken cancellationToken) =>
        (await db.SubscriptionApplications.FromSqlInterpolated($"SELECT * FROM \"SubscriptionApplications\" WHERE \"Id\" = {applicationId} FOR UPDATE").ToListAsync(cancellationToken)).SingleOrDefault();

    /// <summary>Écrit une ligne du journal.</summary>
    public static void Log(JanusDbContext db, SubscriptionApplication application, string type, string actor, DateTimeOffset now, string? detail = null) =>
        db.ApplicationEvents.Add(new ApplicationEvent
        {
            OrganizationId = application.OrganizationId, ApplicationId = application.Id, Type = type, Detail = detail, Actor = actor, At = now
        });

    /// <summary>Efface des images : la colonne est vidée, la ligne reste.</summary>
    public static Task EraseFilesAsync(JanusDbContext db, long applicationId, DateTimeOffset now, CancellationToken cancellationToken, string? kind = null, long? exceptId = null) =>
        db.ApplicationFiles.Where(f => f.ApplicationId == applicationId && f.Content != null && (kind == null || f.Kind == kind) && f.Id != (exceptId ?? 0))
            .ExecuteUpdateAsync(f => f.SetProperty(x => x.Content, (byte[]?)null).SetProperty(x => x.ErasedAt, now), cancellationToken);

    /// <summary>Photo gardée du dossier, sans son contenu ; null s'il n'y en a pas.</summary>
    public static Task<PhotoView?> PhotoOfAsync(JanusDbContext db, long applicationId, CancellationToken cancellationToken) =>
        db.ApplicationFiles.AsNoTracking().Where(f => f.ApplicationId == applicationId && f.Kind == ApplicationFileKinds.Photo && f.Content != null)
            .OrderByDescending(f => f.Id).Select(f => new PhotoView(f.Id, f.Verdict!, SplitIssues(f.Issues))).FirstOrDefaultAsync(cancellationToken);

    /// <summary>Défauts d'une photo.</summary>
    public static IReadOnlyList<string> SplitIssues(string? issues) => string.IsNullOrEmpty(issues) ? [] : issues.Split(',');

    /// <summary>Période d'un abonnement vendu aujourd'hui, avec la fin du tarif ; null si elle est impossible.</summary>
    public static async Task<(SubscriptionTermResult Term, OnlineProfile Profile, OnlineProduct Product)?> TermAsync(
        JanusDbContext db, OnlineCatalog catalog, SubscriptionApplication application, DateOnly today, CancellationToken cancellationToken)
    {
        if (catalog.Profiles.FirstOrDefault(p => p.Id == application.ProfileId) is not { } profile
            || catalog.Products.FirstOrDefault(p => p.Id == application.ProductId) is not { } product)
            return null;
        var first = application.RequestedFirstDay > today ? application.RequestedFirstDay : today;
        DateOnly? profileEnd = null;
        if (application.ProofId is { } proofId)
        {
            // Un justificatif retiré depuis l'accord n'ouvre plus le tarif.
            if (await db.HolderProofWithdrawals.AnyAsync(w => w.ProofId == proofId, cancellationToken))
                return null;
            var proof = await db.HolderProofs.AsNoTracking().SingleAsync(p => p.Id == proofId, cancellationToken);
            // Périmé depuis l'accord, il n'ouvre plus rien ; encore valable, il n'ouvre pas l'année d'après.
            if (proof.LastValidDay < today)
                return null;
            var ruleEnd = ProfileEndRule.LastServiceDay(profile.Nature, today, profile.EndOfYear, proof.LastValidDay);
            profileEnd = ruleEnd > proof.LastValidDay ? proof.LastValidDay : ruleEnd;
        }
        else if (ProfileNatures.HasEndOfYear(profile.Nature))
            profileEnd = ProfileEndRule.EndOfYearAfter(today, profile.EndOfYear!.Value);
        return (SubscriptionTerm.Compute(today, first, product.DurationDays, new CardProfile(profile.Code, profileEnd)), profile, product);
    }

    /// <summary>
    /// Accorde un dossier verrouillé : prix fixé, justificatifs effacés. Un tarif gratuit est délivré tout de suite. Rend faux si le
    /// produit ne se vend plus à ce tarif.
    /// </summary>
    public static async Task<bool> ApproveAsync(
        JanusDbContext db, SubscriptionApplication application, OnlineCatalog catalog, DateOnly today, string actor, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (catalog.PriceOf(application.ProductId, application.ProfileId) is not { } price
            || await TermAsync(db, catalog, application, today, cancellationToken) is not { Term.IsAllowed: true } sale)
            return false;
        application.PriceMillimes = SaleRules.ExpectedSubscriptionPrice(sale.Profile.Nature, price);
        application.GridVersion = catalog.GridVersion;
        application.Status = ApplicationStatuses.Approved;
        application.DecidedAt = now;
        application.DecidedBy = actor;
        application.DecisionReason = null;
        Log(db, application, ApplicationEventTypes.Approved, actor, now);
        // ADR-019, décision 9 : la décision est prise, le document n'a plus de raison d'être ici.
        await EraseFilesAsync(db, application.Id, now, cancellationToken, ApplicationFileKinds.Proof);
        return application.PriceMillimes > 0 || await IssueAsync(db, application, catalog, today, now, cancellationToken);
    }

    /// <summary>Délivre le titre d'un dossier accordé. Rend faux si la période n'est plus possible.</summary>
    public static async Task<bool> IssueAsync(
        JanusDbContext db, SubscriptionApplication application, OnlineCatalog catalog, DateOnly today, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (await TermAsync(db, catalog, application, today, cancellationToken) is not { Term: { IsAllowed: true } term } sale)
            return false;
        application.Status = ApplicationStatuses.Issued;
        db.DigitalPasses.Add(new DigitalPass
        {
            OrganizationId = application.OrganizationId, HolderId = application.HolderId, ApplicationId = application.Id, ProductCode = sale.Product.Code, ProfileCode = sale.Profile.Code,
            ProfileNature = sale.Profile.Nature, Variant = sale.Product.Variant, Perimeter = sale.Product.Perimeter, FirstServiceDay = term.FirstServiceDay!.Value,
            LastServiceDay = term.LastServiceDay!.Value, AmountMillimes = application.PriceMillimes!.Value, GridVersion = application.GridVersion!.Value, SoldOn = today, CreatedAt = now
        });
        Log(db, application, ApplicationEventTypes.Issued, ApplicationRules.AutomaticActor, now);
        return true;
    }

    /// <summary>Ferme un dossier sans suite et efface toutes ses images.</summary>
    public static async Task CloseAsync(JanusDbContext db, SubscriptionApplication application, string status, string eventType, string actor, DateTimeOffset now, CancellationToken cancellationToken, string? reason = null)
    {
        application.Status = status;
        if (reason is not null)
        {
            application.DecisionReason = reason;
            application.DecidedAt = now;
            application.DecidedBy = actor;
        }
        Log(db, application, eventType, actor, now, reason);
        await EraseFilesAsync(db, application.Id, now, cancellationToken);
    }

    /// <summary>Justificatifs du dossier : ses images, et celui qu'un agent a vu au guichet sans en garder d'image.</summary>
    private static int ProofCount(SubscriptionApplication application, int pictures) => pictures + (application.ProofId is null ? 0 : 1);

    /// <summary>Photos essayées par ce client dans les dernières vingt-quatre heures.</summary>
    public static Task<int> PhotosTriedAsync(JanusDbContext db, long holderId, DateTimeOffset now, CancellationToken cancellationToken) =>
        db.ApplicationFiles.CountAsync(f => f.Kind == ApplicationFileKinds.Photo && f.CreatedAt > now.AddDays(-1)
            && db.SubscriptionApplications.Any(a => a.Id == f.ApplicationId && a.HolderId == holderId), cancellationToken);

    /// <summary>Présente un dossier.</summary>
    public static async Task<ApplicationView> ViewAsync(JanusDbContext db, SubscriptionApplication application, DateOnly today, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var holder = await db.Holders.AsNoTracking().SingleAsync(h => h.Id == application.HolderId, cancellationToken);
        var catalog = await OnlineCatalog.ReadAsync(db, application.OrganizationId, today, cancellationToken);
        var names = await NamesAsync(db, application, cancellationToken);
        var pass = await db.DigitalPasses.AsNoTracking().SingleOrDefaultAsync(p => p.ApplicationId == application.Id, cancellationToken);
        var term = pass is null && catalog is not null ? (await TermAsync(db, catalog, application, today, cancellationToken))?.Term : null;
        var photo = await PhotoOfAsync(db, application.Id, cancellationToken);
        var proofs = await db.ApplicationFiles.AsNoTracking().Where(f => f.ApplicationId == application.Id && f.Kind == ApplicationFileKinds.Proof)
            .OrderBy(f => f.Id).Select(f => new ProofView(f.Id, f.DocumentType!, f.CreatedAt, f.Content == null)).ToListAsync(cancellationToken);
        if (ApplicationStatuses.IsEditable(application.Status))
            proofs.RemoveAll(p => p.Erased);
        var minor = holder.BirthDate is { } birth && ApplicationRules.IsMinor(birth, today);
        var price = application.PriceMillimes ?? catalog?.PriceOf(application.ProductId, application.ProfileId) ?? 0;
        var payment = await db.OnlinePayments.AsNoTracking().Where(p => p.ApplicationId == application.Id).OrderByDescending(p => p.Id).Select(p => p.Status).FirstOrDefaultAsync(cancellationToken);
        return new ApplicationView(
            application.Id, application.Status, names.ProductCode, names.ProductName, names.Arabic.GetValueOrDefault(names.ProductName), names.ProfileCode, names.ProfileName,
            names.Arabic.GetValueOrDefault(names.ProfileName), names.Nature, application.RequestedFirstDay, pass?.FirstServiceDay ?? term?.FirstServiceDay, pass?.LastServiceDay ?? term?.LastServiceDay,
            term?.TruncatedByProfile ?? false, names.Nature == ProfileNatures.Free ? 0 : price, minor, application.GuardianName, ProofDocumentTypes.For(names.Nature), photo, proofs,
            ApplicationStatuses.IsEditable(application.Status) ? ApplicationRules.MissingPart(names.Nature, photo?.Verdict, ProofCount(application, proofs.Count), minor, application.GuardianName) : null,
            application.DecisionReason, Math.Max(0, ApplicationRules.MaxPhotosPerDay - await PhotosTriedAsync(db, application.HolderId, now, cancellationToken)), payment,
            ApplicationRules.ExpiresAt(application.CreatedAt, application.SubmittedAt, application.DecidedAt), pass?.Id);
    }

    private sealed record Names(string ProductCode, string ProductName, string ProfileCode, string ProfileName, string Nature, IReadOnlyDictionary<string, string> Arabic);

    private static async Task<Names> NamesAsync(JanusDbContext db, SubscriptionApplication application, CancellationToken cancellationToken)
    {
        var product = await db.Products.AsNoTracking().SingleAsync(p => p.Id == application.ProductId, cancellationToken);
        var profile = await db.Profiles.AsNoTracking().SingleAsync(p => p.Id == application.ProfileId, cancellationToken);
        var name = await db.ProfileVersions.AsNoTracking().Where(v => v.ProfileId == profile.Id).OrderByDescending(v => v.Version).Select(v => v.Name).FirstAsync(cancellationToken);
        return new Names(product.Code, product.Name, profile.Code, name, profile.Nature, await ArabicNameEndpoints.ReadAsync(db, application.OrganizationId, cancellationToken));
    }
}
