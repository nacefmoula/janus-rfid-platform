using Janus.CardSecurity;

namespace Janus.Edge.Tests;

/// <summary>Vecteurs officiels : RFC 4493 §4 (AES-CMAC) et NXP AN10922 §2.2.1 (diversification AES-128).</summary>
public class CryptoTests
{
    private static readonly byte[] RfcKey = Convert.FromHexString("2B7E151628AED2A6ABF7158809CF4F3C");

    [Theory]
    [InlineData("", "BB1D6929E95937287FA37D129B756746")]
    [InlineData("6BC1BEE22E409F96E93D7E117393172A", "070A16B46B4D4144F79BDD9DD04A287C")]
    [InlineData("6BC1BEE22E409F96E93D7E117393172AAE2D8A571E03AC9C9EB76FAC45AF8E5130C81C46A35CE411",
        "DFA66747DE9AE63030CA32611497C827")]
    [InlineData("6BC1BEE22E409F96E93D7E117393172AAE2D8A571E03AC9C9EB76FAC45AF8E5130C81C46A35CE411E5FBC1191A0A52EFF69F2445DF4F9B17AD2B417BE66C3710",
        "51F0BEBF7E3B9D92FC49741779363CFE")]
    public void AesCmac_MatchesRfc4493Vectors(string messageHex, string expectedHex)
    {
        var mac = AesCmac.Compute(RfcKey, Convert.FromHexString(messageHex));

        Assert.Equal(expectedHex, Convert.ToHexString(mac));
    }

    [Fact]
    public void AesCmac_RejectsNon128BitKeys()
    {
        Assert.Throws<ArgumentException>(() => AesCmac.Compute(new byte[24], [1, 2, 3]));
    }

    [Fact]
    public void Diversification_MatchesAn10922Example()
    {
        var master = Convert.FromHexString("00112233445566778899AABBCCDDEEFF");
        var input = KeyDiversification.BuildInput(
            uid: Convert.FromHexString("04782E21801D80"),
            applicationId: Convert.FromHexString("3042F5"),
            systemIdentifier: Convert.FromHexString("4E585020416275"));

        var diversified = KeyDiversification.DiversifyAes128(master, input);

        Assert.Equal("A8DD63A3B89D54B37CA802473FDA9175", Convert.ToHexString(diversified));
    }

    [Fact]
    public void Diversification_GivesEachCardItsOwnKey()
    {
        var master = new byte[16];
        var a = KeyDiversification.DiversifyAes128(master, Convert.FromHexString("04000000000001"));
        var b = KeyDiversification.DiversifyAes128(master, Convert.FromHexString("04000000000002"));

        Assert.NotEqual(a, b);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(32)]
    public void Diversification_RejectsInputOutsideOneTo31Bytes(int length)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => KeyDiversification.DiversifyAes128(new byte[16], new byte[length]));
    }

    [Fact]
    public void Diversification_Accepts31ByteInputWithoutPadding()
    {
        var key = KeyDiversification.DiversifyAes128(new byte[16], new byte[31]);

        Assert.Equal(16, key.Length);
    }
}
