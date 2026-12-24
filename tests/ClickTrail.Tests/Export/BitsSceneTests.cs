using ClickTrail.Core.Video;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>Bits scenes: what each step makes of a number, letters as numbers and bytes, and that they are drawn.</summary>
public sealed class BitsSceneTests
{
    private static string Bits(string part) => $$"""{ "kind": "bits", "title": "Bits", "bits": {{part}} }""";

    [Theory]
    [InlineData("""{ "flip": 1 }""", "00001111", "0", "F", "8 + 4 + 2 + 1 = *15*")]
    [InlineData("""{ "add": 4 }""", "00010001", "1", "1", "16 + 1 = *17*")]
    [InlineData("""{ "add": -13 }""", "00000000", "0", "0", "*0*")]
    [InlineData("""{ "and": "0b0110" }""", "00000100", "0", "4", "*4*")]
    [InlineData("""{ "or": "0xF0" }""", "11111101", "F", "D", "128 + 64 + 32 + 16 + 8 + 4 + 1 = *253*")]
    [InlineData("""{ "xor": 255 }""", "11110010", "F", "2", "128 + 64 + 32 + 16 + 2 = *242*")]
    [InlineData("""{ "not": true }""", "11110010", "F", "2", "128 + 64 + 32 + 16 + 2 = *242*")]
    [InlineData("""{ "left": 3 }""", "01101000", "6", "8", "64 + 32 + 8 = *104*")]
    [InlineData("""{ "right": 2 }""", "00000011", "0", "3", "2 + 1 = *3*")]
    [InlineData("""{ "value": "0x2F" }""", "00101111", "2", "F", "32 + 8 + 4 + 2 + 1 = *47*")]
    public void Each_step_leaves_the_right_bits_digits_and_sum(string step, string bits, string high, string low, string sum)
    {
        var plan = FamilyCheck.Plan(Bits($$"""{ "value": 13, "steps": [ {{step}} ] }"""));
        double end = plan.End + 1;
        // The bits that are seen at the end, from left to right, whatever they were called on the way.
        var row = plan.Sheet.Figures.Where(f => (f.Name.StartsWith("bit ") || f.Name.StartsWith("answer ")) && f.At(end).Seen).OrderBy(f => f.At(end).X).Select(f => f.At(end).Text.To);
        Assert.Equal(bits, string.Concat(row));
        Assert.Equal((high, low, sum), (FamilyCheck.Says(plan, "digit 1", end), FamilyCheck.Says(plan, "digit 0", end), FamilyCheck.Says(plan, "sum", end)));
    }

    [Fact]
    public void A_signed_number_below_zero_is_kept_as_twos_complement_and_a_shift_keeps_its_sign()
    {
        var plan = FamilyCheck.Plan(Bits("""{ "value": -5, "signed": true, "steps": [ { "right": 1 } ] }"""));
        Assert.Equal("−128 + 64 + 32 + 16 + 8 + 2 + 1 = *−5*", FamilyCheck.Says(plan, "sum", 0));
        Assert.EndsWith("= *−3*", FamilyCheck.Says(plan, "sum", plan.End + 1));
    }

    [Fact]
    public void Letters_have_their_number_their_bytes_and_their_bits_in_any_script()
    {
        var plan = FamilyCheck.Plan(Bits("""{ "text": "A₹अ😀" }"""));
        Assert.Equal(new[] { "65", "8377", "2309", "128512" }, Enumerable.Range(1, 4).Select(i => FamilyCheck.Says(plan, "number " + i, 99)));
        Assert.Equal("F0 9F 98 80", string.Join(" ", Enumerable.Range(1, 4).Select(k => FamilyCheck.Says(plan, "byte 4," + k, 99))));
        Assert.Equal("*0*1000001", FamilyCheck.Says(plan, "bits 1,1", 99));
        Assert.Equal("*1110*0010", FamilyCheck.Says(plan, "bits 2,1", 99));
        Assert.Equal("*10*000010", FamilyCheck.Says(plan, "bits 2,2", 99));
        // A letter with an accent of its own stays one letter.
        Assert.Equal(2, BitsFamily.Letters("e\u0301x").Count);
    }

    [Fact]
    public void What_cannot_be_is_said()
    {
        FamilyCheck.Wrong(Bits("""{ "width": 7 }"""), "\"width\" must be one of");
        FamilyCheck.Wrong(Bits("""{ "value": 300 }"""), "300 does not fit in 8 bits");
        FamilyCheck.Wrong(Bits("""{ "value": "12a" }"""), "is not a number");
        FamilyCheck.Wrong(Bits("""{ "steps": [ { "flip": 8 } ] }"""), "a bit from 0 (the last) to 7");
        FamilyCheck.Wrong(Bits("""{ "steps": [ { "flip": 1, "not": true } ] }"""), "does one thing");
        FamilyCheck.Wrong(Bits("""{ "text": "abcdefgh" }"""), "1 to 7 letters");
    }

    [Fact]
    public async Task They_are_drawn_wide_and_upright() => await FamilyCheck.AllAsync(new[]
    {
        Bits("""{ "value": 13, "steps": [ { "flip": 1, "note": "Bit 1 is worth 2" }, { "add": 1 }, { "left": 2 }, { "not": true } ] }"""),
        Bits("""{ "value": "0b11001010", "steps": [ { "and": "0x0F", "note": "The mask keeps the last four bits" }, { "xor": 255 } ] }"""),
        Bits("""{ "width": 16, "value": 1000, "steps": [ { "right": 3 }, { "or": 7 } ] }"""),
        Bits("""{ "text": "Aé₹😀" }"""),
    });
}
