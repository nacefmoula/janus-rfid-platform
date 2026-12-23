using System.Security.Claims;
using Janus.Api.Features.Network;
using Janus.Api.Infrastructure.Persistence;
using Janus.Api.Security;
using Janus.Domain.Accounting;
using Janus.Domain.Accounts;

namespace Janus.Api.Features.Accounting;

/// <summary>Numéros de compte et taux de TVA. Chaque changement est une nouvelle version ; un mois fermé garde la sienne.</summary>
public static class AccountingSettingsEndpoints
{
    /// <summary>Enregistre les routes.</summary>
    public static IEndpointRouteBuilder MapAccountingSettingsEndpoints(this IEndpointRouteBuilder endpoints)
    {
        const string route = "/api/organizations/{organizationCode}/accounting/settings";
        endpoints.MapGet(route, ReadAsync).RequireAuthorization(AccountPermissions.AccountingRead).RequireRateLimiting(JanusRateLimitPolicies.Admin);
        endpoints.MapPost(route, PublishAsync).RequireAuthorization(AccountPermissions.AccountingManage).RequireRateLimiting(JanusRateLimitPolicies.Admin);
        return endpoints;
    }

    private static async Task<IResult> ReadAsync(string organizationCode, JanusDbContext db, CancellationToken cancellationToken)
    {
        var (organization, error) = await ReferentialTransaction.FindOrganizationAsync(db, organizationCode, cancellationToken);
        return organization is null ? error! : Results.Ok(ViewOf(await AccountingStore.SettingsAsync(db, organization.Id, cancellationToken)));
    }

    private static async Task<IResult> PublishAsync(
        string organizationCode, SettingsRequest? request, ClaimsPrincipal user, JanusDbContext db, IConfiguration configuration, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        if (request is null)
            return Results.BadRequest(new { error = "invalid_account", message = "Seven account numbers are required." });
        string?[] accounts =
        [
            request.CashAccount, request.BankAccount, request.CardAccount, request.SalesAccount, request.DeferredAccount, request.VatAccount, request.DifferenceAccount
        ];
        if (!accounts.All(AccountingRules.IsAccount))
            return Results.BadRequest(new { error = "invalid_account", message = $"An account number has 2 to {AccountingRules.AccountMaxLength} digits." });
        if (accounts.Distinct(StringComparer.Ordinal).Count() != accounts.Length)
            return Results.BadRequest(new { error = "duplicate_account", message = "Each account number must be different." });
        if (request.VatPermille is not (>= 0 and <= AccountingRules.MaxVatPermille))
            return Results.BadRequest(new { error = "invalid_vat", message = $"vatPermille must be between 0 and {AccountingRules.MaxVatPermille}." });
        if (ReferentialTransaction.NormalizeReason(request.Reason) is not { } reason)
            return ReferentialTransaction.InvalidReason();
        return await ReferentialTransaction.RunAsync(db, configuration, organizationCode, async organization =>
        {
            var current = await AccountingStore.SettingsAsync(db, organization.Id, cancellationToken);
            var next = new AccountingSettings
            {
                OrganizationId = organization.Id, Version = current.Version + 1, CashAccount = request.CashAccount!, BankAccount = request.BankAccount!, CardAccount = request.CardAccount!,
                SalesAccount = request.SalesAccount!, DeferredAccount = request.DeferredAccount!, VatAccount = request.VatAccount!, DifferenceAccount = request.DifferenceAccount!,
                VatPermille = request.VatPermille.Value, Reason = reason, CreatedBy = ReferentialTransaction.ActorOf(user), CreatedAt = timeProvider.GetUtcNow()
            };
            db.AccountingSettings.Add(next);
            await db.SaveChangesAsync(cancellationToken);
            return Results.Json(ViewOf(next), statusCode: StatusCodes.Status201Created);
        }, cancellationToken);
    }

    private static SettingsView ViewOf(AccountingSettings s) => new(
        s.Version, s.CashAccount, s.BankAccount, s.CardAccount, s.SalesAccount, s.DeferredAccount, s.VatAccount, s.DifferenceAccount, s.VatPermille, s.Reason, s.CreatedBy,
        s.Version == 0 ? null : s.CreatedAt);
}
