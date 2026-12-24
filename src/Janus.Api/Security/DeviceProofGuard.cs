using System.Collections.Concurrent;
using Janus.Domain.Accounts;

namespace Janus.Api.Security;

/// <summary>
/// Vérifie la preuve d'un téléphone (<see cref="DeviceProof"/>) et refuse celle qui a déjà servi (ADR-014). Les preuves vues sont en
/// mémoire, le temps de leur validité : avec plusieurs instances, ou juste après un redémarrage, une même preuve pourrait servir une
/// seconde fois dans les deux minutes. Toutes les écritures mobiles portent leur propre identifiant : les rejouer ne les refait pas.
/// </summary>
public sealed class DeviceProofGuard(TimeProvider timeProvider)
{
    /// <summary>Preuve déjà présentée.</summary>
    public const string Replayed = "proof_replayed";

    private const int SweepEvery = 1024;
    private readonly ConcurrentDictionary<string, long> _seen = new(StringComparer.Ordinal);
    private int _added;

    /// <summary>Preuve de la demande en cours, ou la raison du refus.</summary>
    public (DeviceProofResult? Proof, string? Refusal) Check(HttpRequest request, string? token)
    {
        ArgumentNullException.ThrowIfNull(request);
        // Deux en-têtes : on ne saurait pas lequel croire.
        var headers = request.Headers[DeviceProof.Header];
        return headers.Count == 1
            ? DeviceProof.Verify(headers[0], request.Method, request.Scheme, request.Host.Host, request.Path.Value ?? "/", token, timeProvider.GetUtcNow())
            : (null, DeviceProof.Invalid);
    }

    /// <summary>Retient une preuve acceptée ; faux si elle a déjà servi.</summary>
    public bool Accept(DeviceProofResult proof)
    {
        ArgumentNullException.ThrowIfNull(proof);
        var now = timeProvider.GetUtcNow().ToUnixTimeSeconds();
        if (Interlocked.Increment(ref _added) % SweepEvery == 0)
        {
            foreach (var (key, until) in _seen)
            {
                if (until < now)
                    _seen.TryRemove(key, out _);
            }
        }
        // Valable au plus tard à iat + tolérance, et iat est au plus à now + tolérance.
        return _seen.TryAdd($"{proof.KeyThumbprint}/{proof.ProofId}", now + (long)(DeviceProof.ClockTolerance * 2).TotalSeconds);
    }
}
