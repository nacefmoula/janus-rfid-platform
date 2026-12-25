using System.Security.Cryptography;
using Janus.Api.Configuration;
using Janus.Api.Security;
using Janus.Domain.Passes;

namespace Janus.Api.Features.Passes;

/// <summary>
/// Clé qui signe les titres numériques (ADR-017, décision 12). Elle ne sert à rien d'autre : qui la vole fabrique des titres. En
/// Development et sans fichier, c'est une clé publique d'essai.
/// </summary>
public sealed class PassSigner : IDisposable
{
    private readonly ECDsa _key;

    /// <summary>Charge la clé.</summary>
    /// <exception cref="InvalidOperationException">Fichier illisible, ou clé d'une autre courbe que P-256.</exception>
    public PassSigner(OnlineSalesSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _key = settings.PassSigningKeyPath is { } path ? EquipmentCertificateAuthority.ReadKey(path, "OnlineSales:PassSigningKeyPath") : PassKeys.CreateDemoKey();
        if (_key.KeySize != 256)
            throw new InvalidOperationException("Configuration error: 'OnlineSales:PassSigningKeyPath' must be a P-256 private key.");
        PublicKey = PassKeys.ExportPoint(_key);
    }

    /// <summary>Clé publique, donnée aux contrôleurs.</summary>
    public string PublicKey { get; }

    /// <summary>Écrit et signe un titre.</summary>
    public string Sign(PassTicket ticket) => PassTicketFormat.Sign(ticket, _key);

    /// <inheritdoc />
    public void Dispose() => _key.Dispose();
}
