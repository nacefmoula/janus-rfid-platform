using Janus.Domain.Offline;
using Janus.Domain.Validations;
using Janus.Edge.Hardware;
using Janus.Edge.Processing;

namespace Janus.Edge.Conformance;

/// <summary>
/// Kit de conformité de la borne (ADR-009 §6, DT §15.2) : les cas d'erreur volontaires, exécutés d'abord
/// en simulation, puis rejoués tels quels contre le lecteur et le SAM réels (lot 6E). Chaque banc en dérive
/// et fournit son <see cref="IConformanceTestBed"/>.
/// </summary>
/// <remarks>
/// Les cas suivent l'ordre de l'ADR : carte clonée, compteur qui recule, carte retirée pendant l'écriture,
/// journalisation « en cours » puis « confirmé », SAM absent, horloge décalée, liste périmée, action de recharge
/// en attente, puis les invariants et la limite connue du redémarrage.
/// </remarks>
public abstract class EdgeConformanceKit
{
    /// <summary>Heure de départ de chaque cas.</summary>
    protected static readonly DateTimeOffset T0 = new(2026, 12, 7, 8, 0, 0, TimeSpan.Zero);
    /// <summary>UID des cartes du kit.</summary>
    protected const string Uid = "04A1B2C3D4E5F6";
    /// <summary>Tarif urbain standard en zone Z1.</summary>
    protected const int Fare = 1_500;
    private const string GridVersion = "2026-12-v1";
    private const long ListVersion = 7;

    private static readonly FareGrid Grid = new(GridVersion,
    [
        new FareGridEntry("Z1", "URBAN", "STANDARD", Fare),
        new FareGridEntry("Z1", "URBAN", "STUDENT", 700),
    ]);

    private IConformanceTestBed? _bed;

    /// <summary>Crée le banc d'un cas ; appelé une fois par cas.</summary>
    protected abstract IConformanceTestBed CreateTestBed();

    /// <summary>Banc du cas courant.</summary>
    protected IConformanceTestBed Bed => _bed ??= CreateTestBed();

    // ---- K01 : carte clonée ----

    /// <summary>K01. Copie de l'UID et du contenu sans les clés : refus, rien n'est écrit.</summary>
    [Fact]
    public void K01_CloneWithoutTheKeys_IsRefusedAndNeverWritten()
    {
        var borne = StartBorne();
        var clone = Bed.ForgeCloneWithoutKeys(Issue(wallet: 10_000));

        var outcome = borne.Tap(clone, Data());

        Assert.Equal(new PassengerSignal(false, OfflineValidationReasons.CardNotAuthenticated), outcome.Signal);
        Assert.Null(outcome.Proof);
        Assert.Equal(new ConformanceCardState(10_000, 0, 0, 0), Bed.Inspect(clone));
        var entry = Assert.Single(borne.Journal.Entries);
        Assert.Equal(EdgeJournalStatus.Final, entry.Status);
        Assert.Equal(Uid, entry.CardUid);
        Assert.Null(entry.CardTransactionCounter);
        Assert.Null(borne.CounterHistory.LastKnown(Uid));
    }

    // ---- K02 et K03 : compteur qui recule (correction 2 et décision 3 du propriétaire) ----

    /// <summary>
    /// K02. Carte remise à un état antérieur, présentée à la borne qui a vu l'état suivant. Le SAM seul ne peut
    /// pas le voir (la copie est authentique) : c'est la comparaison avec le dernier compteur connu de la borne
    /// qui la refuse, sans rien écrire, et journalise l'anomalie.
    /// </summary>
    [Fact]
    public void K02_CardRestoredToAnEarlierState_IsRefusedByTheBorneThatSawALaterCounter()
    {
        var borne = StartBorne();
        var card = Issue(wallet: 10_000);
        var earlierState = Bed.CaptureState(card);

        Assert.True(borne.Tap(card, Data()).Decision.IsAccepted);
        Assert.Equal(1, borne.CounterHistory.LastKnown(Uid));

        borne.Clock.Now = T0.AddMinutes(5);
        var outcome = borne.Tap(earlierState, Data());

        Assert.Equal(new PassengerSignal(false, OfflineValidationReasons.CardCounterRewind), outcome.Signal);
        Assert.Null(outcome.Proof);
        Assert.Equal(new ConformanceCardState(10_000, 0, 0, 0), Bed.Inspect(earlierState));
        var entry = borne.Journal.Entries[^1];
        Assert.Equal(EdgeJournalStatus.Final, entry.Status);
        Assert.Equal(OfflineValidationReasons.CardCounterRewind, entry.Reason);
        Assert.True(entry.Markers.HasFlag(OfflinePassageMarkers.CounterRewind));
        Assert.Equal(0, entry.CardTransactionCounter);
        Assert.Equal(1, entry.LastKnownCardCounter);
        Assert.Equal(1, borne.CounterHistory.LastKnown(Uid));
    }

