using System.Text.Json;
using ZiapStudio.Core.Fusion.Combat;

namespace ZiapStudio.Services.Tests;

public sealed class CombatMathTests
{
    [Theory]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("42")]
    [InlineData("[null]")]
    [InlineData("[{\"label\":\"A\",\"latex\":42}]")]
    [InlineData("[{\"latex\":\"x\"}]")]
    public void MalformedOptionalMath_PreservesTheTextModel(string math)
    {
        using var json = JsonDocument.Parse("""
            [{"id":"a","name":"A","kind":"formula","expression":"original","explanation":"description","mathBlocks":MATH},
             {"id":"b","name":"B","kind":"procedure","expression":"original B","explanation":"description B"}]
            """.Replace("MATH", math));
        var catalog = CombatFormulaCatalog.Parse(json.RootElement);
        Assert.Equal(2, catalog.Models.Count);
        Assert.Empty(catalog.Unavailable);
        Assert.Equal("original", catalog.Models[0].Expression);
        Assert.True(catalog.Models[0].MathBlocks is null or { Count: 0 });
    }

    [Fact]
    public void MathIsDescriptive_AndRoundTripsAlongsideTheOriginalText()
    {
        using var json = JsonDocument.Parse("""
            [{"id":"a","name":"A","kind":"formula","expression":"max(S*c,1)","explanation":"description",
              "mathBlocks":[{"label":"Main","latex":"\\max(S \\cdot c,1)"}]}]
            """);
        var model = Assert.Single(CombatFormulaCatalog.Parse(json.RootElement).Models);
        Assert.Equal("max(S*c,1)", model.Expression);
        Assert.Equal(@"\max(S \cdot c,1)", Assert.Single(model.MathBlocks!).Latex);
        var copy = JsonSerializer.Deserialize<CombatFormulaModel>(JsonSerializer.Serialize(model));
        Assert.Equal(model.MathBlocks, copy!.MathBlocks);
    }

    [Fact]
    public void OversizeOptionalMath_FallsBackWithoutDiscardingTheFormula()
    {
        var json = JsonSerializer.SerializeToElement(new[] { new {
            id = "a", name = "A", kind = "formula", expression = "original", explanation = "description",
            mathBlocks = new[] { new { label = "Main", latex = new string('x', 4097) } }
        } });
        var model = Assert.Single(CombatFormulaCatalog.Parse(json).Models);
        Assert.Empty(model.MathBlocks!);
    }
}
