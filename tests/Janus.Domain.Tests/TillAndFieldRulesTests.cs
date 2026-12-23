using Janus.Domain.Field;
using Janus.Domain.Network;
using Janus.Domain.Tills;

namespace Janus.Domain.Tests;

/// <summary>Comptage des caisses, contrôles sur le terrain, textes courts, mode et couleur des lignes.</summary>
public class TillAndFieldRulesTests
{
    [Fact]
    public void CashCount_IsAddedUpHere()
    {
        Assert.True(CashCount.TryRead(new Dictionary<int, int> { [5] = 3, [50_000] = 2, [500] = 1, [100] = 0 }, out var total, out var text));
        Assert.Equal(100_515, total);
        Assert.Equal("50000x2,500x1,5x3", text);
        Assert.True(CashCount.TryRead(new Dictionary<int, int>(), out total, out text));
        Assert.Equal((0L, ""), (total, text));
    }

    [Theory]
    [InlineData(100_000, 1)]
    [InlineData(0, 1)]
    [InlineData(1_000, -1)]
    [InlineData(1_000, CashCount.MaxPieces + 1)]
    public void CashCount_RefusesUnknownPiecesAndAbsurdNumbers(int piece, int number) =>
        Assert.False(CashCount.TryRead(new Dictionary<int, int> { [piece] = number }, out _, out _));

    [Fact]
    public void CashCount_IsRequiredAndCannotOverflow()
    {
        Assert.False(CashCount.TryRead(null, out _, out _));
        Assert.True(CashCount.TryRead(CashCount.Denominations.ToDictionary(d => d, _ => CashCount.MaxPieces), out var total, out _));
        Assert.Equal(CashCount.Denominations.Sum(d => (long)d) * CashCount.MaxPieces, total);
    }

    [Theory]
    [InlineData("  Rendu de monnaie  ", "Rendu de monnaie", true)]
    [InlineData("راجع الصندوق", "راجع الصندوق", true)]
    [InlineData("   ", null, true)]
    [InlineData(null, null, true)]
    [InlineData("ligne\ncoupée", "ligne\ncoupée", false)]
    [InlineData("a\u202Eb", "a\u202Eb", false)]
    [InlineData("a\u200Bb", "a\u200Bb", false)]
    [InlineData("vingt et un caractères", "vingt et un caractères", false)]
    public void ShortText_IsTrimmedAndKeepsNoInvisibleCharacter(string? typed, string? value, bool accepted)
    {
        Assert.Equal(accepted, ShortText.TryRead(typed, 20, out var read));
        Assert.Equal(value, read);
        Assert.Equal(accepted ? value : null, ShortText.ReadOrNull(typed, 20));
    }

    [Fact]
    public void FieldReport_EveryKindHasOneCategory()
    {
        Assert.Distinct(FieldReportKinds.All);
        Assert.All(FieldReportKinds.All, kind => Assert.Contains(FieldReportKinds.CategoryOf(kind)!, FieldReportCategories.All));
        Assert.Equal(FieldReportCategories.Offence, FieldReportKinds.CategoryOf(FieldReportKinds.WrongLine));
        Assert.Equal(FieldReportCategories.Incident, FieldReportKinds.CategoryOf(FieldReportKinds.Other));
        Assert.Null(FieldReportKinds.CategoryOf("other"));
        Assert.Null(FieldReportKinds.CategoryOf(null));
    }

    [Theory]
    [InlineData(" metro ", TransportModes.Metro)]
    [InlineData("TRAIN", TransportModes.Train)]
    [InlineData("bus", TransportModes.Bus)]
    [InlineData("taxi", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Mode_IsNormalizedOrRefused(string? typed, string? expected) => Assert.Equal(expected, TransportModes.Normalize(typed));

    [Theory]
    [InlineData(" #0f7b3c ", "#0F7B3C")]
    [InlineData("#0F7B3", null)]
    [InlineData("0F7B3C", null)]
    [InlineData("#0F7B3C;background:url(x)", null)]
    [InlineData("red", null)]
    [InlineData(null, null)]
    public void Color_IsAPlainHexadecimalValue(string? typed, string? expected) => Assert.Equal(expected, LineColors.Normalize(typed));

    [Fact]
    public void LineVersion_CarriesModeAndColorOrRefusesThem()
    {
        var today = new DateOnly(2026, 12, 22);
        SectionDraft[] sections = [new("A", "Alpha"), new("B", "Bravo")];
        var (valid, _) = LineVersionRules.Validate("Ligne 4", "ACTIVE", today.AddDays(1), sections, today, "metro", "#0f7b3c");
        Assert.Equal((TransportModes.Metro, "#0F7B3C"), (valid!.Mode, valid.Color));
        var (kept, _) = LineVersionRules.Validate("Ligne 4", "ACTIVE", today.AddDays(1), sections, today);
        Assert.Equal((null, null), (kept!.Mode, kept.Color));
        Assert.Equal("invalid_mode", LineVersionRules.Validate("Ligne 4", "ACTIVE", today.AddDays(1), sections, today, "taxi").Refusal?.Code);
        Assert.Equal("invalid_color", LineVersionRules.Validate("Ligne 4", "ACTIVE", today.AddDays(1), sections, today, "BUS", "vert").Refusal?.Code);
    }
}