    /// <summary>
    /// K03. Le même recul, mais par rapport à une écriture faite par une autre borne : la borne qui voit la copie
    /// ne connaît pas le compteur suivant, elle accepte. Seule la plateforme (lot 6B), qui réunit les journaux,
    /// peut le détecter : chaque événement porte le compteur lu, et deux écritures confirmées aboutissent au même
    /// compteur. Ce critère ne dépend pas de l'ordre d'arrivée des lots.
    /// </summary>
    [Fact]
    public void K03_RewindAgainstAnotherBornesWrite_IsOnlyVisibleToThePlatform()
    {
        var clock = new ManualClock(T0);
        var busA = StartBorne("BUS-001", clock);
        var busB = StartBorne("BUS-002", clock);
        var card = Issue(wallet: 10_000);
        var earlierState = Bed.CaptureState(card);

        Assert.True(busA.Tap(card, Data()).Decision.IsAccepted);
        clock.Now = T0.AddMinutes(5);
        var onB = busB.Tap(earlierState, Data(), line: "L1");

        Assert.Equal(OfflineValidationReasons.WalletDebited, onB.Decision.Reason);
        var writeOnA = Assert.Single(busA.Journal.Entries);
        var writeOnB = Assert.Single(busB.Journal.Entries);
        Assert.Null(writeOnB.LastKnownCardCounter);

        // Ce que fera la plateforme avec les deux journaux réunis.
        Assert.Equal(CardCounterCheck.Rewound, CardCounterPolicy.Compare(writeOnB.CardTransactionCounter!.Value, writeOnA.Proof!.TransactionCounter));
        Assert.Equal(writeOnA.Proof.TransactionCounter, writeOnB.Proof!.TransactionCounter);
    }

    // ---- K04 à K07 : écriture carte et journal (décisions 1 et 2 du propriétaire) ----

    /// <summary>K04. Carte retirée pendant l'écriture : journal « en cours » puis « abandonné », carte inchangée ; la présentation suivante débite une seule fois.</summary>
    [Fact]
    public void K04_CardRemovedDuringTheWrite_NothingIsWrittenAndTheNextTapDebitsOnce()
    {
        var borne = StartBorne();
        var card = Issue(wallet: 10_000);
        Bed.TearDuringNextWrite(card);

        var torn = borne.Tap(card, Data(Action(1, 1_000)));

        Assert.Equal(new PassengerSignal(false, EdgeSignalReasons.CardWriteAborted), torn.Signal);
        Assert.False(torn.EquipmentFault);
        Assert.Equal(new ConformanceCardState(10_000, 0, 0, 0), Bed.Inspect(card));
        var aborted = Assert.Single(borne.Journal.Entries);
        Assert.Equal(EdgeJournalStatus.Aborted, aborted.Status);
        Assert.Equal(EdgeJournalEventType.CardWriteAborted, aborted.EventType);
        Assert.Equal(EdgeSignalReasons.CardWriteAborted, aborted.AbortReason);
        Assert.Null(aborted.Proof);
        Assert.Equal(0, borne.CounterHistory.LastKnown(Uid));

        var retry = borne.Tap(card, Data(Action(1, 1_000)));

        Assert.True(retry.Decision.IsAccepted);
        Assert.Equal(new ConformanceCardState(10_000 + 1_000 - Fare, 1, 1, 1), Bed.Inspect(card));
        Assert.Equal(EdgeJournalStatus.Confirmed, borne.Journal.Entries[^1].Status);
    }

