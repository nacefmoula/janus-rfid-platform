using System.Security.Cryptography;
using Janus.Domain.Offline;
using Janus.Domain.Subscriptions;
using Janus.Domain.Validations;
using Janus.CardSecurity;
using Janus.Edge.Hardware;

namespace Janus.Edge.Simulated;

/// <summary>Personnalisation des cartes virtuelles avec les clés d'un SAM logiciel, et injections de fraude.</summary>
public static class VirtualCardIssuer
{
    /// <summary>
    /// Émet une carte dont les clés sont diversifiées depuis les clés maîtres (AN10922). Le guichet scelle
    /// l'environnement et chaque abonnement avec la clé maître des sceaux de données. L'émission n'est pas une
    /// transaction carte : le compteur reste à 0 (ADR-010 §10.1), le premier passage porte le compteur 1.
    /// </summary>
    public static VirtualDesfireCard Issue(SimulationKeySet keys, VirtualCardPersonalization data)
    {
        ArgumentNullException.ThrowIfNull(keys);
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(data.Profile);
        ArgumentNullException.ThrowIfNull(data.Contracts);
        // Contrôles de l'image (emplacements distincts, capacité) avant toute écriture.
        _ = new SubscriptionCardImage(data.Uid, data.CardLastServiceDay, data.Profile, data.Contracts, []);
        var dataKey = keys.DataSealMasterKey();
        var environment = new CardEnvironmentFile(data.CardLastServiceDay, data.Profile,
            CardDataSeals.SealEnvironment(dataKey, data.Uid, data.CardLastServiceDay, data.Profile));
        var card = new VirtualDesfireCard(data.Uid,
            JanusCardKeys.DeriveCardKey(keys.AuthMasterKey(), data.Uid),
            JanusCardKeys.DeriveCardKey(keys.MacMasterKey(), data.Uid),
            keys.KeyVersion,
            environment);
        foreach (var contract in data.Contracts)
            card.WriteContractFile(new CardContractFile(contract, CardDataSeals.SealContract(dataKey, data.Uid, contract)));
        return card;
    }

    /// <summary>
    /// Injection de fraude : copie de l'état de la carte <b>avec ses vraies clés</b>, à restaurer plus tard
    /// (émulateur de carte et clés compromises). Authentique pour le SAM, ses sceaux sont valides : seul
    /// le compteur de transactions, inférieur au dernier connu, la trahit.
    /// </summary>
    public static VirtualDesfireCard CaptureState(VirtualDesfireCard original)
    {
        ArgumentNullException.ThrowIfNull(original);
        return original.CopyWithSameKeys();
    }

    /// <summary>
    /// Injection de fraude : copie exacte de l'UID et du contenu d'une carte, mais sans ses clés,
    /// que le fraudeur ne peut pas extraire. L'authentification doit échouer.
    /// </summary>
    public static VirtualDesfireCard ForgeClone(VirtualDesfireCard original)
    {
        ArgumentNullException.ThrowIfNull(original);
        var forger = SimulationKeySet.CreateRandom(original.KeyVersion);
        return original.CopyWithKeys(
            JanusCardKeys.DeriveCardKey(forger.AuthMasterKey(), original.Uid),
            JanusCardKeys.DeriveCardKey(forger.MacMasterKey(), original.Uid));
    }

    /// <summary>
    /// Injection de fraude : réécrit un abonnement (dates, périmètre…) avec les droits d'écriture du fichier,
    /// mais sans la clé des sceaux de données, détenue par le guichet : l'ancien sceau ne correspond plus.
    /// </summary>
    public static void TamperContract(VirtualDesfireCard card, SubscriptionContract forged)
    {
        ArgumentNullException.ThrowIfNull(card);
        ArgumentNullException.ThrowIfNull(forged);
        card.WriteContractFile(card.ContractFile(forged.Index) with { Contract = forged });
    }

    /// <summary>Injection de fraude : réécrit le profil (fin de droits repoussée…) sans la clé des sceaux de données.</summary>
    public static void TamperProfile(VirtualDesfireCard card, CardProfile forged)
    {
        ArgumentNullException.ThrowIfNull(card);
        ArgumentNullException.ThrowIfNull(forged);
        card.OverwriteEnvironment(card.Environment with { Profile = forged });
    }

    /// <summary>
    /// Injection de fraude : copie un abonnement authentique, sceau compris, d'une autre carte vers le même
    /// emplacement. Le sceau couvre l'UID de la carte d'origine : il ne se vérifie pas sur la carte receveuse.
    /// </summary>
    public static void TransplantContract(VirtualDesfireCard donor, VirtualDesfireCard receiver, int index)
    {
        ArgumentNullException.ThrowIfNull(donor);
        ArgumentNullException.ThrowIfNull(receiver);
        receiver.WriteContractFile(donor.ContractFile(index));
    }
}

