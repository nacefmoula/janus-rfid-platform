using Janus.Api.Infrastructure.Persistence;
using Janus.Domain.EdgeSync;
using Microsoft.EntityFrameworkCore;

namespace Janus.Api.Features.EdgeSync;

/// <summary>
/// Contrats sans vente (lot 7.2a, décision G12) : lève <see cref="EdgeAnomalyTypes.ContractWithoutSale"/> pour chaque vente
/// citée par un passage (guichet et numéro inscrits sur la carte) que la plateforme n'a toujours pas reçue 7 jours après le
/// premier passage qui la cite. Une seule instruction, une anomalie par vente citée (index unique partiel) : sûre avec
/// plusieurs instances de l'API et à chaque passage de la tâche périodique.
/// </summary>
public sealed class ContractWithoutSaleDetector(IServiceScopeFactory scopeFactory, TimeProvider timeProvider)
{
    /// <summary>Lève les anomalies dues ; retourne leur nombre.</summary>
    public async Task<int> DetectAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<JanusDbContext>();
        var now = timeProvider.GetUtcNow();
        var cutoff = ContractWithoutSaleRule.Cutoff(now);
        var type = EdgeAnomalyTypes.ContractWithoutSale;
        // Le premier passage de chaque vente citée (le plus tôt reçu) porte l'anomalie ; elle est due quand il a au moins 7 jours.
        var raised = await db.Database.ExecuteSqlInterpolatedAsync($@"
INSERT INTO ""EdgeAnomalies"" (""OrganizationId"", ""Type"", ""TerminalId"", ""EdgePassageId"", ""EventId"", ""CardUid"", ""Detail"", ""DetectedAt"")
SELECT f.""OrganizationId"", {type}, f.""TerminalId"", f.""Id"", f.""EventId"", f.""CardUid"",
       'sale=' || f.""ContractSaleEquipmentId"" || '/' || f.""ContractSaleNumber"", {now}
FROM (
    SELECT DISTINCT ON (p.""OrganizationId"", p.""ContractSaleEquipmentId"", p.""ContractSaleNumber"")
           p.""OrganizationId"", p.""TerminalId"", p.""Id"", p.""EventId"", p.""CardUid"", p.""ContractSaleEquipmentId"", p.""ContractSaleNumber"", p.""ReceivedAt""
    FROM ""EdgePassages"" p
    WHERE p.""FormatVersion"" = 2 AND p.""ContractSaleEquipmentId"" IS NOT NULL AND p.""ContractSaleNumber"" IS NOT NULL
      AND NOT EXISTS (SELECT 1 FROM ""Sales"" s
                      WHERE s.""OrganizationId"" = p.""OrganizationId"" AND s.""CounterCode"" = p.""ContractSaleEquipmentId""
                        AND s.""SaleNumber"" = p.""ContractSaleNumber"")
    ORDER BY p.""OrganizationId"", p.""ContractSaleEquipmentId"", p.""ContractSaleNumber"", p.""ReceivedAt"", p.""Id""
) f
WHERE f.""ReceivedAt"" <= {cutoff}
ON CONFLICT DO NOTHING", cancellationToken);
        for (var i = 0; i < raised; i++)
            EdgeSyncMetrics.RecordAnomaly(type);
        return raised;
    }
}
