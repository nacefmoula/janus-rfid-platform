using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using Janus.Edge.Hardware;
using Janus.Edge.PcSc;

namespace Janus.Edge.Tests;

/// <summary>
/// Essai qui passe par le vrai service PC/SC de la machine (<c>pcscd</c>) et son lecteur virtuel (<c>vsmartcard-vpcd</c>). La CI les
/// installe et pose <c>JANUS_PCSC=1</c> ; ailleurs, ces essais sont annoncés comme ignorés, jamais comme réussis.
/// </summary>
public sealed class PcScFactAttribute : FactAttribute
{
    public PcScFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("JANUS_PCSC") != "1")
            Skip = "Needs pcscd with the vpcd virtual reader (JANUS_PCSC=1).";
    }
}

/// <summary>Carte sans contact virtuelle : répond aux commandes que le lecteur transmet, comme le ferait une vraie.</summary>
internal sealed class VirtualContactlessCard : IDisposable
{
    private const int VpcdPort = 35963;
    private static readonly byte[] DesfireAtr = Convert.FromHexString("3B8180018080");
    private readonly TcpClient _reader = new();
    private readonly CancellationTokenSource _lifted = new();
    private readonly Func<byte[], byte[]> _answer;

    private VirtualContactlessCard(Func<byte[], byte[]> answer) => _answer = answer;

    public int Commands { get; private set; }

    /// <summary>Premières commandes auxquelles la carte répond mal, comme une carte qui arrive de travers.</summary>
    public int Stumbles { get; private init; }

    public static async Task<VirtualContactlessCard> PlaceAsync(string uid, string? version = null, int stumbles = 0)
    {
        var card = new VirtualContactlessCard(command => Convert.ToHexString(command) switch
        {
            "FFCA000000" => [.. Convert.FromHexString(uid), 0x90, 0x00],
            "9060000000" when version is not null => [.. Convert.FromHexString(version), 0x91, 0xAF],
            _ => [0x6D, 0x00],
        })
        { Stumbles = stumbles };
        await card._reader.ConnectAsync(IPAddress.Loopback, VpcdPort);
        _ = card.ServeAsync();
        return card;
    }

    // Protocole de vpcd : longueur sur deux octets, puis un ordre d'un octet (0 éteint, 1 allumé, 2 remise à zéro, 4 ATR) ou une commande.
    private async Task ServeAsync()
    {
        try
        {
            var stream = _reader.GetStream();
            var header = new byte[2];
            while (true)
            {
                await stream.ReadExactlyAsync(header, _lifted.Token);
                var message = new byte[BinaryPrimitives.ReadUInt16BigEndian(header)];
                await stream.ReadExactlyAsync(message, _lifted.Token);
                if (message is [0 or 1 or 2])
                    continue;
                var answer = message is [4] ? DesfireAtr : Answer(message);
                var reply = new byte[answer.Length + 2];
                BinaryPrimitives.WriteUInt16BigEndian(reply, (ushort)answer.Length);
                answer.CopyTo(reply, 2);
                await stream.WriteAsync(reply, _lifted.Token);
            }
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException or EndOfStreamException)
        {
            // Carte retirée.
        }
    }

    private byte[] Answer(byte[] command)
    {
        return ++Commands <= Stumbles ? [0x63, 0x00] : _answer(command);
    }

    public void Dispose()
    {
        _lifted.Cancel();
        _reader.Dispose();
        _lifted.Dispose();
    }
}

/// <summary>Lecteur PC/SC (ADR-016).</summary>
public sealed class PcScCardFieldTests
{
    private const string Ev3 = "04010133001A05";

    private static async Task<T> EventuallyAsync<T>(Func<T> read, Predicate<T> expected)
    {
        var value = read();
        for (var i = 0; i < 100 && !expected(value); i++)
        {
            await Task.Delay(50);
            value = read();
        }
        return value;
    }

