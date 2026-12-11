using Janus.Domain.Offline;
using Janus.Domain.Subscriptions;
using Janus.Domain.Validations;
using Janus.Edge.Hardware;
using Janus.Edge.Processing;

namespace Janus.Edge.Conformance;

/// <summary>
/// Kit de conformité de la borne (ADR-009 §6, DT §15.2 ; modèle sans porte-monnaie de l'ADR-010 au lot 7.0b) :
/// les cas d'erreur volontaires, exécutés d'abord en simulation, puis rejoués tels quels contre le lecteur et le
/// SAM réels (lot 6E). Chaque banc en dérive et fournit son <see cref="IConformanceTestBed"/>.
/// </summary>
/// <remarks>
/// Les cas suivent l'ordre de l'ADR-009 : carte clonée, compteur qui recule, carte retirée pendant l'écriture,
/// journalisation « en cours » puis « confirmé », SAM absent, horloge décalée, liste périmée, invariants et limite
/// connue du redémarrage ; puis ceux de l'ADR-010 : données de la carte modifiées ou copiées, compteur à 0 après
/// l'émission, journée de service, périmètre et variante ; enfin l'écriture au guichet sur une carte émise (K21, K22, lot 7.2b). Les cas K11, K12 et K12 bis (actions de recharge) ont
/// disparu avec le porte-monnaie.
/// </remarks>
public abstract class EdgeConformanceKit
{
    /// <summary>Heure de départ de chaque cas : lundi 7 décembre 2026, 9 h à Tunis.</summary>
    protected static readonly DateTimeOffset T0 = new(2026, 12, 7, 8, 0, 0, TimeSpan.Zero);
    /// <summary>UID des cartes du kit.</summary>
    protected const string Uid = "04A1B2C3D4E5F6";
    /// <summary>Vente des abonnements du kit.</summary>
    protected static readonly SaleReference Sale = new("GUICHET-01", 41);
    private const long ListVersion = 7;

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
        var clone = Bed.ForgeCloneWithoutKeys(Issue());

        var outcome = borne.Tap(clone, Data());

