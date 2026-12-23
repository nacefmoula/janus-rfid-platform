using System.Security.Cryptography;
using Janus.CardSecurity;
using Janus.Domain.Offline;
using Janus.Domain.Sales;
using Janus.Domain.Subscriptions;
using Janus.Edge.Hardware;

namespace Janus.Edge.Simulated;

/// <summary>
/// SAM logiciel du guichet (lot 7.2b) : les clés maîtres de simulation et la clé privée du journal. Il possède la clé
/// privée et la libère avec lui.
/// </summary>
public sealed class SoftwareCounterSam : ICounterSecureModule, IDisposable
{
    private readonly SimulationKeySet _keys;
    private readonly SoftwareSam _cardSam;
    private readonly ECDsa _journalKey;

    /// <summary>Crée le SAM ; il devient propriétaire de la clé du journal.</summary>
    /// <param name="keys">Clés maîtres de simulation.</param>
    /// <param name="journalKey">Clé privée ECDSA P-256 du journal.</param>
    public SoftwareCounterSam(SimulationKeySet keys, ECDsa journalKey)
    {
        _keys = keys ?? throw new ArgumentNullException(nameof(keys));
        _journalKey = journalKey ?? throw new ArgumentNullException(nameof(journalKey));
        if (journalKey.KeySize != 256)
            throw new ArgumentException("The journal key must be ECDSA P-256.", nameof(journalKey));
        _cardSam = new SoftwareSam(keys);
        JournalPublicKey = SaleJournalKeys.Export(journalKey);
    }

    /// <summary>SAM avec une nouvelle clé de journal aléatoire.</summary>
    public static SoftwareCounterSam CreateWithNewJournalKey(SimulationKeySet keys) =>
        new(keys, ECDsa.Create(ECCurve.NamedCurves.nistP256));

    /// <summary>Injection de panne : faux = SAM absent ou muet.</summary>
    public bool IsAvailable
    {
        get => _cardSam.IsAvailable;
        set => _cardSam.IsAvailable = value;
    }

    /// <inheritdoc />
    public byte KeyVersion => _keys.KeyVersion;

    /// <inheritdoc />
    public string JournalPublicKey { get; }

    /// <inheritdoc />
    public CardAuthenticationStatus Authenticate(ICardSession session) => _cardSam.Authenticate(session);

    /// <inheritdoc />
    public bool VerifyCardData(string cardUid, CardReadout readout) => _cardSam.VerifyCardData(cardUid, readout);

    /// <inheritdoc />
    public bool VerifyTransactionSeal(string cardUid, TransactionContext context, CardTransactionProof proof) =>
        _cardSam.VerifyTransactionSeal(cardUid, context, proof);

    /// <inheritdoc />
    public string SealEnvironment(string cardUid, DateOnly cardLastServiceDay, CardProfile profile) =>
        CardDataSeals.SealEnvironment(_keys.DataSealMasterKey(), cardUid, cardLastServiceDay, profile);

    /// <inheritdoc />
    public string SealContract(string cardUid, SubscriptionContract contract) =>
        CardDataSeals.SealContract(_keys.DataSealMasterKey(), cardUid, contract);

    /// <inheritdoc />
    public string PredictCardWriteSeal(string cardUid, SealedCardWrite write) =>
        Convert.ToHexString(JanusCardSeals.ComputeCardWriteSeal(JanusCardKeys.DeriveCardKey(_keys.MacMasterKey(), cardUid), cardUid, write));

    /// <inheritdoc />
    public string SignJournalLine(string canonicalLine) => SaleJournalFormat.Sign(_journalKey, canonicalLine);

    /// <inheritdoc />
    public void Dispose() => _journalKey.Dispose();
}

/// <summary>
/// Journal du guichet en mémoire : perdu au redémarrage (limite connue, décision H6 : la mémoire durable est livrée pour la borne, pas encore pour le guichet). Une vente hors
/// ligne pas encore envoyée disparaît alors ; la plateforme la rattrape par <c>CONTRACT_WITHOUT_SALE</c> (ADR-010 §6.3).
/// </summary>
public sealed class InMemoryCounterJournal(CounterChainPosition? origin = null) : ICounterJournal
{
    private readonly List<CounterJournalEntry> _entries = [];
    private long _lastSequence;

