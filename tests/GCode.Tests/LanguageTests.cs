using GCode.Language;
using Xunit;

namespace GCode.Tests;

public sealed class LanguageTests
{
    [Fact]
    public void Diagnostics_recover_on_each_line_and_use_zero_based_utf16_ranges()
    {
        var errors = GCodeLanguage.Diagnose("G999\r\n(😀) X? Y?\n; comment\rG1 🚀");

        Assert.Collection(errors,
            first => Assert.Equal(new CodeDiagnostic(1, 5, 1, "Expected a decimal value for X."), first),
            second => Assert.Equal((3, 3, 2), (second.Line, second.Column, second.Length)));
    }

    [Fact]
    public void Completing_the_middle_of_a_compact_code_preserves_neighboring_words()
    {
        const string line = "n10g91X2";
        var matches = GCodeLanguage.Complete(line, 5);

        Assert.All(matches, item => Assert.StartsWith("G9", item.Label));
        var item = Assert.Single(matches, item => item.Label == "G90");
        Assert.Equal("n10G90X2", line.Remove(item.Start, item.Length).Insert(item.Start, item.InsertText));
    }

    [Fact]
    public void A_parameter_completion_leaves_its_value_intact()
    {
        const string line = "G1x-0.5";
        var item = Assert.Single(GCodeLanguage.Complete(line, 3));

        Assert.Equal(new CodeCompletion("X", "X coordinate", "X", 2, 1), item);
        Assert.Empty(GCodeLanguage.Complete(line, 5));
    }

    [Fact]
    public void Completing_at_the_end_of_a_coordinate_offers_the_next_word()
    {
        const string line = "G0 X10 Y5";
        var first = GCodeLanguage.Complete(line, line.Length)[0];
        Assert.Equal(new CodeCompletion("Z", "Z coordinate", " Z", line.Length, 0), first);
    }

    [Theory]
    [InlineData("G1 X1 ", "Y")]
    [InlineData("m3 ", "S")]
    [InlineData("G4 ", "P")]
    [InlineData("G0 (; ignored)m", "M0")]
    public void Suggestions_prioritize_context_and_filter_by_prefix(string line, string first)
    {
        var items = GCodeLanguage.Complete(line, line.Length);
        Assert.Equal(first, items[0].Label);
    }

    [Theory]
    [InlineData("G0 ; G")]
    [InlineData("G0 ( M")]
    public void Comments_suppress_completions(string line) =>
        Assert.Empty(GCodeLanguage.Complete(line, line.Length));

    [Fact]
    public void Word_descriptions_match_completions_even_with_trailing_zeroes()
    {
        var probe = Assert.Single(GCodeLanguage.Complete("g38.", 4));
        Assert.Equal(probe.Detail, GCodeLanguage.Describe(new GCodeWord('G', 38.20m)));
        Assert.Equal("X coordinate", GCodeLanguage.Describe(new GCodeWord('X', 10)));
        Assert.Null(GCodeLanguage.Describe(new GCodeWord('G', 999)));
    }
}
