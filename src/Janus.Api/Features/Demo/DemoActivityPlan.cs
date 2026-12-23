using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Janus.Api.Infrastructure.Persistence;
using Janus.CardSecurity;
using Janus.Domain.Catalog;
using Janus.Domain.Network;
using Janus.Domain.Sales;
using Janus.Domain.Subscriptions;

namespace Janus.Api.Features.Demo;

/// <summary>Tirages reproductibles : la même graine redonne la même démonstration. Aucun usage de sécurité.</summary>
public sealed class DemoDice(ulong seed)
{
    private ulong _state = seed == 0 ? 1 : seed;

    /// <summary>Nombre de 0 (compris) à 1 (exclu).</summary>
    public double Next()
    {
        _state ^= _state << 13;
        _state ^= _state >> 7;
        _state ^= _state << 17;
        return (_state >> 11) / (double)(1UL << 53);
    }

    /// <summary>Entier de 0 à <paramref name="count"/> exclu.</summary>
    public int Next(int count) => (int)(Next() * count);

    /// <summary>Rang tiré selon des poids.</summary>
    public int Pick(IReadOnlyList<double> weights)
    {
        ArgumentNullException.ThrowIfNull(weights);
        var target = Next() * weights.Sum();
        for (var i = 0; i < weights.Count - 1; i++)
        {
            target -= weights[i];
            if (target < 0)
                return i;
        }
        return weights.Count - 1;
    }
}

/// <summary>Taille de l'activité de démonstration.</summary>
/// <param name="Days">Nombre de journées, aujourd'hui compris.</param>
/// <param name="PassagesPerDay">Passages d'un jour ouvré ordinaire.</param>
/// <param name="Cards">Cartes en circulation à la fin.</param>
public sealed record DemoActivitySize(int Days, int PassagesPerDay, int Cards);

/// <summary>Vente de démonstration : une vraie ligne de journal, enchaînée et signée par la clé de son guichet.</summary>
public sealed record DemoSale(int Counter, SaleJournalLine Line, string Canonical, string Hash, string Signature, DateOnly ServiceDay);

/// <summary>Client d'un tarif réduit ou gratuit, déjà enregistré avec ses justificatifs, un par année scolaire.</summary>
public sealed record DemoBeneficiary(long HolderId, string ProfileCode, EndOfYear? EndOfYear, IReadOnlyList<(long ProofId, DateOnly LastValidDay)> Proofs);

/// <summary>Passage de démonstration.</summary>
public sealed record DemoPassage(DateTimeOffset At, DateOnly ServiceDay, string Terminal, string Line, string Section, string CardUid, string? Refusal, DemoSale? Contract);

/// <summary>
/// Une année d'activité fictive sur les lignes réelles du Grand Tunis : ventes signées, puis passages qui utilisent ces
/// abonnements. Les volumes sont inventés ; les règles ne le sont pas : chaque ligne de vente se vérifie comme une vraie, un
/// passage accepté cite toujours une vente dont l'abonnement couvre la journée et la ligne.
/// </summary>
public sealed class DemoActivityPlan
{
    /// <summary>Guichets de démonstration, avec leur part des ventes.</summary>
    public static IReadOnlyList<(string Code, string Label, double Share)> Counters { get; } =
    [
        ("GUICHET-BARCELONE", "Guichet Place de Barcelone", 0.27),
        ("GUICHET-REPUBLIQUE", "Guichet République", 0.21),
        ("GUICHET-MARINE", "Guichet Tunis Marine", 0.19),
        ("GUICHET-BARDO", "Guichet Bardo", 0.12),
        ("GUICHET-ARIANA", "Guichet Ariana", 0.12),
        ("GUICHET-MARSA", "Guichet La Marsa", 0.09)
    ];

