using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Npgsql;

namespace Janus.Api.Tests;

/// <summary>
/// Verrou consultatif transactionnel du provisionnement des droits PostgreSQL
/// (<c>PostgresLeastPrivilegeProvisioner.EnsureProvisionedAsync</c>, clé <c>(20261019, 2)</c>, pris en premier dans sa transaction).
/// <para>
/// Chaque démarrage d'un hôte de test (classe ou <c>WithWebHostBuilder</c>) migre puis provisionne : ce bloc relit et modifie
/// les droits et triggers de toutes les tables et y pose des verrous <c>AccessShare</c>. Un <c>TRUNCATE … CASCADE</c> du
/// propriétaire, lancé par un test de trigger d'une autre classe, pose des verrous <c>AccessExclusive</c> table après table :
/// les deux transactions se bloquaient en ordre inverse (40P01 sur <c>Hld12</c> et <c>Ref11</c>, job SonarCloud de la PR #58).
/// </para>
/// <para>
/// Règle des tests : toute transaction du propriétaire qui envoie un <c>TRUNCATE</c>, un <c>GRANT</c> ou un <c>REVOKE</c> sur la base partagée prend d'abord ce verrou
/// (un <c>GRANT</c> concurrent du provisionnement échoue avec XX000 « tuple concurrently updated »), et un changement de droits validé (<c>COMMIT</c>)
/// ne se fait que sur une base propre au test : sur la base partagée, les tests parallèles le liraient (<c>SEC_LOT7_3B_07</c>).
/// Le provisionnement attend alors la fin de la transaction du test, ou le test attend la fin du provisionnement ; aucun cycle
/// n'est possible et aucune nouvelle tentative n'est nécessaire. <c>SEC_PRV_LOCK</c> (<c>PostgresSecurityTests</c>) vérifie que la clé est bien celle du provisionnement.
/// </para>
/// </summary>
internal static class ProvisioningLock
{
    public const int ClassId = 20261019;
    public const int ObjectId = 2;
    public const string AcquireSql = "SELECT pg_advisory_xact_lock(20261019, 2);";

    public static async Task AcquireAsync(NpgsqlConnection connection, NpgsqlTransaction transaction)
    {
        await using var cmd = new NpgsqlCommand(AcquireSql, connection, transaction);
        await cmd.ExecuteNonQueryAsync();
    }

    public static Task AcquireAsync(DatabaseFacade database) => database.ExecuteSqlRawAsync(AcquireSql);
}
