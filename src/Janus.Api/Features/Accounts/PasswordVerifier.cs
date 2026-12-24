using Janus.Domain.Accounts;

namespace Janus.Api.Features.Accounts;

/// <summary>
/// Calcul des empreintes de mot de passe. Volontairement lent, il est limité en parallèle : une rafale de connexions ne peut pas
/// prendre tous les processeurs aux passages des bornes et aux ventes.
/// </summary>
public sealed class PasswordVerifier : IDisposable
{
    private static readonly TimeSpan MaxWait = TimeSpan.FromSeconds(5);
    /// <summary>Calculs en attente au plus. Au-delà, la réponse est immédiate : une file longue ferait attendre tout le monde pour rien.</summary>
    private const int MaxWaiting = 16;
    private int _waiting;
    private readonly SemaphoreSlim _slots = new(Math.Max(1, Environment.ProcessorCount / 2));

    /// <summary>Vérifie un mot de passe ; null si le serveur est trop occupé.</summary>
    public Task<bool?> VerifyAsync(string password, string stored, CancellationToken cancellationToken) =>
        RunAsync<bool?>(() => PasswordHash.Verify(password, stored), cancellationToken);

    /// <summary>Calcule une empreinte ; null si le serveur est trop occupé.</summary>
    public Task<string?> CreateAsync(string password, CancellationToken cancellationToken) =>
        RunAsync(() => (string?)PasswordHash.Create(password), cancellationToken);

    private async Task<T?> RunAsync<T>(Func<T> compute, CancellationToken cancellationToken)
    {
        try
        {
            if (Interlocked.Increment(ref _waiting) > MaxWaiting || !await _slots.WaitAsync(MaxWait, cancellationToken))
                return default;
        }
        finally
        {
            Interlocked.Decrement(ref _waiting);
        }
        try
        {
            return await Task.Run(compute, cancellationToken);
        }
        finally
        {
            _slots.Release();
        }
    }

    /// <inheritdoc />
    public void Dispose() => _slots.Dispose();
}