    private static readonly Dictionary<string, double> LineShare = new(StringComparer.Ordinal)
    {
        ["1"] = 20.6, ["2"] = 29.2, ["3"] = 18.5, ["4"] = 39.7, ["5"] = 30.9, ["6"] = 26.4, ["TGM"] = 24.0,
        ["20B"] = 9.4, ["33"] = 7.8, ["51A"] = 8.6, ["104"] = 11.2, ["635"] = 6.1
    };

    /// <summary>Forme d'une journée ouvrée, de 5 h à minuit passé.</summary>
    private static readonly double[] HourShare = [1.3, 4.1, 6.9, 6.1, 3.8, 3.4, 4, 5.1, 5.4, 4.4, 4.6, 6.2, 6.9, 5.2, 3.2, 1.9, 1.1, 0.6, 0.3, 0.1];
    private const int FirstHour = 5;

    /// <summary>Dimanche, lundi, …, samedi.</summary>
    private static readonly double[] WeekdayShare = [0.41, 1, 0.99, 1.02, 0.97, 0.96, 0.7];

    private static readonly (string Reason, double Share)[] Refusals =
    [
        (SubscriptionValidationReasons.OutsidePerimeter, 0.3), (SubscriptionValidationReasons.SubscriptionNotInPeriod, 0.27), (SubscriptionValidationReasons.AlreadyValidated, 0.2),
        (SubscriptionValidationReasons.NoSubscription, 0.09), (SubscriptionValidationReasons.CardOpposed, 0.08), (EdgeAborted, 0.06)
    ];
    private const string EdgeAborted = Janus.Domain.EdgeSync.EdgeContractCodes.CardWriteAbortedReason;
    private const double RefusalShare = 0.027;
    private static readonly string[] Hubs = ["Marine", "Barcelone", "République", "Thameur"];

    private readonly DemoDice _dice = new(20261222);
    private readonly ServiceDayClock _clock;
    private readonly IReadOnlyList<DemoLine> _lines;
    private readonly SimulationKeySet _keys;
    private readonly HashSet<DateOnly> _holidays;
    private readonly Dictionary<string, double[]> _stopShare;
    private readonly ECDsa[] _signers;
    private readonly (long Number, string Hash)[] _positions = [.. Counters.Select(_ => (0L, SaleJournalFormat.GenesisHash))];
    private readonly List<CardState> _cards = [];
    private readonly Queue<DemoBeneficiary> _beneficiaries;

    private sealed class CardState(string uid)
    {
        public string Uid { get; } = uid;
        public long Counter { get; set; }
        public DemoSale? Contract { get; set; }
        public DateOnly NextPurchase { get; set; } = DateOnly.MaxValue;
        public string Product { get; set; } = "";
        public DemoBeneficiary? Beneficiary { get; init; }
        /// <summary>Fin des droits écrite sur la carte ; absente au plein tarif.</summary>
        public DateOnly? ProfileLast { get; set; }
    }

    /// <summary>Prépare la génération.</summary>
    public DemoActivityPlan(ServiceDayClock clock, IReadOnlyList<DemoLine> lines, IReadOnlyList<ECDsa> signers, SimulationKeySet keys, IEnumerable<DateOnly> holidays,
        IEnumerable<DemoBeneficiary>? beneficiaries = null)
    {
        _beneficiaries = new Queue<DemoBeneficiary>(beneficiaries ?? []);
        _clock = clock;
        _lines = lines;
        _keys = keys;
        _signers = [.. signers];
        _holidays = [.. holidays];
        _stopShare = lines.ToDictionary(l => l.Code, StopShares, StringComparer.Ordinal);
    }

    /// <summary>Code de la <paramref name="number"/>e borne d'une ligne.</summary>
    public static string TerminalCode(DemoLine line, int number)
    {
        ArgumentNullException.ThrowIfNull(line);
        var prefix = line.Mode switch { TransportModes.Metro => $"RAME-{line.Code}", TransportModes.Train => line.Code, _ => $"BUS-{line.Code}" };
        return string.Create(CultureInfo.InvariantCulture, $"{prefix}-{number:00}");
    }

