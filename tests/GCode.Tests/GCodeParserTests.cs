using System.Globalization;
using Xunit;

namespace GCode.Tests;

public sealed class GCodeParserTests
{
    [Fact]
    public void Sample_exposes_the_positioning_mode_and_both_rapid_moves_in_order()
    {
        var program = GCodeParser.Parse("""
            G90
            G0 X10 Y5
            G0 X1 Y2
            """);

        Assert.Equal(new[] { 1, 2, 3 }, program.Select(block => block.LineNumber));
        Assert.True(program[0].HasCode('G', 90));
        Assert.Null(program[0].X);
        Assert.Collection(program.G(0),
            first =>
            {
                Assert.Equal(10m, first.X);
                Assert.Equal(5m, first.Y);
            },
            second =>
            {
                Assert.Equal(1m, second.X);
                Assert.Equal(2m, second.Y);
                Assert.Null(second.Z);
            });
    }

    [Fact]
    public void Compact_words_preserve_order_and_support_signed_fractional_values()
    {
        var block = Assert.Single(GCodeParser.Parse("g01x-1.25Y+.5z0"));

        Assert.Equal(new[]
        {
            new GCodeWord('G', 1),
            new GCodeWord('X', -1.25m),
            new GCodeWord('Y', 0.5m),
            new GCodeWord('Z', 0)
        }, block.Words);
        Assert.Equal(-1.25m, block['x']);
    }

    [Fact]
    public void Decimal_points_and_adjacent_E_words_are_independent_of_culture()
    {
        var original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            var block = Assert.Single(GCodeParser.Parse("n42 g01 x 1.5e2"));

            Assert.Equal(1, block.LineNumber);
            Assert.Equal(1.5m, block.X);
            Assert.Equal(2m, block['E']);
            Assert.Equal("N42 G1 X1.5 E2", block.ToString());
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    [Fact]
    public void Multiple_codes_share_a_block_and_lookup_returns_the_last_matching_word()
    {
        var program = GCodeParser.Parse("G90 G38.2 X1 M3 S500\nX2");

        var block = Assert.Single(program.G(38.2m));
        Assert.Same(block, Assert.Single(program.G(90)));
        Assert.Same(block, Assert.Single(program.M(3)));
        Assert.Equal(38.2m, block['G']);
        Assert.Equal(500m, block['S']);
        Assert.Equal(2m, program[1].X);
        Assert.Null(program[1]['G']);
    }

    [Fact]
    public void Ignored_lines_and_comments_preserve_physical_line_numbers()
    {
        var program = GCodeParser.Parse("%\r\n\r\n; G1\r\n(comment)\r\n G0 (X9) X3 ; Y4\r\n%");

        var block = Assert.Single(program);
        Assert.Equal(5, block.LineNumber);
        Assert.Equal(3m, block.X);
        Assert.Null(block.Y);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  \n; comment\n (another comment)\n%")]
    public void Input_without_words_returns_an_empty_program(string input) =>
        Assert.Empty(GCodeParser.Parse(input));

    [Theory]
    [InlineData("G90\n  G0 X", 2, 6)]
    [InlineData("G1 X1,2", 1, 6)]
    [InlineData("X1.2.3", 1, 5)]
    [InlineData("; skip\r\n\r\n  @", 3, 3)]
    [InlineData("G0 (open", 1, 4)]
    [InlineData("X1 (a(b))", 1, 6)]
    [InlineData("G1 X-.", 1, 4)]
    public void Malformed_input_reports_the_source_position(string input, int line, int column)
    {
        var error = Assert.Throws<GCodeParseException>(() => GCodeParser.Parse(input));

        Assert.Equal(line, error.LineNumber);
        Assert.Equal(column, error.Column);
    }
}
