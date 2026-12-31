using System.Security.Cryptography;
using Janus.Domain.EdgeSync;
using Janus.Edge.Hardware;
using Janus.Edge.Identity;
using Janus.Edge.Processing;
using Janus.Edge.Storage;
using Janus.Edge.Upload;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Janus.Edge.Terminal.Services;

/// <summary>
/// Seul service qui parle à la plateforme : enrôlement, renouvellement des identifiants, listes signées et envoi des passages. Il part
/// deux secondes après un passage, sinon chaque minute, et s'espace tout seul quand la plateforme ne répond pas. Ses étapes ne
/// dépendent pas l'une de l'autre : des listes refusées ou un renouvellement raté ne retiennent aucun passage.
/// </summary>
internal sealed partial class SyncService(
    PlatformConnection platform, EdgeLists lists, SqliteEdgeStore store, TerminalHealth health, PassageBell bell,
    IOptions<TerminalOptions> options, TimeProvider time, ILogger<SyncService> logger) : BackgroundService
{
    // Regroupe les passages d'une même montée dans un seul envoi.
    private static readonly TimeSpan UploadDelay = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan PurgeInterval = TimeSpan.FromHours(1);
    // Une clé de listes refusée juste après un renouvellement ne se règle pas par un autre.
    private static readonly TimeSpan KeyChangeInterval = TimeSpan.FromHours(1);
    // Des listes qui n'arrivent pas, alors que les passages partent, ne sont pas redemandées à chaque envoi.
    private static readonly TimeSpan ListsRetry = TimeSpan.FromMinutes(1);
    // Le code d'un téléphone accepte 45 secondes d'écart : la borne prévient avant de refuser de bons titres.
    private static readonly TimeSpan ClockWarning = TimeSpan.FromSeconds(20);
    // Une borne sans identité regarde souvent si « enroll » en a posé une.
    private static readonly TimeSpan IdentityLook = TimeSpan.FromSeconds(5);

    private readonly SqliteEventJournal _journal = store.Journal;
    private readonly EdgeUploader _uploader = new(store.Journal, platform);
    private readonly PassUploader _passUploader = new(store.Passes, platform);
    private readonly Backoff _backoff = new(TimeSpan.FromSeconds(5), TimeSpan.FromMinutes(5));
    private readonly Backoff _renewalBackoff = new(TimeSpan.FromMinutes(1), TimeSpan.FromHours(1));
    private readonly Deadline _lists = new(time), _renewal = new(time), _purge = new(time);
    private EquipmentIdentity? _identified;
    private bool _keyChanged;
    private string? _reported;

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            if (await StepAsync(stoppingToken).ConfigureAwait(false))
            {
                _backoff.Reset();
                // Une part de hasard : les bornes allumées ensemble au dépôt ne demandent pas leurs listes ensemble.
                if (await bell.WaitAsync(options.Value.SyncInterval * (0.9 + Random.Shared.NextDouble() / 5), stoppingToken).ConfigureAwait(false))
                    await Task.Delay(UploadDelay, time, stoppingToken).ConfigureAwait(false);
            }
            else
            {
                await PauseAsync(_backoff.Next(), stoppingToken).ConfigureAwait(false);
            }
        }
    }

    private async Task PauseAsync(TimeSpan delay, CancellationToken cancellationToken)
    {
        for (; platform.Identity is null && delay > IdentityLook; delay -= IdentityLook)
        {
            await Task.Delay(IdentityLook, time, cancellationToken).ConfigureAwait(false);
            if (Reload())
                return;
        }
        await Task.Delay(delay, time, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Un échange complet. Faux s'il a échoué, même en partie : le suivant attendra.</summary>
    internal async Task<bool> StepAsync(CancellationToken cancellationToken)
    {
        try
        {
            try
            {
                return await ExchangeAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (EdgePlatformException ex) when (ex.StatusCode is 401 or 403)
            {
                // « enroll --replace » a pu poser une nouvelle identité pendant que la borne tournait.
                if (!Reload())
                    throw;
                return await ExchangeAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        catch (JournalUnavailableException ex)
        {
            health.Disk(Problem.Of(ex));
            return Failed(ex);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException && !cancellationToken.IsCancellationRequested)
        {
            // Rien de ce qui vient du réseau ou d'un fichier n'arrête la borne : les passages continuent, l'échange sera refait.
            return Failed(ex);
        }
    }

    private async Task<bool> ExchangeAsync(CancellationToken cancellationToken)
    {
        if (platform.Identity is null && !Reload() && !await EnrollAsync(cancellationToken).ConfigureAwait(false))
            return Failed(Problem.NotEnrolled, "This terminal has no identity.");
        ResumeIfIdentityChanged();
        await RenewIfDueAsync(cancellationToken).ConfigureAwait(false);
        ResumeIfIdentityChanged();
        var (answered, refusal) = await RefreshListsIfDueAsync(cancellationToken).ConfigureAwait(false);
        var run = await UploadAsync(cancellationToken).ConfigureAwait(false);
        if (run.Results.Count > 0)
        {
            // Des passages sont arrivés : la plateforme est là, le prochain essai n'a pas à attendre longtemps.
            _backoff.Reset();
            if (refusal is EdgePlatformUnavailableException)
            {
                _lists.In(ListsRetry);
                return Failed(Problem.ListsLate, refusal.Message);
            }
        }
        if (!run.Reached)
            return Failed(new EdgePlatformUnavailableException());
        if (refusal is not null)
            return Failed(refusal);
        if (!run.Complete)
            return Failed(Problem.IncompleteAnswer, "Some passages came back without a known result.");
        // Rien à demander ni à envoyer : ce tour ne dit rien du réseau.
        if (!answered && run.Results.Count == 0)
            return true;
        if (_reported is not null)
            Back(logger);
        _reported = null;
        health.Platform(problem: null);
        return true;
    }

    // Vrai si une autre identité a été trouvée sur le disque.
    private bool Reload()
    {
        try
        {
            return platform.Load();
        }
        catch (Exception ex) when (ex is CryptographicException or IOException or UnauthorizedAccessException)
        {
            return false; // déjà dit au démarrage, ou écrite à moitié : au tour suivant
        }
    }

    private async Task<bool> EnrollAsync(CancellationToken cancellationToken)
    {
        var path = options.Value.EnrollmentKeyFile;
        if (path.Length == 0 || !File.Exists(path))
            return false;
        var key = (await File.ReadAllLinesAsync(path, cancellationToken).ConfigureAwait(false)).Select(line => line.Trim()).FirstOrDefault(line => line.Length > 0);
        if (key is null)
            return false;
        await platform.EnrollAsync(key, cancellationToken).ConfigureAwait(false);
        Enrolled(logger, options.Value.Code);
        return true;
    }

    // Une nouvelle identité change la clé des listes, et dit où la suite de la borne doit reprendre. Tant que le disque refuse de le
    // noter, c'est à refaire.
    private void ResumeIfIdentityChanged()
    {
        if (ReferenceEquals(platform.Identity, _identified))
            return;
        store.ResumeAfter(platform.Identity!.LastSequence);
        _lists.Now();
        _keyChanged = false;
        _identified = platform.Identity;
    }

    // Un renouvellement raté ne coupe rien : les identifiants en cours valent encore un tiers de leur vie.
    private async Task RenewIfDueAsync(CancellationToken cancellationToken)
    {
        var identity = platform.Identity!;
        try
        {
            platform.SaveIfNeeded();
            if ((time.GetUtcNow() < identity.RenewFrom && !_keyChanged) || !_renewal.IsDue)
                return;
            _renewal.In(KeyChangeInterval);
            await platform.RenewAsync(cancellationToken).ConfigureAwait(false);
            _renewalBackoff.Reset();
            Renewed(logger, platform.Identity!.ExpiresAt);
        }
        catch (Exception ex) when (ex is EdgePlatformUnavailableException or IOException or UnauthorizedAccessException or CryptographicException
            || (ex is EdgePlatformException refused && refused.StatusCode is not (401 or 403)))
        {
            _renewal.In(_renewalBackoff.Next());
            NotRenewed(logger, identity.ExpiresAt, ex.Message);
        }
    }

    // Réponse reçue, et raison du refus s'il y en a une : l'envoi des passages se fait quand même.
    private async Task<(bool Answered, Exception? Refusal)> RefreshListsIfDueAsync(CancellationToken cancellationToken)
    {
        if (!_lists.IsDue)
            return (false, null);
        try
        {
            lists.Apply(await platform.GetListsAsync(cancellationToken).ConfigureAwait(false));
            var issuedAt = DateTimeOffset.FromUnixTimeSeconds(lists.Current!.IssuedAt);
            health.Lists(issuedAt);
            health.Clock((time.GetUtcNow() - issuedAt).Duration() > ClockWarning ? Problem.ClockGap : null);
            _lists.In(options.Value.SyncInterval * 0.8);
            return (true, null);
        }
        catch (SignedListsException ex)
        {
            _keyChanged |= ex.Refusal == SignedListsRefusal.Signature;
            health.ListsRefused(Problem.Of(ex));
            return (true, ex);
        }
        catch (EdgePlatformException ex) when (ex.StatusCode is not (401 or 403))
        {
            return (true, ex);
        }
        catch (EdgePlatformUnavailableException ex)
        {
            return (false, ex); // l'envoi dira si c'est le réseau, ou seulement les listes
        }
    }

    private async Task<EdgeUploadRun> UploadAsync(CancellationToken cancellationToken)
    {
        var run = await _uploader.RunAsync(lists.Current?.Version ?? 0, cancellationToken).ConfigureAwait(false);
        if (run.Reached)
        {
            var passes = await _passUploader.RunAsync(cancellationToken).ConfigureAwait(false);
            run = new EdgeUploadRun([.. run.Results, .. passes.Results]) { Reached = passes.Reached, Complete = run.Complete && passes.Complete };
        }
        if (run.Results.Count > 0)
            Uploaded(logger, run.Results.Count, _journal.UnsentCount + store.Passes.UnsentCount);
        foreach (var refused in run.Results.Where(r => r.Result is EdgeEventResults.Invalid or EdgeEventResults.Conflict))
            PassageRefused(logger, refused.Sequence, refused.Result, refused.Reason);
        if (_purge.IsDue)
        {
            _journal.PurgeSent(time.GetUtcNow() - options.Value.SentRetention);
            store.Passes.PurgeSent(time.GetUtcNow() - options.Value.SentRetention);
            _purge.In(PurgeInterval);
        }
        return run;
    }

    private bool Failed(Exception exception) => Failed(Problem.Of(exception), exception.Message);

    // Une panne qui dure ne remplit pas le journal technique : elle est écrite une fois, puis quand elle change.
    private bool Failed(string problem, string detail)
    {
        if (!string.Equals(problem, _reported, StringComparison.Ordinal))
            ExchangeFailed(logger, detail);
        _reported = problem;
        health.Platform(problem);
        return false;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "{Code} is enrolled.")]
    private static partial void Enrolled(ILogger logger, string code);

    [LoggerMessage(Level = LogLevel.Information, Message = "Credentials renewed until {Until:u}.")]
    private static partial void Renewed(ILogger logger, DateTimeOffset until);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Credentials not renewed yet (valid until {Until:u}): {Reason}")]
    private static partial void NotRenewed(ILogger logger, DateTimeOffset until, string reason);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Count} passages received by the platform, {Left} waiting.")]
    private static partial void Uploaded(ILogger logger, int count, int left);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The platform did not accept passage {Sequence}: {Result} {Reason}")]
    private static partial void PassageRefused(ILogger logger, long sequence, string result, string? reason);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Exchange with the platform failed: {Reason}")]
    private static partial void ExchangeFailed(ILogger logger, string reason);

    [LoggerMessage(Level = LogLevel.Information, Message = "Exchange with the platform works again.")]
    private static partial void Back(ILogger logger);
}