    /// <summary>Nombre de bornes par ligne.</summary>
    public static int TerminalsOf(DemoLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return line.Mode == TransportModes.Bus ? 2 : 4;
    }

    /// <summary>Journées de l'activité : ventes et passages, dans l'ordre du temps. Rien n'est daté après <paramref name="now"/>.</summary>
    public IEnumerable<(DateOnly Day, IReadOnlyList<DemoSale> Sales, IReadOnlyList<DemoPassage> Passages)> Generate(DemoActivitySize size, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(size);
        var today = _clock.ServiceDayOf(now);
        for (var index = 0; index < size.Days; index++)
        {
            var day = today.AddDays(index - size.Days + 1);
            // La moitié des cartes existe dès le premier jour ; les autres arrivent au fil de l'année.
            var wanted = (int)Math.Ceiling(size.Cards * (0.5 + 0.5 * (index + 1) / size.Days));
            var sales = SellDay(day, wanted - _cards.Count, index, now);
            yield return (day, sales, PassDay(day, size.PassagesPerDay * (0.9 + 0.16 * index / size.Days), now));
        }
    }

    private List<DemoSale> SellDay(DateOnly day, int newCards, int index, DateTimeOffset now)
    {
        var buyers = new List<(DateTimeOffset At, CardState Card, bool IsNew)>();
        for (var i = 0; i < newCards; i++)
            buyers.Add((SaleTime(day), NewCard(), true));
        buyers.AddRange(_cards.Where(c => c.NextPurchase <= day).Select(card => (SaleTime(day), card, false)));

        var sales = new List<DemoSale>();
        foreach (var (at, card, isNew) in buyers.Where(b => b.At < now).OrderBy(b => b.At))
        {
            var counter = _dice.Pick([.. Counters.Select(c => c.Share)]);
            if (isNew)
            {
                sales.Add(AttributeProfile(SaleTypes.CardIssue, card, counter, at, day));
                _cards.Add(card);
            }
            // Un élève ou un étudiant ne reprend pas d'abonnement pendant les grandes vacances : il revient à la rentrée.
            if (card.Beneficiary?.EndOfYear is not null && !isNew && day.Month is 7 or 8)
            {
                card.NextPurchase = new DateOnly(day.Year, 9, 8).AddDays(_dice.Next(18));
                continue;
            }
            // Droits finis : le client revient avec un nouveau justificatif.
            if (card.ProfileLast < day)
                sales.Add(AttributeProfile(SaleTypes.ProfileRenewal, card, counter, at, day));
            // Au premier jour, les abonnements en cours ont commencé à des dates différentes : ils ne finissent pas tous ensemble.
            var product = DemoCatalogSeeder.DemoProducts.First(p => p.Code == card.Product);
            var last = day.AddDays(product.Days - 1 - (index == 0 ? _dice.Next(product.Days - 1) : 0));
            // Le titre ne dépasse jamais la fin des droits.
            if (card.ProfileLast is { } end && end < last)
                last = end;
            var sale = Sign(counter, at.AddMinutes(1), day, new SaleDraft(SaleTypes.Subscription, card, PriceOf(card, product.Code), product.Code, last));
            sales.Add(sale);
            card.Contract = sale;
            // Trois clients sur quatre reviennent dans les jours qui suivent la fin ; les autres laissent passer quelques semaines.
            card.NextPurchase = last.AddDays(_dice.Next() < 0.75 ? 1 + _dice.Next(4) : 12 + _dice.Next(40));
        }
        return sales;
    }

    private sealed record SaleDraft(string Type, CardState Card, int Amount, string? Product, DateOnly? Last, long? ProofId = null);

