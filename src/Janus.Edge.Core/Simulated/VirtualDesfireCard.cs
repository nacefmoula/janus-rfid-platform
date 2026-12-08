using Janus.Domain.Offline;
using Janus.CardSecurity;
using Janus.Edge.Hardware;

namespace Janus.Edge.Simulated;

/// <summary>Données de personnalisation d'une carte virtuelle.</summary>
public sealed record VirtualCardPersonalization
{
    /// <summary>UID hexadécimal (4 à 10 octets).</summary>
    public required string Uid { get; init; }
    /// <summary>Profil tarifaire.</summary>
    public string ProfileCode { get; init; } = "STANDARD";
    /// <summary>Fin de validité de la carte.</summary>
    public required DateTimeOffset CardExpiresAt { get; init; }
    /// <summary>Fin de validité du profil, ou null.</summary>
    public DateTimeOffset? ProfileExpiresAt { get; init; }
    /// <summary>Titres inscrits (fichier 02).</summary>
    public IReadOnlyList<CardContract> Contracts { get; init; } = [];
    /// <summary>Solde initial du porte-monnaie.</summary>
    public int WalletMillimes { get; init; }
    /// <summary>Limite haute du fichier valeur (plafond F-TIT-06).</summary>
    public int WalletLimitMillimes { get; init; } = OfflineRuleSettings.DefaultWalletCapMillimes;
}

/// <summary>
/// Carte DESFire EV3 virtuelle portant l'application JANUS (ADR-009 §2.1 et §6) : environnement (01),
/// contrats (02), porte-monnaie plafonné et jamais négatif (03), passages cycliques (04), dernière action (05),
/// compteur et sceau de transaction (06). Validation groupée en tout ou rien.
/// </summary>
/// <remarks>
/// L'accès est typé, pas octet par octet : le format binaire des fichiers sera fixé avec les adaptateurs
/// réels (lot 6E). L'authentification est un défi-réponse simplifié, pas le protocole EV2 complet.
/// </remarks>
public sealed class VirtualDesfireCard
{
    private readonly byte[] _authKey;
    private readonly byte[] _macKey;
    private readonly List<CardPassageRecord> _passages = [];
    private readonly CardContract[] _contracts;
    private readonly string _profileCode;
    private readonly DateTimeOffset _cardExpiresAt;
    private readonly DateTimeOffset? _profileExpiresAt;
    private readonly int _walletLimit;

