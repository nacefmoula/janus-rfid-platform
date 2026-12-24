using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using Janus.Api.Infrastructure.Persistence;
using Janus.Api.Security;
using Janus.Domain.Accounts;
using Microsoft.EntityFrameworkCore;

namespace Janus.Api.Features.Accounts;

/// <summary>D'où vient un essai de connexion.</summary>
/// <param name="DeviceHash">Appareil présenté ; null s'il n'en présente aucun.</param>
/// <param name="Network">Réseau d'origine.</param>
internal sealed record SignInOrigin(string? DeviceHash, string Network)
{
    public static SignInOrigin OfBrowser(HttpContext http) => new(DeviceCookie.ReadHash(http.Request), NetworkOf(http));

    public static SignInOrigin OfPhone(HttpContext http, string keyThumbprint) => new(DeviceCookie.HashOfPhone(keyThumbprint), NetworkOf(http));

    /// <summary>Adresse IPv4, ou réseau /64 en IPv6 : un abonné y a des milliards d'adresses.</summary>
    public static string NetworkOf(HttpContext http)
    {
        if (http.Connection.RemoteIpAddress is not { } address)
            return "unknown";
        if (address.IsIPv4MappedToIPv6)
            address = address.MapToIPv4();
        return address.AddressFamily == AddressFamily.InterNetworkV6
            ? new IPAddress([.. address.GetAddressBytes()[..8], .. new byte[8]]).ToString() + "/64"
            : address.ToString();
    }
}

/// <summary>
/// Échecs depuis des appareils inconnus, par compte et par réseau. En mémoire : un redémarrage les oublie, mais pas le total du
/// compte, gardé en base (<see cref="LoginThrottle.StrangerFailureLimit"/>).
/// </summary>
public sealed class StrangerThrottle(TimeProvider timeProvider)
{
    private const int MaxEntries = 50_000;
    private readonly ConcurrentDictionary<(long AccountId, string Network), Entry> _entries = new();

    private sealed record Entry(int Failures, DateTimeOffset? LockedUntil, DateTimeOffset LastAt);

    /// <summary>Fin de l'attente en cours ; null sans attente.</summary>
    public DateTimeOffset? LockedUntil(long accountId, string network) =>
        _entries.TryGetValue((accountId, network), out var entry) && entry.LockedUntil > timeProvider.GetUtcNow() ? entry.LockedUntil : null;

    /// <summary>Compte un échec et rend la fin de l'attente qu'il impose, s'il en impose une.</summary>
    public DateTimeOffset? Fail(long accountId, string network)
    {
        var now = timeProvider.GetUtcNow();
        if (_entries.Count >= MaxEntries)
            Shrink(now);
        return _entries.AddOrUpdate((accountId, network), _ => new Entry(1, null, now), (_, entry) =>
        {
            var failures = now - entry.LastAt > LoginThrottle.Memory ? 1 : entry.Failures + 1;
            return new Entry(failures, LoginThrottle.LockedUntil(failures, now), now);
        }).LockedUntil;
    }

    /// <summary>Oublie les échecs d'un compte, partout ou depuis un réseau.</summary>
    public void Forget(long accountId, string? network = null)
    {
        foreach (var key in _entries.Keys)
        {
            if (key.AccountId == accountId && (network is null || key.Network == network))
                _entries.TryRemove(key, out _);
        }
    }

    // Les entrées passées d'abord ; si une attaque remplit tout, les plus anciennes ensuite.
    private void Shrink(DateTimeOffset now)
    {
        var entries = _entries.ToArray();
        var old = entries.Where(e => now - e.Value.LastAt > LoginThrottle.Memory).ToArray();
        foreach (var (key, _) in old.Length > 0 ? old : [.. entries.OrderBy(e => e.Value.LastAt).Take(MaxEntries / 4)])
            _entries.TryRemove(key, out _);
    }
}

/// <summary>
/// Compteur qui s'applique à un essai : celui de l'appareil s'il est connu de ce compte, sinon celui de son réseau et celui de tous
/// les inconnus réunis. Le compte est verrouillé par l'appelant.
/// </summary>
internal sealed class SignInGate(AccountTransaction transaction, StrangerThrottle strangers, JanusDbContext db, Account account, SignInOrigin origin, AccountDevice? device)
{
    public static async Task<SignInGate> OpenAsync(
        AccountTransaction transaction, StrangerThrottle strangers, JanusDbContext db, Account account, SignInOrigin origin, CancellationToken cancellationToken) =>
        new(transaction, strangers, db, account, origin,
            origin.DeviceHash is { } hash ? await db.AccountDevices.SingleOrDefaultAsync(d => d.AccountId == account.Id && d.DeviceHash == hash, cancellationToken) : null);

    /// <summary>L'attente court encore : même le bon mot de passe est refusé, sinon elle ne freinerait pas une recherche.</summary>
    public bool IsClosed(DateTimeOffset now) => device is not null
        ? device.LockedUntil > now
        : account.LockedUntil > now || strangers.LockedUntil(account.Id, origin.Network) > now;

    /// <summary>Compte un échec.</summary>
    public async Task FailAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        var closed = device is not null ? FailKnown(device, now) : FailStranger(now);
        if (closed)
            transaction.Audit(account, AccountAuditActions.Locked, account.Login, now);
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>Retient l'appareil après une connexion réussie, et remet les compteurs à zéro.</summary>
    public void Succeed(string deviceHash, DateTimeOffset now)
    {
        account.FailedAttempts = 0;
        account.LockedUntil = null;
        strangers.Forget(account.Id, origin.Network);
        if (device is null)
        {
            db.AccountDevices.Add(new AccountDevice { AccountId = account.Id, DeviceHash = deviceHash, CreatedAt = now });
            return;
        }
        device.FailedAttempts = 0;
        device.LockedUntil = null;
    }

    private static bool FailKnown(AccountDevice known, DateTimeOffset now)
    {
        known.FailedAttempts = now - known.LockedUntil > LoginThrottle.Memory ? 1 : known.FailedAttempts + 1;
        known.LockedUntil = LoginThrottle.LockedUntil(known.FailedAttempts, now);
        return known.LockedUntil is not null;
    }

    private bool FailStranger(DateTimeOffset now)
    {
        account.FailedAttempts++;
        if (account.FailedAttempts >= LoginThrottle.StrangerFailureLimit)
            account.LockedUntil = now + LoginThrottle.MaxWait;
        return strangers.Fail(account.Id, origin.Network) is not null || account.LockedUntil is not null;
    }
}
