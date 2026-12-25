using Janus.Domain.Catalog;
using Janus.Domain.OnlineSales;

namespace Janus.Domain.Tests;

/// <summary>Dossier en ligne, photo et paiement (ADR-018 et ADR-019).</summary>
public sealed class OnlineSalesRulesTests
{
    private static readonly DetectedFace Face = new(0.35, 0.2, 0.3, 0.4, 0.95, 0, 0);
    private static readonly PhotoMeasures Clear = new([Face], 140, 200, 0.01);

    [Fact]
    public void Photo01_AClearPortrait_IsAccepted() => Assert.Equal((PhotoVerdicts.Accepted, 0), (PhotoRules.Assess(Clear).Verdict, PhotoRules.Assess(Clear).Issues.Count));

    [Fact]
    public void Photo02_AnAnimalOrALandscape_HasNoFace()
    {
        Assert.Equal([PhotoIssues.NoFace], PhotoRules.Assess(Clear with { Faces = [] }).Issues);
        Assert.Equal([PhotoIssues.NoFace], PhotoRules.Assess(Clear with { Faces = [Face with { Score = 0.55 }] }).Issues);
    }

    public static TheoryData<string, PhotoMeasures> Refusals => new()
    {
        { PhotoIssues.SeveralFaces, Clear with { Faces = [Face, Face with { Left = 0.02, Height = 0.2 }] } },
        { PhotoIssues.FaceTooSmall, Clear with { Faces = [Face with { Height = 0.1 }] } },
        { PhotoIssues.FaceCut, Clear with { Faces = [Face with { Left = -0.05 }] } },
        { PhotoIssues.FaceTilted, Clear with { Faces = [Face with { TiltDegrees = -20 }] } },
        { PhotoIssues.FaceTilted, Clear with { Faces = [Face with { Turn = 0.6 }] } },
        { PhotoIssues.Blurred, Clear with { Sharpness = 3 } },
        { PhotoIssues.TooDark, Clear with { Brightness = 15 } },
        { PhotoIssues.TooBright, Clear with { Brightness = 250 } }
    };

    [Theory]
    [MemberData(nameof(Refusals))]
    public void Photo03_EachDefect_IsNamed(string issue, PhotoMeasures measures)
    {
        var assessment = PhotoRules.Assess(measures);
        Assert.Equal((PhotoVerdicts.Refused, issue), (assessment.Verdict, Assert.Single(assessment.Issues)));
    }

    [Fact]
    public void Photo04_APasserbyFarBehind_DoesNotCount() =>
        Assert.Equal(PhotoVerdicts.Accepted, PhotoRules.Assess(Clear with { Faces = [Face, Face with { Left = 0.02, Width = 0.05, Height = 0.08 }] }).Verdict);

    [Fact]
    public void Photo05_AnExplicitPicture_IsRefusedFirst_AndADoubtGoesToAnAgent()
    {
        Assert.Equal([PhotoIssues.Explicit], PhotoRules.Assess(Clear with { ExplicitScore = 0.9, Sharpness = 1 }).Issues);
        Assert.Equal((PhotoVerdicts.ToReview, PhotoIssues.MaybeExplicit), Single(Clear with { ExplicitScore = 0.4 }));
        Assert.Equal((PhotoVerdicts.ToReview, PhotoIssues.UnclearFace), Single(Clear with { Faces = [Face with { Score = 0.7 }] }));
        // ADR-019, décision 13 : sans modèle, rien n'est accepté tout seul.
        Assert.Equal((PhotoVerdicts.ToReview, PhotoIssues.ContentNotChecked), Single(Clear with { ExplicitScore = null }));

        static (string, string) Single(PhotoMeasures measures) => (PhotoRules.Assess(measures).Verdict, Assert.Single(PhotoRules.Assess(measures).Issues));
    }

    [Theory]
    [InlineData(ProfileNatures.Civil, null, 0, false, null, "photo_required")]
    [InlineData(ProfileNatures.Civil, PhotoVerdicts.Refused, 0, false, null, "photo_required")]
    [InlineData(ProfileNatures.Civil, PhotoVerdicts.ToReview, 0, false, null, null)]
    [InlineData(ProfileNatures.School, PhotoVerdicts.Accepted, 0, false, null, "proof_required")]
    [InlineData(ProfileNatures.School, PhotoVerdicts.Accepted, 1, true, null, "guardian_required")]
    [InlineData(ProfileNatures.School, PhotoVerdicts.Accepted, 1, true, "Leila", null)]
    public void App01_WhatIsMissing_IsSaidOneThingAtATime(string nature, string? verdict, int proofs, bool minor, string? guardian, string? expected) =>
        Assert.Equal(expected, ApplicationRules.MissingPart(nature, verdict, proofs, minor, guardian));

    [Fact]
    public void App02_OnlyAnAdultAtFullFare_WithAClearPhoto_PassesWithoutAnAgent()
    {
        Assert.True(ApplicationRules.IsAutomatic(ProfileNatures.Civil, PhotoVerdicts.Accepted, minor: false));
        Assert.False(ApplicationRules.IsAutomatic(ProfileNatures.Civil, PhotoVerdicts.ToReview, minor: false));
        Assert.False(ApplicationRules.IsAutomatic(ProfileNatures.Civil, PhotoVerdicts.Accepted, minor: true));
        Assert.False(ApplicationRules.IsAutomatic(ProfileNatures.Free, PhotoVerdicts.Accepted, minor: false));
        Assert.True(ApplicationRules.IsMinor(new DateOnly(2008, 12, 26), new DateOnly(2026, 12, 25)));
        Assert.False(ApplicationRules.IsMinor(new DateOnly(2008, 12, 25), new DateOnly(2026, 12, 25)));
    }

    [Theory]
    [InlineData(PaymentStatuses.Paid, 60_000, ApplicationStatuses.Approved, PaymentStatuses.Paid)]
    [InlineData(PaymentStatuses.Paid, 100, ApplicationStatuses.Approved, PaymentStatuses.ToRefund)]
    [InlineData(PaymentStatuses.Paid, 60_000, ApplicationStatuses.Issued, PaymentStatuses.ToRefund)]
    [InlineData(PaymentStatuses.Paid, 60_000, ApplicationStatuses.Cancelled, PaymentStatuses.ToRefund)]
    [InlineData(PaymentStatuses.Failed, 0, ApplicationStatuses.Approved, PaymentStatuses.Failed)]
    [InlineData(PaymentStatuses.Pending, 60_000, ApplicationStatuses.Approved, PaymentStatuses.Pending)]
    public void Pay01_OnlyTheExactAmount_ForAWaitingApplication_IsAPayment(string answer, int amount, string application, string expected) =>
        Assert.Equal(expected, PaymentRules.Settle(new ProviderAnswer(answer, amount, OnlinePaymentMethods.Card), 60_000, application));

    [Fact]
    public void App03_ThirtyDays_CountFromTheLastStep()
    {
        var at = new DateTimeOffset(2026, 12, 1, 8, 0, 0, TimeSpan.Zero);
        Assert.Equal(at.AddDays(30), ApplicationRules.ExpiresAt(at, null, null));
        Assert.Equal(at.AddDays(40), ApplicationRules.ExpiresAt(at, at.AddDays(10), null));
        Assert.Equal(at.AddDays(59), ApplicationRules.ExpiresAt(at, at.AddDays(10), at.AddDays(29)));
    }
}
