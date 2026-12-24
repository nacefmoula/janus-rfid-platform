using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Janus.Domain.Subscriptions;
using Janus.Edge.Processing;

namespace Janus.Edge.Terminal;

/// <summary>Service rendu par la borne.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<TerminalState>))]
internal enum TerminalState
{
    /// <summary>Attend sa mise en service.</summary>
    NotEnrolled,
    /// <summary>N'a pas encore reçu de listes : aucune carte n'est traitée.</summary>
    NotReady,
    /// <summary>En service.</summary>
    InService,
    /// <summary>En service avec des listes de plus de 24 h.</summary>
    Degraded,
    /// <summary>Lecteur ou journal en panne : toutes les cartes sont refusées.</summary>
    Fault
}

/// <summary>Dernier passage traité ; le numéro de la carte est coupé.</summary>
internal sealed record LastPassage(DateTimeOffset At, string Card, bool Accepted, string Reason);

/// <summary>État de la borne à un instant.</summary>
internal sealed record TerminalSnapshot(
    string Code, string Software, TerminalState State, DateTimeOffset UpdatedAt, DateTimeOffset StartedAt, int Unsent,
    DateTimeOffset? LastContactAt, DateTimeOffset? ListsIssuedAt, DateTimeOffset? CredentialsExpireAt, LastPassage? LastPassage, string? Problem)
{
    /// <summary>Au-delà, le programme est considéré comme arrêté.</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(2);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    public string Write() => JsonSerializer.Serialize(this, Json);

    /// <summary>Dernier état écrit, ou null s'il n'y en a pas de lisible.</summary>
    public static TerminalSnapshot? Read(string path)
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<TerminalSnapshot>(File.ReadAllText(path), Json) : null;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}

/// <summary>Ce que les services de la borne savent d'elle. Chacun écrit ses faits ; l'état s'en déduit.</summary>
internal sealed class TerminalHealth(TimeProvider time)
{
    private static readonly TimeSpan MaxListAge = SubscriptionRuleSettings.Default().MaxListAge;

    private readonly Lock _gate = new();
    private readonly DateTimeOffset _startedAt = time.GetUtcNow();
    private long _passageLoop = time.GetTimestamp();
    private DateTimeOffset? _lastContactAt, _listsIssuedAt, _credentialsExpireAt;
    private LastPassage? _lastPassage;
    private string? _readerFault, _journalFault, _platformProblem;
    private bool _enrolled;

    /// <summary>Peut-on espérer une réponse de la plateforme ? Faux après un échange raté, jusqu'au suivant qui aboutit.</summary>
    public bool Online { get { lock (_gate) return _enrolled && _platformProblem is null; } }

    /// <summary>Temps écoulé depuis le dernier tour de la boucle des passages : le chien de garde s'en sert.</summary>
    public TimeSpan SincePassageLoop { get { lock (_gate) return time.GetElapsedTime(_passageLoop); } }

    /// <summary>La boucle des passages tourne ; <paramref name="readerFault"/> dit pourquoi le lecteur ne répond pas.</summary>
    public void PassageLoop(string? readerFault)
    {
        lock (_gate)
        {
            _passageLoop = time.GetTimestamp();
            _readerFault = readerFault;
        }
    }

    public void Enrolled(DateTimeOffset credentialsExpireAt) { lock (_gate) (_enrolled, _credentialsExpireAt) = (true, credentialsExpireAt); }

    public void Lists(DateTimeOffset issuedAt) { lock (_gate) _listsIssuedAt = issuedAt; }

    /// <summary>Échange avec la plateforme : <paramref name="problem"/> est null s'il a abouti.</summary>
    public void Platform(string? problem)
    {
        lock (_gate)
        {
            _platformProblem = problem;
            if (problem is null)
                _lastContactAt = time.GetUtcNow();
        }
    }

    public void Journal(string? fault) { lock (_gate) _journalFault = fault; }

    public void Passage(string cardUid, PassageOutcome outcome)
    {
        lock (_gate)
        {
            _lastPassage = new LastPassage(time.GetUtcNow(), Mask(cardUid), outcome.Signal.Accepted, outcome.Signal.Reason);
            _journalFault = outcome.EquipmentFault ? "The journal refused a write." : null;
        }
    }

    public TerminalSnapshot Snapshot(string code, string software, int unsent)
    {
        lock (_gate)
        {
            var now = time.GetUtcNow();
            var state = !_enrolled ? TerminalState.NotEnrolled
                : _readerFault is not null || _journalFault is not null ? TerminalState.Fault
                : _listsIssuedAt is not { } issued ? TerminalState.NotReady
                : now - issued > MaxListAge ? TerminalState.Degraded
                : TerminalState.InService;
            return new TerminalSnapshot(code, software, state, now, _startedAt, unsent, _lastContactAt, _listsIssuedAt, _credentialsExpireAt, _lastPassage,
                _journalFault ?? _readerFault ?? _platformProblem);
        }
    }

    /// <summary>Fin du numéro d'une carte : assez pour la reconnaître, pas pour la copier.</summary>
    public static string Mask(string cardUid) => cardUid.Length > 4 ? "…" + cardUid[^4..] : "…";
}