    [PcScFact]
    public async Task ACardPlacedOnTheReader_IsReadOnce_ThenGoneWhenLifted()
    {
        using var field = new PcScCardField("Virtual PCD 00 00");
        Assert.Null(await EventuallyAsync(field.ReadUid, uid => uid is null));
        using (var card = await VirtualContactlessCard.PlaceAsync("04A1B2C3D4E5F6"))
        {
            Assert.Equal("04A1B2C3D4E5F6", await EventuallyAsync(field.ReadUid, uid => uid is not null));
            for (var i = 0; i < 50; i++)
                Assert.Equal("04A1B2C3D4E5F6", field.ReadUid());
            Assert.Equal(1, card.Commands);
        }
        Assert.Null(await EventuallyAsync(field.ReadUid, uid => uid is null));

        using var next = await VirtualContactlessCard.PlaceAsync("0411223344");
        Assert.Equal("0411223344", await EventuallyAsync(field.ReadUid, uid => uid is not null));
    }

    [PcScFact]
    public async Task ADesfireCard_IsRecognised_AndAnotherIsJustACard()
    {
        using var field = new PcScCardField();
        using (await VirtualContactlessCard.PlaceAsync("04A1B2C3D4E5F6", Ev3))
        {
            var card = await EventuallyAsync(field.Identify, c => c is not null);
            Assert.Equal(new CardIdentity("04A1B2C3D4E5F6", "3B8180018080", "MIFARE DESFire EV3"), card);
        }
        Assert.Null(await EventuallyAsync(field.Identify, c => c is null));
        using (await VirtualContactlessCard.PlaceAsync("08112233"))
            Assert.Null((await EventuallyAsync(field.Identify, c => c is not null))!.Model);
    }

    [PcScFact]
    public async Task ACardThatAnswersBadlyAtFirst_IsReadAnyway_AndAnUnreadableOneIsNotHammered()
    {
        using var field = new PcScCardField("Virtual PCD 00 00");
        using (await VirtualContactlessCard.PlaceAsync("04A1B2C3D4E5F6", stumbles: 3))
            Assert.Equal("04A1B2C3D4E5F6", await EventuallyAsync(field.ReadUid, uid => uid is not null));
        Assert.Null(await EventuallyAsync(field.ReadUid, uid => uid is null));
        using var mute = await VirtualContactlessCard.PlaceAsync("0411223344", stumbles: int.MaxValue);
        var said = 0;
        async Task<int> LookAsync()
        {
            await Task.Yield();
            try
            {
                Assert.Null(field.ReadUid());
            }
            catch (CardUnreadableException)
            {
                said++;
            }
            return mute.Commands;
        }
        for (var i = 0; i < 100 && await LookAsync() == 0; i++)
            await Task.Delay(50);
        for (var i = 0; i < 100; i++)
            await LookAsync();
        Assert.InRange(mute.Commands, 2, 10);
        Assert.Equal(1, said); // une fois par présentation : le voyageur a son rouge, le lecteur n'est pas harcelé
    }

    [PcScFact]
    public void AReaderThatIsNotThere_IsNamed()
    {
        using var field = new PcScCardField("Reader that does not exist");
        Assert.Contains("Reader that does not exist", Assert.Throws<CardReaderUnavailableException>(field.ReadUid).Message, StringComparison.Ordinal);
        Assert.NotEmpty(PcScReaders.List());
    }

    [Theory]
    [InlineData(null, "ACS ACR1252 1S CL Reader PICC 0")]
    [InlineData("sam", "ACS ACR1252 1S CL Reader SAM 0")]
    [InlineData("absent", null)]
    public void TheContactlessSideOfAReader_IsChosen_NotItsSecureModule(string? wanted, string? expected) =>
        Assert.Equal(expected, PcScReaders.Select(["ACS ACR1252 1S CL Reader SAM 0", "Contact reader 0", "ACS ACR1252 1S CL Reader PICC 0"], wanted));

    [Theory]
    [InlineData("04010101001605", "MIFARE DESFire EV1")]
    [InlineData("04010112001605", "MIFARE DESFire EV2")]
    [InlineData(Ev3, "MIFARE DESFire EV3")]
    [InlineData("04080130001305", "MIFARE DESFire Light")]
    [InlineData("04010144001605", "MIFARE DESFire (version 44)")]
    [InlineData("05010133001605", null)]
    [InlineData("0401", null)]
    public void TheModelOfACard_ComesFromItsVersion(string version, string? model) =>
        Assert.Equal(model, PcScCardField.ModelOf(Convert.FromHexString(version)));
}
