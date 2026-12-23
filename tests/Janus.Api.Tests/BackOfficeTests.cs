using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Janus.Domain.Accounting;
using Janus.Domain.Accounts;
using Janus.Domain.Sales;
using Janus.Domain.Tills;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using static Janus.Api.Tests.DemoOrganization;

namespace Janus.Api.Tests;

/// <summary>
/// Caisses, banque et comptabilité (ADR-013). Les montants rendus sont comparés à un calcul direct sur les ventes signées, jamais à une
/// valeur recopiée.
/// </summary>
[Collection(ProfilesAndHoldersCollection.Name)]
public sealed partial class BackOfficeTests(DemoOrganization demo) : IClassFixture<DemoOrganization>
{
    private const string Accountant = AccountRoles.Accountant;
    private string Accounting => demo.Base + "/accounting";

    private async Task<JsonElement> GetAsync(string path, string role = Accountant) => await ReadAsync(await (await demo.AsAsync(role)).GetAsync(path));

    private async Task<JsonElement> PostAsync(string path, object? body, HttpStatusCode expected, string? error = null, string role = Accountant) =>
        await ReadAsync(await (await demo.AsAsync(role)).PostAsJsonAsync(path, body), expected, error);

    private static long Sum(JsonElement list, string name) => list.EnumerateArray().Sum(x => x.GetProperty(name).GetInt64());

    private async Task<List<Sale>> SalesOfAsync(int month)
    {
        await using var db = demo.Factory.CreateDbContext();
        return await db.Sales.AsNoTracking().Where(s => s.OrganizationId == demo.Id && s.ServiceDay.Year == 2026 && s.ServiceDay.Month == month).ToListAsync();
    }

    // ------------------------------------------------------------------ mois

    [Fact]
    public async Task Off01_TheMonth_AddsUpTheSignedSales()
    {
        var sales = await SalesOfAsync(2);
        var collected = sales.Sum(s => (long)s.AmountMillimes);
        var summary = await GetAsync(Accounting + "/months/2026-02");
        Assert.Equal((sales.Count, 0), (summary.GetProperty("saleCount").GetInt32(), summary.GetProperty("lateSaleCount").GetInt32()));
        Assert.Equal(collected, summary.GetProperty("collectedMillimes").GetInt64());
        Assert.Equal(collected, summary.GetProperty("cashMillimes").GetInt64() + summary.GetProperty("cardMillimes").GetInt64());
        Assert.Equal(collected, Sum(summary.GetProperty("counters"), "amountMillimes"));

        // Le même argent, suivi du guichet jusqu'au mois où il est gagné : rien ne se perd d'une étape à l'autre.
        var flows = summary.GetProperty("flows");
        Assert.Equal(collected, Sum(flows, "cashMillimes") + Sum(flows, "cardMillimes"));
        Assert.Equal(summary.GetProperty("vatMillimes").GetInt64(), Sum(flows, "vatMillimes"));
        Assert.Equal(collected, Sum(flows, "vatMillimes") + Sum(flows, "thisMonthMillimes") + Sum(flows, "nextMonthMillimes") + Sum(flows, "laterMillimes"));
        Assert.Equal(collected - Sum(flows, "vatMillimes"), Sum(summary.GetProperty("earnedIn"), "netMillimes"));
    }

    [Fact]
    public async Task Off02_WhatIsEarned_IsSpreadOverTheDaysOfEachTitle()
    {
        await using var db = demo.Factory.CreateDbContext();
        var sales = await db.Sales.AsNoTracking().Where(s => s.OrganizationId == demo.Id && s.ServiceDay < new DateOnly(2026, 3, 1) && s.AmountMillimes > 0).ToListAsync();
        var (from, to) = (new DateOnly(2026, 2, 1), new DateOnly(2026, 2, 28));
        var earned = sales.Sum(s =>
        {
            var net = RevenueSpread.WithoutVat(s.AmountMillimes, 70);
            return s.Type == SaleTypes.Subscription ? RevenueSpread.EarnedBetween(net, s.FirstServiceDay!.Value, s.LastServiceDay!.Value, from, to) : s.ServiceDay >= from ? net : 0;
        });
        var summary = await GetAsync(Accounting + "/months/2026-02");
        Assert.Equal(earned, summary.GetProperty("earnedNetMillimes").GetInt64());

        var shares = await GetAsync(Accounting + "/months/2026-02/line-shares");
        Assert.Equal(earned, shares.GetProperty("earnedNetMillimes").GetInt64());
        Assert.Equal(earned, Sum(shares.GetProperty("lines"), "netMillimes"));

        var spread = await GetAsync(Accounting + "/months/2026-02/spread?months=1");
        Assert.Equal(28, spread.GetProperty("earnedNetMillimes").GetArrayLength());
        Assert.Equal(sales.Where(s => s.ServiceDay >= from).Sum(s => RevenueSpread.WithoutVat(s.AmountMillimes, 70)), spread.GetProperty("soldNetMillimes").EnumerateArray().Last().GetInt64());
    }

