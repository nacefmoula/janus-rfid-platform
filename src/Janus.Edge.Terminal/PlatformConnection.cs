using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Janus.Edge.Identity;
using Janus.Edge.Upload;
using Microsoft.Extensions.Options;

namespace Janus.Edge.Terminal;

/// <summary>
/// Lien de la borne avec la plateforme : son identité, gardée d'un démarrage à l'autre, et la connexion qui la présente. Le disque est
/// éprouvé avant toute demande d'identifiants ; s'il lâche quand même entre la demande et l'écriture, la borne travaille avec les nouveaux
/// et réessaie de les écrire.
/// </summary>
internal sealed class PlatformConnection : IEdgePlatform, IPassPlatform, IDisposable
{
    private const long MaxAnswerBytes = 16 * 1024 * 1024;
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private readonly TerminalOptions _options;
    private readonly TerminalFiles _files;
    private readonly TerminalHealth _health;
    private readonly Func<EquipmentIdentity?, HttpMessageHandler> _handler;
    private readonly X509Certificate2? _authority;
    private Link? _link, _retired;
    private bool _unsaved;

    private sealed record Link(EquipmentIdentity Identity, HttpClient Http, HttpEdgePlatform Platform) : IDisposable
    {
        public void Dispose()
        {
            Http.Dispose();
            Identity.Dispose();
        }
    }

    public PlatformConnection(IOptions<TerminalOptions> options, TerminalFiles files, TerminalHealth health, Func<EquipmentIdentity?, HttpMessageHandler>? handler = null)
    {
        _options = options.Value;
        _files = files;
        _health = health;
        _authority = _options.ServerAuthority.Length > 0 ? X509CertificateLoader.LoadCertificateFromFile(_options.ServerAuthority) : null;
        _handler = handler ?? (identity => EquipmentIdentity.CreateHandler(identity, _authority));
    }

    /// <summary>Identité en service, ou null avant l'enrôlement.</summary>
    public EquipmentIdentity? Identity => _link?.Identity;

    /// <summary>Clé qui signe les listes.</summary>
    public string ListsPublicKey => Current.Identity.ListsPublicKey;

    /// <summary>Client HTTP de la borne, avec son certificat.</summary>
    public HttpClient Http => Current.Http;

    private Link Current => _link ?? throw new InvalidOperationException("This terminal is not enrolled yet.");

    /// <summary>
    /// Reprend l'identité gardée si elle est nouvelle : au démarrage, ou après la commande <c>enroll</c> lancée à côté de la borne en
    /// marche.
    /// </summary>
    /// <returns>Vrai si une autre identité est maintenant en service.</returns>
    /// <exception cref="CryptographicException">Identité illisible, ou d'une autre borne.</exception>
    public bool Load()
    {
        if (!File.Exists(_files.Identity))
            return false;
        var identity = EquipmentIdentity.Import(File.ReadAllText(_files.Identity));
        if (!string.Equals(OwnerOf(identity), _options.Code, StringComparison.Ordinal))
        {
            identity.Dispose();
            throw new CryptographicException($"The identity in '{_files.Identity}' belongs to another equipment, not to {_options.Code}.");
        }
        if (string.Equals(identity.Token, Identity?.Token, StringComparison.Ordinal))
        {
            identity.Dispose();
            return false;
        }
        Use(identity);
        return true;
    }

    /// <summary>Échange la clé d'enrôlement contre une identité.</summary>
    /// <exception cref="EdgePlatformUnavailableException">À recommencer.</exception>
    /// <exception cref="EdgePlatformException">Clé refusée.</exception>
    /// <exception cref="WrongKeyException">Clé d'un autre équipement : l'identité en place est gardée.</exception>
    /// <exception cref="IOException">Le disque refuse d'écrire.</exception>
    public async Task EnrollAsync(string enrollmentKey, CancellationToken cancellationToken)
    {
        _files.CheckWritable();
        using var http = Client(null);
        var identity = await new EquipmentCredentialClient(http).RequestAsync(_options.Code, enrollmentKey, cancellationToken).ConfigureAwait(false);
        // La plateforme signe au nom du propriétaire de la clé : deux clés échangées au dépôt ne doivent pas se remplacer.
        var owner = OwnerOf(identity);
        if (!string.Equals(owner, _options.Code, StringComparison.Ordinal))
        {
            identity.Dispose();
            throw new WrongKeyException(owner, _options.Code);
        }
        Adopt(identity);
    }

