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

    /// <summary>Ouvre une session du site et retourne son jeton (à écrire dans le cookie, jamais journalisé).</summary>
    public string OpenSession(long accountId, DateTimeOffset now) => AddSession(accountId, SessionToken.Generate(), SessionClients.Web, null, null, now);

    /// <summary>
    /// Ouvre la session d'un téléphone (ADR-014) et retourne son jeton. Celle que ce téléphone avait déjà est fermée, et l'appareil le
    /// plus ancien cède sa place au-delà de <see cref="SessionClients.MaxDevices"/>. Le compte est verrouillé par l'appelant.
    /// </summary>
    public async Task<string> OpenDeviceSessionAsync(long accountId, MobileDevice device, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var devices = await db.AccountSessions.AsNoTracking()
            .Where(s => s.AccountId == accountId && s.RevokedAt == null && s.Client != SessionClients.Web && s.ExpiresAt > now)
            .OrderByDescending(s => s.Id).Select(s => new { s.Id, s.DeviceKeyThumbprint }).ToListAsync(cancellationToken);
        var same = devices.Where(s => s.DeviceKeyThumbprint == device.KeyThumbprint).Select(s => s.Id).ToList();
        var surplus = devices.Select(s => s.Id).Except(same).Skip(SessionClients.MaxDevices - 1).ToList();
        await CloseAsync(same, SessionEndReasons.LoggedOut, now, cancellationToken);
        await CloseAsync(surplus, SessionEndReasons.DeviceRemoved, now, cancellationToken);
        return AddSession(accountId, SessionToken.Generate(SessionToken.MobilePrefix), device.Client, device.Name, device.KeyThumbprint, now);
    }

    private async Task CloseAsync(List<long> sessionIds, string reason, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (sessionIds.Count > 0)
            await db.AccountSessions.Where(s => sessionIds.Contains(s.Id) && s.RevokedAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.RevokedAt, now).SetProperty(x => x.EndReason, reason), cancellationToken);
    }

    private string AddSession(long accountId, string token, string client, string? deviceName, string? keyThumbprint, DateTimeOffset now)
    {
        db.AccountSessions.Add(new AccountSession
        {
            AccountId = accountId,
            TokenHash = SessionToken.ComputeHash(token),
            CreatedAt = now,
            LastSeenAt = now,
            ExpiresAt = now + SessionClients.AbsoluteTimeout(client),
            Client = client,
            DeviceName = deviceName,
            DeviceKeyThumbprint = keyThumbprint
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