    [Theory]
    [InlineData("2026-01")]
    [InlineData("2026-02")]
    [InlineData("2026-03")]
    public async Task Off03_TheEntries_AreBalanced_AndExportedAsShown(string month)
    {
        var view = await GetAsync($"{Accounting}/months/{month}/entries");
        var entries = view.GetProperty("entries").EnumerateArray().ToList();
        Assert.NotEmpty(entries);
        Assert.Equal(view.GetProperty("debitMillimes").GetInt64(), view.GetProperty("creditMillimes").GetInt64());

        using var file = await (await demo.AsAsync(Accountant)).GetAsync($"{Accounting}/months/{month}/entries.csv");
        Assert.Equal("text/csv", file.Content.Headers.ContentType?.MediaType);
        Assert.Contains(month == "2026-01" ? "definitives" : "provisoires", file.Content.Headers.ContentDisposition?.FileName, StringComparison.Ordinal);
        var lines = Encoding.UTF8.GetString(await file.Content.ReadAsByteArrayAsync()).TrimStart('\uFEFF').Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(entries.Count + 1, lines.Length);
        Assert.Equal("Date;Journal;Compte;Libellé;Débit;Crédit", lines[0]);
        static long Amount(string cell) => cell.Length == 0 ? 0 : long.Parse(cell.Replace(",", "", StringComparison.Ordinal), CultureInfo.InvariantCulture);
        Assert.Equal(view.GetProperty("debitMillimes").GetInt64(), lines.Skip(1).Sum(l => Amount(l.Split(';')[^2])));
    }

    [Fact]
    public async Task Off04_AClosedMonth_IsChainedWithTheOneBefore_AndNothingRewritesIt()
    {
        await using var db = demo.Factory.CreateDbContext();
        var months = await db.AccountingMonths.AsNoTracking().Where(m => m.OrganizationId == demo.Id).OrderBy(m => m.Month).ToListAsync();
        Assert.Equal([new DateOnly(2025, 12, 1), new DateOnly(2026, 1, 1)], months.Select(m => m.Month));
        var previous = SaleJournalFormat.GenesisHash;
        foreach (var month in months)
        {
            var stored = await db.AccountingEntries.AsNoTracking().Where(e => e.MonthId == month.Id).OrderBy(e => e.Number).ToListAsync();
            var lines = stored.Select(e => new LedgerLine(e.Day, e.Journal, e.Account, e.Label, e.DebitMillimes, e.CreditMillimes));
            Assert.Equal(month.EntriesHash, Ledger.Hash(previous, lines));
            previous = month.EntriesHash;
        }
        foreach (var table in new[] { "AccountingMonths", "AccountingEntries", "TillClosings", "TillReviews", "BankLines", "SalePayments" })
        {
            var refused = await Assert.ThrowsAsync<PostgresException>(() => demo.OwnerAsync($"DELETE FROM \"{table}\""));
            Assert.Equal("23000", refused.SqlState);
        }
        var changed = await Assert.ThrowsAsync<PostgresException>(() => demo.OwnerAsync("UPDATE \"AccountingEntries\" SET \"DebitMillimes\" = 1"));
        Assert.Equal("23000", changed.SqlState);
    }