    /// <summary>Un client sur trois a un tarif réduit ou gratuit, tant qu'il reste des clients enregistrés.</summary>
    private CardState NewCard()
    {
        var beneficiary = _beneficiaries.Count > 0 && _dice.Next() < 0.34 ? _beneficiaries.Dequeue() : null;
        return new CardState(NewUid()) { Product = beneficiary is null ? ChooseProduct() : "RESEAU-30", Beneficiary = beneficiary };
    }

    /// <summary>
    /// Émission de la carte ou renouvellement des droits : c'est là que le justificatif est présenté. Rarement, l'agent oublie de
    /// l'enregistrer.
    /// </summary>
    private DemoSale AttributeProfile(string type, CardState card, int counter, DateTimeOffset at, DateOnly day)
    {
        long? proofId = null;
        if (card.Beneficiary is { } client)
        {
            card.ProfileLast = client.EndOfYear is { } end ? ProfileEndRule.EndOfYearAfter(day, end) : ProfileEndRule.FreeEnd(day, client.Proofs[^1].LastValidDay);
            if (_dice.Next() >= 0.015)
                proofId = client.Proofs.Where(p => p.LastValidDay >= day).Select(p => (long?)p.ProofId).FirstOrDefault();
        }
        return Sign(counter, at, day, new SaleDraft(type, card, 0, null, null, proofId));
    }

    private static int PriceOf(CardState card, string product)
    {
        var (civil, school, university) = DemoCatalogSeeder.DemoPrices[product];
        return card.Beneficiary?.ProfileCode switch { null => civil, "SCOLAIRE" => school, "UNIVERSITAIRE" => university, _ => 0 };
    }

    private DemoSale Sign(int counter, DateTimeOffset at, DateOnly day, SaleDraft draft)
    {
        var (number, previous) = _positions[counter];
        var code = Counters[counter].Code;
        var line = new SaleJournalLine
        {
            CounterCode = code, SaleNumber = number + 1, PreviousHash = previous, SoldAt = at, Type = draft.Type, CardUid = draft.Card.Uid,
            HolderId = draft.Card.Beneficiary?.HolderId, ProofId = draft.ProofId, ProfileCode = draft.Card.Beneficiary?.ProfileCode ?? "CIVIL",
            ProfileLastServiceDay = draft.Card.ProfileLast, AmountMillimes = draft.Amount
        };
        if (draft.Type == SaleTypes.CardIssue)
            line = line with { CardLastServiceDay = day.AddYears(8) };
        else
        {
            var write = new SealedCardWrite(at, code, ++draft.Card.Counter, number + 1, 0);
            line = line with
            {
                CardCounter = draft.Card.Counter,
                KeyVersion = _keys.KeyVersion,
                CardSeal = Convert.ToHexString(JanusCardSeals.ComputeCardWriteSeal(JanusCardKeys.DeriveCardKey(_keys.MacMasterKey(), draft.Card.Uid), draft.Card.Uid, write))
            };
        }
        if (draft.Product is not null)
            line = line with { ProductCode = draft.Product, ContractIndex = 0, FirstServiceDay = day, LastServiceDay = draft.Last, GridVersion = 1 };
        var canonical = SaleJournalFormat.Canonical(line);
        var hash = SaleJournalFormat.Hash(canonical);
        _positions[counter] = (number + 1, hash);
        return new DemoSale(counter, line, canonical, hash, SaleJournalFormat.Sign(_signers[counter], canonical), day);
    }

