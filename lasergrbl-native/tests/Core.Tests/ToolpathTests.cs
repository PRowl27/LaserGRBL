using Core.GCode;
using Xunit;

namespace Core.Tests;

public class ToolpathTests
{
    private static Toolpath Follow(params string[] lines)
    {
        var file = new GrblFile();
        file.Load(new StringReader(string.Join('\n', lines)), append: false);
        return Toolpath.FromFile(file);
    }

    [Fact]
    public void StraightMoves_GiveOnePieceEach()
    {
        Assert.Equal([
            new ToolpathPiece(0, 0, 10, 0, 255, PieceKind.Burn, 1),
            new ToolpathPiece(10, 0, 0, 0, 0, PieceKind.Travel, 2),
        ], Follow("M4 S100", "G1 X10 F600", "G0 X0").Pieces);
    }

    [Fact]
    public void LinesWithoutAMove_GiveNoPiece()
    { Assert.Equal([1, 5], Follow("M4 S100", "G1 X10 F600", "M5", "G4 P1", "G92 X0", "X5", "(end)").Pieces.Select(p => p.Command)); }

    [Theory]
    [InlineData("S1000", "S500", 127)]
    [InlineData("S1000", "S1", 1)] // never invisible while burning
    public void Power_IsRelativeToTheHighest(string highest, string line, int power)
    { Assert.Equal(power, Follow("M4 " + highest, "G1 X1 F600", "X2 " + line).Pieces[1].Power); }

    [Fact]
    public void LaserOnWithoutPower_IsTravel()
    { Assert.Equal(PieceKind.Travel, Assert.Single(Follow("M4 S0", "G1 X1 F600").Pieces).Kind); }

    [Theory]
    [InlineData("G2")]
    [InlineData("G3")]
    public void Arc_StaysOnItsCircle(string direction)
    {
        IReadOnlyList<ToolpathPiece> pieces = Follow("M4 S1", direction + " X10 Y0 I5 J0 F600").Pieces;

        Assert.All(pieces, p =>
        {
            Assert.Equal(5, Radius(p.X1, p.Y1), 0.0001);
            Assert.Equal(5, Radius(p.X2, p.Y2), 0.0001);
            Assert.InRange(Radius((p.X1 + p.X2) / 2, (p.Y1 + p.Y2) / 2), 5 - 0.0101, 5);
            Assert.True(direction == "G2" ? p.Y1 >= 0 && p.Y2 >= 0 : p.Y1 <= 0 && p.Y2 <= 0);
        });
        for (int i = 1; i < pieces.Count; i++)
            Assert.Equal((pieces[i - 1].X2, pieces[i - 1].Y2), (pieces[i].X1, pieces[i].Y1));
        Assert.Equal((0, 0, 10, 0), (pieces[0].X1, pieces[0].Y1, pieces[^1].X2, pieces[^1].Y2));

        static double Radius(double x, double y) => Math.Sqrt((x - 5) * (x - 5) + y * y);
    }

    [Theory]
    [InlineData("G2 X0 Y0 I0.001 F600")] // smaller than the tolerance
    [InlineData("G2 X0 Y0 I100000 F600")]
    public void FullCircleOfAnySize_HasAReasonableNumberOfPieces(string arc)
    { Assert.InRange(Follow("M4 S1", arc).Pieces.Count, 24, 1000); }

    [Fact]
    public void RefusedLine_IsLeftOut()
    { Assert.Empty(Follow("G1 X10").Pieces); }

    [Fact]
    public void EmptyProgram_HasNoPieces()
    { Assert.Empty(Follow().Pieces); }
}
