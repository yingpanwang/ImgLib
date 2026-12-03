using ImgLib.Models;
using ImgLib.Services;

namespace ImgLib.Tests.Services;

public sealed class ColorHexParserTests
{
    [Theory]
    [InlineData("#1aF", 255, 17, 170, 255)]
    [InlineData("#112233", 255, 17, 34, 51)]
    [InlineData("#80112233", 128, 17, 34, 51)]
    [InlineData("#00000000", 0, 0, 0, 0)]
    public void TryParse_AcceptsSupportedForms(
        string text, byte alpha, byte red, byte green, byte blue)
    {
        bool parsed = ColorHexParser.TryParse(text, out ArgbColor color);

        Assert.True(parsed);
        Assert.Equal(new ArgbColor(alpha, red, green, blue), color);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("#")]
    [InlineData("FFF")]
    [InlineData("##FFF")]
    [InlineData("#GG0000")]
    [InlineData("#12")]
    [InlineData("#1234")]
    [InlineData("#12345")]
    [InlineData("#1234567")]
    [InlineData("#123456789")]
    [InlineData(" #FFFFFF")]
    [InlineData("#FFFFFF ")]
    public void TryParse_RejectsUnsupportedInputWithoutThrowing(string? text)
    {
        bool parsed = ColorHexParser.TryParse(text, out _);

        Assert.False(parsed);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("#GG0000")]
    [InlineData("#12345")]
    public void ParseOrFallback_UsesCallerSpecifiedLogicalColor(string? text)
    {
        var fallback = new ArgbColor(128, 10, 20, 30);

        Assert.Equal(fallback, ColorHexParser.ParseOrFallback(text, fallback));
    }
}