    [Fact]
    public async Task Off05_AMonth_IsClosedOnlyWhenEverythingIsCounted()
    {
        var current = await PostAsync(Accounting + "/months/2026-03/closing", null, HttpStatusCode.Conflict, "month_not_ready");
        var codes = current.GetProperty("blockers").EnumerateArray().Select(b => b.GetProperty("code").GetString()).ToList();
        Assert.Contains("month_not_ended", codes);
        Assert.Contains("previous_month_open", codes);
        Assert.Contains("tills_to_review", codes);
        await PostAsync(Accounting + "/months/2026-01/closing", null, HttpStatusCode.Conflict, "month_already_closed");
        await PostAsync(Accounting + "/months/2025-06/closing", null, HttpStatusCode.Conflict, "month_without_sales");
        await PostAsync(Accounting + "/months/2026-13/closing", null, HttpStatusCode.BadRequest, "invalid_month");
        var list = await GetAsync(Accounting + "/months");
        Assert.Equal(["2026-03", "2026-02", "2026-01", "2025-12"], list.GetProperty("items").EnumerateArray().Select(m => m.GetProperty("month").GetString()));
    }

    [Fact]
    public async Task Off06_Compensation_CountsOnlyTitlesWithTheirDocument()
    {
        var sales = (await SalesOfAsync(2)).Where(s => s.Type == SaleTypes.Subscription && s.ProfileCode is not (null or "CIVIL")).ToList();
        var view = await GetAsync(Accounting + "/months/2026-02/compensation");
        var lines = view.GetProperty("lines").EnumerateArray().ToList();
        Assert.Equal(4, lines.Count);
        Assert.Equal(sales.Count, lines.Sum(l => l.GetProperty("count").GetInt64()));
        Assert.All(lines, l => Assert.Equal(l.GetProperty("fullMillimes").GetInt64() - l.GetProperty("paidMillimes").GetInt64(), l.GetProperty("dueMillimes").GetInt64()));
        Assert.Equal(lines.Sum(l => l.GetProperty("dueMillimes").GetInt64()), view.GetProperty("totalDueMillimes").GetInt64());
        Assert.True(view.GetProperty("totalDueMillimes").GetInt64() > 0);
    }

    [Theory]
    [InlineData("/months/2026-2", "invalid_month")]
    [InlineData("/months/2026-02/spread?months=0", "invalid_months")]
    [InlineData("/months/2026-02/spread?months=14", "invalid_months")]
    [InlineData("/tills?from=2026-03-01&to=2026-02-01", "invalid_period")]
    [InlineData("/tills?from=2026-01-01&to=2026-12-31", "invalid_period")]
    [InlineData("/deposits?from=hier&to=2026-02-01", "invalid_period")]
    [InlineData("/bank-lines", "invalid_period")]
    [InlineData("/journals/GUICHET-MARINE?limit=1", "invalid_limit")]
    public async Task Off07_BadReadings_AreRefusedWithTheirReason(string path, string error) =>
        await ReadAsync(await (await demo.AsAsync(Accountant)).GetAsync(Accounting + path), HttpStatusCode.BadRequest, error);

    [Fact]
    public async Task Off08_Settings_AreVersioned_AndAClosedMonthKeepsItsOwn()
    {
        var before = await GetAsync(Accounting + "/months/2026-01");
        var body = new Dictionary<string, object>
        {
            ["cashAccount"] = "5411", ["bankAccount"] = "5321", ["cardAccount"] = "5311", ["salesAccount"] = "7061", ["deferredAccount"] = "4721", ["vatAccount"] = "43671", ["differenceAccount"] = "6361",
            ["vatPermille"] = 70, ["reason"] = "Plan comptable de la société"
        };
        await PostAsync(Accounting + "/settings", new Dictionary<string, object>(body) { ["cashAccount"] = "54A" }, HttpStatusCode.BadRequest, "invalid_account");
        await PostAsync(Accounting + "/settings", new Dictionary<string, object>(body) { ["cashAccount"] = "5321" }, HttpStatusCode.BadRequest, "duplicate_account");
        await PostAsync(Accounting + "/settings", new Dictionary<string, object>(body) { ["vatPermille"] = 301 }, HttpStatusCode.BadRequest, "invalid_vat");
        await PostAsync(Accounting + "/settings", new Dictionary<string, object>(body) { ["reason"] = " " }, HttpStatusCode.BadRequest, "invalid_reason");
        var version = (await PostAsync(Accounting + "/settings", body, HttpStatusCode.Created)).GetProperty("version").GetInt32();
        Assert.Equal(version, (await GetAsync(Accounting + "/settings")).GetProperty("version").GetInt32());

        var accounts = (await GetAsync(Accounting + "/months/2026-02/entries")).GetProperty("entries").EnumerateArray().Select(e => e.GetProperty("account").GetString()).Distinct();
        Assert.Contains("5411", accounts);
        Assert.DoesNotContain("541", accounts);
        var closed = (await GetAsync(Accounting + "/months/2026-01/entries")).GetProperty("entries").EnumerateArray().Select(e => e.GetProperty("account").GetString()).Distinct();
        Assert.Contains("541", closed);
        Assert.Equal(before.GetProperty("month").GetRawText(), (await GetAsync(Accounting + "/months/2026-01")).GetProperty("month").GetRawText());
    }

