using System.Globalization;
using System.Text;

namespace BatchMuxer.Core;

/// <summary>
/// Collects the mkvmerge command line and CLI output for one mux job so the Job Queue "View Log" popup can show it,
/// including while the job is still running. Repetitive "Progress: N%" lines are dropped and the stored output is
/// capped so a misbehaving mkvmerge can never bloat memory or job-queue.json.
/// </summary>
public sealed class MuxCliLog
{
    /// <summary>Maximum characters of captured mkvmerge output kept per job (256 KB).</summary>
    public const int MaxOutputChars = 256 * 1024;

    private const string TruncatedMarker = "[... log truncated at 256 KB ...]";

    private readonly object _sync = new();
    private readonly StringBuilder _output = new();
    private string? _commandLine;
    private readonly List<string> _notes = [];
    private int? _exitCode;
    private TimeSpan? _duration;
    private bool _finished;
    private bool _truncated;

    /// <summary>Records the full command line (exe plus quoted arguments).</summary>
    public void SetCommand(string exe, IReadOnlyList<string> arguments)
    {
        lock (_sync)
        {
            _commandLine = FormatCommandLine(exe, arguments);
        }
    }

    /// <summary>Appends one mkvmerge output line unless it is a progress line.</summary>
    public void AddLine(string? line)
    {
        if (line is null)
        {
            return;
        }

        var trimmed = line.TrimEnd();
        if (MuxProgressMath.TryParseProgressLine(trimmed, out _))
        {
            return;
        }

        lock (_sync)
        {
            AppendLocked(trimmed);
        }
    }

    /// <summary>Appends a block of mkvmerge output (stdout or stderr), split into lines, dropping progress lines.</summary>
    public void AddText(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        foreach (var line in text.Replace("\r\n", "\n").Split('\n', '\r'))
        {
            if (line.Length > 0)
            {
                AddLine(line);
            }
        }
    }

    /// <summary>Adds a BatchMuxer note (for example why mkvmerge was not run, or that the job was canceled).</summary>
    public void AddNote(string note)
    {
        if (string.IsNullOrWhiteSpace(note))
        {
            return;
        }

        lock (_sync)
        {
            _notes.Add(note.Trim());
        }
    }

    /// <summary>Marks the job finished with its exit code (null when mkvmerge did not run or was canceled) and duration.</summary>
    public void Finish(int? exitCode, TimeSpan? duration)
    {
        lock (_sync)
        {
            _exitCode = exitCode;
            _duration = duration;
            _finished = true;
        }
    }

    public int? ExitCode
    {
        get
        {
            lock (_sync)
            {
                return _exitCode;
            }
        }
    }

    public TimeSpan? Duration
    {
        get
        {
            lock (_sync)
            {
                return _duration;
            }
        }
    }

    /// <summary>The command and captured output so far, without the job summary header.</summary>
    public string FormatBody()
    {
        lock (_sync)
        {
            var sb = new StringBuilder();
            if (_commandLine is not null)
            {
                sb.Append("Command:\n").Append(_commandLine).Append("\n\n");
            }

            sb.Append("Output:\n");
            if (_output.Length == 0)
            {
                sb.Append(_finished ? "(no output)\n" : _commandLine is null ? "(not started yet)\n" : "(no output yet)\n");
            }
            else
            {
                sb.Append(_output);
                if (_output[^1] != '\n')
                {
                    sb.Append('\n');
                }
            }

            if (_truncated)
            {
                sb.Append(TruncatedMarker).Append('\n');
            }

            foreach (var note in _notes)
            {
                sb.Append('\n').Append(note).Append('\n');
            }

            if (_finished)
            {
                sb.Append('\n').Append("Exit code: ").Append(_exitCode is int code ? code.ToString(CultureInfo.InvariantCulture) : "(none)").Append('\n');
                if (_duration is { } d)
                {
                    sb.Append("Duration: ").Append(FormatDuration(d)).Append('\n');
                }
            }

            return sb.ToString();
        }
    }

    public static string FormatDuration(TimeSpan duration)
    {
        if (duration.TotalSeconds < 60)
        {
            return duration.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture) + " s";
        }

        return string.Create(CultureInfo.InvariantCulture, $"{(int)duration.TotalMinutes} min {duration.Seconds} s");
    }

    /// <summary>Builds "exe" plus arguments, quoting any argument that is empty or contains whitespace or quotes.</summary>
    public static string FormatCommandLine(string exe, IReadOnlyList<string> arguments)
    {
        var sb = new StringBuilder(QuoteArgument(exe ?? string.Empty));
        foreach (var arg in arguments ?? [])
        {
            sb.Append(' ').Append(QuoteArgument(arg ?? string.Empty));
        }

        return sb.ToString();
    }

    /// <summary>Quotes one argument using Windows command-line rules (backslashes before quotes are doubled).</summary>
    public static string QuoteArgument(string argument)
    {
        if (argument.Length > 0 && argument.IndexOfAny([' ', '\t', '\n', '\v', '"']) < 0)
        {
            return argument;
        }

        var sb = new StringBuilder("\"");
        var backslashes = 0;
        foreach (var c in argument)
        {
            if (c == '\\')
            {
                backslashes++;
                continue;
            }

            if (c == '"')
            {
                sb.Append('\\', backslashes * 2 + 1).Append('"');
            }
            else
            {
                sb.Append('\\', backslashes).Append(c);
            }

            backslashes = 0;
        }

        sb.Append('\\', backslashes * 2).Append('"');
        return sb.ToString();
    }

    /// <summary>Caps a stored log body at <see cref="MaxOutputChars"/> characters.</summary>
    public static string? Cap(string? text)
    {
        if (text is null || text.Length <= MaxOutputChars)
        {
            return text;
        }

        return text[..MaxOutputChars] + "\n" + TruncatedMarker + "\n";
    }

    private void AppendLocked(string line)
    {
        if (_truncated)
        {
            return;
        }

        if (_output.Length + line.Length + 1 > MaxOutputChars)
        {
            var room = MaxOutputChars - _output.Length;
            if (room > 0)
            {
                _output.Append(line.AsSpan(0, Math.Min(room, line.Length)));
            }

            _truncated = true;
            return;
        }

        _output.Append(line).Append('\n');
    }
}