        Assert.Equal(new PassengerSignal(false, SubscriptionValidationReasons.CardNotAuthenticated), outcome.Signal);
        Assert.Null(outcome.Proof);
        Assert.Equal(new ConformanceCardState(0, 0), Bed.Inspect(clone));
        var entry = Assert.Single(borne.Journal.Entries);
        Assert.Equal(EdgeJournalStatus.Final, entry.Status);
        Assert.Equal(Uid, entry.CardUid);
        Assert.Null(entry.CardTransactionCounter);
        Assert.Null(borne.CounterHistory.LastKnown(Uid));
    }

    // ---- K02 et K03 : compteur qui recule (correction 2 et décision 3 du propriétaire) ----

    /// <summary>
    /// K02. Carte remise à un état antérieur, présentée à la borne qui a vu l'état suivant. Le SAM seul ne peut
    /// pas le voir (la copie est authentique, ses sceaux aussi) : c'est la comparaison avec le dernier compteur connu
    /// de la borne qui la refuse, sans rien écrire, et journalise l'anomalie.
    /// </summary>
    [Fact]
    public void K02_CardRestoredToAnEarlierState_IsRefusedByTheBorneThatSawALaterCounter()
    {
        var borne = StartBorne();
        var card = Issue();
        var earlierState = Bed.CaptureState(card);

        Assert.True(borne.Tap(card, Data()).Decision.IsAccepted);
        Assert.Equal(1, borne.CounterHistory.LastKnown(Uid));

        borne.Clock.Now = T0.AddMinutes(5);
        var outcome = borne.Tap(earlierState, Data());

        Assert.Equal(new PassengerSignal(false, SubscriptionValidationReasons.CardCounterRewind), outcome.Signal);
        Assert.Null(outcome.Proof);
        Assert.Equal(new ConformanceCardState(0, 0), Bed.Inspect(earlierState));
        var entry = borne.Journal.Entries[^1];
        Assert.Equal(EdgeJournalStatus.Final, entry.Status);
        Assert.Equal(SubscriptionValidationReasons.CardCounterRewind, entry.Reason);
        Assert.True(entry.Markers.HasFlag(SubscriptionPassageMarkers.CounterRewind));
        Assert.Equal(0, entry.CardTransactionCounter);
        Assert.Equal(1, entry.LastKnownCardCounter);
        Assert.Equal(1, borne.CounterHistory.LastKnown(Uid));
    }

    /// <summary>
    /// K03. Le même recul, mais par rapport à une écriture faite par une autre borne : la borne qui voit la copie
    /// ne connaît pas le compteur suivant, elle accepte. Seule la plateforme, qui réunit les journaux, peut le
    /// détecter : deux écritures confirmées aboutissent au même compteur, quel que soit l'ordre d'arrivée des lots.
    /// </summary>
    [Fact]
    public void K03_RewindAgainstAnotherBornesWrite_IsOnlyVisibleToThePlatform()
    {
        var clock = new ManualClock(T0);
        var busA = StartBorne("BUS-001", clock);
        var busB = StartBorne("BUS-002", clock);
        var card = Issue();
        var earlierState = Bed.CaptureState(card);

        Assert.True(busA.Tap(card, Data()).Decision.IsAccepted);
        clock.Now = T0.AddMinutes(5);
        var onB = busB.Tap(earlierState, Data());

        Assert.Equal(SubscriptionValidationReasons.SubscriptionValid, onB.Decision.Reason);
        var writeOnA = Assert.Single(busA.Journal.Entries);
        var writeOnB = Assert.Single(busB.Journal.Entries);
        Assert.Null(writeOnB.LastKnownCardCounter);

        // Ce que fera la plateforme avec les deux journaux réunis.
        Assert.Equal(CardCounterCheck.Rewound, CardCounterPolicy.Compare(writeOnB.CardTransactionCounter!.Value, writeOnA.Proof!.TransactionCounter));
        Assert.Equal(writeOnA.Proof.TransactionCounter, writeOnB.Proof!.TransactionCounter);
    }

    // ---- K04 à K07 : écriture carte et journal (décisions 1 et 2 du propriétaire) ----

    /// <summary>K04. Carte retirée pendant l'écriture : journal « en cours » puis « abandonné », carte inchangée ; la présentation suivante écrit une seule fois.</summary>
    [Fact]
    public void K04_CardRemovedDuringTheWrite_NothingIsWrittenAndTheNextTapWritesOnce()
    {
        var borne = StartBorne();
        var card = Issue();
        Bed.TearDuringNextWrite(card);

        var torn = borne.Tap(card, Data());

        Assert.Equal(new PassengerSignal(false, EdgeSignalReasons.CardWriteAborted), torn.Signal);
        Assert.False(torn.EquipmentFault);
        Assert.Equal(new ConformanceCardState(0, 0), Bed.Inspect(card));
        var aborted = Assert.Single(borne.Journal.Entries);
        Assert.Equal(EdgeJournalStatus.Aborted, aborted.Status);
        Assert.Equal(EdgeJournalEventType.CardWriteAborted, aborted.EventType);
        Assert.Equal(EdgeSignalReasons.CardWriteAborted, aborted.AbortReason);
        Assert.Equal(ValidationDecision.Accepted, aborted.Decision);
        Assert.Null(aborted.Proof);
        Assert.Equal(0, borne.CounterHistory.LastKnown(Uid));

        var retry = borne.Tap(card, Data());

        Assert.True(retry.Decision.IsAccepted);
        Assert.Equal(new ConformanceCardState(1, 1), Bed.Inspect(card));
        Assert.Equal(EdgeJournalStatus.Confirmed, borne.Journal.Entries[^1].Status);
    }

    /// <summary>
    /// K05. Ordre de la journalisation : l'événement est inscrit « en cours » alors que la carte n'est pas encore
    /// écrite, puis « confirmé » avec la preuve de la carte, et le signal n'est allumé qu'après la confirmation.
    /// L'événement porte la journée de service, la section, l'abonnement utilisé et sa vente, sans aucun montant.
    /// </summary>
    [Fact]
    public void K05_InProgressBeforeTheCardWrite_ConfirmedWithAVerifiedProof_ThenTheSignal()
    {
        var borne = StartBorne();
        var card = Issue();
        ConformanceCardState? cardAtBegin = null;
        EdgeJournalStatus? statusAtBegin = null;
        borne.Journal.AfterBegin = entry =>
        {
            statusAtBegin = entry.Status;
            cardAtBegin = Bed.Inspect(card);
        };

        var outcome = borne.Tap(card, Data());

        Assert.Equal(EdgeJournalStatus.InProgress, statusAtBegin);
        Assert.Equal(new ConformanceCardState(0, 0), cardAtBegin);
        Assert.Equal(new ConformanceCardState(1, 1), Bed.Inspect(card));

        var entry = Assert.Single(borne.Journal.Entries);
        Assert.Equal(EdgeJournalStatus.Confirmed, entry.Status);
        Assert.Equal(EdgeJournalEventType.Validation, entry.EventType);
        Assert.Equal(outcome.JournalSequence, entry.Sequence);
        Assert.Equal(Uid, entry.CardUid);
        Assert.Equal(borne.EquipmentId, entry.EquipmentId);
        Assert.Equal(T0, entry.OccurredAt);
        Assert.Equal(PassageUsage.Contract, entry.Usage);
        Assert.Equal(0, entry.ContractIndex);
        Assert.Equal(Sale, entry.ContractSale);
        Assert.Equal(new DateOnly(2026, 12, 7), entry.ServiceDay);
        Assert.Equal(("L1", "S1", SectionSource.Gps), (entry.LineId, entry.SectionId, entry.SectionSource));
        Assert.Equal(ListVersion, entry.ListVersion);
        Assert.Equal(0, entry.CardTransactionCounter);
        Assert.Equal(1, entry.Proof!.TransactionCounter);
        Assert.True(Bed.SecureModule.VerifyTransactionSeal(Uid, Context(entry), entry.Proof));
        Assert.Equal(1, borne.CounterHistory.LastKnown(Uid));

        var signal = Assert.Single(borne.Signals);
        Assert.Equal(new PassengerSignal(true, SubscriptionValidationReasons.SubscriptionValid), signal.Signal);
        Assert.Equal(EdgeJournalStatus.Confirmed, Assert.Single(signal.JournalAtSignal).Status);
    }

    /// <summary>K06. Journal indisponible avant l'écriture : la carte n'est jamais écrite, signal rouge, borne en défaut.</summary>
    [Fact]
    public void K06_JournalUnavailableBeforeTheWrite_TheCardIsNeverWritten()
    {
        var borne = StartBorne();
        borne.Journal.IsAvailable = false;
        var card = Issue();

        var outcome = borne.Tap(card, Data());

        Assert.Equal(new PassengerSignal(false, EdgeSignalReasons.JournalUnavailable), outcome.Signal);
        Assert.True(outcome.EquipmentFault);
        Assert.Null(outcome.JournalSequence);
        Assert.Equal(new ConformanceCardState(0, 0), Bed.Inspect(card));
        Assert.Empty(borne.Journal.Entries);
    }

    /// <summary>K07. Journal indisponible après l'écriture : le passage est sur la carte, signal vert, borne en défaut, trace « en cours ».</summary>
    [Fact]
    public void K07_JournalFailsAfterTheWrite_GreenWithEquipmentFaultAndAnInProgressTrace()
    {
        var borne = StartBorne();
        borne.Journal.AfterBegin = _ => borne.Journal.IsAvailable = false;
        var card = Issue();

        var outcome = borne.Tap(card, Data());

        Assert.Equal(new PassengerSignal(true, SubscriptionValidationReasons.SubscriptionValid), outcome.Signal);
        Assert.True(outcome.EquipmentFault);
        Assert.Equal(new ConformanceCardState(1, 1), Bed.Inspect(card));
        var entry = Assert.Single(borne.Journal.Entries);
        Assert.Equal(EdgeJournalStatus.InProgress, entry.Status);
        Assert.Null(entry.Proof);
        Assert.Equal(1, borne.CounterHistory.LastKnown(Uid));
    }

    // ---- K08 : SAM absent ----

    /// <summary>K08. SAM absent : refus avec sa propre raison (incident d'exploitation), rien n'est écrit.</summary>
    [Fact]
    public void K08_SecureModuleUnavailable_IsRefusedWithItsOwnReasonAndNothingIsWritten()
    {
        var borne = StartBorne();
        Bed.SetSecureModuleAvailable(false);
        var card = Issue();

        var outcome = borne.Tap(card, Data());

        Assert.Equal(new PassengerSignal(false, SubscriptionValidationReasons.SamUnavailable), outcome.Signal);
        Assert.Equal(new ConformanceCardState(0, 0), Bed.Inspect(card));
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
        var card = Issue();

        Assert.True(aheadBus.Tap(card, Data()).Decision.IsAccepted);
        var second = onTimeBus.Tap(card, Data());

        if (blocked)
        {
            Assert.Equal(SubscriptionValidationReasons.AlreadyValidated, second.Decision.Reason);
            Assert.Equal(new ConformanceCardState(1, 1), Bed.Inspect(card));
        }
        else
        {
            Assert.Equal(SubscriptionValidationReasons.SubscriptionValid, second.Decision.Reason);
            Assert.Equal(new ConformanceCardState(2, 2), Bed.Inspect(card));
        }
    }

    // ---- K10 : listes périmées ----

    /// <summary>K10. Listes de plus de 24 h : la borne décide quand même (mode dégradé) et marque le passage.</summary>
    [Fact]
    public void K10_StaleLists_TheBorneStillDecidesAndMarksThePassage()
    {
        var borne = StartBorne();
        var card = Issue();

        var outcome = borne.Tap(card, DataWith(listsIssuedAt: T0.AddHours(-25)));

        Assert.True(outcome.Decision.IsAccepted);
        Assert.True(Assert.Single(borne.Journal.Entries).Markers.HasFlag(SubscriptionPassageMarkers.ListsStale));
    }

    // ---- K13 : invariants ----

    /// <summary>
    /// K13. Sur une suite de passages variés : séquences strictement croissantes et identifiants uniques ;
    /// chaque carte lue porte son compteur ; chaque écriture confirmée a une preuve vérifiée par le SAM dont le
    /// compteur suit le compteur lu ; seul un passage accepté écrit la carte ; chaque signal suit un journal où
    /// l'événement n'est plus « en cours ».
    /// </summary>
    [Fact]
    public void K13_Invariants_OverAMixOfPassages()
    {
        var borne = StartBorne();
        var card = Issue();
        var clone = Bed.ForgeCloneWithoutKeys(card);

        borne.Tap(card, Data());                                    // abonnement valable
        borne.Clock.Now = T0.AddSeconds(20);
        borne.Tap(card, Data());                                    // anti-retour
        borne.Tap(clone, Data());                                   // clone
        borne.Clock.Now = T0.AddMinutes(5);
        Bed.TearDuringNextWrite(card);
        borne.Tap(card, Data());                                    // carte retirée
        borne.Tap(card, Data());                                    // présentée à nouveau
        borne.Clock.Now = T0.AddMinutes(10);
        borne.Tap(card, DataWith(opposedEquipments: [borne.EquipmentId])); // équipement en opposition

        var entries = borne.Journal.Entries;
        Assert.Equal(6, entries.Count);
        Assert.Equal(Enumerable.Range(1, 6).Select(i => (long)i), entries.Select(e => e.Sequence));
        Assert.Equal(entries.Count, entries.Select(e => e.EventId).Distinct().Count());
        Assert.All(entries.Where(e => e.Reason != SubscriptionValidationReasons.CardNotAuthenticated),
            e => Assert.NotNull(e.CardTransactionCounter));
        Assert.All(entries.Where(e => e.Status == EdgeJournalStatus.Confirmed), e =>
        {
            Assert.Equal(ValidationDecision.Accepted, e.Decision);
            Assert.Equal(e.CardTransactionCounter + 1, e.Proof!.TransactionCounter);
            Assert.True(Bed.SecureModule.VerifyTransactionSeal(e.CardUid, Context(e), e.Proof));
        });
        Assert.All(entries.Where(e => e.Decision == ValidationDecision.Rejected), e =>
        {
            Assert.Equal(EdgeJournalStatus.Final, e.Status);
            Assert.Null(e.ContractIndex);
            Assert.Null(e.ContractSale);
        });
        Assert.All(borne.Signals, s => Assert.NotEqual(EdgeJournalStatus.InProgress, s.JournalAtSignal[^1].Status));
        Assert.Equal(new ConformanceCardState(2, 2), Bed.Inspect(card));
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
        var card = Issue();
        var earlierState = Bed.CaptureState(card);
        Assert.True(borne.Tap(card, Data()).Decision.IsAccepted);

        var restarted = borne.Restart();
        restarted.Clock.Now = T0.AddMinutes(5);
        var outcome = restarted.Tap(earlierState, Data());

        if (restarted.CounterHistory.SurvivesRestart)
        {
            Assert.Equal(SubscriptionValidationReasons.CardCounterRewind, outcome.Decision.Reason);
            Assert.Equal(1, Assert.Single(restarted.Journal.Entries).LastKnownCardCounter);
        }
        else
        {
            Assert.Equal(SubscriptionValidationReasons.SubscriptionValid, outcome.Decision.Reason);
            var entry = Assert.Single(restarted.Journal.Entries);
            Assert.Null(entry.LastKnownCardCounter);
            Assert.Equal(0, entry.CardTransactionCounter);
        }
    }

    // ---- K15 à K17 : données de la carte modifiées ou copiées (ADR-010 §5, étape 1) ----

    /// <summary>
    /// K15. Abonnement terminé, prolongé sur la carte sans la clé des sceaux de données : le SAM refuse le sceau de
    /// contrat, la borne refuse avec <c>CARD_DATA_INVALID</c> sans rien écrire et marque le passage.
    /// </summary>
    [Fact]
    public void K15_ContractExtendedWithoutTheDataKey_IsRefusedAsCardDataInvalid()
    {
        var borne = StartBorne();
        var card = Issue(contracts: [Contract(last: new DateOnly(2026, 12, 6))]);
        Assert.Equal(SubscriptionValidationReasons.SubscriptionNotInPeriod, borne.Tap(card, Data()).Decision.Reason);

        Bed.TamperContract(card, Contract(last: new DateOnly(2027, 1, 31)));
        borne.Clock.Now = T0.AddMinutes(5);
        var outcome = borne.Tap(card, Data());

        AssertCardDataInvalid(borne, card, outcome);
    }

    /// <summary>K16. Profil expiré, prolongé sur la carte sans la clé des sceaux de données : sceau d'environnement refusé.</summary>
    [Fact]
    public void K16_ProfileExtendedWithoutTheDataKey_IsRefusedAsCardDataInvalid()
    {
        var borne = StartBorne();
        var card = Issue(profile: new CardProfile("STUDENT", new DateOnly(2026, 11, 30)));
        Assert.Equal(SubscriptionValidationReasons.ProfileExpired, borne.Tap(card, Data()).Decision.Reason);

        Bed.TamperProfile(card, new CardProfile("STUDENT", new DateOnly(2027, 6, 30)));
        borne.Clock.Now = T0.AddMinutes(5);
        var outcome = borne.Tap(card, Data());

        AssertCardDataInvalid(borne, card, outcome);
    }

    /// <summary>
    /// K17. Abonnement authentique copié, sceau compris, depuis une autre carte : le sceau couvre l'UID de la carte
    /// d'origine, il ne se vérifie pas sur la carte receveuse.
    /// </summary>
    [Fact]
    public void K17_ContractTransplantedFromAnotherCard_IsRefusedAsCardDataInvalid()
    {
        var borne = StartBorne();
        var donor = Bed.Issue(new ConformanceCardSpec
        {
            Uid = "04B1B2C3D4E5F7",
            CardLastServiceDay = new DateOnly(2030, 12, 31),
            Profile = new CardProfile("CIVIL", null),
            Contracts = [Contract()],
        });
        var card = Issue(contracts: []);
        Assert.Equal(SubscriptionValidationReasons.NoSubscription, borne.Tap(card, Data()).Decision.Reason);

        Bed.TransplantContract(donor, card, index: 0);
        borne.Clock.Now = T0.AddMinutes(5);
        var outcome = borne.Tap(card, Data());

        AssertCardDataInvalid(borne, card, outcome);
    }

    // ---- K18 : compteur à 0 après l'émission (ADR-010 §10.1, T11) ----

    /// <summary>
    /// K18. Émission avec un profil et deux abonnements : aucune transaction carte, le compteur reste à 0. Le premier
    /// passage lit 0 et écrit 1 : la plateforme règle la suite des compteurs à partir de 1, sans trou.
    /// </summary>
    [Fact]
    public void K18_IssuanceLeavesTheCounterAtZero_TheFirstPassageWritesCounterOne()
    {
        var borne = StartBorne();
        var card = Issue(
            profile: new CardProfile("STUDENT", new DateOnly(2027, 6, 30)),
            contracts: [Contract(index: 1, perimeter: Lines(("L2", ["S1"]))), Contract(index: 3)]);

        Assert.Equal(new ConformanceCardState(0, 0), Bed.Inspect(card));

        var outcome = borne.Tap(card, Data());

        Assert.True(outcome.Decision.IsAccepted);
        Assert.Equal(3, outcome.Decision.ContractIndex);
        var entry = Assert.Single(borne.Journal.Entries);
        Assert.Equal(0, entry.CardTransactionCounter);
        Assert.Equal(1, entry.Proof!.TransactionCounter);
        Assert.Equal(new ConformanceCardState(1, 1), Bed.Inspect(card));
    }

    // ---- K19 et K20 : journée de service, périmètre et variante (ADR-010 §2) ----

    /// <summary>
    /// K19. Journée de service finissant à 3 h à Tunis : un passage à 2 h 30 compte pour la veille, dernier jour de
    /// l'abonnement (accepté) ; à 3 h, c'est le lendemain (refusé).
    /// </summary>
    [Fact]
    public void K19_ServiceDayEndsAtThreeInTunis_ANightPassageCountsForThePreviousDay()
    {
        var borne = StartBorne(clock: new ManualClock(new DateTimeOffset(2026, 12, 8, 1, 30, 0, TimeSpan.Zero)));
        var card = Issue(contracts: [Contract(last: new DateOnly(2026, 12, 7))]);

        var night = borne.Tap(card, Data());
        borne.Clock.Now = new DateTimeOffset(2026, 12, 8, 2, 0, 0, TimeSpan.Zero);
        var morning = borne.Tap(card, Data());

        Assert.True(night.Decision.IsAccepted);
        Assert.Equal(new DateOnly(2026, 12, 7), borne.Journal.Entries[0].ServiceDay);
        Assert.Equal(SubscriptionValidationReasons.SubscriptionNotInPeriod, morning.Decision.Reason);
        Assert.Equal(new DateOnly(2026, 12, 8), borne.Journal.Entries[1].ServiceDay);
    }

    /// <summary>
    /// K20. Abonnement « dimanches et jours fériés » sur deux sections de la ligne L1 : refusé un lundi ordinaire
    /// (jour non couvert) et sur une autre ligne (hors périmètre) ; accepté le dimanche et un lundi férié.
    /// </summary>
    [Fact]
    public void K20_PerimeterAndSundayVariant_AreCheckedOnTheCard()
    {
        var borne = StartBorne();
        var card = Issue(contracts: [Contract(perimeter: Lines(("L1", ["S1", "S2"])), variant: SubscriptionVariant.SundaysAndHolidays)]);
        var holidays = new HolidayCalendar([new DateOnly(2026, 12, 14)]);

        var monday = borne.Tap(card, DataWith(holidays: holidays));
        var otherLine = borne.Tap(card, DataWith(holidays: holidays), line: "L2");
        borne.Clock.Now = T0.AddDays(6);
        var sunday = borne.Tap(card, DataWith(holidays: holidays), section: "S2");
        borne.Clock.Now = T0.AddDays(7);
        var holiday = borne.Tap(card, DataWith(holidays: holidays));

        Assert.Equal(SubscriptionValidationReasons.DayNotCovered, monday.Decision.Reason);
        Assert.Equal(SubscriptionValidationReasons.OutsidePerimeter, otherLine.Decision.Reason);
        Assert.True(sunday.Decision.IsAccepted);
        Assert.True(holiday.Decision.IsAccepted);
        Assert.Equal(new ConformanceCardState(2, 2), Bed.Inspect(card));
    }

    // ---- K21 et K22 : écriture au guichet sur une carte émise (ADR-010 §10.3, G13 ; lot 7.2b) ----

    /// <summary>
    /// K21. Le guichet vend un abonnement sur une carte émise : son écriture est une transaction carte qui avance le
    /// compteur (1). La borne accepte l'abonnement écrit, lit le compteur 1 et écrit le 2 : la vente et les passages forment
    /// une seule suite de compteurs, sans faux trou.
    /// </summary>
    [Fact]
    public void K21_ContractWrittenAtTheCounter_IsAcceptedByTheBorne_InOneCounterSequence()
    {
        var borne = StartBorne();
        var card = Issue(contracts: []);
        var sold = new SubscriptionContract(2, "MONTH-NETWORK", new DateOnly(2026, 12, 7), new DateOnly(2027, 1, 5),
            SubscriptionPerimeter.Network, SubscriptionVariant.AllDays, new SaleReference("GUICHET-01", 42));

        var write = Bed.WriteContractAtCounter(card, sold, T0.AddMinutes(-10));
        Assert.Equal(1, write.TransactionCounter);
        Assert.Equal(new ConformanceCardState(1, 0), Bed.Inspect(card));

        var outcome = borne.Tap(card, Data());

        Assert.True(outcome.Decision.IsAccepted);
        Assert.Equal(2, outcome.Decision.ContractIndex);
        Assert.Equal(new SaleReference("GUICHET-01", 42), outcome.Decision.Sale);
        var entry = Assert.Single(borne.Journal.Entries);
        Assert.Equal(1, entry.CardTransactionCounter);
        Assert.Equal(2, entry.Proof!.TransactionCounter);
        Assert.True(Bed.SecureModule.VerifyTransactionSeal(Uid, Context(entry), entry.Proof));
    }

    /// <summary>
    /// K22. Une copie de la carte prise avant la vente (vraies clés, compteur 0, sans le nouvel abonnement) est présentée à
    /// la borne qui a vu la carte après la vente : le compteur recule, la copie est refusée et rien n'est écrit. Une vente au
    /// guichet ne peut pas être annulée en restaurant l'ancienne carte.
    /// </summary>
    [Fact]
    public void K22_CardRestoredToItsStateBeforeTheCounterWrite_IsRefusedByTheBorneThatSawTheWrite()
    {
        var borne = StartBorne();
        var card = Issue();
        var beforeSale = Bed.CaptureState(card);
        Bed.WriteContractAtCounter(card, Contract(index: 1, last: new DateOnly(2027, 1, 5)), T0.AddMinutes(-10));

        Assert.True(borne.Tap(card, Data()).Decision.IsAccepted);
        Assert.Equal(2, borne.CounterHistory.LastKnown(Uid));

        borne.Clock.Now = T0.AddMinutes(5);
        var outcome = borne.Tap(beforeSale, Data());

        Assert.Equal(new PassengerSignal(false, SubscriptionValidationReasons.CardCounterRewind), outcome.Signal);
        Assert.Null(outcome.Proof);
        Assert.Equal(new ConformanceCardState(0, 0), Bed.Inspect(beforeSale));
        Assert.Equal(0, borne.Journal.Entries[^1].CardTransactionCounter);
        Assert.Equal(2, borne.Journal.Entries[^1].LastKnownCardCounter);
    }

    // ---- Outils ----

    /// <summary>Démarre une borne du banc courant.</summary>
    protected ConformanceBorne StartBorne(string equipmentId = "BUS-001", ManualClock? clock = null) =>
        new(Bed, equipmentId, clock ?? new ManualClock(T0));

    /// <summary>Émet une carte du kit, valable jusqu'en 2030 ; par défaut un profil civil et un abonnement réseau de décembre.</summary>
    protected IConformanceCard Issue(CardProfile? profile = null, IReadOnlyList<SubscriptionContract>? contracts = null) =>
        Bed.Issue(new ConformanceCardSpec
        {
            Uid = Uid,
            CardLastServiceDay = new DateOnly(2030, 12, 31),
            Profile = profile ?? new CardProfile("CIVIL", null),
            Contracts = contracts ?? [Contract()],
        });

    /// <summary>Abonnement du kit : par défaut, tout le réseau, tous les jours, du 1er au 30 décembre 2026.</summary>
    protected static SubscriptionContract Contract(
        int index = 0,
        DateOnly? last = null,
        SubscriptionPerimeter? perimeter = null,
        SubscriptionVariant variant = SubscriptionVariant.AllDays) =>
        new(index, "MONTH-NETWORK", new DateOnly(2026, 12, 1), last ?? new DateOnly(2026, 12, 30), perimeter ?? SubscriptionPerimeter.Network, variant, Sale);

    /// <summary>Périmètre de lignes et sections.</summary>
    protected static SubscriptionPerimeter Lines(params (string Line, string[] Sections)[] lines) =>
        SubscriptionPerimeter.ForLines(lines.Select(l => new LineSections(l.Line, l.Sections)));

    /// <summary>Données de décision de la borne.</summary>
    protected static EdgeDecisionData Data() => DataWith();

    /// <summary>Données de décision de la borne, avec listes paramétrées.</summary>
    protected static EdgeDecisionData DataWith(
        DateTimeOffset? listsIssuedAt = null,
        IReadOnlyList<string>? opposedCards = null,
        IReadOnlyList<string>? opposedEquipments = null,
        HolidayCalendar? holidays = null) =>
        new(new SubscriptionLists(ListVersion, listsIssuedAt ?? T0.AddHours(-1), opposedCards ?? [], opposedEquipments ?? [], holidays ?? HolidayCalendar.Empty),
            SubscriptionRuleSettings.Default());

    /// <summary>Données scellées d'une écriture journalisée, pour vérifier sa preuve avec le SAM.</summary>
    protected static TransactionContext Context(EdgeJournalEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return new TransactionContext(entry.OccurredAt, entry.EquipmentId, entry.ContractIndex!.Value, entry.ContractSale!, entry.LineId, entry.SectionId);
    }

    private void AssertCardDataInvalid(ConformanceBorne borne, IConformanceCard card, PassageOutcome outcome)
    {
        Assert.Equal(new PassengerSignal(false, SubscriptionValidationReasons.CardDataInvalid), outcome.Signal);
        Assert.Null(outcome.Proof);
        Assert.Equal(new ConformanceCardState(0, 0), Bed.Inspect(card));
        var entry = borne.Journal.Entries[^1];
        Assert.Equal(EdgeJournalStatus.Final, entry.Status);
        Assert.True(entry.Markers.HasFlag(SubscriptionPassageMarkers.CardDataInvalid));
        // La carte est authentique : son compteur est lu et retenu, même si ses données sont refusées.
        Assert.Equal(0, entry.CardTransactionCounter);
        Assert.Null(entry.ContractIndex);
    }
}
