namespace Janus.Api.Features.OnlineSales.Photos;

/// <summary>
/// Limite les images lues en même temps, photos et documents ensemble : chacune peut prendre une centaine de mégaoctets une fois
/// décodée, et quelques envois simultanés suffiraient à arrêter le serveur. Les suivantes attendent, sans rien occuper.
/// </summary>
internal sealed class ImageGate : IDisposable
{
    private const int Slots = 2;
    // Un envoi volontairement lent ne garde pas sa place.
    private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(20);
    private readonly SemaphoreSlim _slots = new(Slots, Slots);

    /// <summary>Lit l'image envoyée puis la traite. <paramref name="work"/> reçoit null si elle est vide, trop lourde ou trop lente.</summary>
    public async Task<T> RunAsync<T>(HttpContext http, Func<byte[]?, Task<T>> work, CancellationToken cancellationToken)
    {
        await _slots.WaitAsync(cancellationToken);
        try
        {
            return await work(await ReadAsync(http, cancellationToken));
        }
        finally
        {
            _slots.Release();
        }
    }

    /// <inheritdoc />
    public void Dispose() => _slots.Dispose();

    // Le corps est l'image elle-même. La taille annoncée n'est pas crue : la lecture s'arrête à la limite.
    private static async Task<byte[]?> ReadAsync(HttpContext http, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(ReadTimeout);
        using var buffer = new MemoryStream();
        try
        {
            await http.Request.Body.CopyToAsync(buffer, limit.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }
        return buffer.Length is > 0 and <= ImageRewriter.MaxUploadBytes ? buffer.ToArray() : null;
    }
}