    /// <summary>
    /// K05. Ordre de la journalisation : l'événement est inscrit « en cours » alors que la carte n'est pas encore
    /// écrite, puis « confirmé » avec la preuve de la carte, et le signal n'est allumé qu'après la confirmation.
    /// </summary>
    [Fact]
    public void K05_InProgressBeforeTheCardWrite_ConfirmedWithAVerifiedProof_ThenTheSignal()
    {
        var borne = StartBorne();
        var card = Issue(wallet: 10_000);
        ConformanceCardState? cardAtBegin = null;
        EdgeJournalStatus? statusAtBegin = null;
        borne.Journal.AfterBegin = entry =>
        {
            statusAtBegin = entry.Status;
            cardAtBegin = Bed.Inspect(card);
        };

        var outcome = borne.Tap(card, Data());

        Assert.Equal(EdgeJournalStatus.InProgress, statusAtBegin);
        Assert.Equal(new ConformanceCardState(10_000, 0, 0, 0), cardAtBegin);
        Assert.Equal(new ConformanceCardState(10_000 - Fare, 1, 0, 1), Bed.Inspect(card));

        var entry = Assert.Single(borne.Journal.Entries);
        Assert.Equal(EdgeJournalStatus.Confirmed, entry.Status);
        Assert.Equal(EdgeJournalEventType.Validation, entry.EventType);
        Assert.Equal(outcome.JournalSequence, entry.Sequence);
        Assert.Equal(Uid, entry.CardUid);
        Assert.Equal(borne.EquipmentId, entry.EquipmentId);
        Assert.Equal(T0, entry.OccurredAt);
        Assert.Equal(PassageUsage.Wallet, entry.Usage);
        Assert.Equal(Fare, entry.DebitMillimes);
        Assert.Equal(GridVersion, entry.FareGridVersion);
        Assert.Equal(ListVersion, entry.ListVersion);
        Assert.Equal(10_000, entry.WalletBeforeMillimes);
        Assert.Equal(10_000 - Fare, entry.WalletAfterMillimes);
        Assert.Equal(0, entry.CardTransactionCounter);
        Assert.Equal(1, entry.Proof!.TransactionCounter);
        Assert.True(Bed.SecureModule.VerifyTransactionMac(Uid, new TransactionContext(entry.OccurredAt, entry.EquipmentId), entry.Proof));
        Assert.Equal(1, borne.CounterHistory.LastKnown(Uid));

        var signal = Assert.Single(borne.Signals);
        Assert.Equal(new PassengerSignal(true, OfflineValidationReasons.WalletDebited), signal.Signal);
        Assert.Equal(EdgeJournalStatus.Confirmed, Assert.Single(signal.JournalAtSignal).Status);
    }

    /// <summary>K06. Journal indisponible avant l'écriture : la carte n'est jamais débitée, signal rouge, borne en défaut.</summary>
    [Fact]
    public void K06_JournalUnavailableBeforeTheWrite_TheCardIsNeverDebited()
    {
        var borne = StartBorne();
        borne.Journal.IsAvailable = false;
        var card = Issue(wallet: 10_000);

        var outcome = borne.Tap(card, Data(Action(1, 1_000)));

        Assert.Equal(new PassengerSignal(false, EdgeSignalReasons.JournalUnavailable), outcome.Signal);
        Assert.True(outcome.EquipmentFault);
        Assert.Null(outcome.JournalSequence);
        Assert.Equal(new ConformanceCardState(10_000, 0, 0, 0), Bed.Inspect(card));
        Assert.Empty(borne.Journal.Entries);
    }

    /// <summary>K07. Journal indisponible après l'écriture : le voyageur a payé, signal vert, borne en défaut, trace « en cours ».</summary>
    [Fact]
    public void K07_JournalFailsAfterTheWrite_GreenWithEquipmentFaultAndAnInProgressTrace()
    {
        var borne = StartBorne();
        borne.Journal.AfterBegin = _ => borne.Journal.IsAvailable = false;
        var card = Issue(wallet: 10_000);

        var outcome = borne.Tap(card, Data());

        Assert.Equal(new PassengerSignal(true, OfflineValidationReasons.WalletDebited), outcome.Signal);
        Assert.True(outcome.EquipmentFault);
        Assert.Equal(new ConformanceCardState(10_000 - Fare, 1, 0, 1), Bed.Inspect(card));
        var entry = Assert.Single(borne.Journal.Entries);
        Assert.Equal(EdgeJournalStatus.InProgress, entry.Status);
        Assert.Equal(10_000 - Fare, entry.WalletAfterMillimes);
        Assert.Equal(1, borne.CounterHistory.LastKnown(Uid));
    }