    // ------------------------------------------------------------------ preuve des ventes

    [Fact]
    public async Task Off09_TheChainOfSales_IsVerified_WithoutTrustingTheScreen()
    {
        var view = await GetAsync(Accounting + "/journals/GUICHET-REPUBLIQUE?limit=2000");
        await using var db = demo.Factory.CreateDbContext();
        Assert.Equal(await db.Sales.CountAsync(s => s.OrganizationId == demo.Id && s.CounterCode == "GUICHET-REPUBLIQUE"), view.GetProperty("checked").GetInt32());
        Assert.True(view.GetProperty("valid").GetBoolean());
        Assert.Equal(0, view.GetProperty("missingNumbers").GetInt64());
        // L'écran refait le calcul à partir de la ligne et de la clé publique.
        foreach (var sale in view.GetProperty("latest").EnumerateArray())
        {
            Assert.Equal(sale.GetProperty("lineHash").GetString(), SaleJournalFormat.Hash(sale.GetProperty("line").GetString()!));
            Assert.True(SaleJournalFormat.VerifySignature(view.GetProperty("publicKey").GetString()!, sale.GetProperty("line").GetString()!, sale.GetProperty("signature").GetString()!));
        }
        await ReadAsync(await (await demo.AsAsync(Accountant)).GetAsync(Accounting + "/journals/INCONNU"), HttpStatusCode.NotFound, "counter_not_found");
    }

    // ------------------------------------------------------------------ caisses et banque

