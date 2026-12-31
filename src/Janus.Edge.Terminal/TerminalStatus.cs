using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Janus.Domain.Subscriptions;
using Janus.Edge.Hardware;
using Janus.Edge.Processing;

namespace Janus.Edge.Terminal;

/// <summary>Service rendu par la borne.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<TerminalState>))]
internal enum TerminalState
{
    /// <summary>Attend sa mise en service.</summary>
    NotEnrolled,
    /// <summary>N'a pas de listes utilisables : aucune carte n'est traitée.</summary>
    NotReady,
    /// <summary>En service.</summary>
    InService,
    /// <summary>En service avec des listes de plus de 24 h.</summary>
    Degraded,
    /// <summary>Lecteur de cartes, lecteur de codes ou journal en panne.</summary>
    Fault,
    /// <summary>Arrêtée proprement.</summary>
    Stopped
}

/// <summary>
/// Dernier passage traité ; le numéro de la carte, ou du support d'un titre numérique, est coupé. « Qr » est vrai pour un code et absent
/// pour une carte ; « CheckPhoto » est vrai pour un titre papier accepté.
/// </summary>
internal sealed record LastPassage(DateTimeOffset At, string Card, bool Accepted, string Reason, bool? Qr = null, bool? CheckPhoto = null);

/// <summary>État de la borne à un instant, à l'heure de la machine.</summary>
internal sealed record TerminalSnapshot(
    string Code, string Software, string Hardware, TerminalState State, DateTimeOffset UpdatedAt, DateTimeOffset StartedAt, int Unsent,
    DateTimeOffset? LastContactAt, DateTimeOffset? ListsIssuedAt, DateTimeOffset? CredentialsExpireAt, LastPassage? LastPassage, string? Problem)
{
    /// <summary>L'état est réécrit au moins à cet intervalle.</summary>
    public static readonly TimeSpan Refresh = TimeSpan.FromSeconds(10);

    /// <summary>Au-delà, le programme est considéré comme arrêté.</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromSeconds(35);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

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
    private long? _passLoop;
    private DateTimeOffset? _lastContactAt, _listsIssuedAt, _credentialsExpireAt;
    private LastPassage? _lastPassage;
    private string? _readerFault, _codeReaderFault, _diskFault, _listsProblem, _clockProblem, _platformProblem;
    private bool _enrolled;

    /// <summary>Peut-on espérer une réponse de la plateforme ? Faux après un échange raté, jusqu'au suivant qui aboutit.</summary>
    public bool Online { get { lock (_gate) return _enrolled && _platformProblem is null; } }

    /// <summary>Le disque a refusé une écriture, et aucune n'a réussi depuis.</summary>
    public bool DiskFault { get { lock (_gate) return _diskFault is not null; } }

    /// <summary>Temps écoulé depuis le dernier tour de la plus lente des deux boucles, cartes et codes : le chien de garde s'en sert.</summary>
    public TimeSpan SincePassageLoop { get { lock (_gate) return time.GetElapsedTime(Math.Min(_passageLoop, _passLoop ?? _passageLoop)); } }

    /// <summary>La boucle des passages tourne ; <paramref name="readerFault"/> dit pourquoi le lecteur ne répond pas.</summary>
    public void PassageLoop(string? readerFault)
    {
        lock (_gate)
        {
            _passageLoop = time.GetTimestamp();
            _readerFault = readerFault;
        }
    }

    /// <summary>La boucle des codes QR tourne ; <paramref name="readerFault"/> dit pourquoi leur lecteur ne répond pas.</summary>
    public void PassLoop(string? readerFault)
    {
        lock (_gate)
        {
            _passLoop = time.GetTimestamp();
            _codeReaderFault = readerFault;
        }
    }

    public void Enrolled(DateTimeOffset credentialsExpireAt) { lock (_gate) (_enrolled, _credentialsExpireAt) = (true, credentialsExpireAt); }

    /// <summary>Listes en service.</summary>
    public void Lists(DateTimeOffset issuedAt) { lock (_gate) (_listsIssuedAt, _listsProblem) = (issuedAt, null); }

    /// <summary>Listes gardées ou reçues, mais refusées.</summary>
    public void ListsRefused(string problem) { lock (_gate) _listsProblem = problem; }

    /// <summary>Écart d'heure avec la plateforme : <paramref name="problem"/> est null s'il est assez petit pour les codes des téléphones.</summary>
    public void Clock(string? problem) { lock (_gate) _clockProblem = problem; }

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

    /// <summary>Écriture sur le disque : seule une écriture réussie efface une panne.</summary>
    public void Disk(string? fault) { lock (_gate) _diskFault = fault; }

    /// <summary>Carte traitée ; <paramref name="diskFault"/> si le journal a refusé une écriture.</summary>
    public void Passage(string cardUid, PassengerSignal signal, bool diskFault)
    {
        lock (_gate)
        {
            _lastPassage = new LastPassage(time.GetUtcNow(), Mask(cardUid), signal.Accepted, signal.Reason);
            _diskFault = diskFault ? Problem.DiskRefuses : null;
        }
    }

    /// <summary>Code QR traité.</summary>
    public void Pass(PassOutcome outcome)
    {
        lock (_gate)
        {
            _lastPassage = new LastPassage(time.GetUtcNow(), Mask(outcome.Result?.Ticket?.CredentialCode ?? ""), outcome.Signal.Accepted, outcome.Signal.Reason,
                Qr: true, CheckPhoto: outcome.Signal.CheckPhoto ? true : null);
            if (outcome.EquipmentFault)
                _diskFault = Problem.DiskRefuses;
            else if (outcome.Result is not null)
                _diskFault = null;
        }
    }

    /// <summary>Carte refusée sans être traitée : borne pas prête, ou panne imprévue.</summary>
    public void Turned(string cardUid, string reason) { lock (_gate) _lastPassage = new LastPassage(time.GetUtcNow(), Mask(cardUid), Accepted: false, reason); }

    public TerminalSnapshot Snapshot(TerminalOptions options, int unsent, bool stopped = false)
    {
        lock (_gate)
        {
            var now = time.GetUtcNow();
            var state = stopped ? TerminalState.Stopped
                : !_enrolled ? TerminalState.NotEnrolled
                : _readerFault is not null || _codeReaderFault is not null || _diskFault is not null ? TerminalState.Fault
                : _listsIssuedAt is not { } issued ? TerminalState.NotReady
                : now - issued > MaxListAge ? TerminalState.Degraded
                : TerminalState.InService;
            var last = _lastPassage is null ? null : _lastPassage with { At = Local(_lastPassage.At) };
            return new TerminalSnapshot(options.Code, SoftwareInfo.Version, options.Hardware.ToString(), state, Local(now), Local(_startedAt), unsent,
                Local(_lastContactAt), Local(_listsIssuedAt), Local(_credentialsExpireAt), last,
                stopped ? null : _diskFault ?? _readerFault ?? _codeReaderFault ?? _listsProblem ?? _clockProblem ?? _platformProblem);
        }
    }

    /// <summary>Fin du numéro d'une carte : assez pour la reconnaître, pas pour la copier.</summary>
    public static string Mask(string cardUid) => cardUid.Length > 4 ? "…" + cardUid[^4..] : "…";

    private DateTimeOffset Local(DateTimeOffset at) => TimeZoneInfo.ConvertTime(at, time.LocalTimeZone);

    private DateTimeOffset? Local(DateTimeOffset? at) => at is { } value ? Local(value) : null;
}
