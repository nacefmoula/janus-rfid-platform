using Janus.Api.Features.Network;
using Janus.Api.Infrastructure.Persistence;
using Janus.Api.Security;
using Janus.Domain.Accounts;
using Janus.Domain.Organizations;
using Janus.Domain.Sales;
using Janus.Domain.Terminals;
using Microsoft.EntityFrameworkCore;

namespace Janus.Api.Features.Accounting;

/// <summary>
/// Contrôle du journal signé d'un guichet : chaque ligne est relue, son empreinte refaite, sa signature vérifiée et son lien avec la
/// vente précédente comparé. Rien n'est cru sur parole, pas même la base.
/// </summary>
public static class JournalVerificationEndpoints
{
    /// <summary>Nombre maximal de ventes contrôlées par appel.</summary>
    public const int MaxLimit = 2_000;
    private const int DefaultLimit = 500;
    private const int LatestCount = 12;

    /// <summary>Enregistre la route.</summary>
    public static IEndpointRouteBuilder MapJournalVerificationEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/organizations/{organizationCode}/accounting/journals/{counterCode}", VerifyAsync)
            .RequireAuthorization(AccountPermissions.AccountingRead).RequireRateLimiting(JanusRateLimitPolicies.Admin);
        return endpoints;
    }

    private static async Task<IResult> VerifyAsync(string organizationCode, string counterCode, int? limit, JanusDbContext db, CancellationToken cancellationToken)
    {
        var size = limit ?? DefaultLimit;
        if (size is < LatestCount or > MaxLimit)
            return Results.BadRequest(new { error = "invalid_limit", message = $"limit must be between {LatestCount} and {MaxLimit}." });
        var (organization, error) = await ReferentialTransaction.FindOrganizationAsync(db, organizationCode, cancellationToken);
        if (organization is null)
            return error!;
        var code = OrganizationCodes.Normalize(counterCode);
        var counter = await db.Terminals.AsNoTracking().Where(t => t.OrganizationId == organization.Id && t.Code == code && t.EquipmentType == EquipmentTypes.Counter)
            .Select(t => new { t.Id, t.Code, t.Label, t.JournalPublicKey }).SingleOrDefaultAsync(cancellationToken);
        if (counter is null)
            return Results.NotFound(new { error = "counter_not_found" });
        // Une vente de plus que demandé : elle donne l'empreinte attendue par la première vente contrôlée.
        var rows = await db.Sales.AsNoTracking().Where(s => s.CounterId == counter.Id).OrderByDescending(s => s.SaleNumber).Take(size + 1)
            .Select(s => new { s.SaleNumber, s.SoldAt, s.Type, s.AmountMillimes, s.PreviousHash, s.LineHash, s.Line, s.Signature }).ToListAsync(cancellationToken);
        rows.Reverse();
        var checkedSales = new List<SignedSale>(rows.Count);
        for (var i = rows.Count > size ? 1 : 0; i < rows.Count; i++)
        {
            var sale = rows[i];
            var before = i == 0 ? null : rows[i - 1];
            var linked = before is not null && before.SaleNumber == sale.SaleNumber - 1
                ? string.Equals(sale.PreviousHash, before.LineHash, StringComparison.Ordinal)
                : sale.SaleNumber > 1 || string.Equals(sale.PreviousHash, SaleJournalFormat.GenesisHash, StringComparison.Ordinal);
            checkedSales.Add(new SignedSale(sale.SaleNumber, sale.SoldAt, sale.Type, sale.AmountMillimes, sale.PreviousHash, sale.LineHash, sale.Line, sale.Signature,
                string.Equals(SaleJournalFormat.Hash(sale.Line), sale.LineHash, StringComparison.Ordinal), linked,
                counter.JournalPublicKey is { } key && SaleJournalFormat.VerifySignature(key, sale.Line, sale.Signature)));
        }
        var invalid = checkedSales.Find(s => !s.HashValid || !s.LinkValid || !s.SignatureValid);
        var (first, last) = checkedSales.Count == 0 ? ((long?)null, (long?)null) : (checkedSales[0].SaleNumber, checkedSales[^1].SaleNumber);
        return Results.Ok(new JournalVerification(counter.Code, counter.Label, checkedSales.Count, first, last, invalid is null, invalid?.SaleNumber,
            last is null ? 0 : last.Value - first!.Value + 1 - checkedSales.Count, counter.JournalPublicKey, [.. checkedSales.TakeLast(LatestCount)]));
    }
}
