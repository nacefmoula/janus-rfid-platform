using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Janus.CardSecurity;
using Janus.Edge.Hardware;
using Janus.Edge.Simulated;
using Microsoft.Extensions.Logging;

namespace Janus.Edge.Terminal.Hardware;

/// <summary>Là où une borne simulée trouve le contenu d'une carte qu'elle ne connaît pas.</summary>
internal interface ICardSource
{
    /// <summary>Contenu de la carte, ou null si la source ne la connaît pas ou ne répond pas.</summary>
    VirtualCardFile? Find(string cardUid);
}

/// <summary>
/// Plateforme de démonstration : elle recopie une carte vendue par son guichet. La route n'existe qu'en simulation ; ailleurs, elle
/// répond 404 et toute carte est étrangère.
/// </summary>
internal sealed class PlatformCardSource(PlatformConnection platform, TerminalHealth health) : ICardSource
{
    private const string Route = "/api/terminals/me/simulated-card";
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(2);

    public VirtualCardFile? Find(string cardUid)
    {
        if (!health.Online || platform.Identity is not { } identity)
            return null;
        using var timeout = new CancellationTokenSource(Patience);
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(Route, UriKind.Relative)) { Content = JsonContent.Create(new { cardUid }) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", identity.Token);
        try
        {
            using var response = platform.Http.Send(request, timeout.Token);
            if (!response.IsSuccessStatusCode)
                return null;
            using var body = response.Content.ReadAsStream(timeout.Token);
            return JsonSerializer.Deserialize<VirtualCardFile>(body, TwinCards.Json);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException or IOException)
        {
            return null;
        }
    }
}

/// <summary>Cartes virtuelles d'une borne simulée, une par fichier : elles gardent leurs passages d'un démarrage à l'autre.</summary>
internal sealed partial class TwinCards(string directory, ICardSource source, ILogger<TwinCards> logger)
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    /// <summary>
    /// Carte de ce numéro, ou null si personne ne la connaît. Le guichet écrit les abonnements, la borne les passages : la copie du
    /// guichet apporte les premiers, le fichier de la borne garde les seconds tant qu'aucune autre borne n'a écrit la carte.
    /// </summary>
    public VirtualDesfireCard? Find(string cardUid)
    {
        var known = Load(cardUid);
        var fresh = source.Find(cardUid);
        var file = fresh is null ? known
            : known is null || known.TransactionCounter < fresh.TransactionCounter ? fresh
            : fresh with { TransactionCounter = known.TransactionCounter, Passages = known.Passages };
        if (file is null)
            return null;
        try
        {
            return VirtualCardFiles.Restore(SimulationKeySet.Test, file);
        }
        catch (ArgumentException ex)
        {
            Unusable(logger, TerminalHealth.Mask(cardUid), ex.Message);
            return null;
        }
    }

    /// <summary>Garde la carte après une écriture.</summary>
    public void Save(VirtualDesfireCard card)
    {
        try
        {
            TerminalFiles.Replace(PathOf(card.Uid), JsonSerializer.Serialize(card.ToFile(), Json), durable: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Unusable(logger, TerminalHealth.Mask(card.Uid), ex.Message);
        }
    }

    private VirtualCardFile? Load(string cardUid)
    {
        try
        {
            return File.Exists(PathOf(cardUid)) ? JsonSerializer.Deserialize<VirtualCardFile>(File.ReadAllText(PathOf(cardUid)), Json) : null;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            Unusable(logger, TerminalHealth.Mask(cardUid), ex.Message);
            return null;
        }
    }

    // Le numéro vient d'un lecteur ou d'un fichier : seuls des chiffres hexadécimaux deviennent un nom de fichier.
    private string PathOf(string cardUid) => Path.Combine(directory, Convert.ToHexString(JanusCardKeys.UidBytes(cardUid)) + ".json");

    [LoggerMessage(Level = LogLevel.Warning, Message = "The virtual card {Card} cannot be used: {Reason}")]
    private static partial void Unusable(ILogger logger, string card, string reason);
}

/// <summary>Lecteur d'une borne simulée : relie la carte posée dans le champ à la carte virtuelle du même numéro.</summary>
internal sealed class TwinCardReader(ICardField field, TwinCards cards) : ICardReader
{
    private string? _uid;
    private VirtualDesfireCard? _card;

    public ICardSession? DetectCard()
    {
        if (field.ReadUid() is not { } uid)
        {
            (_uid, _card) = (null, null);
            return null;
        }
        if (!string.Equals(uid, _uid, StringComparison.Ordinal))
            (_uid, _card) = (uid, IsUid(uid) ? cards.Find(uid) : null);
        if (_card is null)
            return new ForeignCard(uid);
        var reader = new SimulatedCardReader();
        reader.Present(_card);
        return new TwinSession(reader.DetectCard()!, _card, cards);
    }

    private static bool IsUid(string uid) => uid.Length is >= 8 and <= 20 && uid.Length % 2 == 0 && uid.All(char.IsAsciiHexDigit);

    /// <summary>Session d'une carte virtuelle, gardée sur le disque après chaque écriture.</summary>
    private sealed class TwinSession(ICardSession inner, VirtualDesfireCard card, TwinCards cards) : ICardSession
    {
        public string Uid => inner.Uid;
        public byte[] RespondToChallenge(ReadOnlySpan<byte> challenge) => inner.RespondToChallenge(challenge);
        public CardReadout Read() => inner.Read();
        public void StagePassage(Domain.Subscriptions.SubscriptionPassageRecord record) => inner.StagePassage(record);
        public void StageEnvironment(CardEnvironmentFile file) => inner.StageEnvironment(file);
        public void StageContract(CardContractFile file) => inner.StageContract(file);
        public CardTransactionProof Commit(TransactionContext context) => Saved(inner.Commit(context));
        public CardTransactionProof CommitCardWrite(CardWriteContext context) => Saved(inner.CommitCardWrite(context));
        public void Abort() => inner.Abort();

        private CardTransactionProof Saved(CardTransactionProof proof)
        {
            cards.Save(card);
            return proof;
        }
    }

    /// <summary>Carte sans application JANUS (carte bancaire, badge, carte d'une autre société) : elle échoue à l'authentification.</summary>
    private sealed class ForeignCard(string uid) : ICardSession
    {
        public string Uid => uid;
        public byte[] RespondToChallenge(ReadOnlySpan<byte> challenge) => RandomNumberGenerator.GetBytes(16);
        public CardReadout Read() => throw Refusal();
        public void StagePassage(Domain.Subscriptions.SubscriptionPassageRecord record) => throw Refusal();
        public void StageEnvironment(CardEnvironmentFile file) => throw Refusal();
        public void StageContract(CardContractFile file) => throw Refusal();
        public CardTransactionProof Commit(TransactionContext context) => throw Refusal();
        public CardTransactionProof CommitCardWrite(CardWriteContext context) => throw Refusal();
        public void Abort() { }

        private static CardOperationException Refusal() => new("This card has no JANUS application.");
    }
}