    [Fact]
    public async Task Off10_ATill_IsReviewed_ThenDeposited_ThenMatchedWithTheBank()
    {
        var day = Today.AddDays(-1);
        var tills = await GetAsync($"{Accounting}/tills?from={Iso(day)}&to={Iso(day)}");
        var waiting = tills.GetProperty("items").EnumerateArray().Where(t => t.GetProperty("review").ValueKind == JsonValueKind.Null).ToList();
        Assert.True(waiting.Count >= 2);
        var first = waiting[0].GetProperty("closing");
        var id = first.GetProperty("id").GetInt64();

        // Pas de remise sans validation, pas d'écart sans explication, une seule validation.
        var deposit = new { requestId = Guid.NewGuid(), reference = "REM-TEST-1", day = Iso(Today), closingIds = new[] { id } };
        await PostAsync(Accounting + "/deposits", deposit, HttpStatusCode.Conflict, "till_not_reviewed");
        var recounted = first.GetProperty("expectedCashMillimes").GetInt64() - 500;
        await PostAsync($"{Accounting}/tills/{id}/review", new { recountedCashMillimes = recounted }, HttpStatusCode.BadRequest, "note_required");
        await PostAsync($"{Accounting}/tills/{id}/review", new { recountedCashMillimes = -1 }, HttpStatusCode.BadRequest, "invalid_recount");
        await PostAsync($"{Accounting}/tills/{id}/review", new { note = new string('x', 301) }, HttpStatusCode.BadRequest, "invalid_note");
        await PostAsync($"{Accounting}/tills/{id}/review", new { recountedCashMillimes = recounted, note = "Une pièce de 500 en moins" }, HttpStatusCode.Created);
        await PostAsync($"{Accounting}/tills/{id}/review", new { note = "Encore" }, HttpStatusCode.Conflict, "till_already_reviewed");
        await PostAsync($"{Accounting}/tills/{long.MaxValue}/review", new { note = "x" }, HttpStatusCode.NotFound, "till_not_found");

        var amount = recounted - first.GetProperty("floatMillimes").GetInt64();
        if (amount <= 0)
        {
            await PostAsync(Accounting + "/deposits", deposit, HttpStatusCode.Conflict, "nothing_to_deposit");
            return;
        }
        await PostAsync(Accounting + "/deposits", deposit with { day = Iso(day.AddDays(-1)) }, HttpStatusCode.BadRequest, "invalid_day");
        await PostAsync(Accounting + "/deposits", deposit with { closingIds = [id, id] }, HttpStatusCode.BadRequest, "invalid_tills");
        await PostAsync(Accounting + "/deposits", deposit with { closingIds = [id, long.MaxValue] }, HttpStatusCode.NotFound, "till_not_found");
        await PostAsync(Accounting + "/deposits", deposit with { reference = "" }, HttpStatusCode.BadRequest, "invalid_reference");
        var created = await PostAsync(Accounting + "/deposits", deposit, HttpStatusCode.Created);
        Assert.Equal(amount, created.GetProperty("amountMillimes").GetInt64());
        // Le même envoi rend la même remise ; une autre demande ne reprend ni la caisse ni la référence.
        Assert.Equal(created.GetProperty("id").GetInt64(), (await PostAsync(Accounting + "/deposits", deposit, HttpStatusCode.OK)).GetProperty("id").GetInt64());
        await PostAsync(Accounting + "/deposits", deposit with { requestId = Guid.NewGuid() }, HttpStatusCode.Conflict, "reference_already_used");
        await PostAsync(Accounting + "/deposits", deposit with { requestId = Guid.NewGuid(), reference = "REM-TEST-2" }, HttpStatusCode.Conflict, "till_already_deposited");
        Assert.Contains((await GetAsync($"{Accounting}/deposits?from={Iso(Today)}&to={Iso(Today)}")).GetProperty("items").EnumerateArray(), d => d.GetProperty("reference").GetString() == "REM-TEST-1");

        // La banque crédite un dinar de moins : l'explication est obligatoire, puis le rapprochement se défait et se refait.
        var line = await ImportAsync("VRS-TEST-1", amount - 1_000);
        var match = new { bankLineId = line, kind = BankMatchKinds.Deposit, depositId = created.GetProperty("id").GetInt64(), note = (string?)null };
        await PostAsync(Accounting + "/bank-matches", match, HttpStatusCode.BadRequest, "note_required");
        var made = await PostAsync(Accounting + "/bank-matches", match with { note = "Commission de la banque" }, HttpStatusCode.Created);
        await PostAsync(Accounting + "/bank-matches", match with { note = "Encore" }, HttpStatusCode.Conflict, "already_matched");
        var cancellation = $"{Accounting}/bank-matches/{made.GetProperty("id").GetInt64()}/cancellation";
        await PostAsync(cancellation, new { reason = "" }, HttpStatusCode.BadRequest, "invalid_reason");
        await PostAsync(cancellation, new { reason = "Mauvaise ligne" }, HttpStatusCode.OK);
        await PostAsync(cancellation, new { reason = "Mauvaise ligne" }, HttpStatusCode.Conflict, "match_already_cancelled");
        await PostAsync(Accounting + "/bank-matches", match with { note = "Commission de la banque" }, HttpStatusCode.Created);
        await PostAsync($"{Accounting}/bank-matches/{long.MaxValue}/cancellation", new { reason = "x" }, HttpStatusCode.NotFound, "match_not_found");

        // Une caisse de la journée attend encore : le règlement des cartes ne peut pas être rapproché.
        await PostAsync(Accounting + "/bank-matches", new { bankLineId = await ImportAsync("CB-TEST-1", 1_000), kind = BankMatchKinds.Cards, cardDay = Iso(day), note = "x" }, HttpStatusCode.Conflict, "till_not_reviewed");
    }

    private async Task<long> ImportAsync(string reference, long amount)
    {
        var result = await PostAsync(Accounting + "/bank-lines", new { lines = new[] { new { day = Iso(Today), label = "VERSEMENT", reference, amountMillimes = amount } } }, HttpStatusCode.OK);
        Assert.Equal(1, result.GetProperty("added").GetInt32());
        await using var db = demo.Factory.CreateDbContext();
        return await db.BankLines.Where(l => l.OrganizationId == demo.Id && l.Reference == reference).Select(l => l.Id).SingleAsync();
    }

