using System.Data;
using Janus.Api.Configuration;
using Janus.Api.Infrastructure.Persistence;
using Janus.Domain.Accounts;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Janus.Api.Features.Accounts;

/// <summary>
/// Écriture sur un compte : transaction courte, délais bornés, ligne du compte verrouillée. Deux connexions, une remise à zéro et
/// un changement de mot de passe simultanés passent l'un après l'autre ; le compteur d'échecs ne peut donc pas être contourné
/// par des essais lancés en même temps.
/// </summary>
internal sealed class AccountTransaction(JanusDbContext db, IConfiguration configuration)
{
    /// <summary>
    /// Exécute <paramref name="action"/> et engage si elle le demande. Un refus peut devoir être engagé (échec de connexion compté) :
    /// l'action le dit explicitement.
    /// </summary>
    public async Task<IResult> RunAsync(Func<Task<(IResult Result, bool Commit)>> action, CancellationToken cancellationToken)
    {
        var lockTimeoutMs = ConfigurationReader.GetClampedInt(configuration, "Database:LockTimeoutMs", "DATABASE_LOCK_TIMEOUT_MS", 5000, 50, 60000);
        var statementTimeoutMs = ConfigurationReader.GetClampedInt(configuration, "Database:StatementTimeoutMs", "DATABASE_STATEMENT_TIMEOUT_MS", 10000, 100, 120000);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        try
        {
            await PostgresTransactions.ApplyTimeoutsAsync(db, lockTimeoutMs, statementTimeoutMs);
            var (result, commit) = await action();
            if (commit)
                await tx.CommitAsync(CancellationToken.None);
            else
                await tx.RollbackAsync(CancellationToken.None);
            return result;
        }
        catch (DbUpdateException ex) when (PostgresErrors.TryGetSqlState(ex) == PostgresErrors.UniqueViolation
                                           && (ex.InnerException as PostgresException)?.ConstraintName == "IX_Accounts_Login")
        {
            await tx.RollbackAsync(CancellationToken.None);
            return Results.Conflict(new { error = "login_taken", message = "This login already exists. A login is never given to another person." });
        }
        catch (Exception ex) when (PostgresErrors.TryGetSqlState(ex) is PostgresErrors.LockNotAvailable or PostgresErrors.QueryCanceled)
        {
            await tx.RollbackAsync(CancellationToken.None);
            return Busy();
        }
    }

    /// <summary>Compte verrouillé jusqu'à la fin de la transaction ; null s'il n'existe pas.</summary>
    public Task<Account?> LockAsync(long accountId, CancellationToken cancellationToken) =>
        db.Accounts.FromSqlInterpolated($"SELECT * FROM \"Accounts\" WHERE \"Id\" = {accountId} FOR UPDATE").SingleOrDefaultAsync(cancellationToken);

    /// <summary>Ferme les sessions ouvertes du compte, sauf <paramref name="keepSessionId"/>.</summary>
    public Task CloseSessionsAsync(long accountId, string reason, DateTimeOffset now, CancellationToken cancellationToken, long? keepSessionId = null) =>
        db.AccountSessions
            .Where(s => s.AccountId == accountId && s.RevokedAt == null && s.Id != (keepSessionId ?? 0))
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.RevokedAt, now).SetProperty(x => x.EndReason, reason), cancellationToken);

    /// <summary>Ouvre une session et retourne son jeton (à écrire dans le cookie, jamais journalisé).</summary>
    public string OpenSession(long accountId, DateTimeOffset now)
    {
        var token = SessionToken.Generate();
        db.AccountSessions.Add(new AccountSession
        {
            AccountId = accountId,
            TokenHash = SessionToken.ComputeHash(token),
            CreatedAt = now,
            LastSeenAt = now,
            ExpiresAt = now + SessionToken.AbsoluteTimeout
        });
        return token;
    }

    /// <summary>Ajoute une ligne au journal des comptes, dans la même transaction que l'action.</summary>
    public void Audit(Account account, string action, string actor, DateTimeOffset now, string? reason = null) =>
        db.AccountAuditLogs.Add(new AccountAuditLog
        {
            OrganizationId = account.OrganizationId,
            AccountId = account.Id,
            Action = action,
            Reason = reason,
            Actor = actor,
            CreatedAt = now
        });

    /// <summary>Réponse quand la base ou le calcul d'empreinte est saturé.</summary>
    public static IResult Busy() =>
        Results.Json(new { error = "service_busy", message = "The service is busy. Please retry." }, statusCode: StatusCodes.Status503ServiceUnavailable);
}