/// <summary>Lecteur simulé : on y pose et on en retire une carte virtuelle.</summary>
public sealed class SimulatedCardReader : ICardReader
{
    private VirtualDesfireCard? _card;

    /// <summary>Pose une carte dans le champ.</summary>
    public void Present(VirtualDesfireCard card) => _card = card ?? throw new ArgumentNullException(nameof(card));

    /// <summary>Retire la carte du champ.</summary>
    public void RemoveCard() => _card = null;

    /// <inheritdoc />
    public ICardSession? DetectCard() => _card?.OpenSession();
}

/// <summary>SAM logiciel : clés maîtres de simulation, authentification et vérification des sceaux de données et de transaction.</summary>
/// <param name="keys">Clés maîtres.</param>
public sealed class SoftwareSam(SimulationKeySet keys) : ISecureModule
{
    private readonly SimulationKeySet _keys = keys ?? throw new ArgumentNullException(nameof(keys));

    /// <summary>Injection de panne : faux = SAM absent ou muet.</summary>
    public bool IsAvailable { get; set; } = true;

    /// <inheritdoc />
    public CardAuthenticationStatus Authenticate(ICardSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (!IsAvailable)
            return CardAuthenticationStatus.SecureModuleUnavailable;

        byte[] expected;
        try
        {
            expected = JanusCardKeys.DeriveCardKey(_keys.AuthMasterKey(), session.Uid);
        }
        catch (ArgumentException)
        {
            return CardAuthenticationStatus.Failed;
        }
        var challenge = RandomNumberGenerator.GetBytes(16);
        var response = session.RespondToChallenge(challenge);
        var reference = JanusCardKeys.ChallengeResponse(expected, challenge, session.Uid);
        return CryptographicOperations.FixedTimeEquals(response, reference)
            ? CardAuthenticationStatus.Authenticated
            : CardAuthenticationStatus.Failed;
    }

    /// <inheritdoc />
    public bool VerifyCardData(string cardUid, CardReadout readout)
    {
        ArgumentNullException.ThrowIfNull(readout);
        return IsAvailable && CardDataSeals.Verify(_keys.DataSealMasterKey(), cardUid, readout);
    }

    /// <inheritdoc />
    public bool VerifyTransactionSeal(string cardUid, TransactionContext context, CardTransactionProof proof)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(proof);
        if (proof.KeyVersion != _keys.KeyVersion)
            return false;
        return JanusCardSeals.VerifyTransactionSealV2(_keys.MacMasterKey(), cardUid, context.ToSealed(proof.TransactionCounter), proof.TransactionMac);
    }
}

/// <summary>Journal en mémoire, pour les essais : perdu au redémarrage. Le journal durable est dans <c>Janus.Edge.Storage</c>.</summary>
public sealed class InMemoryEventJournal : IEventJournal
{
    private readonly List<EdgeJournalEntry> _entries = [];
    private long _lastSequence;

    /// <summary>Crée un journal vide, dont la première séquence est 1.</summary>
    public InMemoryEventJournal() { }