    [Fact]
    public async Task Off11_AStatement_IsImportedOnce_AndRefusedWhole()
    {
        object Line(string reference, long amount, string day = "2026-03-10", string label = "OPERATION") => new { day, label, reference, amountMillimes = amount };
        Task<JsonElement> Import(HttpStatusCode expected, string? error, params object[] lines) => PostAsync(Accounting + "/bank-lines", new { lines }, expected, error);

        var added = await Import(HttpStatusCode.OK, null, Line("A-1", 10_000), Line("A-2", -2_000));
        Assert.Equal((2, 0), (added.GetProperty("added").GetInt32(), added.GetProperty("alreadyKnown").GetInt32()));
        var again = await Import(HttpStatusCode.OK, null, Line("A-1", 10_000), Line("A-3", 1_000));
        Assert.Equal((1, 1), (again.GetProperty("added").GetInt32(), again.GetProperty("alreadyKnown").GetInt32()));
        await Import(HttpStatusCode.Conflict, "bank_line_changed", Line("A-4", 5), Line("A-1", 11_000));
        await Import(HttpStatusCode.BadRequest, "duplicate_reference", Line("A-5", 5), Line("A-5", 5));
        await Import(HttpStatusCode.BadRequest, "invalid_lines");
        var bad = await Import(HttpStatusCode.BadRequest, "invalid_line", Line("A-6", 5), Line("A-7", 0));
        Assert.Equal(2, bad.GetProperty("line").GetInt32());
        await Import(HttpStatusCode.BadRequest, "invalid_line", Line("A-8", long.MinValue));
        await Import(HttpStatusCode.BadRequest, "invalid_line", Line("A-8", 5, day: "2027-01-01"));
        await Import(HttpStatusCode.BadRequest, "invalid_line", Line("A-8", 5, label: "a\u202Eb"));
        var references = (await GetAsync($"{Accounting}/bank-lines?from=2026-03-10&to=2026-03-10")).GetProperty("items").EnumerateArray().Select(l => l.GetProperty("reference").GetString()).ToList();
        Assert.Contains("A-3", references);
        Assert.DoesNotContain("A-4", references);

        await using var db = demo.Factory.CreateDbContext();
        var fee = await db.BankLines.Where(l => l.OrganizationId == demo.Id && l.Reference == "A-2").Select(l => l.Id).SingleAsync();
        await PostAsync(Accounting + "/bank-matches", new { bankLineId = fee, kind = BankMatchKinds.Other }, HttpStatusCode.BadRequest, "note_required");
        await PostAsync(Accounting + "/bank-matches", new { bankLineId = fee, kind = BankMatchKinds.Other, depositId = 1 }, HttpStatusCode.BadRequest, "invalid_match");
        await PostAsync(Accounting + "/bank-matches", new { bankLineId = long.MaxValue, kind = BankMatchKinds.Other, note = "x" }, HttpStatusCode.NotFound, "bank_line_not_found");
        await PostAsync(Accounting + "/bank-matches", new { bankLineId = fee, kind = BankMatchKinds.Cards, cardDay = "2020-01-01", note = "x" }, HttpStatusCode.Conflict, "no_card_payment");
        await PostAsync(Accounting + "/bank-matches", new { bankLineId = fee, kind = BankMatchKinds.Other, note = "Frais" }, HttpStatusCode.Created);
    }

    [Fact]
    public async Task Off12_TheReconciliation_FollowsTheMoneyDayByDay()
    {
        var february = await GetAsync(Accounting + "/months/2026-02/reconciliation");
        var days = february.GetProperty("days").EnumerateArray().ToList();
        Assert.Equal((await SalesOfAsync(2)).Sum(s => (long)s.AmountMillimes), days.Sum(d => d.GetProperty("salesMillimes").GetInt64()));
        Assert.All(days, d => Assert.Equal((0, 0), (d.GetProperty("tillsToReview").GetInt32(), d.GetProperty("countersNotClosed").GetInt32())));
        // Une proposition ne porte que sur un montant exact, et jamais deux fois la même ligne.
        var march = await GetAsync(Accounting + "/months/2026-03/reconciliation");
        var lines = march.GetProperty("unmatchedLines").EnumerateArray().ToDictionary(l => l.GetProperty("id").GetInt64(), l => l.GetProperty("amountMillimes").GetInt64());
        var suggested = march.GetProperty("expected").EnumerateArray().Where(e => e.GetProperty("suggestedBankLineId").ValueKind == JsonValueKind.Number).ToList();
        Assert.All(suggested, e => Assert.Equal(e.GetProperty("expectedMillimes").GetInt64(), lines[e.GetProperty("suggestedBankLineId").GetInt64()]));
        Assert.Distinct(suggested.Select(e => e.GetProperty("suggestedBankLineId").GetInt64()));
    }

