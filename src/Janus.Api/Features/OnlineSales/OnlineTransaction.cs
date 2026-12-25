using System.Data;
using Janus.Api.Configuration;
using Janus.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Janus.Api.Features.OnlineSales;

/// <summary>Transaction courte des dossiers et des titres : délais bornés, engagée seulement si l'action réussit.</summary>
internal static class OnlineTransaction
{
    /// <summary>Exécute l'action ; un résultat 4xx ou 5xx annule tout.</summary>
    public static async Task<IResult> RunAsync(JanusDbContext db, IConfiguration configuration, Func<Task<IResult>> action, CancellationToken cancellationToken)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        try
        {
            await PostgresTransactions.ApplyTimeoutsAsync(db,
                ConfigurationReader.GetClampedInt(configuration, "Database:LockTimeoutMs", "DATABASE_LOCK_TIMEOUT_MS", 5000, 50, 60000),
                ConfigurationReader.GetClampedInt(configuration, "Database:StatementTimeoutMs", "DATABASE_STATEMENT_TIMEOUT_MS", 10000, 100, 120000));
            var result = await action();
            if (result is IStatusCodeHttpResult { StatusCode: >= 400 })
                await tx.RollbackAsync(CancellationToken.None);
            else
                await tx.CommitAsync(CancellationToken.None);
            return result;
        }
        catch (Exception ex) when (PostgresErrors.TryGetSqlState(ex) is PostgresErrors.LockNotAvailable or PostgresErrors.QueryCanceled or PostgresErrors.UniqueViolation
                                   && !cancellationToken.IsCancellationRequested)
        {
            // Une même demande est déjà en cours : la recommencer lit son résultat.
            await tx.RollbackAsync(CancellationToken.None);
            db.ChangeTracker.Clear();
            return Results.Json(new { error = "service_busy", message = "The service is busy. Please retry." }, statusCode: StatusCodes.Status503ServiceUnavailable);
        }
    }
}
