using System.Xml.Linq;
using Xunit;

namespace BatchMuxer.Core.Tests;

public class CheckBoxGlyphTests
{
    [Fact]
    public void ImplicitCheckBoxStyle_UsesStaticCheckGlyphAndNoDash()
    {
        using var stream = typeof(CheckBoxGlyphTests).Assembly.GetManifestResourceStream("BatchMuxer.App.xaml");
        Assert.NotNull(stream);
        var doc = XDocument.Load(stream!);
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var style = doc.Descendants().Single(e =>
            e.Name.LocalName == "Style" &&
            (string?)e.Attribute("TargetType") == "CheckBox" &&
            e.Attribute(x + "Key") is null);

        Assert.DoesNotContain(style.Descendants(), e => e.Name.LocalName == "AnimatedIcon");
        var glyph = style.Descendants().Single(e => e.Name.LocalName == "FontIcon" && (string?)e.Attribute(x + "Name") == "CheckGlyph");
        Assert.Equal("\uE73E", (string?)glyph.Attribute("Glyph"));
        Assert.Equal("0", (string?)glyph.Attribute("Opacity"));

        foreach (var state in style.Descendants().Where(e => e.Name.LocalName == "VisualState"))
        {
            var name = (string?)state.Attribute(x + "Name") ?? "";
            var opacity = state.Descendants()
                .Where(e => e.Name.LocalName == "Setter" && (string?)e.Attribute("Target") == "CheckGlyph.Opacity")
                .Select(e => (string?)e.Attribute("Value"))
                .SingleOrDefault();
            if (name.StartsWith("Checked", StringComparison.Ordinal))
            {
                Assert.Equal("1", opacity);
            }
            else if (name.StartsWith("Indeterminate", StringComparison.Ordinal) || name is "UncheckedPointerOver" or "UncheckedPressed" or "UncheckedDisabled")
            {
                Assert.Equal("0", opacity);
            }
        }
    }
}
