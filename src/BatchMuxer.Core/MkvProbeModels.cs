using System.Text.Json;

using System.Text.Json.Serialization;

namespace BatchMuxer.Core;

/// <summary>Root of <c>mkvmerge -J</c> identification output.</summary>
public sealed class MkvIdentification
{
    [JsonPropertyName("file_name")]
    public string? FileName { get; set; }

    [JsonPropertyName("container")]
    public MkvContainer? Container { get; set; }

    [JsonPropertyName("tracks")]
    public List<MkvTrack> Tracks { get; set; } = [];

    [JsonPropertyName("attachments")]
    public List<MkvAttachment> Attachments { get; set; } = [];

    [JsonPropertyName("chapters")]
    public List<MkvChapterGroup> Chapters { get; set; } = [];

    [JsonPropertyName("global_tags")]
    public List<MkvTagGroup> GlobalTags { get; set; } = [];

    [JsonPropertyName("errors")]
    public List<string> Errors { get; set; } = [];

    [JsonPropertyName("warnings")]
    public List<string> Warnings { get; set; } = [];

    [JsonIgnore]
    public int ChapterEntries => Chapters.Sum(c => c.NumEntries);

    public static MkvIdentification Parse(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        var trimmed = json.TrimStart('\uFEFF', ' ', '\r', '\n', '\t');
        return JsonSerializer.Deserialize(trimmed, MkvJsonContext.Default.MkvIdentification)
            ?? throw new InvalidDataException("mkvmerge -J returned empty JSON.");
    }
}

public sealed class MkvContainer
{
    [JsonPropertyName("recognized")]
    public bool Recognized { get; set; }

    [JsonPropertyName("supported")]
    public bool Supported { get; set; }

    [JsonPropertyName("type")]
    public string? Type { get; set; }

    [JsonPropertyName("properties")]
    public MkvContainerProperties Properties { get; set; } = new();
}

public sealed class MkvContainerProperties
{
    [JsonPropertyName("title")]
    public string? Title { get; set; }

    [JsonPropertyName("duration")]
    public long? Duration { get; set; }

    [JsonPropertyName("muxing_application")]
    public string? MuxingApplication { get; set; }

    [JsonPropertyName("writing_application")]
    public string? WritingApplication { get; set; }
}

public sealed class MkvTrack
{
    [JsonPropertyName("id")]
    public int Id { get; set; }

    /// <summary>"video", "audio", or "subtitles".</summary>
    [JsonPropertyName("type")]
    public string Type { get; set; } = string.Empty;

    [JsonPropertyName("codec")]
    public string? Codec { get; set; }

    [JsonPropertyName("properties")]
    public MkvTrackProperties Properties { get; set; } = new();

    [JsonIgnore]
    public bool IsVideo => string.Equals(Type, "video", StringComparison.OrdinalIgnoreCase);

    [JsonIgnore]
    public bool IsAudio => string.Equals(Type, "audio", StringComparison.OrdinalIgnoreCase);

    [JsonIgnore]
    public bool IsSubtitle => string.Equals(Type, "subtitles", StringComparison.OrdinalIgnoreCase);
    /// <summary>Language used for planning when the stored language is undefined and English was detected; null otherwise.</summary>
    [JsonIgnore]
    public string? InferredLanguage { get; set; }

    /// <summary>Why the undefined language was treated as English, shown in the Before pane.</summary>
    [JsonIgnore]
    public string? LanguageInferenceNote { get; set; }
}

public sealed class MkvTrackProperties
{
    [JsonPropertyName("number")]
    public int? Number { get; set; }

    [JsonPropertyName("codec_id")]
    public string? CodecId { get; set; }

    [JsonPropertyName("language")]
    public string? Language { get; set; }

    [JsonPropertyName("language_ietf")]
    public string? LanguageIetf { get; set; }

    [JsonPropertyName("track_name")]
    public string? TrackName { get; set; }

    [JsonPropertyName("default_track")]
    public bool? DefaultTrack { get; set; }

    [JsonPropertyName("forced_track")]
    public bool? ForcedTrack { get; set; }

    [JsonPropertyName("enabled_track")]
    public bool? EnabledTrack { get; set; }

    [JsonPropertyName("flag_hearing_impaired")]
    public bool? FlagHearingImpaired { get; set; }

    [JsonPropertyName("flag_commentary")]
    public bool? FlagCommentary { get; set; }

    [JsonPropertyName("flag_original")]
    public bool? FlagOriginal { get; set; }

    [JsonPropertyName("audio_channels")]
    public int? AudioChannels { get; set; }

    [JsonPropertyName("pixel_dimensions")]
    public string? PixelDimensions { get; set; }
}

public sealed class MkvAttachment
{
    [JsonPropertyName("id")]
    public int Id { get; set; }

    [JsonPropertyName("file_name")]
    public string? FileName { get; set; }

    [JsonPropertyName("content_type")]
    public string? ContentType { get; set; }

    [JsonPropertyName("size")]
    public long? Size { get; set; }
}

public sealed class MkvChapterGroup
{
    [JsonPropertyName("num_entries")]
    public int NumEntries { get; set; }
}

public sealed class MkvTagGroup
{
    [JsonPropertyName("num_entries")]
    public int NumEntries { get; set; }
}

[JsonSourceGenerationOptions(ReadCommentHandling = JsonCommentHandling.Skip)]
[JsonSerializable(typeof(MkvIdentification))]
internal sealed partial class MkvJsonContext : JsonSerializerContext;