    internal VirtualDesfireCard(VirtualCardPersonalization data, byte[] authKey, byte[] macKey, byte keyVersion)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentOutOfRangeException.ThrowIfNegative(data.WalletMillimes);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(data.WalletMillimes, data.WalletLimitMillimes);
        Uid = Convert.ToHexString(JanusCardKeys.UidBytes(data.Uid));
        _authKey = authKey;
        _macKey = macKey;
        KeyVersion = keyVersion;
        _profileCode = data.ProfileCode;
        _cardExpiresAt = data.CardExpiresAt;
        _profileExpiresAt = data.ProfileExpiresAt;
        _contracts = [.. data.Contracts];
        WalletMillimes = data.WalletMillimes;
        _walletLimit = data.WalletLimitMillimes;
    }

    /// <summary>UID (hexadécimal, majuscules).</summary>
    public string Uid { get; }
    /// <summary>Version des clés de la carte.</summary>
    public byte KeyVersion { get; }
    /// <summary>Solde du porte-monnaie (inspection de simulation).</summary>
    public int WalletMillimes { get; private set; }
    /// <summary>Fichier 05 (inspection de simulation).</summary>
    public long LastAppliedActionNumber { get; private set; }
    /// <summary>Compteur de transactions (inspection de simulation).</summary>
    public long TransactionCounter { get; private set; }
    /// <summary>Passages inscrits, du plus ancien au plus récent (inspection de simulation).</summary>
    public IReadOnlyList<CardPassageRecord> RecentPassages => _passages;

    /// <summary>Injection de panne : la prochaine validation échoue comme si la carte quittait le champ.</summary>
    public bool TearOnNextCommit { get; set; }

    internal ICardSession OpenSession() => new Session(this);

    internal VirtualDesfireCard CopyWithSameKeys() => CopyWithKeys((byte[])_authKey.Clone(), (byte[])_macKey.Clone());

    internal VirtualDesfireCard CopyWithKeys(byte[] authKey, byte[] macKey)
    {
        var copy = new VirtualDesfireCard(new VirtualCardPersonalization
        {
            Uid = Uid,
            ProfileCode = _profileCode,
            CardExpiresAt = _cardExpiresAt,
            ProfileExpiresAt = _profileExpiresAt,
            Contracts = _contracts,
            WalletMillimes = WalletMillimes,
            WalletLimitMillimes = _walletLimit,
        }, authKey, macKey, KeyVersion)
        {
            LastAppliedActionNumber = LastAppliedActionNumber,
            TransactionCounter = TransactionCounter,
        };
        copy._passages.AddRange(_passages);
        return copy;
    }

    private sealed class Session(VirtualDesfireCard card) : ICardSession
    {
        private bool _authenticated;
        private int _credits;
        private int _debits;
        private readonly List<CardPassageRecord> _stagedPassages = [];
        private long? _stagedLastAction;

        public string Uid => card.Uid;

        public byte[] RespondToChallenge(ReadOnlySpan<byte> challenge)
        {
            _authenticated = true;
            return JanusCardKeys.ChallengeResponse(card._authKey, challenge, card.Uid);
        }

        public CardReadout Read()
        {
            RequireAuthentication();
            var image = new CardImage(card.Uid, card._profileCode, card._cardExpiresAt, card._profileExpiresAt,
                card._contracts, card.WalletMillimes, card._passages, card.LastAppliedActionNumber);
            return new CardReadout(image, card.TransactionCounter, card.KeyVersion);
        }

        public void StageCredit(int amountMillimes)
        {
            RequireAuthentication();
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(amountMillimes);
            _credits = checked(_credits + amountMillimes);
        }

        public void StageDebit(int amountMillimes)
        {
            RequireAuthentication();
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(amountMillimes);
            _debits = checked(_debits + amountMillimes);
        }

        public void StagePassage(CardPassageRecord record)
        {
            RequireAuthentication();
            ArgumentNullException.ThrowIfNull(record);
            _stagedPassages.Add(record);
        }

        public void StageLastAppliedAction(long actionNumber)
        {
            RequireAuthentication();
            _stagedLastAction = actionNumber;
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

                // Contrôles du fichier valeur DESFire : crédit sous la limite haute, débit sans passer sous zéro.
                var before = card.WalletMillimes;
                var afterCredits = (long)before + _credits;
                if (afterCredits > card._walletLimit)
                    throw new CardOperationException("Credit would exceed the value file upper limit.");
                var after = afterCredits - _debits;
                if (after < 0)
                    throw new CardOperationException("Debit would make the value file negative.");
                var lastAction = _stagedLastAction ?? card.LastAppliedActionNumber;
                if (lastAction < card.LastAppliedActionNumber || (_stagedLastAction is not null && lastAction == card.LastAppliedActionNumber))
                    throw new CardOperationException("The last applied action number must strictly increase.");

                var counter = card.TransactionCounter + 1;
                var mac = JanusCardKeys.ComputeTransactionMac(card._macKey, card.Uid,
                    new SealedTransaction(context.OccurredAt, context.EquipmentId, counter, before, (int)after, lastAction));

                card.WalletMillimes = (int)after;
                card.LastAppliedActionNumber = lastAction;
                card.TransactionCounter = counter;
                card._passages.AddRange(_stagedPassages);
                if (card._passages.Count > CardLayout.PassageRecordCapacity)
                    card._passages.RemoveRange(0, card._passages.Count - CardLayout.PassageRecordCapacity);

                return new CardTransactionProof(counter, Convert.ToHexString(mac), card.KeyVersion, before, (int)after, lastAction);
            }
            finally
            {
                Abort();
            }
        }

        public void Abort()
        {
            _credits = 0;
            _debits = 0;
            _stagedPassages.Clear();
            _stagedLastAction = null;
        }

        private void RequireAuthentication()
        {
            if (!_authenticated)
                throw new CardOperationException("Authentication required.");
        }
    }
}
