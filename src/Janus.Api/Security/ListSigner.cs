using System.Security.Cryptography;
using Janus.Api.Configuration;
using Janus.Domain.EdgeSync;
using Janus.Domain.Sales;

namespace Janus.Api.Security;

/// <summary>Clé qui signe les listes des bornes (ADR-012). Elle ne sert à rien d'autre : ni à TLS, ni aux certificats, ni aux ventes.</summary>
public sealed class ListSigner : IDisposable
{
    private readonly ECDsa _key;

    /// <summary>Charge la clé ; en Development et sans fichier, en tire une qui vit le temps du processus.</summary>
    /// <exception cref="InvalidOperationException">Fichier illisible, ou clé d'une autre courbe que P-256.</exception>
    public ListSigner(EquipmentTlsSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _key = settings.ListSigningKeyPath is { } path
            ? EquipmentCertificateAuthority.ReadKey(path, "EquipmentTls:ListSigningKeyPath")
            : ECDsa.Create(ECCurve.NamedCurves.nistP256);
        PublicKey = SaleJournalKeys.Normalize(SaleJournalKeys.Export(_key))
            ?? throw new InvalidOperationException("Configuration error: 'EquipmentTls:ListSigningKeyPath' must be a P-256 private key.");
    }

    /// <summary>Clé publique (SubjectPublicKeyInfo en base64), remise à chaque équipement avec son certificat.</summary>
    public string PublicKey { get; }

    /// <summary>Signe des listes.</summary>
    public string Sign(EquipmentLists lists) => SignedLists.Sign(lists, _key);

    /// <inheritdoc />
    public void Dispose() => _key.Dispose();
}
