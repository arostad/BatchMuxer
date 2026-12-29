using System.Xml.Linq;
using BatchMuxer.Core;
using Xunit;

namespace BatchMuxer.Core.Tests;

public class JobQueueStatusColorTests
{
    [Theory]
    [InlineData(JobStatus.Pending, "QueueStatusPrimaryBrush")]
    [InlineData(JobStatus.Running, "QueueStatusPrimaryBrush")]
    [InlineData(JobStatus.CompletedOk, "QueueStatusOkBrush")]
    [InlineData(JobStatus.CompletedWithWarnings, "QueueStatusWarningBrush")]
    [InlineData(JobStatus.Failed, "QueueStatusErrorBrush")]
    [InlineData(JobStatus.Canceled, "QueueStatusMutedBrush")]
    public void StatusResourceKey_MapsEachStatus(JobStatus status, string expected)
    {
        Assert.Equal(expected, JobQueueLogic.StatusResourceKey(status));
    }

    [Theory]
    [InlineData("Light", "#E4000000")]
    [InlineData("Dark", "#FFFFFFFF")]
    [InlineData("HighContrast", "{ThemeResource SystemColorWindowTextColor}")]
    public void EveryStatus_HasBrushInThemeDictionary(string theme, string primary)
    {
        using var stream = typeof(JobQueueStatusColorTests).Assembly.GetManifestResourceStream("BatchMuxer.App.xaml");
        Assert.NotNull(stream);
        var doc = XDocument.Load(stream!);
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var dictionary = doc.Descendants().Single(e =>
            e.Name.LocalName == "ResourceDictionary" && (string?)e.Attribute(x + "Key") == theme);
        Assert.Equal("ThemeDictionaries", dictionary.Parent!.Name.LocalName.Split('.').Last());
        Assert.Equal("ResourceDictionary", dictionary.Parent.Parent!.Name.LocalName);
        Assert.Equal("App", doc.Root!.Attribute(x + "Class")!.Value.Split('.').Last());

        var brushes = dictionary.Elements()
            .Where(e => e.Name.LocalName == "SolidColorBrush")
            .ToDictionary(e => (string)e.Attribute(x + "Key")!, e => (string?)e.Attribute("Color"));

        foreach (var status in Enum.GetValues<JobStatus>())
        {
            var key = JobQueueLogic.StatusResourceKey(status);
            Assert.True(brushes.ContainsKey(key), $"{theme} is missing {key} for {status}.");
        }
        Assert.Equal(primary, brushes[JobQueueLogic.StatusResourceKey(JobStatus.Running)]);
    }
}
