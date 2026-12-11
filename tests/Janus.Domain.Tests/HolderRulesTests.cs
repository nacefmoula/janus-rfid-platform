using Janus.Domain.Catalog;
using Janus.Domain.Holders;

namespace Janus.Domain.Tests;

/// <summary>Porteurs et justificatifs (lot 7.1c, ADR-010 §2.5 ; décisions D2 à D7).</summary>
public class HolderRulesTests
{
    private static readonly DateOnly Today = new(2027, 3, 1);
    private static readonly EndOfYear SchoolEnd = new(6, 30);

    private static DateOnly D(int year, int month, int day) => new(year, month, day);

    private static HolderProof Proof(DateOnly verifiedOn, DateOnly lastValidDay, int profileId = 7) => new()
    {
        HolderId = 1,
        ProfileId = profileId,
        DocumentReference = "REF-1",
        VerifiedOn = verifiedOn,
        LastValidDay = lastValidDay,
        CreatedBy = "admin"
    };

    private static HolderProofWithdrawal Withdrawal(DateOnly on) => new() { ProofId = 1, WithdrawnOn = on, ReasonCode = HolderReasonCodes.FraudSuspected, CreatedBy = "admin" };

    // ---------------------------------------------------------------- identité (D2)

    [Theory]
    [InlineData("Ben Salah", "Ben Salah")]
    [InlineData("  Ben   Salah  ", "Ben Salah")]
    [InlineData("Ben\tSalah", "Ben Salah")]
    [InlineData("M'Barek", "M'Barek")]
    [InlineData("Ben-Ali", "Ben-Ali")]
    [InlineData("Élodie", "Élodie")]
    [InlineData("بن صالح", "بن صالح")]
    [InlineData("محمَّد", "محمَّد")] // signes diacritiques arabes
    public void Por01_ANameIsNormalized_InLatinOrArabic(string input, string expected) =>
        Assert.Equal(expected, HolderIdentityRules.NormalizeName(input));