    /// <summary>
    /// Crée un journal vide qui reprend après la séquence <paramref name="lastSequence"/> (borne hébergée redémarrée : sa
    /// suite reprend au dernier passage reçu par la plateforme, sans trou ni doublon de séquence).
    /// </summary>
    public InMemoryEventJournal(long lastSequence)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(lastSequence);
        _lastSequence = lastSequence;
    }

    /// <summary>Injection de panne : faux = toute écriture lève <see cref="JournalUnavailableException"/>.</summary>
    public bool IsAvailable { get; set; } = true;

    /// <summary>Appelé après l'inscription d'un événement en cours (pour simuler une panne entre deux écritures).</summary>
    public Action<EdgeJournalEntry>? AfterBegin { get; set; }

    /// <summary>Événements, par séquence croissante.</summary>
    public IReadOnlyList<EdgeJournalEntry> Entries => _entries;

    /// <inheritdoc />
    public long Append(EdgeJournalEntry entry) => Add(entry, EdgeJournalStatus.Final);

    /// <inheritdoc />
    public long Begin(EdgeJournalEntry entry)
    {
        var sequence = Add(entry, EdgeJournalStatus.InProgress);
        AfterBegin?.Invoke(_entries[^1]);
        return sequence;
    }

    /// <inheritdoc />
    public void Confirm(long sequence, CardTransactionProof proof)
    {
        ArgumentNullException.ThrowIfNull(proof);
        Update(sequence, e => e with { Status = EdgeJournalStatus.Confirmed, Proof = proof });
    }

    /// <inheritdoc />
    public void Abort(long sequence, string reason) =>
        Update(sequence, e => e with { Status = EdgeJournalStatus.Aborted, EventType = EdgeJournalEventType.CardWriteAborted, AbortReason = reason });

    /// <inheritdoc />
    public int UnsentCount
    {
        get
        {
            EnsureAvailable();
            return _entries.Count(IsUnsent);
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<EdgeJournalEntry> Unsent(int max)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(max);
        EnsureAvailable();
        return [.. _entries.Where(IsUnsent).Take(max)];
    }

    /// <inheritdoc />
    public void RecordUploads(IReadOnlyCollection<EdgeJournalUpload> uploads)
    {
        ArgumentNullException.ThrowIfNull(uploads);
        EnsureAvailable();
        // Tout est vérifié avant la première écriture : toutes les réponses sont enregistrées, ou aucune.
        var updates = new List<(int Index, string Result)>();
        foreach (var upload in uploads)
        {
            var index = _entries.FindIndex(e => e.Sequence == upload.Sequence && e.Status != EdgeJournalStatus.InProgress);
            if (index < 0)
                throw new InvalidOperationException($"No finished journal entry with sequence {upload.Sequence}.");
            updates.Add((index, upload.Result));
        }
        foreach (var (index, result) in updates)
            _entries[index] = _entries[index] with { UploadResult = result };
    }

    /// <inheritdoc />
    public int PurgeSent(DateTimeOffset before)
    {
        EnsureAvailable();
        return _entries.RemoveAll(e => e.UploadResult is not null && e.OccurredAt < before);
    }

    private static bool IsUnsent(EdgeJournalEntry entry) => entry.Status != EdgeJournalStatus.InProgress && entry.UploadResult is null;

    private long Add(EdgeJournalEntry entry, EdgeJournalStatus status)
    {
        ArgumentNullException.ThrowIfNull(entry);
        EnsureAvailable();
        var sequence = ++_lastSequence;
        _entries.Add(entry with { Sequence = sequence, Status = status });
        return sequence;
    }

    private void Update(long sequence, Func<EdgeJournalEntry, EdgeJournalEntry> change)
    {
        EnsureAvailable();
        var index = _entries.FindIndex(e => e.Sequence == sequence);
        if (index < 0 || _entries[index].Status != EdgeJournalStatus.InProgress)
            throw new InvalidOperationException($"No in-progress journal entry with sequence {sequence}.");
        _entries[index] = change(_entries[index]);
    }

    private void EnsureAvailable()
    {
        if (!IsAvailable)
            throw new JournalUnavailableException();
    }
}

/// <summary>
/// Historique des compteurs en mémoire, pour les essais : perdu au redémarrage de la borne (K14 du kit de conformité).
/// L'historique durable est dans <c>Janus.Edge.Storage</c>.
/// </summary>
public sealed class InMemoryCardCounterHistory : ICardCounterHistory
{
    private readonly Dictionary<string, long> _lastKnown = new(StringComparer.Ordinal);

    /// <inheritdoc />
    public bool SurvivesRestart => false;

    /// <inheritdoc />
    public long? LastKnown(string cardUid) =>
        _lastKnown.TryGetValue(ValidationPolicy.NormalizeCardUid(cardUid), out var counter) ? counter : null;

    /// <inheritdoc />
    public void Record(string cardUid, long counter)
    {
        var uid = ValidationPolicy.NormalizeCardUid(cardUid);
        _lastKnown[uid] = CardCounterPolicy.Advance(LastKnown(uid), counter);
    }
}

/// <summary>Listes gardées en mémoire, pour les essais : perdues au redémarrage.</summary>
public sealed class InMemoryEquipmentListStore : IEquipmentListStore
{
    private string? _document;

    /// <inheritdoc />
    public string? Load() => _document;

    /// <inheritdoc />
    public void Save(string document) => _document = document ?? throw new ArgumentNullException(nameof(document));
}

/// <summary>Signal voyageur simulé : garde la liste des signaux allumés.</summary>
public sealed class RecordingPassengerSignal : IPassengerSignal
{
    private readonly List<PassengerSignal> _signals = [];

    /// <summary>Signaux allumés, dans l'ordre.</summary>
    public IReadOnlyList<PassengerSignal> Signals => _signals;

    /// <inheritdoc />
    public void Show(PassengerSignal signal) => _signals.Add(signal ?? throw new ArgumentNullException(nameof(signal)));
}
