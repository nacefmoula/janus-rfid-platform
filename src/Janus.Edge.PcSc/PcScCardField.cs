using Janus.Edge.Hardware;
using PCSC;
using PCSC.Exceptions;

namespace Janus.Edge.PcSc;

/// <summary>Carte posée sur un lecteur PC/SC.</summary>
/// <param name="Uid">UID (hexadécimal, majuscules).</param>
/// <param name="Atr">Réponse au réveil de la carte (hexadécimal).</param>
/// <param name="Model">Modèle DESFire annoncé par la carte, ou null pour une autre carte.</param>
public sealed record CardIdentity(string Uid, string Atr, string? Model);

/// <summary>
/// Champ d'un lecteur PC/SC. Il se répare seul : un lecteur débranché puis rebranché, ou un service redémarré, est repris à la lecture
/// suivante. Il ne fait que lire l'UID ; le dialogue sécurisé avec la carte est le travail d'un <see cref="ICardSession"/>.
/// </summary>
/// <param name="readerName">Partie du nom du lecteur ; null pour le premier lecteur sans contact.</param>
public sealed class PcScCardField(string? readerName = null) : ICardField, IDisposable
{
    // Commande PC/SC partie 3 : UID de la carte, donnée par le lecteur lui-même.
    private static readonly byte[] GetUid = [0xFF, 0xCA, 0x00, 0x00, 0x00];
    // DESFire GetVersion, première réponse : fabricant, type, sous-type, version majeure…
    private static readonly byte[] GetVersion = [0x90, 0x60, 0x00, 0x00, 0x00];

    private readonly Lock _gate = new();
    private ISCardContext? _context;
    private string? _reader;
    private (int Event, string? Uid)? _seen;
    private (int Event, int Count) _failures;

    // Lectures ratées d'une même carte avant d'y renoncer jusqu'à ce qu'elle soit retirée : une demi-seconde.
    private const int MaxFailures = 10;

    /// <summary>Lecteur utilisé, une fois trouvé.</summary>
    public string? ReaderName => _reader;

    /// <inheritdoc />
    public string? ReadUid()
    {
        lock (_gate)
        {
            return OnReader((context, reader) =>
            {
                if (!IsPresent(context, reader, out var change))
                    return null;
                // La même carte, toujours posée : inutile de lui reparler vingt fois par seconde.
                if (_seen is { } seen && seen.Event == change)
                    return seen.Uid;
                using var card = context.ConnectReader(reader, SCardShareMode.Shared, SCardProtocol.Any);
                var uid = Send(card, GetUid) is { Length: >= 4 and <= 10 } bytes ? Convert.ToHexString(bytes) : null;
                // Une mauvaise réponse n'est pas retenue tout de suite : la carte arrive souvent de travers.
                _failures = uid is null ? (change, _failures.Event == change ? _failures.Count + 1 : 1) : default;
                if (uid is null && _failures.Count < MaxFailures)
                    return null;
                _seen = (change, uid);
                return uid ?? throw new CardUnreadableException();
            });
        }
    }

    /// <summary>Lit l'UID et le modèle de la carte posée, ou rend null si le champ est vide ou la carte illisible.</summary>
    /// <exception cref="CardReaderUnavailableException">Lecteur débranché ou muet.</exception>
    public CardIdentity? Identify()
    {
        lock (_gate)
        {
            return OnReader((context, reader) =>
            {
                if (!IsPresent(context, reader, out _))
                    return null;
                using var card = context.ConnectReader(reader, SCardShareMode.Shared, SCardProtocol.Any);
                if (Send(card, GetUid) is not { Length: >= 4 and <= 10 } uid)
                    return null;
                return new CardIdentity(Convert.ToHexString(uid), Convert.ToHexString(card.GetStatus().GetAtr() ?? []), ModelOf(Send(card, GetVersion)));
            });
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_gate)
            Close();
    }

    /// <summary>Modèle d'après la première réponse à GetVersion (note d'application NXP AN10833).</summary>
    internal static string? ModelOf(ReadOnlySpan<byte> version)
    {
        if (version.Length < 7 || version[0] != 0x04 || (version[1] & 0x0F) is not (0x01 or 0x08))
            return null;
        return version[3] switch
        {
            _ when (version[1] & 0x0F) == 0x08 => "MIFARE DESFire Light",
            0x01 => "MIFARE DESFire EV1",
            0x12 => "MIFARE DESFire EV2",
            0x33 => "MIFARE DESFire EV3",
            var major => $"MIFARE DESFire (version {major:X2})",
        };
    }

    private T? OnReader<T>(Func<ISCardContext, string, T?> action) where T : class
    {
        try
        {
            var (context, reader) = Open();
            return action(context, reader);
        }
        catch (Exception ex) when (ex is RemovedCardException or NoSmartcardException or UnresponsiveCardException or UnpoweredCardException || IsReset(ex))
        {
            // La carte est partie pendant l'échange : elle sera relue à sa prochaine présentation.
            _seen = null;
            return null;
        }
        catch (Exception ex) when (ex is PCSCException or DllNotFoundException)
        {
            Close();
            throw new CardReaderUnavailableException($"The card reader is unavailable: {ex.Message}", ex);
        }
    }

    private static bool IsReset(Exception ex) => ex is PCSCException { SCardError: SCardError.ResetCard or SCardError.CommunicationError or SCardError.NotTransacted };

    private (ISCardContext Context, string Reader) Open()
    {
        if (_context is not null && _context.IsValid() && _reader is not null)
            return (_context, _reader);
        Close();
        _context = ContextFactory.Instance.Establish(SCardScope.System);
        string[] names;
        try
        {
            names = _context.GetReaders() ?? [];
        }
        catch (NoReadersAvailableException)
        {
            names = [];
        }
        _reader = PcScReaders.Select(names, readerName);
        if (_reader is null)
        {
            Close();
            throw new CardReaderUnavailableException(names.Length == 0 ? "No card reader is connected." : $"No reader matches '{readerName}' among: {string.Join(", ", names)}.") { Connected = names, Wanted = readerName };
        }
        return (_context, _reader);
    }

    private static bool IsPresent(ISCardContext context, string reader, out int change)
    {
        using var state = context.GetReaderStatus(reader);
        if (state.EventState.HasFlag(SCRState.Unavailable) || state.EventState.HasFlag(SCRState.Unknown))
            throw new ReaderUnavailableException(SCardError.ReaderUnavailable);
        change = state.CardChangeEventCnt;
        return state.EventState.HasFlag(SCRState.Present) && !state.EventState.HasFlag(SCRState.Mute);
    }

    // Données de la réponse, sans les deux octets d'état ; null si la carte ou le lecteur refuse la commande.
    private static byte[]? Send(PCSC.ICardReader card, byte[] command)
    {
        var buffer = new byte[258];
        var length = card.Transmit(command, buffer);
        return length >= 2 && (buffer[length - 2], buffer[length - 1]) is (0x90, 0x00) or (0x91, 0xAF) ? buffer[..(length - 2)] : null;
    }

    private void Close()
    {
        _seen = null;
        _reader = null;
        try
        {
            _context?.Dispose();
        }
        catch (PCSCException)
        {
            // Service déjà arrêté : il n'y a plus rien à rendre.
        }
        _context = null;
    }
}
