using Janus.CardSecurity;
using Janus.Domain.Offline;
using Janus.Domain.Subscriptions;
using Janus.Edge.Hardware;

namespace Janus.Edge.Simulated;

/// <summary>Données de personnalisation d'une carte virtuelle (écrites par le guichet à l'émission).</summary>
public sealed record VirtualCardPersonalization
{
    /// <summary>UID hexadécimal (4 à 10 octets).</summary>
    public required string Uid { get; init; }
    /// <summary>Dernière journée de service de la carte.</summary>
    public required DateOnly CardLastServiceDay { get; init; }
    /// <summary>Profil du porteur.</summary>
    public required CardProfile Profile { get; init; }
    /// <summary>Abonnements inscrits (fichier 02), au plus <see cref="CardLayout.MaxContracts"/>.</summary>
    public IReadOnlyList<SubscriptionContract> Contracts { get; init; } = [];
}

/// <summary>
/// Carte DESFire EV3 virtuelle portant l'application JANUS sans porte-monnaie (ADR-010 §5) : environnement et
/// profil scellés (01), abonnements scellés (02), passages cycliques (04), compteur et sceau de transaction v2
/// (06). Validation groupée en tout ou rien. Les fichiers 03 (porte-monnaie) et 05 (dernière action) n'existent plus.
/// </summary>
/// <remarks>
/// L'accès est typé, pas octet par octet : le format binaire des fichiers sera fixé avec les adaptateurs
/// réels (lot 6E). L'authentification est un défi-réponse simplifié, pas le protocole EV2 complet.
/// Les fichiers 01 et 02 sont écrits à l'émission, sans faire avancer le compteur (ADR-010 §10.1) ; seul un
/// passage accepté écrit la carte ensuite.
/// </remarks>
public sealed class VirtualDesfireCard
{
    private readonly byte[] _authKey;
    private readonly byte[] _macKey;
    private readonly List<SubscriptionPassageRecord> _passages = [];
    private readonly SortedDictionary<int, CardContractFile> _contracts = [];

    internal VirtualDesfireCard(string uid, byte[] authKey, byte[] macKey, byte keyVersion, CardEnvironmentFile environment)
    {
        Uid = Convert.ToHexString(JanusCardKeys.UidBytes(uid));
        _authKey = authKey;
        _macKey = macKey;
        KeyVersion = keyVersion;
        Environment = environment;
    }

    /// <summary>UID (hexadécimal, majuscules).</summary>
    public string Uid { get; }
    /// <summary>Version des clés de la carte.</summary>
    public byte KeyVersion { get; }
    /// <summary>Fichier 01 (inspection de simulation).</summary>
    public CardEnvironmentFile Environment { get; private set; }
    /// <summary>Fichier 02, par emplacement croissant (inspection de simulation).</summary>
    public IReadOnlyList<CardContractFile> Contracts => [.. _contracts.Values];
    /// <summary>Compteur de transactions (inspection de simulation).</summary>
    public long TransactionCounter { get; private set; }
    /// <summary>Passages inscrits, du plus ancien au plus récent (inspection de simulation).</summary>
    public IReadOnlyList<SubscriptionPassageRecord> RecentPassages => _passages;

    /// <summary>Injection de panne : la prochaine validation échoue comme si la carte quittait le champ.</summary>
    public bool TearOnNextCommit { get; set; }

    internal ICardSession OpenSession() => new Session(this);

    /// <summary>Personnalisation : inscrit un abonnement scellé, sans transaction carte (le compteur ne bouge pas).</summary>
    internal void WriteContractFile(CardContractFile file)
    {
        if (!_contracts.ContainsKey(file.Contract.Index) && _contracts.Count >= CardLayout.MaxContracts)
            throw new CardOperationException("The contract file is full.");
        _contracts[file.Contract.Index] = file;
    }

    /// <summary>Injection de fraude : réécrit le fichier 01 sans la clé de données (le sceau reste l'ancien).</summary>
    internal void OverwriteEnvironment(CardEnvironmentFile environment) => Environment = environment;

    internal CardContractFile ContractFile(int index) =>
        _contracts.TryGetValue(index, out var file) ? file : throw new ArgumentOutOfRangeException(nameof(index), index, "No contract in this slot.");

    internal VirtualDesfireCard CopyWithSameKeys() => CopyWithKeys((byte[])_authKey.Clone(), (byte[])_macKey.Clone());

    internal VirtualDesfireCard CopyWithKeys(byte[] authKey, byte[] macKey)
    {
        var copy = new VirtualDesfireCard(Uid, authKey, macKey, KeyVersion, Environment) { TransactionCounter = TransactionCounter };
        foreach (var file in _contracts.Values)
            copy._contracts[file.Contract.Index] = file;
        copy._passages.AddRange(_passages);
        return copy;
    }

    private sealed class Session(VirtualDesfireCard card) : ICardSession
    {
        private bool _authenticated;
        private readonly List<SubscriptionPassageRecord> _stagedPassages = [];

        public string Uid => card.Uid;

        public byte[] RespondToChallenge(ReadOnlySpan<byte> challenge)
        {
            _authenticated = true;
            return JanusCardKeys.ChallengeResponse(card._authKey, challenge, card.Uid);
        }

        public CardReadout Read()
        {
            RequireAuthentication();
            return new CardReadout(card.Environment, card.Contracts, [.. card._passages], card.TransactionCounter, card.KeyVersion);
        }

        public void StagePassage(SubscriptionPassageRecord record)
        {
            RequireAuthentication();
            ArgumentNullException.ThrowIfNull(record);
            _stagedPassages.Add(record);
        }

        public CardTransactionProof Commit(TransactionContext context)
        {
            ArgumentNullException.ThrowIfNull(context);
            RequireAuthentication();
            try
            {
                if (card.TearOnNextCommit)
                {
                    card.TearOnNextCommit = false;
                    throw new CardRemovedException();
                }

                var counter = card.TransactionCounter + 1;
                var seal = JanusCardSeals.ComputeTransactionSealV2(card._macKey, card.Uid, context.ToSealed(counter));

                card.TransactionCounter = counter;
                card._passages.AddRange(_stagedPassages);
                if (card._passages.Count > CardLayout.PassageRecordCapacity)
                    card._passages.RemoveRange(0, card._passages.Count - CardLayout.PassageRecordCapacity);

                return new CardTransactionProof(counter, Convert.ToHexString(seal), card.KeyVersion);
            }
            finally
            {
                Abort();
            }
        }

        public void Abort() => _stagedPassages.Clear();

        private void RequireAuthentication()
        {
            if (!_authenticated)
                throw new CardOperationException("Authentication required.");
        }
    }
}
