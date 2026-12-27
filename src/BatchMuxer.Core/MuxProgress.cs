using System.Globalization;
using System.Text.RegularExpressions;

namespace BatchMuxer.Core;

/// <summary>Stage of a season mux run, reported with every <see cref="MuxProgress"/> update.</summary>
public enum MuxPhase
{
    Muxing,
    WritingReleaseInfo,
    Complete,
    Canceled,
}

/// <summary>One progress update while muxing a season.</summary>
/// <param name="FileIndex">1-based index of the file being muxed (0 before the first file starts).</param>
/// <param name="TotalFiles">Number of files in this run.</param>
/// <param name="CompletedFiles">Files finished so far (muxed, warned, failed, or skipped).</param>
/// <param name="CurrentOutputFileName">Output file name of the current file, e.g. "Seinfeld (1989) S03E03 - 4k.mkv".</param>
/// <param name="CurrentFilePercent">Progress of the current file, 0-100.</param>
/// <param name="OverallPercent">Progress of the whole run, 0-100.</param>
/// <param name="Phase">Current stage.</param>
public sealed record MuxProgress(
    int FileIndex,
    int TotalFiles,
    int CompletedFiles,
    string CurrentOutputFileName,
    double CurrentFilePercent,
    double OverallPercent,
    MuxPhase Phase);

public static partial class MuxProgressMath
{
    // "#GUI#progress 42%" (mkvmerge --gui-mode) or "Progress: 42%" (plain mkvmerge output).
    [GeneratedRegex(@"^(?:#GUI#progress\s+|Progress:\s*)(?<pct>\d{1,3})%\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex ProgressLine();

    /// <summary>Parses an mkvmerge progress line. Returns false for any other line.</summary>
    public static bool TryParseProgressLine(string? line, out int percent)
    {
        percent = 0;
        if (string.IsNullOrWhiteSpace(line))
        {
            return false;
        }

        var match = ProgressLine().Match(line.Trim());
        if (!match.Success
            || !int.TryParse(match.Groups["pct"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var value))
        {
            return false;
        }

        percent = Math.Clamp(value, 0, 100);
        return true;
    }

    /// <summary>
    /// Overall progress across a multi-file run: ((completedFiles + currentFilePercent / 100) / totalFiles) * 100,
    /// clamped to 0-100. Returns 0 when there are no files.
    /// </summary>
    public static double OverallPercent(int completedFiles, double currentFilePercent, int totalFiles)
    {
        if (totalFiles <= 0)
        {
            return 0;
        }

        var current = Math.Clamp(currentFilePercent, 0, 100) / 100.0;
        var done = Math.Clamp(completedFiles, 0, totalFiles);
        return Math.Clamp((done + current) / totalFiles * 100.0, 0, 100);
    }
}