    /// <summary>Renouvelle l'identité avec celle en cours.</summary>
    /// <exception cref="EdgePlatformUnavailableException">À recommencer.</exception>
    /// <exception cref="EdgePlatformException">Demande refusée.</exception>
    /// <exception cref="IOException">Le disque refuse d'écrire : rien n'a été demandé, ou la nouvelle identité sert sans être encore gardée.</exception>
    public async Task RenewAsync(CancellationToken cancellationToken)
    {
        _files.CheckWritable();
        Adopt(await new EquipmentCredentialClient(Http).RequestAsync(_options.Code, Current.Identity.Token, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>Écrit l'identité en service si le disque l'avait refusée.</summary>
    /// <exception cref="IOException">Le disque refuse toujours.</exception>
    public void SaveIfNeeded()
    {
        if (_unsaved)
            Save(Current.Identity);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<EdgeUploadResult>> SendBatchAsync(Guid batchId, long listVersion, IReadOnlyList<EdgeBatchEventBody> events, CancellationToken cancellationToken) =>
        Current.Platform.SendBatchAsync(batchId, listVersion, events, cancellationToken);

    /// <inheritdoc />
    public Task<IReadOnlyList<PassPassageAnswer>> SendPassesAsync(IReadOnlyList<PassPassageBody> events, CancellationToken cancellationToken) =>
        Current.Platform.SendPassesAsync(events, cancellationToken);

    /// <inheritdoc />
    public Task<string> GetListsAsync(CancellationToken cancellationToken) => Current.Platform.GetListsAsync(cancellationToken);

    /// <inheritdoc />
    public void Dispose()
    {
        _link?.Dispose();
        _retired?.Dispose();
        _authority?.Dispose();
    }

    private static string OwnerOf(EquipmentIdentity identity) => identity.Certificate.GetNameInfo(X509NameType.SimpleName, forIssuer: false);

    private void Adopt(EquipmentIdentity identity)
    {
        // Les précédents ne valent plus que 24 h : les nouveaux servent tout de suite, même si le disque les refuse.
        Use(identity);
        _unsaved = true;
        Save(identity);
    }

    private void Save(EquipmentIdentity identity)
    {
        TerminalFiles.Replace(_files.Identity, identity.Export(), durable: true);
        _unsaved = false;
    }

    private void Use(EquipmentIdentity identity)
    {
        var http = Client(identity);
        // L'ancienne connexion peut encore porter une demande : elle est fermée au changement suivant.
        _retired?.Dispose();
        _retired = _link;
        _link = new Link(identity, http, new HttpEdgePlatform(http, identity.Token, $"{SoftwareInfo.Version}-{_options.Hardware}".ToLowerInvariant()));
        _health.Enrolled(identity.ExpiresAt);
    }

    private HttpClient Client(EquipmentIdentity? identity) =>
        new(_handler(identity), disposeHandler: true) { BaseAddress = new Uri(_options.Platform), Timeout = Timeout, MaxResponseContentBufferSize = MaxAnswerBytes };
}

/// <summary>La clé d'enrôlement est celle d'un autre équipement.</summary>
internal sealed class WrongKeyException(string owner, string expected) : Exception($"This key belongs to {owner}, not to {expected}.")
{
    public string Owner { get; } = owner;
    public string Expected { get; } = expected;
}

/// <summary>Version du programme, envoyée à la plateforme avec chaque lot, suivie du matériel.</summary>
internal static class SoftwareInfo
{
    public static string Version { get; } = typeof(SoftwareInfo).Assembly.GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "0.0.0";
}
