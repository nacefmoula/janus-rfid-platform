using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Janus.Domain.EdgeSync;
using Janus.Domain.Sales;
using Janus.Domain.Terminals;

namespace Janus.Domain.Tests;

/// <summary>Règles de l'identité des équipements (ADR-012) : jeton et certificat liés, remplacement, listes signées.</summary>
public class EquipmentIdentityRulesTests
{
    private static readonly DateTimeOffset T0 = new(2026, 3, 12, 6, 0, 0, TimeSpan.Zero);
    private const string First = "FIRST";
    private const string Second = "SECOND";

    private static EquipmentCredential Complete(long id, string thumbprint, DateTimeOffset at) => new()
    {
        Id = id, Kind = EquipmentCredentialKinds.Renewed, TokenHash = "", IssuedBy = "BORNE-01", IssuedAt = at, ExpiresAt = at.AddDays(90),
        CertificateThumbprint = thumbprint, CertificateSerial = "40", CertificateExpiresAt = at.AddDays(90)
    };

    private static EquipmentCredential Reset(long id, DateTimeOffset at) => new()
    {
        Id = id, Kind = EquipmentCredentialKinds.Reset, TokenHash = "", IssuedBy = "manager", IssuedAt = at, ExpiresAt = at.AddDays(90)
    };

    private static EquipmentCredentialDecision Decide(EquipmentCredential? used, EquipmentCredential[] all, string? presented, DateTimeOffset now, bool required = true) =>
        EquipmentCredentialPolicy.Evaluate(used, all, presented, required, now);

