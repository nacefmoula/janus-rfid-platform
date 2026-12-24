using System.Security.Cryptography;
using Janus.Domain.EdgeSync;
using Janus.Edge.Hardware;
using Janus.Edge.Processing;
using Janus.Edge.Upload;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Janus.Edge.Terminal.Services;

/// <summary>
/// Seul service qui parle à la plateforme : enrôlement, renouvellement des identifiants, listes signées et envoi des passages. Il part
/// deux secondes après un passage, sinon chaque minute, et s'espace tout seul quand la plateforme ne répond pas.
/// </summary>
internal sealed partial class SyncService(
    PlatformConnection platform, EdgeLists lists, IEventJournal journal, TerminalHealth health, PassageBell bell,
    IOptions<TerminalOptions> options, TimeProvider time, ILogger<SyncService> logger) : BackgroundService
{
    // Regroupe les passages d'une même montée dans un seul envoi.
    private static readonly TimeSpan UploadDelay = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan PurgeInterval = TimeSpan.FromHours(1);

    private readonly EdgeUploader _uploader = new(journal, platform);
    private readonly Backoff _backoff = new(TimeSpan.FromSeconds(5), TimeSpan.FromMinutes(5));
    private readonly Backoff _renewalBackoff = new(TimeSpan.FromMinutes(1), TimeSpan.FromHours(1));
    private DateTimeOffset _nextLists, _nextRenewal, _nextPurge;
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
                await Task.Delay(_backoff.Next(), time, stoppingToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Un échange complet. Faux s'il a échoué : le suivant attendra.</summary>
    internal async Task<bool> StepAsync(CancellationToken cancellationToken)
    {
        try
        {
            if (platform.Identity is null && !await EnrollAsync(cancellationToken).ConfigureAwait(false))
                return false;
            await RenewIfDueAsync(cancellationToken).ConfigureAwait(false);
            var answered = await RefreshListsIfDueAsync(cancellationToken).ConfigureAwait(false);
            var run = await _uploader.RunAsync(lists.Current?.Version ?? 0, cancellationToken).ConfigureAwait(false);
            if (run.Results.Count > 0)
                Uploaded(logger, run.Results.Count, journal.UnsentCount);
            foreach (var refused in run.Results.Where(r => r.Result is EdgeEventResults.Invalid or EdgeEventResults.Conflict))
                PassageRefused(logger, refused.Sequence, refused.Result, refused.Reason);
            PurgeIfDue();
            health.Journal(fault: null);
            if (!run.Reached)
                return Failed("The platform is unreachable.");
            // Rien à demander ni à envoyer : ce tour ne dit rien du réseau.
            if (!answered && run.Results.Count == 0)
                return true;
            if (_reported is not null)
                Back(logger);
            _reported = null;
            health.Platform(problem: null);
            return true;
        }
        catch (EdgePlatformUnavailableException ex)
        {
            return Failed(ex.Message);
        }
        catch (EdgePlatformException ex)
        {
            return Failed(ex.Message);
        }
        catch (SignedListsException ex)
        {
            return Failed($"The lists received are refused: {ex.Message}");
        }
        catch (JournalUnavailableException ex)
        {
            health.Journal(ex.Message);
            return Failed(ex.Message);
        }
        catch (Exception ex) when (ex is CryptographicException or IOException or UnauthorizedAccessException)
        {
            return Failed($"The identity cannot be saved: {ex.Message}");
        }
    }

    private async Task<bool> EnrollAsync(CancellationToken cancellationToken)
    {
        var path = options.Value.EnrollmentKeyFile;
        if (path.Length == 0 || !File.Exists(path))
            return Failed("This terminal is not enrolled: run 'janus-terminal enroll'.");
        await platform.EnrollAsync((await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false)).Trim(), cancellationToken).ConfigureAwait(false);
        Enrolled(logger, options.Value.Code);
        return true;
    }

    // Un renouvellement raté ne coupe rien : les identifiants en cours valent encore un tiers de leur vie.
    private async Task RenewIfDueAsync(CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        if (platform.Identity is not { } identity || now < identity.RenewFrom || now < _nextRenewal)
            return;
        try
        {
            await platform.RenewAsync(cancellationToken).ConfigureAwait(false);
            _renewalBackoff.Reset();
            Renewed(logger, platform.Identity.ExpiresAt);
        }
        catch (Exception ex) when (ex is EdgePlatformException or EdgePlatformUnavailableException or CryptographicException or IOException or UnauthorizedAccessException)
        {
            _nextRenewal = now + _renewalBackoff.Next();
            NotRenewed(logger, identity.ExpiresAt, ex.Message);
        }
    }

    private async Task<bool> RefreshListsIfDueAsync(CancellationToken cancellationToken)
    {
        if (time.GetUtcNow() < _nextLists)
            return false;
        lists.Apply(await platform.GetListsAsync(cancellationToken).ConfigureAwait(false));
        health.Lists(DateTimeOffset.FromUnixTimeSeconds(lists.Current!.IssuedAt));
        _nextLists = time.GetUtcNow() + options.Value.SyncInterval * 0.8;
        return true;
    }

    private void PurgeIfDue()
    {
        var now = time.GetUtcNow();
        if (now < _nextPurge)
            return;
        journal.PurgeSent(now - options.Value.SentRetention);
        _nextPurge = now + PurgeInterval;
    }

    // Une panne qui dure ne remplit pas le journal technique : elle est écrite une fois, puis quand elle change.
    private bool Failed(string problem)
    {
        if (!string.Equals(problem, _reported, StringComparison.Ordinal))
            Problem(logger, problem);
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

    [LoggerMessage(Level = LogLevel.Warning, Message = "Exchange with the platform failed: {Problem}")]
    private static partial void Problem(ILogger logger, string problem);

    [LoggerMessage(Level = LogLevel.Information, Message = "Exchange with the platform works again.")]
    private static partial void Back(ILogger logger);
}
