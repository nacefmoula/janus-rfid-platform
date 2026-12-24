using System.Text;
using Janus.Domain.Accounts;
using Janus.Domain.Organizations;

namespace Janus.Domain.Tests;

/// <summary>Comptes nominatifs (ADR-011) : identifiants, mots de passe, attente, second facteur, sessions et droits.</summary>
public class AccountRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 9, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("  Leila.Hamdi ", "leila.hamdi", true)]
    [InlineData("a1", "a1", false)]
    [InlineData(".leila", ".leila", false)]
    [InlineData("leila-", "leila-", false)]
    [InlineData("leïla", "leïla", false)]
    [InlineData("leila hamdi", "leila hamdi", false)]
    [InlineData("leila\nhamdi", "leila\nhamdi", false)]
    [InlineData("", null, false)]
    [InlineData(null, null, false)]
    public void Login_IsNormalizedAndRestrictedToPlainAscii(string? typed, string? normalized, bool valid)
    {
        Assert.Equal(normalized, AccountLogins.Normalize(typed));
        Assert.Equal(valid, AccountLogins.IsValid(AccountLogins.Normalize(typed)));
    }

    [Fact]
    public void Login_HasAMaximumLength()
    {
        Assert.True(AccountLogins.IsValid(new string('a', AccountLogins.MaxLength)));
        Assert.False(AccountLogins.IsValid(new string('a', AccountLogins.MaxLength + 1)));
    }

    [Theory]
    [InlineData("  Leïla Hamdi ", "Leïla Hamdi")]
    [InlineData("ليلى الحمدي", "ليلى الحمدي")]
    [InlineData("Leïla\u202EidmaH", null)]
    [InlineData("a\u0000b", null)]
    [InlineData("   ", null)]
    public void DisplayName_AcceptsAnyAlphabetButNoInvisibleCharacter(string typed, string? expected) =>
        Assert.Equal(expected, AccountLogins.NormalizeDisplayName(typed));

    [Theory]
    [InlineData("quatorze carac", "password_too_short")]
    [InlineData(null, "password_too_short")]
    [InlineData("Azertyuiopqsdfgh", "password_too_common")]
    [InlineData("password12345678", "password_too_common")]
    [InlineData("Administrateur-2026", "password_too_common")]
    [InlineData("Bienvenue!Tunis!4321", "password_too_common")]
    [InlineData("motdepasse abcdefgh", "password_too_common")]
    [InlineData("aaaaaaaaaaaaaaaaaaaa", "password_too_simple")]
    [InlineData("metrobus metrobus metrobus ", "password_too_simple")]
    [InlineData("leila.hamdileila.hamdi", "password_contains_login")]
    [InlineData("leila.hamdi2026", "password_contains_login")]
    [InlineData("le tramway vert part à midi", null)]
    [InlineData("le secret du guichet de tunis", null)]
    [InlineData("قطار الضاحية الشمالية", null)]
    public void Password_IsJudgedOnLengthAndPredictabilityOnly(string? password, string? refusal) =>
        Assert.Equal(refusal, PasswordRules.Validate(password, "leila.hamdi"));

    [Fact]
    public void Password_HasBounds()
    {
        var phrase = string.Concat(Enumerable.Range(0, 200).Select(i => (char)('a' + i * 7 % 26)));
        Assert.Null(PasswordRules.Validate(phrase[..PasswordRules.MinLength], "leila"));
        Assert.Equal("password_too_short", PasswordRules.Validate(phrase[..(PasswordRules.MinLength - 1)], "leila"));
        Assert.Null(PasswordRules.Validate("Une phrase " + phrase[..(PasswordRules.MaxLength - 11)], "leila"));
        Assert.Equal("password_too_long", PasswordRules.Validate(new string('a', PasswordRules.MaxLength + 1), "leila"));
    }

    [Fact]
    public void Password_LengthCountsWhatThePersonSees()
    {
        // 14 lettres accentuées écrites en deux signes : 28 signes, mais 14 caractères pour la personne.
        var decomposed = string.Concat("abcdefghijklmn".Select(c => c + "\u0301"));
        Assert.Equal("password_too_short", PasswordRules.Validate(decomposed, "leila"));
    }

    [Fact]
    public void TemporaryPassword_IsRandomReadableAndAccepted()
    {
        var passwords = Enumerable.Range(0, 200).Select(_ => PasswordRules.GenerateTemporary()).ToList();
        Assert.Equal(200, passwords.Distinct().Count());
        Assert.All(passwords, p =>
        {
            Assert.Matches("^([a-hjkmnp-z2-9]{4}-){4}[a-hjkmnp-z2-9]{4}$", p);
            Assert.Null(PasswordRules.Validate(p, "leila.hamdi"));
        });
    }

    [Fact]
    public void Hash_IsSaltedVersionedAndVerified()
    {
        var first = PasswordHash.Create("le tramway vert part à midi");
        var second = PasswordHash.Create("le tramway vert part à midi");
        Assert.NotEqual(first, second);
        Assert.StartsWith("v1$220000$", first, StringComparison.Ordinal);
        Assert.True(first.Length <= PasswordHash.MaxLength);
        Assert.True(PasswordHash.Verify("le tramway vert part à midi", first));
        Assert.False(PasswordHash.Verify("Le tramway vert part à midi", first));
        Assert.False(PasswordHash.NeedsRehash(first));
        // Même phrase tapée avec un accent composé ou décomposé.
        Assert.True(PasswordHash.Verify("le tramway vert part a\u0300 midi", first));
    }

    [Theory]
    [InlineData("")]
    [InlineData("v1$220000$AAAA$AAAA")]
    [InlineData("v2$220000$AAAAAAAAAAAAAAAAAAAAAA==$AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=")]
    [InlineData("v1$0$AAAAAAAAAAAAAAAAAAAAAA==$AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=")]
    [InlineData("v1$999999999$AAAAAAAAAAAAAAAAAAAAAA==$AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=")]
    [InlineData("v1$1000$pas-du-base64$AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=")]
    public void Hash_UnreadableValueNeverVerifies(string stored)
    {
        Assert.False(PasswordHash.Verify("peu importe la phrase", stored));
        Assert.True(PasswordHash.NeedsRehash(stored));
    }

    [Fact]
    public void Hash_WithFewerIterationsStillVerifiesAndAsksForARehash()
    {
        var salt = new byte[16];
        var hash = System.Security.Cryptography.Rfc2898DeriveBytes.Pbkdf2("ancienne phrase de passe", salt, 1000, System.Security.Cryptography.HashAlgorithmName.SHA512, 32);
        var stored = $"v1$1000${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
        Assert.True(PasswordHash.Verify("ancienne phrase de passe", stored));
        Assert.True(PasswordHash.NeedsRehash(stored));
    }

    [Theory]
    [InlineData(0, null)]
    [InlineData(4, null)]
    [InlineData(5, 1)]
    [InlineData(6, 2)]
    [InlineData(8, 8)]
    [InlineData(9, 15)]
    [InlineData(500, 15)]
    public void Throttle_WaitsLongerAfterEachFailureButNeverForever(int failures, int? minutes) =>
        Assert.Equal(minutes is { } m ? Now.AddMinutes(m) : null, LoginThrottle.LockedUntil(failures, Now));

    // RFC 6238, annexe B : secret « 12345678901234567890 », six derniers chiffres des codes SHA-1.
    [Theory]
    [InlineData(59, "287082")]
    [InlineData(1111111109, "081804")]
    [InlineData(1111111111, "050471")]
    [InlineData(1234567890, "005924")]
    [InlineData(2000000000, "279037")]
    [InlineData(20000000000, "353130")]
    public void TimeBasedCode_MatchesTheRfcVectors(long seconds, string code)
    {
        var secret = Encoding.ASCII.GetBytes("12345678901234567890");
        var at = DateTimeOffset.FromUnixTimeSeconds(seconds);
        Assert.Equal(code, TimeBasedCode.Compute(secret, TimeBasedCode.StepOf(at)));
        Assert.Equal(TimeBasedCode.StepOf(at), TimeBasedCode.Match(secret, code, at, null));
    }

    [Fact]
    public void TimeBasedCode_ToleratesOneStepAndNeverServesTwice()
    {
        var secret = TimeBasedCode.GenerateSecret();
        var step = TimeBasedCode.StepOf(Now);
        Assert.Equal(step - 1, TimeBasedCode.Match(secret, TimeBasedCode.Compute(secret, step - 1), Now, null));
        Assert.Equal(step + 1, TimeBasedCode.Match(secret, TimeBasedCode.Compute(secret, step + 1), Now, null));
        Assert.Null(TimeBasedCode.Match(secret, TimeBasedCode.Compute(secret, step - 2), Now, null));
        Assert.Null(TimeBasedCode.Match(secret, TimeBasedCode.Compute(secret, step + 2), Now, null));
        Assert.Null(TimeBasedCode.Match(secret, TimeBasedCode.Compute(secret, step), Now, step));
        Assert.Null(TimeBasedCode.Match(secret, TimeBasedCode.Compute(secret, step - 1), Now, step));
        Assert.Equal(step + 1, TimeBasedCode.Match(secret, TimeBasedCode.Compute(secret, step + 1), Now, step));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("12345")]
    [InlineData("1234567")]
    [InlineData("12a456")]
    [InlineData("١٢٣٤٥٦")]
    public void TimeBasedCode_RefusesAnythingButSixAsciiDigits(string? code) =>
        Assert.Null(TimeBasedCode.Match(TimeBasedCode.GenerateSecret(), code, Now, null));

    [Fact]
    public void TimeBasedCode_AcceptsTheSpaceShownByTheApplications()
    {
        var secret = TimeBasedCode.GenerateSecret();
        var code = TimeBasedCode.Compute(secret, TimeBasedCode.StepOf(Now));
        Assert.NotNull(TimeBasedCode.Match(secret, code[..3] + " " + code[3..], Now, null));
    }

    [Fact]
    public void Base32_MatchesTheRfcVectors()
    {
        Assert.Equal("MZXW6YTBOI", TimeBasedCode.ToBase32("foobar"u8.ToArray()));
        Assert.Equal("MZXW6YQ", TimeBasedCode.ToBase32("foob"u8.ToArray()));
        Assert.Equal("", TimeBasedCode.ToBase32([]));
        Assert.Equal(32, TimeBasedCode.ToBase32(TimeBasedCode.GenerateSecret()).Length);
    }

    [Fact]
    public void Uri_NamesTheIssuerAndEscapesTheLogin()
    {
        var uri = TimeBasedCode.ToUri("12345678901234567890"u8.ToArray(), "JANUS", "leila.hamdi");
        Assert.Equal("otpauth://totp/JANUS:leila.hamdi?secret=GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ&issuer=JANUS&algorithm=SHA1&digits=6&period=30", uri);
    }

    [Fact]
    public void SessionToken_IsRandomShapedAndOnlyItsHashIsKept()
    {
        var token = SessionToken.Generate();
        Assert.True(SessionToken.HasValidShape(token));
        Assert.NotEqual(token, SessionToken.Generate());
        Assert.Matches("^[0-9A-F]{64}$", SessionToken.ComputeHash(token));
        Assert.DoesNotContain(token, SessionToken.CsrfToken(token), StringComparison.Ordinal);
        Assert.NotEqual(SessionToken.CsrfToken(token), SessionToken.CsrfToken(SessionToken.Generate()));
        Assert.Equal(SessionToken.CsrfToken(token), SessionToken.CsrfToken(token));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("js_court")]
    [InlineData("jt_AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    [InlineData("js_AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA' OR")]
    public void SessionToken_RefusesAnyOtherShape(string? token) => Assert.False(SessionToken.HasValidShape(token));

    [Fact]
    public void Session_EndsOnIdlenessAbsoluteLimitOrRevocation()
    {
        AccountSession Session() => new() { TokenHash = "x", CreatedAt = Now, LastSeenAt = Now, ExpiresAt = Now + SessionToken.AbsoluteTimeout };
        Assert.True(Session().IsOpen(Now));
        Assert.True(Session().IsOpen(Now + SessionToken.IdleTimeout - TimeSpan.FromSeconds(1)));
        Assert.False(Session().IsOpen(Now + SessionToken.IdleTimeout));

        var active = Session();
        active.LastSeenAt = Now + SessionToken.AbsoluteTimeout - TimeSpan.FromMinutes(1);
        Assert.True(active.IsOpen(Now + SessionToken.AbsoluteTimeout - TimeSpan.FromSeconds(1)));
        Assert.False(active.IsOpen(Now + SessionToken.AbsoluteTimeout));

        var closed = Session();
        closed.RevokedAt = Now;
        Assert.False(closed.IsOpen(Now));
    }

    [Fact]
    public void Access_IsRefusedForAClosedSessionADisabledAccountOrASuspendedCompany()
    {
        var session = new AccountSession { TokenHash = "x", CreatedAt = Now, LastSeenAt = Now, ExpiresAt = Now.AddHours(1) };
        Assert.Null(AccountAccessPolicy.Refusal(session, AccountStatus.Active, OrganizationStatus.Active, Now));
        Assert.Null(AccountAccessPolicy.Refusal(session, AccountStatus.Active, null, Now));
        Assert.Equal("session_ended", AccountAccessPolicy.Refusal(session, AccountStatus.Active, null, Now.AddHours(2)));
        Assert.Equal("session_ended", AccountAccessPolicy.Refusal(session, AccountStatus.Disabled, OrganizationStatus.Active, Now));
        // Une remise d'accès se dit : la personne sait alors si elle l'a demandée.
        Assert.Equal("access_reset", AccountAccessPolicy.Refusal(
            new AccountSession { TokenHash = "x", CreatedAt = Now, LastSeenAt = Now, ExpiresAt = Now.AddHours(1), RevokedAt = Now, EndReason = SessionEndReasons.AccessReset }, AccountStatus.Active, null, Now));
        Assert.Equal("organization_suspended", AccountAccessPolicy.Refusal(session, AccountStatus.Active, OrganizationStatus.Suspended, Now));
    }

    [Theory]
    [InlineData(AccountRoles.Manager, true, false, true, "password_change_required")]
    [InlineData(AccountRoles.Manager, false, false, true, "second_factor_required")]
    [InlineData(AccountRoles.Accountant, false, false, true, "second_factor_required")]
    [InlineData(AccountRoles.Platform, false, false, true, "second_factor_required")]
    [InlineData(AccountRoles.Manager, false, true, true, null)]
    [InlineData(AccountRoles.Manager, false, false, false, null)]
    [InlineData(AccountRoles.CounterClerk, false, false, true, null)]
    [InlineData(AccountRoles.Traveller, true, false, true, "password_change_required")]
    public void PendingStep_ComesBeforeAnyRight(string role, bool mustChange, bool enabled, bool enforced, string? expected) =>
        Assert.Equal(expected, AccountAccessPolicy.PendingStep(role, mustChange, enabled, enforced));

    [Fact]
    public void Permissions_KeepRolesApart()
    {
        // La plateforme ne lit aucune donnée d'exploitation, le voyageur aucune donnée de la société.
        Assert.Equal([AccountPermissions.Self, AccountPermissions.AccountsManage, AccountPermissions.OrganizationsManage],
            AccountPermissions.Of(AccountRoles.Platform).Order(StringComparer.Ordinal).ToArray());
        Assert.Equal([AccountPermissions.Self], AccountPermissions.Of(AccountRoles.Traveller).Intersect(AccountPermissions.Of(AccountRoles.Manager)));
        Assert.DoesNotContain(AccountPermissions.HoldersManage, AccountPermissions.Of(AccountRoles.Inspector));
        Assert.DoesNotContain(AccountPermissions.HoldersManage, AccountPermissions.Of(AccountRoles.Accountant));
        Assert.DoesNotContain(AccountPermissions.ReferentialManage, AccountPermissions.Of(AccountRoles.CounterClerk));
        Assert.DoesNotContain(AccountPermissions.OrganizationsManage, AccountPermissions.Of(AccountRoles.Manager));
        Assert.Empty(AccountPermissions.Of("INCONNU"));
        Assert.All(AccountRoles.All, role => Assert.Contains(AccountPermissions.Self, AccountPermissions.Of(role)));
    }

    [Fact]
    public void Roles_OnlyManagersAndThePlatformCreateAccounts()
    {
        Assert.Equal([AccountRoles.Manager], AccountRoles.CreatableBy(AccountRoles.Platform));
        Assert.Equal(AccountRoles.Staff, AccountRoles.CreatableBy(AccountRoles.Manager));
        Assert.DoesNotContain(AccountRoles.Platform, AccountRoles.CreatableBy(AccountRoles.Manager));
        Assert.Empty(AccountRoles.CreatableBy(AccountRoles.CounterClerk));
        Assert.Equal(AccountRoles.Accountant, AccountRoles.Normalize(" accountant "));
        Assert.Null(AccountRoles.Normalize("ADMIN"));
        Assert.Null(AccountRoles.Normalize(null));
    }
}
