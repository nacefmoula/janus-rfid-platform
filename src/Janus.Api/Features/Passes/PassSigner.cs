using System.Security.Cryptography;
using Janus.Api.Configuration;
using Janus.Api.Security;
using Janus.Domain.Passes;

namespace Janus.Api.Features.Passes;

/// <summary>
/// Clé qui signe les titres numériques (ADR-017, décision 12). Elle ne sert à rien d'autre : qui la vole fabrique des titres. En
/// Development et sans fichier, c'est une clé publique d'essai ; ailleurs et sans fichier, rien ne se signe ni ne s'accepte.
/// </summary>
public sealed class PassSigner : IDisposable
{
    /// <summary>Fin du nom de la clé d'avant, posée à côté de la clé en service pendant un remplacement.</summary>
    public const string PreviousSuffix = ".previous";
    private const string Setting = "OnlineSales:PassSigningKeyPath";
    private const int KeyIdLength = 16;

    private readonly ECDsa? _key;

    /// <summary>Charge la clé, et celle d'avant s'il y en a une.</summary>
    /// <exception cref="InvalidOperationException">Fichier illisible, ou clé d'une autre courbe que P-256.</exception>
    public PassSigner(OnlineSalesSettings settings, IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (settings.PassSigningKeyPath is not { } path)
            _key = environment.IsDevelopment() ? PassKeys.CreateDemoKey() : null;
        else
            _key = Read(path);
        if (_key is null)
            return;
        var current = PassKeys.ExportPoint(_key);
        KeyId = current[..KeyIdLength];
        PublicKeys = [current];
        if (settings.PassSigningKeyPath is { } known && File.Exists(known + PreviousSuffix))
        {
            using var previous = Read(known + PreviousSuffix);
            PublicKeys = [current, PassKeys.ExportPoint(previous)];
        }
    }

    /// <summary>Clés publiques données aux contrôleurs ; deux pendant un remplacement, aucune si rien ne se signe.</summary>
    public IReadOnlyList<string> PublicKeys { get; } = [];

    /// <summary>Début de la clé en service : un téléphone dont le titre porte une autre clé le renouvelle.</summary>
    public string KeyId { get; } = "";

    /// <summary>Écrit et signe un titre.</summary>
    /// <exception cref="InvalidOperationException">Aucune clé n'est en place.</exception>
    public string Sign(PassTicket ticket) =>
        PassTicketFormat.Sign(ticket, _key ?? throw new InvalidOperationException($"Configuration error: '{Setting}' is required to sign a pass."));

    /// <inheritdoc />
    public void Dispose() => _key?.Dispose();

    private static ECDsa Read(string path)
    {
        var key = EquipmentCertificateAuthority.ReadKey(path, Setting);
        if (key.KeySize == 256)
            return key;
        key.Dispose();
        throw new InvalidOperationException($"Configuration error: '{Setting}' must be a P-256 private key.");
    }
}