    [Fact]
    public void EnrollmentToken_OnlyAsksForACertificate_WhereOneIsRequired()
    {
        Assert.Equal(EquipmentCredentialDecision.CertificateRequestOnly, Decide(null, [], null, T0));
        Assert.Equal(EquipmentCredentialDecision.Allowed, Decide(null, [], null, T0, required: false));
        Assert.Equal(EquipmentCredentialDecision.CertificateUnknown, Decide(null, [], First, T0));
        Assert.Equal(EquipmentCredentialDecision.CertificateUnknown, Decide(null, [], First, T0, required: false));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void EnrollmentToken_AfterTheFirstCertificate_KeepsTenMinutesToAskAgain(bool required)
    {
        var first = Complete(1, First, T0);
        Assert.Equal(EquipmentCredentialDecision.CertificateRequestOnly, Decide(null, [first], null, T0.AddMinutes(9), required));
        Assert.Equal(EquipmentCredentialDecision.Superseded, Decide(null, [first], null, T0.AddMinutes(10), required));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TokenOfACertificate_NeedsThatCertificate_WhateverTheSetting(bool required)
    {
        var first = Complete(1, First, T0);
        Assert.Equal(EquipmentCredentialDecision.Allowed, Decide(first, [first], First, T0.AddDays(89), required));
        Assert.Equal(EquipmentCredentialDecision.CertificateMissing, Decide(first, [first], null, T0, required));
        Assert.Equal(EquipmentCredentialDecision.CertificateUnknown, Decide(first, [first], Second, T0, required));
        Assert.Equal(EquipmentCredentialDecision.CertificateExpired, Decide(first, [first], First, T0.AddDays(90), required));
    }

    [Fact]
    public void Renewal_LeavesADayToThePreviousPair_AndNeverMixesTheTwo()
    {
        var first = Complete(1, First, T0);
        var second = Complete(2, Second, T0.AddDays(60));
        EquipmentCredential[] all = [second, first];
        Assert.Equal(EquipmentCredentialDecision.Allowed, Decide(first, all, First, T0.AddDays(60).AddHours(23)));
        Assert.Equal(EquipmentCredentialDecision.Superseded, Decide(first, all, First, T0.AddDays(61)));
        Assert.Equal(EquipmentCredentialDecision.Allowed, Decide(second, all, Second, T0.AddDays(61)));
        Assert.Equal(EquipmentCredentialDecision.CertificateUnknown, Decide(first, all, Second, T0.AddDays(60)));
        Assert.Equal(EquipmentCredentialDecision.CertificateUnknown, Decide(second, all, First, T0.AddDays(60)));
    }

    [Fact]
    public void Reset_RefusesEverythingBefore_AtOnce()
    {
        var first = Complete(1, First, T0);
        var reset = Reset(2, T0.AddDays(1));
        Assert.Equal(EquipmentCredentialDecision.Superseded, Decide(null, [reset], null, T0.AddDays(1)));
        Assert.Equal(EquipmentCredentialDecision.Superseded, Decide(first, [first, reset], First, T0.AddDays(1)));
        Assert.Equal(EquipmentCredentialDecision.CertificateRequestOnly, Decide(reset, [first, reset], null, T0.AddDays(1)));
        // Un renouvellement suivi d'une remise à zéro : le délai du renouvellement ne protège plus rien.
        var second = Complete(2, Second, T0.AddDays(1));
        var later = Reset(3, T0.AddDays(1).AddMinutes(1));
        Assert.Equal(EquipmentCredentialDecision.Superseded, Decide(first, [first, second, later], First, T0.AddDays(1).AddMinutes(1)));
    }

    [Fact]
    public void EachRefusal_HasItsOwnReason_AndNoOtherDecisionHasOne()
    {
        var reasons = Enum.GetValues<EquipmentCredentialDecision>().ToDictionary(d => d, EquipmentCredentialPolicy.ToFailureReason);
        Assert.Null(reasons[EquipmentCredentialDecision.Allowed]);
        Assert.Null(reasons[EquipmentCredentialDecision.CertificateRequestOnly]);
        Assert.Equal(["client_certificate_expired", "client_certificate_missing", "client_certificate_unknown", "superseded_token"],
            reasons.Values.OfType<string>().Order(StringComparer.Ordinal));
    }

    // ------------------------------------------------------------------ listes signées

    private static EquipmentLists Lists(string organization = "AUTRE-RESEAU", DateTimeOffset? at = null) =>
        new(organization, (at ?? T0).ToUnixTimeSeconds(), (at ?? T0).ToUnixTimeSeconds(), ["04AABBCCDDEEFF"], ["BORNE-09"], ["2026-03-20"], "Africa/Tunis", 180);

    private static (ECDsa Key, string Public) NewKey()
    {
        var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        return (key, SaleJournalKeys.Normalize(SaleJournalKeys.Export(key))!);
    }

    [Fact]
    public void SignedLists_AreOpenedByTheirOrganization_AndApplied()
    {
        var (key, publicKey) = NewKey();
        using (key)
        {
            var opened = SignedLists.Open(SignedLists.Sign(Lists(), key), publicKey, "AUTRE-RESEAU", T0.ToUnixTimeSeconds(), T0);
            var applied = opened.ToSubscriptionLists();
            Assert.True(applied.IsCardOpposed("04AABBCCDDEEFF"));
            Assert.False(applied.IsCardOpposed("04AABBCCDDEE00"));
            Assert.True(applied.IsEquipmentOpposed("BORNE-09"));
            Assert.True(applied.Holidays.IsHoliday(new DateOnly(2026, 3, 20)));
            Assert.Equal((T0.ToUnixTimeSeconds(), T0), (applied.Version, applied.IssuedAt));
            Assert.Equal(TimeSpan.FromHours(3), opened.ToServiceDayClock().EndTime);
        }
    }

    [Fact]
    public void SignedLists_AreRefused_WhenAnythingIsNotRight()
    {
        var (key, publicKey) = NewKey();
        var (otherKey, _) = NewKey();
        using (key)
        using (otherKey)
        {
            var good = SignedLists.Sign(Lists(), key);
            var parts = good.Split('.');
            var version = T0.ToUnixTimeSeconds();
            string Refusal(string document, string organization = "AUTRE-RESEAU", long last = 0, DateTimeOffset? now = null, string? key = null) =>
                Assert.Throws<SignedListsException>(() => SignedLists.Open(document, key ?? publicKey, organization, last, now ?? T0)).Message;

            Assert.Contains("signature", Refusal(SignedLists.Sign(Lists(), otherKey)), StringComparison.Ordinal);
            var emptied = Base64Url.EncodeToString(Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(Base64Url.DecodeFromChars(parts[1])).Replace("04AABBCCDDEEFF", "", StringComparison.Ordinal)));
            Assert.Contains("signature", Refusal($"{parts[0]}.{emptied}.{parts[2]}"), StringComparison.Ordinal);
            Assert.Contains("another organization", Refusal(good, organization: "TRAIN-DEMO"), StringComparison.Ordinal);
            Assert.Contains("older", Refusal(good, last: version + 1), StringComparison.Ordinal);
            Assert.Contains("future", Refusal(good, now: T0 - SignedLists.ClockTolerance - TimeSpan.FromSeconds(1)), StringComparison.Ordinal);
            Assert.Contains("P-256", Refusal(good, key: "nope"), StringComparison.Ordinal);
            Assert.Contains("cannot be read", Refusal($"{parts[0]}.{parts[1]}.***"), StringComparison.Ordinal);
            // Un en-tête qui annonce « sans signature » n'est jamais lu.
            var none = Base64Url.EncodeToString("""{"alg":"none"}"""u8);
            Assert.Contains("format", Refusal($"{none}.{parts[1]}."), StringComparison.Ordinal);
            Assert.Contains("format", Refusal(parts[1]), StringComparison.Ordinal);
            Assert.Contains("format", Refusal(""), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void SignedLists_ThatHoldNothing_AreRefused()
    {
        var (key, publicKey) = NewKey();
        using (key)
        {
            var header = SignedLists.Sign(Lists(), key).Split('.')[0];
            string Forge(string content)
            {
                var signed = $"{header}.{Base64Url.EncodeToString(Encoding.UTF8.GetBytes(content))}";
                return $"{signed}.{Base64Url.EncodeToString(key.SignData(Encoding.ASCII.GetBytes(signed), HashAlgorithmName.SHA256))}";
            }
            Assert.Contains("empty", Assert.Throws<SignedListsException>(() => SignedLists.Open(Forge("null"), publicKey, "AUTRE-RESEAU", 0, T0)).Message, StringComparison.Ordinal);
            Assert.Contains("cannot be read", Assert.Throws<SignedListsException>(() => SignedLists.Open(Forge("{"), publicKey, "AUTRE-RESEAU", 0, T0)).Message, StringComparison.Ordinal);
        }
        Assert.NotNull(new SignedListsException().Message);
        Assert.Null(new SignedListsException("x").InnerException);
    }
}
