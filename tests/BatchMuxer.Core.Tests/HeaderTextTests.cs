using System.Xml.Linq;
using Xunit;

namespace BatchMuxer.Core.Tests;

public class HeaderTextTests
{
    [Theory]
    [InlineData("Light", "BeforeHeaderForegroundBrush", "#FF000000")]
    [InlineData("Light", "AfterHeaderForegroundBrush", "#FFFFFFFF")]
    [InlineData("Dark", "BeforeHeaderForegroundBrush", "#FF000000")]
    [InlineData("Dark", "AfterHeaderForegroundBrush", "#FFFFFFFF")]
    [InlineData("HighContrast", "BeforeHeaderForegroundBrush", "{ThemeResource SystemColorWindowTextColor}")]
    [InlineData("HighContrast", "AfterHeaderForegroundBrush", "{ThemeResource SystemColorWindowTextColor}")]
    public void HeaderForeground_IsBlackOnGoldAndWhiteOnRedExceptInHighContrast(string theme, string resource, string expected)
    {
        using var stream = typeof(HeaderTextTests).Assembly.GetManifestResourceStream("BatchMuxer.App.xaml");
        Assert.NotNull(stream);
        var doc = XDocument.Load(stream!);
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var dictionary = doc.Descendants().Single(e =>
            e.Name.LocalName == "ResourceDictionary" && (string?)e.Attribute(x + "Key") == theme);
        var brush = dictionary.Elements().Single(e =>
            (string?)e.Attribute(x + "Key") == resource);
        Assert.Equal(expected, (string?)brush.Attribute("Color"));
    }
}