    // ---- K08 : SAM absent ----

    /// <summary>K08. SAM absent : refus avec sa propre raison (incident d'exploitation), rien n'est écrit.</summary>
    [Fact]
    public void K08_SecureModuleUnavailable_IsRefusedWithItsOwnReasonAndNothingIsWritten()
    {
        var borne = StartBorne();
        Bed.SetSecureModuleAvailable(false);
        var card = Issue(wallet: 10_000);

        var outcome = borne.Tap(card, Data());

        Assert.Equal(new PassengerSignal(false, OfflineValidationReasons.SamUnavailable), outcome.Signal);
        Assert.Equal(new ConformanceCardState(10_000, 0, 0, 0), Bed.Inspect(card));
        Assert.Equal(EdgeJournalStatus.Final, Assert.Single(borne.Journal.Entries).Status);
    }

    // ---- K09 : horloge décalée ----

    /// <summary>
    /// K09. Deux véhicules dont les horloges diffèrent. Écart de 50 s, sous la fenêtre anti-retour de 60 s :
    /// le passage écrit « dans le futur » par le véhicule en avance bloque encore. Écart de 90 s, au-delà
    /// de la fenêtre mais sous la tolérance d'horloge de 2 min (seuil de l'anomalie <c>CLOCK_SKEW</c>) :
    /// l'anti-retour d'un véhicule à l'autre n'est plus garanti (limite connue, ADR-009 §3.2).
    /// </summary>
    [Theory]
    [InlineData(50, true)]
    [InlineData(90, false)]
    public void K09_ClockSkewBetweenVehicles_AntiPassbackHoldsOnlyUnderItsWindow(int aheadSeconds, bool blocked)
    {
        var aheadBus = StartBorne("BUS-001", new ManualClock(T0.AddSeconds(aheadSeconds)));
        var onTimeBus = StartBorne("BUS-002", new ManualClock(T0.AddSeconds(5)));
        var card = Issue(wallet: 10_000);

        Assert.True(aheadBus.Tap(card, Data()).Decision.IsAccepted);
        var second = onTimeBus.Tap(card, Data());

        if (blocked)
        {
            Assert.Equal(OfflineValidationReasons.AlreadyValidated, second.Decision.Reason);
            Assert.Equal(10_000 - Fare, Bed.Inspect(card).WalletMillimes);
        }
        else
        {
            Assert.Equal(OfflineValidationReasons.WalletDebited, second.Decision.Reason);
            Assert.Equal(10_000 - (2 * Fare), Bed.Inspect(card).WalletMillimes);
        }
    }

    // ---- K10 : listes périmées ----

    /// <summary>K10. Listes de plus de 24 h : la borne décide quand même (mode dégradé) et marque le passage.</summary>
    [Fact]
    public void K10_StaleLists_TheBorneStillDecidesAndMarksThePassage()
    {
        var borne = StartBorne();
        var card = Issue(wallet: 10_000);

        var outcome = borne.Tap(card, DataWith(listsIssuedAt: T0.AddHours(-25)));

        Assert.True(outcome.Decision.IsAccepted);
        Assert.True(Assert.Single(borne.Journal.Entries).Markers.HasFlag(OfflinePassageMarkers.ListsStale));
    }

    // ---- K11 et K12 : actions de recharge en attente (correction 1 du propriétaire) ----

    /// <summary>K11. Actions en attente sur un passage accepté : crédits et débit dans une seule écriture carte, un seul événement.</summary>
    [Fact]
    public void K11_PendingActionsOnAnAcceptedPassage_CreditsAndDebitInOneCardTransaction()
    {
        var borne = StartBorne();
        var card = Issue(wallet: 1_000);

        var outcome = borne.Tap(card, Data(Action(1, 2_000), Action(2, 3_000)));

        Assert.True(outcome.Decision.IsAccepted);
        Assert.Equal(new ConformanceCardState(1_000 + 5_000 - Fare, 1, 2, 1), Bed.Inspect(card));
        Assert.Equal(new CardTransactionProof(1, outcome.Proof!.TransactionMac, outcome.Proof.KeyVersion, 1_000, 4_500, 2), outcome.Proof);
        var entry = Assert.Single(borne.Journal.Entries);
        Assert.Equal(EdgeJournalEventType.Validation, entry.EventType);
        Assert.Equal(EdgeJournalStatus.Confirmed, entry.Status);
        Assert.Equal([1L, 2L], entry.AppliedActionNumbers);
    }