    [Fact]
    public void Por02_ADecomposedAccent_IsRecomposed_ToNfc()
    {
        var decomposed = "Élodie"; // E + accent aigu combinant
        Assert.Equal("Élodie", HolderIdentityRules.NormalizeName(decomposed));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Ben2")]
    [InlineData("Ben_Salah")]
    [InlineData("Ben.Salah")]
    [InlineData("-Ben")]
    [InlineData("Ben-")]
    [InlineData("'Ben")]
    [InlineData("Ben\u0000")]
    [InlineData("Ben%")]
    public void Por03_AnInvalidName_IsRefused(string? input) => Assert.Null(HolderIdentityRules.NormalizeName(input));

    [Fact]
    public void Por04_ANameIsLimitedTo64Characters()
    {
        Assert.NotNull(HolderIdentityRules.NormalizeName(new string('a', JanusSchemaLimits.HolderNameMaxLength)));
        Assert.Null(HolderIdentityRules.NormalizeName(new string('a', JanusSchemaLimits.HolderNameMaxLength + 1)));
        // La longueur se mesure après fusion des espaces.
        Assert.NotNull(HolderIdentityRules.NormalizeName(new string('a', 31) + "     " + new string('b', 32)));
    }

    [Fact]
    public void Por05_AnInvalidUnicodeSequence_IsRefused() => Assert.Null(HolderIdentityRules.NormalizeName("Ben\uD800"));

    [Fact]
    public void Por06_AValidIdentity_IsNormalized()
    {
        var (identity, refusal) = HolderIdentityRules.Validate(" Ben  Salah ", "Amira", D(2010, 5, 4), Today);
        Assert.Null(refusal);
        Assert.Equal(new HolderIdentity("Ben Salah", "Amira", D(2010, 5, 4)), identity);
    }

    [Theory]
    [InlineData("", "Amira", "invalid_name")]
    [InlineData("Ben Salah", "", "invalid_name")]
    public void Por07_AMissingName_IsRefused(string lastName, string firstName, string code) =>
        Assert.Equal(code, HolderIdentityRules.Validate(lastName, firstName, D(2010, 5, 4), Today).Refusal?.Code);

    [Fact]
    public void Por08_TheBirthDate_IsBetween1900AndToday()
    {
        Assert.Null(HolderIdentityRules.Validate("A", "B", D(1900, 1, 1), Today).Refusal);
        Assert.Null(HolderIdentityRules.Validate("A", "B", Today, Today).Refusal);
        Assert.Equal("invalid_birth_date", HolderIdentityRules.Validate("A", "B", D(1899, 12, 31), Today).Refusal?.Code);
        Assert.Equal("invalid_birth_date", HolderIdentityRules.Validate("A", "B", Today.AddDays(1), Today).Refusal?.Code);
        Assert.Equal("invalid_birth_date", HolderIdentityRules.Validate("A", "B", null, Today).Refusal?.Code);
    }

    [Fact]
    public void Por09_ARefusal_NeverEchoesTheSubmittedValue()
    {
        var refusal = HolderIdentityRules.Validate("Secret9", "Amira", D(2010, 5, 4), Today).Refusal!;
        Assert.DoesNotContain("Secret9", refusal.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Por10_ChangedFields_ListsNamesNeverValues()
    {
        var holder = new Holder { LastName = "Ben Salah", FirstName = "Amira", BirthDate = D(2010, 5, 4), CreatedBy = "admin" };
        Assert.Empty(HolderIdentityRules.ChangedFields(holder, new HolderIdentity("Ben Salah", "Amira", D(2010, 5, 4))));
        Assert.Equal(["lastName", "birthDate"], HolderIdentityRules.ChangedFields(holder, new HolderIdentity("Ben Saleh", "Amira", D(2010, 5, 5))));
        Assert.Equal(["firstName"], HolderIdentityRules.ChangedFields(holder, new HolderIdentity("Ben Salah", "Amina", D(2010, 5, 4))));
    }

    [Theory]
    [InlineData("Ben", "ben")]
    [InlineData(" BEN  sa ", "ben sa")]
    [InlineData("بن", "بن")]
    [InlineData("B", null)]
    [InlineData("B%", null)]
    [InlineData(null, null)]
    public void Por11_ASearchPrefix_HasAtLeastTwoCharacters_AndNoWildcard(string? input, string? expected) =>
        Assert.Equal(expected, HolderIdentityRules.NormalizeSearchPrefix(input));

    // ---------------------------------------------------------------- justificatifs (D3)

    [Theory]
    [InlineData("ref-2027/15", "REF-2027/15")]
    [InlineData(" A1 ", "A1")]
    [InlineData("12345678901234567890123456789012", "12345678901234567890123456789012")]
    public void Jus01_ADocumentReference_IsNormalized(string input, string expected) =>
        Assert.Equal(expected, HolderProofRules.NormalizeReference(input));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("-A1")]
    [InlineData("/A1")]
    [InlineData("A 1")]
    [InlineData("A_1")]
    [InlineData("É1")]
    [InlineData("123456789012345678901234567890123")]
    public void Jus02_AnInvalidDocumentReference_IsRefused(string? input) => Assert.Null(HolderProofRules.NormalizeReference(input));

    [Fact]
    public void Jus03_TheIssuer_IsOptional_AndBounded()
    {
        Assert.Equal((null, true), HolderProofRules.NormalizeIssuer(null));
        Assert.Equal(("Lycée Ibn Rachiq, Kairouan", true), HolderProofRules.NormalizeIssuer("  Lycée  Ibn Rachiq,   Kairouan "));
        Assert.Equal((null, false), HolderProofRules.NormalizeIssuer("   "));
        Assert.Equal((null, false), HolderProofRules.NormalizeIssuer("Lycée\u0007"));
        Assert.Equal((null, false), HolderProofRules.NormalizeIssuer(new string('x', JanusSchemaLimits.HolderIssuerMaxLength + 1)));
        Assert.True(HolderProofRules.NormalizeIssuer(new string('x', JanusSchemaLimits.HolderIssuerMaxLength)).Valid);
    }

    [Fact]
    public void Jus04_ACivilProfile_NeedsNoProof() =>
        Assert.Equal("proof_not_required", HolderProofRules.Validate(ProfileNatures.Civil, null, "REF", null, null, Today).Refusal?.Code);

    [Fact]
    public void Jus05_AFreeProof_NeedsTheLastDayOfTheDocument_NotYetPassed()
    {
        Assert.Equal("invalid_valid_until", HolderProofRules.Validate(ProfileNatures.Free, null, "REF", null, null, Today).Refusal?.Code);
        Assert.Equal("proof_expired", HolderProofRules.Validate(ProfileNatures.Free, null, "REF", null, Today.AddDays(-1), Today).Refusal?.Code);

        var (proof, refusal) = HolderProofRules.Validate(ProfileNatures.Free, null, "ref", "Ministère", Today, Today);
        Assert.Null(refusal);
        Assert.Equal(new ValidHolderProof("REF", "Ministère", Today, Today), proof);
    }

    [Theory]
    [InlineData(ProfileNatures.School)]
    [InlineData(ProfileNatures.University)]
    public void Jus06_ASchoolOrUniversityProof_HasNoValidUntil(string nature) =>
        Assert.Equal("invalid_valid_until", HolderProofRules.Validate(nature, SchoolEnd, "REF", null, Today.AddDays(30), Today).Refusal?.Code);

    [Theory]
    [InlineData(2027, 6, 29, 2027, 6, 30)] // contrôle la veille de la fin d'année : valable un jour
    [InlineData(2027, 6, 30, 2028, 6, 30)] // contrôle le jour même : l'année suivante (strictement après)
    [InlineData(2027, 7, 1, 2028, 6, 30)]
    [InlineData(2027, 9, 15, 2028, 6, 30)]
    public void Jus07_ASchoolProof_LastsUntilTheFirstEndOfYearStrictlyAfterTheCheck(int y, int m, int d, int ey, int em, int ed)
    {
        var (proof, refusal) = HolderProofRules.Validate(ProfileNatures.School, SchoolEnd, "CERT-1", null, null, D(y, m, d));
        Assert.Null(refusal);
        Assert.Equal(D(y, m, d), proof!.VerifiedOn);
        Assert.Equal(D(ey, em, ed), proof.LastValidDay);
    }

    [Fact]
    public void Jus08_InvalidReferenceOrIssuer_AreRefusedBeforeTheDates()
    {
        Assert.Equal("invalid_document_reference", HolderProofRules.Validate(ProfileNatures.Free, null, "a b", null, Today, Today).Refusal?.Code);
        Assert.Equal("invalid_issuer", HolderProofRules.Validate(ProfileNatures.Free, null, "REF", " ", Today, Today).Refusal?.Code);
    }

    [Fact]
    public void Jus09_ASchoolProfileWithoutEndOfYear_IsAProgrammingError() =>
        Assert.Throws<ArgumentException>(() => HolderProofRules.Validate(ProfileNatures.School, null, "REF", null, null, Today));

    // ---------------------------------------------------------------- justifie une attribution (D7)

    [Fact]
    public void Jus10_AProofJustifies_FromItsCheckToItsLastValidDay_Inclusive()
    {
        var proof = Proof(D(2027, 3, 1), D(2027, 6, 30));
        Assert.False(HolderProofRules.Justifies(proof, 7, null, false, D(2027, 2, 28)));
        Assert.True(HolderProofRules.Justifies(proof, 7, null, false, D(2027, 3, 1)));
        Assert.True(HolderProofRules.Justifies(proof, 7, null, false, D(2027, 6, 30)));
        Assert.False(HolderProofRules.Justifies(proof, 7, null, false, D(2027, 7, 1)));
    }

    [Fact]
    public void Jus11_AProofJustifiesOnlyItsOwnProfile() =>
        Assert.False(HolderProofRules.Justifies(Proof(D(2027, 3, 1), D(2027, 6, 30)), 8, null, false, D(2027, 4, 1)));

    [Fact]
    public void Jus12_AWithdrawnProof_NoLongerJustifies_FromTheWithdrawalDay()
    {
        var proof = Proof(D(2027, 3, 1), D(2027, 6, 30));
        var withdrawal = Withdrawal(D(2027, 4, 10));
        Assert.True(HolderProofRules.Justifies(proof, 7, withdrawal, false, D(2027, 4, 9)));
        Assert.False(HolderProofRules.Justifies(proof, 7, withdrawal, false, D(2027, 4, 10)));
        Assert.False(HolderProofRules.Justifies(proof, 7, withdrawal, false, D(2027, 5, 1)));
    }

    [Fact]
    public void Jus13_TheProofOfAnErasedHolder_NeverJustifies() =>
        Assert.False(HolderProofRules.Justifies(Proof(D(2027, 3, 1), D(2027, 6, 30)), 7, null, true, D(2027, 4, 1)));

    [Fact]
    public void Jus14_TheStatusOfAProof_IsValidExpiredOrWithdrawn()
    {
        var proof = Proof(D(2027, 3, 1), D(2027, 6, 30));
        Assert.Equal(HolderProofStatuses.Valid, HolderProofRules.StatusOn(proof, null, D(2027, 6, 30)));
        Assert.Equal(HolderProofStatuses.Expired, HolderProofRules.StatusOn(proof, null, D(2027, 7, 1)));
        Assert.Equal(HolderProofStatuses.Withdrawn, HolderProofRules.StatusOn(proof, Withdrawal(D(2027, 4, 1)), D(2027, 4, 2)));
    }

    // ---------------------------------------------------------------- motifs et effacement (D4, D5)

    [Theory]
    [InlineData("holder_request", HolderReasonCodes.HolderRequest)]
    [InlineData(" PURPOSE_ENDED ", HolderReasonCodes.PurposeEnded)]
    [InlineData("Erreur de saisie", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Eff01_AReason_IsAClosedCode_NeverFreeText(string? input, string? expected) =>
        Assert.Equal(expected, HolderReasonCodes.Normalize(input));

    [Fact]
    public void Eff02_OnlyRectificationWithdrawalAndErasure_RequireAReason()
    {
        Assert.Equal([HolderAuditActions.Rectified, HolderAuditActions.ProofWithdrawn, HolderAuditActions.Erased],
            HolderAuditActions.All.Where(HolderAuditActions.RequiresReason));
    }

    [Fact]
    public void Eff03_AnErasedHolder_IsRecognizedByItsErasureTime()
    {
        var holder = new Holder { CreatedBy = "admin" };
        Assert.False(holder.IsErased);
        holder.ErasedAt = DateTimeOffset.UnixEpoch;
        Assert.True(holder.IsErased);
    }

    [Fact]
    public void Eff04_TheReferencePattern_MatchesTheDomainRule()
    {
        // Le motif SQL de la contrainte accepte exactement ce que le domaine produit.
        var regex = new System.Text.RegularExpressions.Regex(HolderProofRules.ReferenceSqlPattern, System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1));
        foreach (var sample in new[] { "A", "REF-2027/15", new string('9', 32) })
            Assert.Matches(regex, HolderProofRules.NormalizeReference(sample)!);
        Assert.DoesNotMatch(regex, new string('9', 33));
        Assert.DoesNotMatch(regex, "-A");
    }
}
