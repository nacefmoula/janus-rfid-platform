using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Janus.Api.Features.Accounts;
using Janus.Api.Infrastructure.Persistence;
using Janus.CardSecurity;
using Janus.Domain.Cards;
using Janus.Domain.EdgeSync;
using Janus.Domain.Network;
using Janus.Domain.Organizations;
using Janus.Domain.Passes;
using Janus.Domain.Sales;
using Janus.Domain.Subscriptions;
using Janus.Domain.Terminals;
using Janus.Domain.Validations;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;

namespace Janus.Api.Features.Demo;

/// <summary>
/// Écrit une année d'activité fictive dans la société de démonstration, pour montrer les écrans de statistiques avec de vrais
/// calculs. Development seulement, sur demande (<c>--seed-demo-activity</c>), une seule fois : jamais au démarrage ordinaire.
/// </summary>
public static partial class DemoActivitySeeder
{
    /// <summary>Argument de ligne de commande.</summary>
    public const string Argument = "--seed-demo-activity";

    /// <summary>Acteur inscrit sur les équipements créés.</summary>
    public const string Actor = "démonstration";

    /// <summary>Une année pleine et la même semaine de l'année précédente.</summary>
    public static readonly DemoActivitySize DefaultSize = new(400, 900, 1600);

    /// <summary>Écrit l'activité si elle est demandée. Rend un code de sortie, ou null si rien n'est demandé.</summary>
    public static async Task<int?> RunAsync(WebApplication app, string[] args)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(args);
        if (!args.Contains(Argument, StringComparer.OrdinalIgnoreCase))
            return null;
        if (!app.Environment.IsDevelopment())
        {
            LogRefused(app.Logger);
            return 1;
        }
        var size = new DemoActivitySize(
            app.Configuration.GetValue("Demo:Days", DefaultSize.Days),
            app.Configuration.GetValue("Demo:PassagesPerDay", DefaultSize.PassagesPerDay),
            app.Configuration.GetValue("Demo:Cards", DefaultSize.Cards));
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<JanusDbContext>();
        await AddVehiclesAsync(db, app.Services.GetRequiredService<TimeProvider>().GetUtcNow(), OrganizationDefaults.DemoOrganizationId);
        var written = await WriteAsync(db, app.Services.GetRequiredService<ServiceDayClock>(), app.Services.GetRequiredService<TimeProvider>().GetUtcNow(), size, OrganizationDefaults.DemoOrganizationId);
        LogWritten(app.Logger, written.Sales, written.Passages);
        // Le voyageur de démonstration a besoin d'une carte et de trajets : son compte ne peut être créé qu'ici.
        await DemoAccounts.SeedAsync(app);
        var boardings = await new DemoJourneys(db, app.Services.GetRequiredService<ServiceDayClock>(), app.Services.GetRequiredService<TimeProvider>().GetUtcNow(), OrganizationDefaults.DemoOrganizationId).WriteAsync();
        LogJourneys(app.Logger, boardings);
        return 0;
    }

    /// <summary>Trois bus à autocollant, pour essayer le scan à la montée.</summary>
    private static async Task AddVehiclesAsync(JanusDbContext db, DateTimeOffset now, int organizationId)
    {
        if (await db.Vehicles.AnyAsync(v => v.OrganizationId == organizationId))
            return;
        var lines = DemoNetworkSeeder.ReadDemoLines();
        db.Vehicles.AddRange(lines.Take(3).Select((line, i) => new Vehicle { OrganizationId = organizationId, Code = $"DEMO-{101 + i}", LineCode = line.Code, CreatedAt = now, CreatedBy = Actor }));
        await db.SaveChangesAsync();
    }

    /// <summary>Écrit l'activité dans une société. Sans effet si ses guichets de démonstration existent déjà.</summary>
    public static async Task<(int Sales, int Passages)> WriteAsync(JanusDbContext db, ServiceDayClock clock, DateTimeOffset now, DemoActivitySize size, int organizationId)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(size);
        var firstCounter = DemoActivityPlan.Counters[0].Code;
        if (await db.Terminals.AnyAsync(t => t.Code == firstCounter))
            return (0, 0);

        var signers = DemoActivityPlan.Counters.Select(_ => ECDsa.Create(ECCurve.NamedCurves.nistP256)).ToList();
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            db.Database.SetCommandTimeout(TimeSpan.FromMinutes(10));
            var lines = DemoNetworkSeeder.ReadDemoLines();
            var counters = await EnrollAsync(db, organizationId, lines, signers, now);
            var holidays = await db.PublicHolidayEvents.AsNoTracking().Where(e => e.OrganizationId == organizationId).Select(e => e.Day).ToListAsync();
            var beneficiaries = await DemoBeneficiaries.WriteAsync(db, organizationId, size, clock.ServiceDayOf(now), now);
            var plan = new DemoActivityPlan(clock, lines, signers, SimulationKeySet.Test, holidays, beneficiaries);
            var writer = new Writer(db, organizationId, counters, clock.ServiceDayOf(now).AddDays(-1));
            foreach (var (_, sales, passages) in plan.Generate(size, now))
            {
                await writer.AddSalesAsync(sales);
                await writer.AddPassagesAsync(passages);
            }
            await writer.FlushAsync();
            await new DemoBackOffice(db, organizationId, counters, clock, now).WriteAsync();
            await transaction.CommitAsync();
            return (writer.Sales, writer.Passages);
        }
        finally
        {
            signers.ForEach(s => s.Dispose());
        }
    }

    /// <summary>Enrôle guichets et bornes. Leurs jetons sont tirés au hasard et aussitôt oubliés : personne ne peut s'en servir.</summary>
    private static async Task<IReadOnlyList<int>> EnrollAsync(JanusDbContext db, int organizationId, IReadOnlyList<DemoLine> lines, List<ECDsa> signers, DateTimeOffset now)
    {
        var counters = DemoActivityPlan.Counters.Select((counter, i) => NewEquipment(organizationId, counter.Code, counter.Label, EquipmentTypes.Counter, SaleJournalKeys.Export(signers[i]), now)).ToList();
        var terminals = lines.SelectMany(line => Enumerable.Range(1, DemoActivityPlan.TerminalsOf(line)).Select(n =>
            NewEquipment(organizationId, DemoActivityPlan.TerminalCode(line, n), $"{line.Name}, borne {n}", EquipmentTypes.Terminal, null, now)));
        List<Terminal> all = [.. counters, .. terminals];
        db.Terminals.AddRange(all);
        await db.SaveChangesAsync();
        db.TerminalAuditLogs.AddRange(all.Select(t => new TerminalAuditLog
        {
            OrganizationId = organizationId, TerminalId = t.Id, TerminalCode = t.Code, Action = TerminalAuditActions.Enrolled, Reason = "Activité de démonstration",
            TokenExpiresAt = t.ExpiresAt, Actor = Actor, CreatedAt = now
        }));
        await db.SaveChangesAsync();
        return [.. counters.Select(c => c.Id)];
    }

    private static Terminal NewEquipment(int organizationId, string code, string label, string type, string? journalKey, DateTimeOffset now) => new()
    {
        OrganizationId = organizationId, Code = code, Label = label[..Math.Min(label.Length, 120)], EquipmentType = type, JournalPublicKey = journalKey, Status = TerminalStatus.Active,
        TokenHash = TerminalToken.ComputeHash(Convert.ToHexString(RandomNumberGenerator.GetBytes(32))), ExpiresAt = now.AddDays(TerminalTokenLifetime.DefaultDays), CreatedAt = now, CreatedBy = Actor
    };

    /// <summary>Écriture par paquets, avec la copie binaire de PostgreSQL pour les passages.</summary>
    private sealed class Writer(JanusDbContext db, int organizationId, IReadOnlyList<int> counters, DateOnly oddDay)
    {
        private const int Batch = 20_000;
        private readonly Dictionary<string, int> _cards = new(StringComparer.Ordinal);
        private readonly Dictionary<string, long> _sequences = new(StringComparer.Ordinal);
        private readonly List<DemoPassage> _passages = [];
        /// <summary>Bornes qui ont un incident la veille : des passages manquent, ou la liste des cartes bloquées était trop vieille.</summary>
        private readonly Dictionary<string, string> _incidents = new(StringComparer.Ordinal)
        {
            ["BUS-33-01"] = EdgeAnomalyTypes.TerminalSequenceGap, ["TGM-02"] = EdgeAnomalyTypes.ListsStale, ["RAME-5-02"] = EdgeAnomalyTypes.ListsStale
        };

        public int Sales { get; private set; }

        public int Passages { get; private set; }

        public async Task AddSalesAsync(IReadOnlyList<DemoSale> sales)
        {
            var cards = sales.Where(s => s.Line.Type == SaleTypes.CardIssue)
                .Select(s => new TransitCard { OrganizationId = organizationId, Uid = s.Line.CardUid, Status = CardStatus.Active, Label = "Carte de démonstration" }).ToList();
            db.Cards.AddRange(cards);
            await db.SaveChangesAsync();
            cards.ForEach(c => _cards[c.Uid] = c.Id);
            var rows = sales.Select(ToSale).ToList();
            db.Sales.AddRange(rows);
            await db.SaveChangesAsync();
            db.CardHolders.AddRange(rows.Where(s => s is { Type: SaleTypes.CardIssue, HolderId: not null })
                .Select(s => new CardHolder { OrganizationId = organizationId, CardId = s.CardId!.Value, HolderId = s.HolderId!.Value, SaleId = s.Id, LinkedAt = s.ReceivedAt }));
            // Le serveur relève toujours un tarif réduit vendu sans justificatif : la démonstration aussi.
            db.SaleAnomalies.AddRange(rows.Where(s => SaleTypes.AttributesProfile(s.Type) && s is { HolderId: not null, ProofId: null })
                .Select(s => new SaleAnomaly
                {
                    OrganizationId = organizationId, CounterId = s.CounterId, Type = SaleAnomalyTypes.ProofMissing, SaleId = s.Id, SaleNumber = s.SaleNumber, CardUid = s.CardUid, DetectedAt = s.ReceivedAt
                }));
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            Sales += sales.Count;
        }

        public async Task AddPassagesAsync(IReadOnlyList<DemoPassage> passages)
        {
            _passages.AddRange(passages);
            if (_passages.Count >= Batch)
                await FlushAsync();
        }

        public async Task FlushAsync()
        {
            if (_passages.Count == 0)
                return;
            var connection = (NpgsqlConnection)db.Database.GetDbConnection();
            var ids = await db.Database.SqlQueryRaw<long>(
                """SELECT nextval(pg_get_serial_sequence('"Validations"', 'Id')) AS "Value" FROM generate_series(1, @count)""", new NpgsqlParameter("count", _passages.Count)).ToListAsync();
            var events = _passages.Select(_ => Guid.CreateVersion7()).ToList();
            await CopyValidationsAsync(connection, ids, events);
            var odd = await CopyPassagesAsync(connection, ids, events);
            foreach (var (eventId, type, detail) in odd)
            {
                db.EdgeAnomalies.Add(await db.EdgePassages.AsNoTracking().Where(p => p.EventId == eventId).Select(p => new EdgeAnomaly
                {
                    OrganizationId = organizationId, Type = type, TerminalId = p.TerminalId, EdgePassageId = p.Id, EventId = p.EventId, CardUid = p.CardUid, Detail = detail, DetectedAt = p.ReceivedAt
                }).SingleAsync());
            }
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            Passages += _passages.Count;
            _passages.Clear();
        }

        private async Task CopyValidationsAsync(NpgsqlConnection connection, List<long> ids, List<Guid> events)
        {
            await using var copy = await connection.BeginBinaryImportAsync(
                """COPY "Validations" ("Id", "OrganizationId", "TerminalId", "EventId", "CardUid", "PayloadHash", "EventType", "Decision", "Reason", "OccurredAt", "ReceivedAt") FROM STDIN (FORMAT BINARY)""");
            for (var i = 0; i < _passages.Count; i++)
            {
                var p = _passages[i];
                await copy.StartRowAsync();
                await copy.WriteAsync(ids[i], NpgsqlDbType.Bigint);
                await copy.WriteAsync(organizationId, NpgsqlDbType.Integer);
                await copy.WriteAsync(p.Terminal, NpgsqlDbType.Varchar);
                await copy.WriteAsync(events[i], NpgsqlDbType.Uuid);
                await copy.WriteAsync(p.CardUid, NpgsqlDbType.Varchar);
                await copy.WriteAsync(Fingerprint(events[i], "payload"), NpgsqlDbType.Char);
                await copy.WriteAsync(EdgeContractCodes.EventType, NpgsqlDbType.Varchar);
                await copy.WriteAsync((int)(p.Refusal is null ? ValidationDecision.Accepted : ValidationDecision.Rejected), NpgsqlDbType.Integer);
                await copy.WriteAsync(p.Refusal ?? SubscriptionValidationReasons.SubscriptionValid, NpgsqlDbType.Varchar);
                await copy.WriteAsync(p.At, NpgsqlDbType.TimestampTz);
                await copy.WriteAsync(p.At.AddSeconds(2), NpgsqlDbType.TimestampTz);
            }
            await copy.CompleteAsync();
        }

        /// <summary>Copie les passages et rend ceux qui portent un incident.</summary>
        private async Task<List<(Guid EventId, string Type, string Detail)>> CopyPassagesAsync(NpgsqlConnection connection, List<long> ids, List<Guid> events)
        {
            var odd = new List<(Guid, string, string)>();
            await using var copy = await connection.BeginBinaryImportAsync(
                """
                COPY "EdgePassages" ("FormatVersion", "OrganizationId", "ValidationId", "TerminalId", "EventId", "BatchId", "Sequence", "Kind", "Status", "CardId", "CardUid", "DecisionHash",
                    "EdgeDecision", "EdgeReason", "Usage", "ContractIndex", "ContractSaleEquipmentId", "ContractSaleNumber", "DebitMillimes", "AppliedActionNumbers", "Markers", "ListVersion",
                    "LineId", "SectionId", "SectionSource", "ServiceDay", "ReportedServiceDay", "MacStatus", "OccurredAt", "ReceivedAt", "Result") FROM STDIN (FORMAT BINARY)
                """);
            for (var i = 0; i < _passages.Count; i++)
            {
                var p = _passages[i];
                var before = _sequences.GetValueOrDefault(p.Terminal);
                var incident = p.ServiceDay == oddDay && _incidents.Remove(p.Terminal, out var type) ? type : null;
                var sequence = _sequences[p.Terminal] = before + (incident == EdgeAnomalyTypes.TerminalSequenceGap ? 4 : 1);
                if (incident is not null)
                    odd.Add((events[i], incident, incident == EdgeAnomalyTypes.TerminalSequenceGap ? string.Create(CultureInfo.InvariantCulture, $"previousSequence={before}, sequence={sequence}") : "listVersion=1"));
                var aborted = p.Refusal == EdgeContractCodes.CardWriteAbortedReason;
                await copy.StartRowAsync();
                await copy.WriteAsync(EdgePassageFormats.V2, NpgsqlDbType.Smallint);
                await copy.WriteAsync(organizationId, NpgsqlDbType.Integer);
                await copy.WriteAsync(ids[i], NpgsqlDbType.Bigint);
                await copy.WriteAsync(p.Terminal, NpgsqlDbType.Varchar);
                await copy.WriteAsync(events[i], NpgsqlDbType.Uuid);
                await copy.WriteAsync(events[i], NpgsqlDbType.Uuid);
                await copy.WriteAsync(sequence, NpgsqlDbType.Bigint);
                await copy.WriteAsync(aborted ? "CARD_WRITE_ABORTED" : "VALIDATION", NpgsqlDbType.Varchar);
                await copy.WriteAsync(aborted ? "ABORTED" : "FINAL", NpgsqlDbType.Varchar);
                await copy.WriteAsync(_cards[p.CardUid], NpgsqlDbType.Integer);
                await copy.WriteAsync(p.CardUid, NpgsqlDbType.Varchar);
                await copy.WriteAsync(Fingerprint(events[i], "decision"), NpgsqlDbType.Char);
                await copy.WriteAsync(p.Contract is null ? "REJECTED" : "ACCEPTED", NpgsqlDbType.Varchar);
                await copy.WriteAsync(p.Contract is null ? p.Refusal! : SubscriptionValidationReasons.SubscriptionValid, NpgsqlDbType.Varchar);
                await copy.WriteAsync(p.Contract is null ? "NONE" : "CONTRACT", NpgsqlDbType.Varchar);
                await WriteContractAsync(copy, p.Contract);
                await copy.WriteAsync(0, NpgsqlDbType.Integer);
                await copy.WriteAsync(Array.Empty<long>(), NpgsqlDbType.Array | NpgsqlDbType.Bigint);
                await copy.WriteAsync(0, NpgsqlDbType.Integer);
                await copy.WriteAsync(1L, NpgsqlDbType.Bigint);
                await copy.WriteAsync(p.Line, NpgsqlDbType.Varchar);
                await copy.WriteAsync(p.Section, NpgsqlDbType.Varchar);
                await copy.WriteAsync("GPS", NpgsqlDbType.Varchar);
                await copy.WriteAsync(p.ServiceDay, NpgsqlDbType.Date);
                await copy.WriteAsync(p.ServiceDay, NpgsqlDbType.Date);
                await copy.WriteAsync("ABSENT", NpgsqlDbType.Varchar);
                await copy.WriteAsync(p.At, NpgsqlDbType.TimestampTz);
                await copy.WriteAsync(p.At.AddSeconds(2), NpgsqlDbType.TimestampTz);
                await copy.WriteAsync(incident is null ? "RECORDED" : "ANOMALY", NpgsqlDbType.Varchar);
            }
            await copy.CompleteAsync();
            return odd;
        }

        private static async Task WriteContractAsync(NpgsqlBinaryImporter copy, DemoSale? contract)
        {
            if (contract is null)
            {
                await copy.WriteNullAsync();
                await copy.WriteNullAsync();
                await copy.WriteNullAsync();
                return;
            }
            await copy.WriteAsync(contract.Line.ContractIndex!.Value, NpgsqlDbType.Integer);
            await copy.WriteAsync(contract.Line.CounterCode, NpgsqlDbType.Varchar);
            await copy.WriteAsync(contract.Line.SaleNumber, NpgsqlDbType.Bigint);
        }

        private Sale ToSale(DemoSale sale)
        {
            var line = sale.Line;
            return new Sale
            {
                OrganizationId = organizationId, CounterId = counters[sale.Counter], CounterCode = line.CounterCode, BatchId = Guid.CreateVersion7(), SaleNumber = line.SaleNumber,
                Type = line.Type, SoldAt = line.SoldAt, ServiceDay = sale.ServiceDay, CardUid = line.CardUid, CardId = _cards[line.CardUid], ProfileCode = line.ProfileCode,
                HolderId = line.HolderId, ProofId = line.ProofId, ProfileLastServiceDay = line.ProfileLastServiceDay,
                CardLastServiceDay = line.CardLastServiceDay, ProductCode = line.ProductCode, ContractIndex = (short?)line.ContractIndex, FirstServiceDay = line.FirstServiceDay,
                LastServiceDay = line.LastServiceDay, AmountMillimes = line.AmountMillimes, GridVersion = line.GridVersion, CardCounter = line.CardCounter, CardSeal = line.CardSeal,
                KeyVersion = line.KeyVersion, CardSealStatus = line.CardSeal is null ? SaleCardSealStatuses.Absent : SaleCardSealStatuses.Valid, PreviousHash = line.PreviousHash,
                LineHash = sale.Hash, Line = sale.Canonical, Signature = sale.Signature, ReceivedAt = line.SoldAt.AddSeconds(3),
                Result = SaleTypes.AttributesProfile(line.Type) && line is { HolderId: not null, ProofId: null } ? SaleResults.Anomaly : SaleResults.Recorded
            };
        }

        private static string Fingerprint(Guid eventId, string use) =>
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Create(CultureInfo.InvariantCulture, $"{use}/{eventId:N}"))));
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Demo activity written: {Sales} sales, {Passages} passages (0 when it already exists).")]
    private static partial void LogWritten(ILogger logger, int sales, int passages);

    [LoggerMessage(Level = LogLevel.Information, Message = "Demo digital passes written: {Boardings} scanned boardings (0 when they already exist).")]
    private static partial void LogJourneys(ILogger logger, int boardings);

    [LoggerMessage(Level = LogLevel.Error, Message = "--seed-demo-activity is refused outside Development.")]
    private static partial void LogRefused(ILogger logger);
}