    // ------------------------------------------------------------------ caisse de l'agent

    [Fact]
    public async Task Off13_TheClerk_CountsBlind_AndTheServerKeepsTheDifference()
    {
        // Le guichet de la Marsa a une caisse ouverte par la démonstration, ou aucune : on part d'un état connu.
        var till = demo.Base + "/counters/GUICHET-MARSA/till";
        var state = await GetAsync(till, AccountRoles.Manager);
        if (!state.GetProperty("open").GetBoolean())
        {
            await PostAsync(till + "/openings", new { requestId = Guid.NewGuid(), floatMillimes = -1 }, HttpStatusCode.BadRequest, "invalid_float", AccountRoles.Manager);
            var opening = new { requestId = Guid.NewGuid(), floatMillimes = 100_000 };
            await PostAsync(till + "/openings", opening, HttpStatusCode.Created, null, AccountRoles.Manager);
            await PostAsync(till + "/openings", opening, HttpStatusCode.OK, null, AccountRoles.Manager);
            await PostAsync(till + "/openings", opening with { floatMillimes = 1 }, HttpStatusCode.Conflict, "request_id_conflict", AccountRoles.Manager);
        }
        await PostAsync(till + "/openings", new { requestId = Guid.NewGuid(), floatMillimes = 0 }, HttpStatusCode.Conflict, "till_already_open", AccountRoles.Manager);
        state = await GetAsync(till, AccountRoles.Manager);
        Assert.DoesNotContain("expected", state.GetProperty("lastClosing").ValueKind == JsonValueKind.Null ? "" : string.Join(' ', state.EnumerateObject().Where(p => p.Name != "lastClosing").Select(p => p.Name)), StringComparison.OrdinalIgnoreCase);

        await PostAsync(till + "/payments", new { saleNumber = 1, method = PaymentMethods.BankCard }, HttpStatusCode.Conflict, null, AccountRoles.Manager);
        await PostAsync(till + "/payments", new { saleNumber = 0, method = PaymentMethods.BankCard }, HttpStatusCode.BadRequest, "invalid_sale_number", AccountRoles.Manager);
        await PostAsync(till + "/payments", new { saleNumber = 900_000, method = "CHEQUE" }, HttpStatusCode.BadRequest, "invalid_method", AccountRoles.Manager);

        var closing = new { requestId = Guid.NewGuid(), pieces = new Dictionary<int, int> { [50_000] = 2, [5] = 1 }, cardMillimes = 0L, note = "Une pièce trouvée" };
        await PostAsync(till + "/closings", new { requestId = Guid.NewGuid(), pieces = new Dictionary<int, int> { [3] = 1 }, cardMillimes = 0 }, HttpStatusCode.BadRequest, "invalid_count", AccountRoles.Manager);
        await PostAsync(till + "/closings", new { requestId = Guid.NewGuid(), pieces = closing.pieces, cardMillimes = -5 }, HttpStatusCode.BadRequest, "invalid_card_total", AccountRoles.Manager);
        var closed = await PostAsync(till + "/closings", closing, HttpStatusCode.Created, null, AccountRoles.Manager);
        Assert.Equal(100_005, closed.GetProperty("countedCashMillimes").GetInt64());
        Assert.Equal(100_005 - closed.GetProperty("expectedCashMillimes").GetInt64(), closed.GetProperty("cashDifferenceMillimes").GetInt64());
        Assert.Equal("50000x2,5x1", closed.GetProperty("denominations").GetString());
        await PostAsync(till + "/closings", closing, HttpStatusCode.OK, null, AccountRoles.Manager);
        await PostAsync(till + "/closings", closing with { cardMillimes = 5 }, HttpStatusCode.Conflict, "request_id_conflict", AccountRoles.Manager);
        await PostAsync(till + "/closings", closing with { requestId = Guid.NewGuid() }, HttpStatusCode.Conflict, "till_not_open", AccountRoles.Manager);
        await ReadAsync(await (await demo.AsAsync(AccountRoles.Manager)).GetAsync(demo.Base + "/counters/INCONNU/till"), HttpStatusCode.NotFound, "counter_not_found");
        // Un agent sans guichet confié ne touche à aucune caisse.
        await ReadAsync(await (await demo.AsAsync(AccountRoles.CounterClerk)).GetAsync(till), HttpStatusCode.Forbidden, "counter_not_assigned");
    }

