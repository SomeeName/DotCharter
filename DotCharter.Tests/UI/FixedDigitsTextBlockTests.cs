using DotCharter.UI.Controls;

namespace DotCharter.Tests.UI;

/// <summary>
///     The speed read-out's sizing text: every value the speed can show is sized as the
///     same widest three-digit form, whatever the culture put around the number.
/// </summary>
public sealed class FixedDigitsTextBlockTests
{
    [Theory]
    [InlineData("25 %", "888 %")]
    [InlineData("70 %", "888 %")]
    [InlineData("100 %", "888 %")]
    [InlineData("200 %", "888 %")]
    [InlineData("70%", "888%")]
    [InlineData("200%", "888%")]
    [InlineData("1234 %", "8888 %")]
    [InlineData("Off", "Off")]
    [InlineData("", "")]
    public void WidestForm_PadsTheNumberAndUsesTheWidestDigit(string text, string expected) =>
        Assert.Equal(expected, FixedDigitsTextBlock.WidestForm(text, 3, '8'));
}