    /// <summary>Injection de panne : faux = toute écriture lève <see cref="JournalUnavailableException"/>.</summary>
    public bool IsAvailable { get; set; } = true;

    /// <summary>Appelé juste après l'inscription d'une vente en attente (pour observer l'ordre journal puis carte).</summary>
    public Action<CounterJournalEntry>? AfterAddPending { get; set; }

    /// <inheritdoc />
    public CounterChainPosition Origin { get; } = origin ?? CounterChainPosition.Genesis;

    /// <inheritdoc />
    public IReadOnlyList<CounterJournalEntry> Entries => _entries;

    /// <inheritdoc />
    public long AddPending(CounterJournalEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        EnsureAvailable();
        if (_entries.Any(e => e.Status == CounterJournalStatus.Pending))
            throw new InvalidOperationException("A sale is already pending.");
        var sequence = ++_lastSequence;
        _entries.Add(entry with { Sequence = sequence, Status = CounterJournalStatus.Pending, Upload = CounterUploadStatus.NotSent });
        AfterAddPending?.Invoke(_entries[^1]);
        return sequence;
    }

    /// <inheritdoc />
    public void Confirm(long sequence) => UpdatePending(sequence, e => e with { Status = CounterJournalStatus.Confirmed });

    /// <inheritdoc />
    public void Abandon(long sequence, string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        UpdatePending(sequence, e => e with { Status = CounterJournalStatus.Abandoned, AbandonReason = reason });
    }

    /// <inheritdoc />
    public void RecordUpload(long sequence, CounterUploadStatus status, string result, string? reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(result);
        EnsureAvailable();
        var index = _entries.FindIndex(e => e.Sequence == sequence);
        if (index < 0 || _entries[index].Status != CounterJournalStatus.Confirmed)
            throw new InvalidOperationException($"No confirmed sale with sequence {sequence}.");
        _entries[index] = _entries[index] with { Upload = status, UploadResult = result, UploadReason = reason };
    }

    private void UpdatePending(long sequence, Func<CounterJournalEntry, CounterJournalEntry> change)
    {
        EnsureAvailable();
        var index = _entries.FindIndex(e => e.Sequence == sequence);
        if (index < 0 || _entries[index].Status != CounterJournalStatus.Pending)
            throw new InvalidOperationException($"No pending sale with sequence {sequence}.");
        _entries[index] = change(_entries[index]);
    }

    private void EnsureAvailable()
    {
        if (!IsAvailable)
            throw new JournalUnavailableException();
    }
}

/// <summary>Encodeur simulé : personnalise des cartes virtuelles avec les clés de simulation.</summary>
/// <param name="keys">Clés maîtres (les mêmes que celles du SAM du guichet).</param>
public sealed class SimulatedCardPersonalizer(SimulationKeySet keys) : ICardPersonalizer
{
    private readonly SimulationKeySet _keys = keys ?? throw new ArgumentNullException(nameof(keys));
    private readonly Dictionary<string, VirtualDesfireCard> _issued = new(StringComparer.Ordinal);

    /// <summary>Injection de panne : la prochaine personnalisation est interrompue avant d'écrire quoi que ce soit.</summary>
    public bool FailNextPersonalization { get; set; }

    /// <summary>Cartes personnalisées, par UID.</summary>
    public IReadOnlyDictionary<string, VirtualDesfireCard> Issued => _issued;

    /// <inheritdoc />
    public void Personalize(string cardUid, CardEnvironmentFile environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        var uid = Convert.ToHexString(JanusCardKeys.UidBytes(cardUid));
        if (_issued.ContainsKey(uid))
            throw new CardOperationException("The card is not blank.");
        if (FailNextPersonalization)
        {
            FailNextPersonalization = false;
            throw new CardRemovedException();
        }
        _issued[uid] = new VirtualDesfireCard(uid,
            JanusCardKeys.DeriveCardKey(_keys.AuthMasterKey(), uid),
            JanusCardKeys.DeriveCardKey(_keys.MacMasterKey(), uid),
            _keys.KeyVersion,
            environment);
    }

    /// <inheritdoc />
    public bool IsPersonalized(string cardUid) =>
        _issued.ContainsKey(Convert.ToHexString(JanusCardKeys.UidBytes(cardUid)));
}