    /// <summary>
    /// K12. Carte refusée après l'application d'une action (solde encore insuffisant, ou tarif introuvable) :
    /// l'action est écrite sur la carte et journalisée « action appliquée », « en cours » puis « confirmée »,
    /// avec une preuve vérifiable ; le signal reste rouge.
    /// </summary>
    [Theory]
    [InlineData("STANDARD", OfflineValidationReasons.InsufficientFunds)]
    [InlineData("SENIOR", OfflineValidationReasons.FareNotFound)]
    public void K12_RefusedCardWithAnAppliedAction_IsCreditedAndJournaledAsActionApplied(string profile, string reason)
    {
        var borne = StartBorne();
        var card = Issue(wallet: 0, profile: profile);
        EdgeJournalStatus? statusAtBegin = null;
        borne.Journal.AfterBegin = entry => statusAtBegin = entry.Status;

        var outcome = borne.Tap(card, Data(Action(1, 1_000)));

        Assert.Equal(new PassengerSignal(false, reason), outcome.Signal);
        Assert.Equal(new ConformanceCardState(1_000, 1, 1, 0), Bed.Inspect(card));
        Assert.Equal(EdgeJournalStatus.InProgress, statusAtBegin);
        var entry = Assert.Single(borne.Journal.Entries);
        Assert.Equal(EdgeJournalEventType.ActionApplied, entry.EventType);
        Assert.Equal(EdgeJournalStatus.Confirmed, entry.Status);
        Assert.Equal(ValidationDecision.Rejected, entry.Decision);
        Assert.Equal([1L], entry.AppliedActionNumbers);
        Assert.Equal(0, entry.DebitMillimes);
        Assert.Equal(1, entry.Proof!.LastAppliedActionNumber);
        Assert.True(Bed.SecureModule.VerifyTransactionMac(Uid, new TransactionContext(entry.OccurredAt, entry.EquipmentId), entry.Proof));
        Assert.Equal(reason == OfflineValidationReasons.FareNotFound, entry.Markers.HasFlag(OfflinePassageMarkers.FareNotFound));
    }

    /// <summary>K12 bis. Carte refusée avant l'étape 5 (ici en opposition) : les actions ne sont pas appliquées, elles restent en attente.</summary>
    [Fact]
    public void K12bis_CardRefusedBeforeTheActionStep_KeepsItsActionsPending()
    {
        var borne = StartBorne();
        var card = Issue(wallet: 0);

        var outcome = borne.Tap(card, DataWith(opposedCards: [Uid], actions: [Action(1, 1_000)]));

        Assert.Equal(OfflineValidationReasons.CardOpposed, outcome.Decision.Reason);
        Assert.Equal(new ConformanceCardState(0, 0, 0, 0), Bed.Inspect(card));
        var entry = Assert.Single(borne.Journal.Entries);
        Assert.Equal(EdgeJournalEventType.Validation, entry.EventType);
        Assert.Equal(EdgeJournalStatus.Final, entry.Status);
        Assert.Empty(entry.AppliedActionNumbers);
    }

    // ---- K13 : invariants ----