    // ------------------------------------------------------------------ journal

    [Theory]
    [InlineData("cards")]
    [InlineData("holders")]
    [InlineData("equipment")]
    [InlineData("accounts")]
    [InlineData("referential")]
    public async Task Off14_EachRegisterOfTheJournal_ReadsTheNewestFirst(string register)
    {
        await demo.AsAsync(AccountRoles.Manager);
        var page = await GetAsync($"{demo.Base}/journal/{register}?limit=2", AccountRoles.Manager);
        var items = page.GetProperty("items").EnumerateArray().ToList();
        Assert.NotEmpty(items);
        Assert.True(items.Count <= 2);
        Assert.Equal(items.Select(i => i.GetProperty("at").GetDateTimeOffset()).OrderDescending(), items.Select(i => i.GetProperty("at").GetDateTimeOffset()));
        if (page.GetProperty("nextAfterId").ValueKind == JsonValueKind.Number)
        {
            var next = page.GetProperty("nextAfterId").GetInt64();
            var following = (await GetAsync($"{demo.Base}/journal/{register}?limit=2&afterId={next}", AccountRoles.Manager)).GetProperty("items").EnumerateArray();
            Assert.All(following, i => Assert.True(i.GetProperty("id").GetInt64() < next));
        }
    }

    [Fact]
    public async Task Off15_TheJournal_RefusesUnknownRegistersAndSizes()
    {
        var manager = await demo.AsAsync(AccountRoles.Manager);
        await ReadAsync(await manager.GetAsync(demo.Base + "/journal/secrets"), HttpStatusCode.NotFound, "register_not_found");
        await ReadAsync(await manager.GetAsync(demo.Base + "/journal/cards?limit=101"), HttpStatusCode.BadRequest, "invalid_limit");
    }

    // ------------------------------------------------------------------ activité de démonstration

    [Fact]
    public async Task Off16_TheDemoActivity_HasVerifiableSales_AndPassagesCoveredByThem()
    {
        await using var db = demo.Factory.CreateDbContext();
        var stored = await db.Sales.AsNoTracking().Where(s => s.OrganizationId == demo.Id).OrderBy(s => s.CounterCode).ThenBy(s => s.SaleNumber).ToListAsync();
        var keys = await db.Terminals.AsNoTracking().Where(t => t.OrganizationId == demo.Id && t.JournalPublicKey != null).ToDictionaryAsync(t => t.Code, t => t.JournalPublicKey!);
        foreach (var journal in stored.GroupBy(s => s.CounterCode))
        {
            var previous = SaleJournalFormat.GenesisHash;
            foreach (var (sale, index) in journal.Select((s, i) => (s, i)))
            {
                Assert.Equal((index + 1, previous), (sale.SaleNumber, sale.PreviousHash));
                Assert.True(SaleJournalFormat.VerifySignature(keys[sale.CounterCode], sale.Line, sale.Signature));
                previous = SaleJournalFormat.Hash(sale.Line);
                Assert.Equal(previous, sale.LineHash);
            }
        }

        var contracts = stored.ToDictionary(s => (s.CounterCode, s.SaleNumber));
        var taps = await db.EdgePassages.AsNoTracking().Where(p => p.OrganizationId == demo.Id).ToListAsync();
        Assert.All(taps, p => Assert.True(p.OccurredAt < Now && Clock.ServiceDayOf(p.OccurredAt) == p.ServiceDay));
        foreach (var tap in taps.Where(p => p.EdgeDecision == "ACCEPTED"))
        {
            var sale = contracts[(tap.ContractSaleEquipmentId!, tap.ContractSaleNumber!.Value)];
            Assert.Equal(tap.CardUid, sale.CardUid);
            Assert.True(tap.ServiceDay >= sale.FirstServiceDay && tap.ServiceDay <= sale.LastServiceDay);
            Assert.True(!sale.ProductCode!.StartsWith('L') || sale.ProductCode[1..].StartsWith(tap.LineId, StringComparison.Ordinal));
        }
    }
}