    private List<DemoPassage> PassDay(DateOnly day, double ordinary, DateTimeOffset now)
    {
        var rest = day.DayOfWeek == DayOfWeek.Sunday || _holidays.Contains(day);
        var share = _holidays.Contains(day) ? 0.47 : WeekdayShare[(int)day.DayOfWeek];
        // Été plus calme, rentrée chargée ; une petite variation d'un jour à l'autre.
        var season = 1 - 0.14 * Math.Exp(-Math.Pow((day.DayOfYear - 213) / 28.0, 2)) + 0.05 * Math.Exp(-Math.Pow((day.DayOfYear - 275) / 30.0, 2));
        var count = (int)Math.Round(ordinary * share * season * (0.96 + 0.08 * _dice.Next()));
        var holders = _cards.Where(c => c.Contract is not null && c.Contract.Line.LastServiceDay >= day && (rest || c.Product != "L3-DIM-30")).ToList();
        var passages = new List<DemoPassage>(count);
        if (holders.Count == 0)
            return passages;
        var weights = _lines.Select(l => LineShare.GetValueOrDefault(l.Code, 1) * (l.Code == "TGM" && rest ? 1.45 : 1)).ToArray();
        for (var i = 0; i < count; i++)
        {
            var at = PassageTime(day);
            if (at >= now)
                continue;
            passages.Add(OnePassage(day, at, holders, weights));
        }
        passages.Sort((a, b) => a.At.CompareTo(b.At));
        return passages;
    }

    private DemoPassage OnePassage(DateOnly day, DateTimeOffset at, List<CardState> holders, double[] weights)
    {
        var card = holders[_dice.Next(holders.Count)];
        var perimeter = DemoCatalogSeeder.DemoProducts.First(p => p.Code == card.Product).Line;
        var refusal = _dice.Next() < RefusalShare ? Refusals[_dice.Pick([.. Refusals.Select(r => r.Share)])].Reason : null;
        // Un abonnement d'une ligne ne passe que sur elle : ailleurs, la borne refuse.
        if (refusal == SubscriptionValidationReasons.OutsidePerimeter && perimeter is null)
            refusal = SubscriptionValidationReasons.SubscriptionNotInPeriod;
        var line = _lines[_dice.Pick(weights)];
        if (perimeter is not null && refusal != SubscriptionValidationReasons.OutsidePerimeter)
            line = _lines.First(l => l.Code == perimeter);
        else if (perimeter == line.Code)
            line = _lines.First(l => l.Code != perimeter);
        var stop = _dice.Pick(_stopShare[line.Code]);
        // Une carte retirée trop tôt est une décision favorable dont l'écriture n'a pas abouti : elle cite encore l'abonnement.
        var contract = refusal is null or EdgeAborted ? card.Contract : null;
        return new DemoPassage(at, day, TerminalCode(line, 1 + _dice.Next(TerminalsOf(line))), line.Code, DemoNetworkSeeder.SectionCode(stop + 1), card.Uid, refusal, contract);
    }

    private DateTimeOffset PassageTime(DateOnly day)
    {
        var hour = FirstHour + _dice.Pick(HourShare) - _clock.EndTime.Hours;
        return _clock.StartOf(day).AddHours(hour).AddSeconds(_dice.Next(3600)).AddMilliseconds(_dice.Next(1000)).ToUniversalTime();
    }

    /// <summary>Heure d'ouverture des guichets : de 7 h à 19 h.</summary>
    private DateTimeOffset SaleTime(DateOnly day) => _clock.StartOf(day).AddHours(7 - _clock.EndTime.Hours).AddSeconds(_dice.Next(12 * 3600 - 120)).ToUniversalTime();

    private string ChooseProduct() => _dice.Next() switch { < 0.76 => "RESEAU-30", < 0.86 => "RESEAU-365", < 0.92 => "L4-30", < 0.96 => "L4-7", _ => "L3-DIM-30" };

    private string NewUid() => "04DE" + ((long)(_dice.Next() * 1099511627776)).ToString("X10", CultureInfo.InvariantCulture);

    private static double[] StopShares(DemoLine line) =>
    [
        .. line.Stops.Select((stop, index) =>
        {
            var hash = SHA256.HashData(Encoding.UTF8.GetBytes(line.Code + "/" + stop));
            var share = 0.35 + hash[0] / 255.0;
            if (Hubs.Any(hub => stop.Contains(hub, StringComparison.Ordinal)))
                share *= 2.3;
            return index == line.Stops.Count - 1 ? share * 1.5 : share;
        })
    ];
}