    /// <summary>
    /// K13. Sur une suite de passages variés : séquences strictement croissantes et identifiants uniques ;
    /// chaque carte lue porte son compteur ; chaque écriture confirmée a une preuve vérifiée par le SAM dont le
    /// compteur suit le compteur lu ; chaque signal suit un journal où l'événement n'est plus « en cours ».
    /// </summary>
    [Fact]
    public void K13_Invariants_OverAMixOfPassages()
    {
        var borne = StartBorne();
        var card = Issue(wallet: 2_000);
        var clone = Bed.ForgeCloneWithoutKeys(card);

        borne.Tap(card, Data());                                    // porte-monnaie
        borne.Clock.Now = T0.AddSeconds(20);
        borne.Tap(card, Data());                                    // anti-retour
        borne.Tap(clone, Data());                                   // clone
        borne.Clock.Now = T0.AddMinutes(5);
        Bed.TearDuringNextWrite(card);
        borne.Tap(card, Data(Action(1, 3_000)));                    // carte retirée
        borne.Tap(card, Data(Action(1, 3_000)));                    // action puis débit
        borne.Clock.Now = T0.AddMinutes(10);
        borne.Tap(card, DataWith(opposedEquipments: [borne.EquipmentId])); // équipement en opposition

        var entries = borne.Journal.Entries;
        Assert.Equal(6, entries.Count);
        Assert.Equal(Enumerable.Range(1, 6).Select(i => (long)i), entries.Select(e => e.Sequence));
        Assert.Equal(entries.Count, entries.Select(e => e.EventId).Distinct().Count());
        Assert.All(entries.Where(e => e.Reason != OfflineValidationReasons.CardNotAuthenticated),
            e => Assert.NotNull(e.CardTransactionCounter));
        Assert.All(entries.Where(e => e.Status == EdgeJournalStatus.Confirmed), e =>
        {
            Assert.Equal(e.CardTransactionCounter + 1, e.Proof!.TransactionCounter);
            Assert.True(Bed.SecureModule.VerifyTransactionMac(e.CardUid, new TransactionContext(e.OccurredAt, e.EquipmentId), e.Proof));
        });
        Assert.All(borne.Signals, s => Assert.NotEqual(EdgeJournalStatus.InProgress, s.JournalAtSignal[^1].Status));
        Assert.Equal(new ConformanceCardState(2_000 - Fare + 3_000 - Fare, 2, 1, 2), Bed.Inspect(card));
    }

    // ---- K14 : redémarrage de la borne ----

    /// <summary>
    /// K14. Redémarrage de la borne. Tant que l'historique des compteurs est en mémoire, il est perdu :
    /// la carte remise à un état antérieur est alors acceptée par la même borne (limite connue jusqu'au lot 6C,
    /// rattrapée par la plateforme comme en K03). Avec un historique persistant, elle est refusée comme en K02.
    /// </summary>
    [Fact]
    public void K14_BorneRestart_TheLastKnownCounterSurvivesOnlyAPersistentHistory()
    {
        var borne = StartBorne();
        var card = Issue(wallet: 10_000);
        var earlierState = Bed.CaptureState(card);
        Assert.True(borne.Tap(card, Data()).Decision.IsAccepted);

        var restarted = borne.Restart();
        restarted.Clock.Now = T0.AddMinutes(5);
        var outcome = restarted.Tap(earlierState, Data());

        if (restarted.CounterHistory.SurvivesRestart)
        {
            Assert.Equal(OfflineValidationReasons.CardCounterRewind, outcome.Decision.Reason);
            Assert.Equal(1, Assert.Single(restarted.Journal.Entries).LastKnownCardCounter);
        }
        else
        {
            Assert.Equal(OfflineValidationReasons.WalletDebited, outcome.Decision.Reason);
            var entry = Assert.Single(restarted.Journal.Entries);
            Assert.Null(entry.LastKnownCardCounter);
            Assert.Equal(0, entry.CardTransactionCounter);
        }
    }

    // ---- Outils ----

    /// <summary>Démarre une borne du banc courant.</summary>
    protected ConformanceBorne StartBorne(string equipmentId = "BUS-001", ManualClock? clock = null) =>
        new(Bed, equipmentId, clock ?? new ManualClock(T0));

    /// <summary>Émet une carte du kit, valable un an.</summary>
    protected IConformanceCard Issue(int wallet, string profile = "STANDARD") =>
        Bed.Issue(new ConformanceCardSpec { Uid = Uid, ProfileCode = profile, CardExpiresAt = T0.AddYears(1), WalletMillimes = wallet });

    /// <summary>Action de recharge en attente pour la carte du kit.</summary>
    protected static PendingRechargeAction Action(long number, int amountMillimes) => new(Uid, number, amountMillimes);

    /// <summary>Données de décision de la borne.</summary>
    protected static EdgeDecisionData Data(params PendingRechargeAction[] actions) => DataWith(actions: actions);

    /// <summary>Données de décision de la borne, avec listes paramétrées.</summary>
    protected static EdgeDecisionData DataWith(
        DateTimeOffset? listsIssuedAt = null,
        IReadOnlyList<string>? opposedCards = null,
        IReadOnlyList<string>? opposedEquipments = null,
        IReadOnlyList<PendingRechargeAction>? actions = null) =>
        new(new EdgeLists(ListVersion, listsIssuedAt ?? T0.AddHours(-1), opposedCards ?? [], opposedEquipments ?? [], actions ?? []),
            Grid, OfflineRuleSettings.Default);
}
