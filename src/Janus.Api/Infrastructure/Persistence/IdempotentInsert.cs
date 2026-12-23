using Microsoft.EntityFrameworkCore;

namespace Janus.Api.Infrastructure.Persistence;

/// <summary>Ajout d'une ligne qui porte une clé d'idempotence : la même demande envoyée deux fois n'écrit qu'une ligne.</summary>
internal static class IdempotentInsert
{
    /// <summary>
    /// Écrit <paramref name="entity"/>, ou retourne la ligne déjà écrite pour la même clé. <paramref name="find"/> la cherche par
    /// cette clé ; une violation d'unicité sans ligne trouvée est une autre erreur et remonte.
    /// </summary>
    public static async Task<(T Entity, bool Created)> InsertOrFindAsync<T>(this JanusDbContext db, T entity, Func<Task<T?>> find) where T : class
    {
        if (await find() is { } existing)
            return (existing, false);
        db.Add(entity);
        try
        {
            await db.SaveChangesAsync(CancellationToken.None);
            return (entity, true);
        }
        catch (DbUpdateException ex) when (PostgresErrors.TryGetSqlState(ex) == PostgresErrors.UniqueViolation)
        {
            db.Entry(entity).State = EntityState.Detached;
            if (await find() is { } concurrent)
                return (concurrent, false);
            throw;
        }
    }
}
