using System.IO.Compression;
using System.Text;

namespace BatchMuxer.Core;

/// <summary>
/// Read-only sequential Matroska reader that samples text-subtitle payloads from the start of a file.
/// </summary>
public static class MatroskaSubtitleSampler
{
    public const long DefaultByteCap = 128L * 1024 * 1024;
    public const int DefaultTextCap = 64 * 1024;

    private const uint IdEbml = 0x1A45DFA3;
    private const uint IdSegment = 0x18538067;
    private const uint IdTracks = 0x1654AE6B;
    private const uint IdTrackEntry = 0xAE;
    private const uint IdTrackNumber = 0xD7;
    private const uint IdContentEncodings = 0x6D80;
    private const uint IdContentEncoding = 0x6240;
    private const uint IdContentEncodingOrder = 0x5031;
    private const uint IdContentEncodingType = 0x5033;
    private const uint IdContentCompression = 0x5034;
    private const uint IdContentCompAlgo = 0x4254;
    private const uint IdContentCompSettings = 0x4255;
    private const uint IdCluster = 0x1F43B675;
    private const uint IdSimpleBlock = 0xA3;
    private const uint IdBlockGroup = 0xA0;
    private const uint IdBlock = 0xA1;

    public sealed class SampleResult
    {
        public Dictionary<int, string> TextByTrackNumber { get; } = [];
        public long BytesRead { get; set; }
        public bool HitByteCap { get; set; }
    }

    public static SampleResult Sample(string path, IReadOnlyCollection<int> trackNumbers, long byteCap = DefaultByteCap, int textCap = DefaultTextCap, CancellationToken cancellationToken = default)
    {
        var result = new SampleResult();
        var wanted = new HashSet<int>(trackNumbers);
        if (wanted.Count == 0)
        {
            return result;
        }

        var collected = wanted.ToDictionary(n => n, _ => new MemoryStream());
        var encodings = new Dictionary<int, List<EncodingStep>>();
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024, FileOptions.SequentialScan);
        var reader = new EbmlReader(stream, byteCap);

        try
        {
            if (!reader.TryReadElement(out var ebmlId, out var ebmlSize) || ebmlId != IdEbml)
            {
                return Finish(result, reader, collected, encodings, wanted, hitCap: false);
            }

            reader.Skip(ebmlSize);
            if (!reader.TryReadElement(out var segmentId, out var segmentSize) || segmentId != IdSegment)
            {
                return Finish(result, reader, collected, encodings, wanted, hitCap: false);
            }

            var segmentEnd = EndOf(reader.Position, segmentSize);
            while (!reader.Eof && reader.Position < segmentEnd && !AllSatisfied(collected, encodings, textCap))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (reader.HitCap)
                {
                    break;
                }

                if (!reader.TryReadElement(out var id, out var size))
                {
                    break;
                }

                if (id == IdTracks)
                {
                    ReadTracks(reader, EndOf(reader.Position, size), encodings);
                }
                else if (id == IdCluster)
                {
                    ReadCluster(reader, EndOf(reader.Position, size), wanted, collected, encodings, textCap, cancellationToken);
                }
                else if (size < 0)
                {
                    break;
                }
                else
                {
                    reader.Skip(size);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            // Return whatever text was collected.
        }

        return Finish(result, reader, collected, encodings, wanted, reader.HitCap);
    }

    private static SampleResult Finish(SampleResult result, EbmlReader reader, Dictionary<int, MemoryStream> collected, Dictionary<int, List<EncodingStep>> encodings, HashSet<int> wanted, bool hitCap)
    {
        result.BytesRead = reader.BytesRead;
        result.HitByteCap = hitCap && !AllSatisfied(collected, encodings, DefaultTextCap);
        foreach (var number in wanted)
        {
            var raw = collected[number].ToArray();
            if (raw.Length == 0)
            {
                continue;
            }

            result.TextByTrackNumber[number] = DecodeFrames(raw, encodings.GetValueOrDefault(number));
        }

        return result;
    }

    private static bool AllSatisfied(Dictionary<int, MemoryStream> collected, Dictionary<int, List<EncodingStep>> encodings, int textCap) =>
        collected.All(kv => IsEnough(kv.Value, encodings.GetValueOrDefault(kv.Key), textCap));

    private static bool IsEnough(MemoryStream collected, List<EncodingStep>? steps, int textCap)
    {
        if (collected.Length == 0)
        {
            return false;
        }

        var text = DecodeFrames(collected.ToArray(), steps);
        if (text.Length >= textCap)
        {
            return true;
        }

        var tokens = 0;
        var inWord = false;
        foreach (var c in text)
        {
            if (char.IsLetter(c) || c == '\'')
            {
                if (!inWord)
                {
                    tokens++;
                    inWord = true;
                }
            }
            else
            {
                inWord = false;
            }
        }

        return tokens >= 20;
    }
    private static long EndOf(long position, long size) => size < 0 ? long.MaxValue : position + size;

    private sealed record EncodingStep(int Order, int Type, int Algo, byte[] Settings);

    private static void ReadTracks(EbmlReader reader, long end, Dictionary<int, List<EncodingStep>> encodings)
    {
        while (reader.Position < end && !reader.Eof && reader.TryReadElement(out var id, out var size))
        {
            if (id == IdTrackEntry)
            {
                ReadTrackEntry(reader, EndOf(reader.Position, size), encodings);
            }
            else if (size < 0)
            {
                return;
            }
            else
            {
                reader.Skip(size);
            }
        }
    }

    private static void ReadTrackEntry(EbmlReader reader, long end, Dictionary<int, List<EncodingStep>> encodings)
    {
        int? number = null;
        var steps = new List<EncodingStep>();
        while (reader.Position < end && !reader.Eof && reader.TryReadElement(out var id, out var size))
        {
            if (id == IdTrackNumber && size >= 0)
            {
                number = (int)reader.ReadUInt((int)size);
            }
            else if (id == IdContentEncodings)
            {
                ReadEncodings(reader, EndOf(reader.Position, size), steps);
            }
            else if (size < 0)
            {
                return;
            }
            else
            {
                reader.Skip(size);
            }
        }

        if (number is int n && steps.Count > 0)
        {
            encodings[n] = steps;
        }
    }

    private static void ReadEncodings(EbmlReader reader, long end, List<EncodingStep> steps)
    {
        while (reader.Position < end && !reader.Eof && reader.TryReadElement(out var id, out var size))
        {
            if (id == IdContentEncoding)
            {
                steps.Add(ReadEncoding(reader, EndOf(reader.Position, size)));
            }
            else if (size < 0)
            {
                return;
            }
            else
            {
                reader.Skip(size);
            }
        }
    }

    private static EncodingStep ReadEncoding(EbmlReader reader, long end)
    {
        var order = 0;
        var type = 0;
        var algo = 0;
        var settings = Array.Empty<byte>();
        while (reader.Position < end && !reader.Eof && reader.TryReadElement(out var id, out var size))
        {
            if (id == IdContentEncodingOrder && size >= 0)
            {
                order = (int)reader.ReadUInt((int)size);
            }
            else if (id == IdContentEncodingType && size >= 0)
            {
                type = (int)reader.ReadUInt((int)size);
            }
            else if (id == IdContentCompression)
            {
                var compEnd = EndOf(reader.Position, size);
                while (reader.Position < compEnd && !reader.Eof && reader.TryReadElement(out var cid, out var csize))
                {
                    if (cid == IdContentCompAlgo && csize >= 0)
                    {
                        algo = (int)reader.ReadUInt((int)csize);
                    }
                    else if (cid == IdContentCompSettings && csize >= 0)
                    {
                        settings = reader.ReadBytes((int)csize);
                    }
                    else if (csize < 0)
                    {
                        break;
                    }
                    else
                    {
                        reader.Skip(csize);
                    }
                }
            }
            else if (size < 0)
            {
                break;
            }
            else
            {
                reader.Skip(size);
            }
        }

        return new EncodingStep(order, type, algo, settings);
    }

    private static void ReadCluster(EbmlReader reader, long end, HashSet<int> wanted, Dictionary<int, MemoryStream> collected, Dictionary<int, List<EncodingStep>> encodings, int textCap, CancellationToken cancellationToken)
    {
        while (reader.Position < end && !reader.Eof && !reader.HitCap && !AllSatisfied(collected, encodings, textCap))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!reader.TryPeekId(out var peek))
            {
                return;
            }

            if (end == long.MaxValue && IsSegmentLevel(peek))
            {
                return;
            }

            if (!reader.TryReadElement(out var id, out var size))
            {
                return;
            }

            if (id == IdSimpleBlock || id == IdBlock)
            {
                if (size < 0)
                {
                    return;
                }

                ReadBlock(reader, (int)size, wanted, collected);
            }
            else if (id == IdBlockGroup)
            {
                ReadBlockGroup(reader, EndOf(reader.Position, size), wanted, collected);
            }
            else if (size < 0)
            {
                return;
            }
            else
            {
                reader.Skip(size);
            }
        }
    }

    private static void ReadBlockGroup(EbmlReader reader, long end, HashSet<int> wanted, Dictionary<int, MemoryStream> collected)
    {
        while (reader.Position < end && !reader.Eof && reader.TryReadElement(out var id, out var size))
        {
            if (id == IdBlock && size >= 0)
            {
                ReadBlock(reader, (int)size, wanted, collected);
            }
            else if (size < 0)
            {
                return;
            }
            else
            {
                reader.Skip(size);
            }
        }
    }

    private static bool IsSegmentLevel(uint id) => id is IdCluster or IdTracks or 0x114D9B74 or 0x1549A966 or 0x1C53BB6B or 0x1941A469 or 0x1043A770 or 0x1254C367;

    private static void ReadBlock(EbmlReader reader, int size, HashSet<int> wanted, Dictionary<int, MemoryStream> collected)
    {
        var payload = reader.ReadBytes(size);
        if (payload.Length < 4)
        {
            return;
        }

        if (!TryReadVint(payload, 0, out var track, out var trackLen, keepMarker: false))
        {
            return;
        }

        var flagsIndex = trackLen + 2;
        if (flagsIndex >= payload.Length)
        {
            return;
        }

        var trackNumber = (int)track;
        if (!wanted.Contains(trackNumber))
        {
            return;
        }

        var flags = payload[flagsIndex];
        var lacing = (flags >> 1) & 0x03;
        var dataStart = flagsIndex + 1;
        var frames = SplitFrames(payload, dataStart, lacing);
        var output = collected[trackNumber];
        foreach (var frame in frames)
        {
            var len = BitConverter.GetBytes(frame.Length);
            output.Write(len);
            output.Write(frame);
        }
    }

    private static List<byte[]> SplitFrames(byte[] payload, int start, int lacing)
    {
        var frames = new List<byte[]>();
        if (start > payload.Length)
        {
            return frames;
        }

        if (lacing == 0)
        {
            frames.Add(payload[start..]);
            return frames;
        }

        if (start >= payload.Length)
        {
            return frames;
        }

        var count = payload[start] + 1;
        var pos = start + 1;
        var sizes = new int[count];
        try
        {
            if (lacing == 2)
            {
                var remaining = payload.Length - pos;
                if (count == 0 || remaining % count != 0)
                {
                    return frames;
                }

                var each = remaining / count;
                for (var i = 0; i < count; i++)
                {
                    sizes[i] = each;
                }
            }
            else if (lacing == 1)
            {
                var sum = 0;
                for (var i = 0; i < count - 1; i++)
                {
                    var size = 0;
                    while (pos < payload.Length)
                    {
                        var b = payload[pos++];
                        size += b;
                        if (b != 255)
                        {
                            break;
                        }
                    }

                    sizes[i] = size;
                    sum += size;
                }

                sizes[count - 1] = payload.Length - pos - sum;
            }
            else
            {
                if (!TryReadVint(payload, pos, out var first, out var len, keepMarker: false))
                {
                    return frames;
                }

                pos += len;
                sizes[0] = (int)first;
                var sum = sizes[0];
                for (var i = 1; i < count - 1; i++)
                {
                    if (!TryReadSignedVint(payload, pos, out var delta, out var dlen))
                    {
                        return frames;
                    }

                    pos += dlen;
                    sizes[i] = sizes[i - 1] + delta;
                    sum += sizes[i];
                }

                if (count > 1)
                {
                    sizes[count - 1] = payload.Length - pos - sum;
                }
            }

            for (var i = 0; i < count; i++)
            {
                if (sizes[i] < 0 || pos + sizes[i] > payload.Length)
                {
                    return frames;
                }

                frames.Add(payload[pos..(pos + sizes[i])]);
                pos += sizes[i];
            }
        }
        catch (Exception ex) when (ex is IndexOutOfRangeException or ArgumentOutOfRangeException or OverflowException)
        {
            return frames;
        }

        return frames;
    }

    private static string DecodeFrames(byte[] raw, List<EncodingStep>? steps)
    {
        // Frames are stored separately, separated by newlines, because compression applies per frame.
        var frames = SplitStoredFrames(raw);
        var text = new StringBuilder();
        foreach (var frame in frames)
        {
            var decoded = DecodeOne(frame, steps);
            if (decoded is null)
            {
                continue;
            }

            text.Append(DecodeText(decoded));
            text.Append('\n');
        }

        return text.ToString();
    }

    private static List<byte[]> SplitStoredFrames(byte[] raw)
    {
        var frames = new List<byte[]>();
        var pos = 0;
        while (pos + 4 <= raw.Length)
        {
            var len = BitConverter.ToInt32(raw, pos);
            pos += 4;
            if (len < 0 || pos + len > raw.Length)
            {
                break;
            }

            frames.Add(raw[pos..(pos + len)]);
            pos += len;
        }

        return frames;
    }

    private static byte[]? DecodeOne(byte[] frame, List<EncodingStep>? steps)
    {
        if (steps is null || steps.Count == 0)
        {
            return frame;
        }

        var data = frame;
        foreach (var step in steps.OrderByDescending(s => s.Order))
        {
            if (step.Type != 0)
            {
                return null;
            }

            if (step.Algo == 0)
            {
                try
                {
                    using var input = new MemoryStream(data);
                    using var zlib = new ZLibStream(input, CompressionMode.Decompress);
                    using var output = new MemoryStream();
                    zlib.CopyTo(output);
                    data = output.ToArray();
                }
                catch (InvalidDataException)
                {
                    return null;
                }
            }
            else if (step.Algo == 3)
            {
                if (step.Settings.Length > 0)
                {
                    var joined = new byte[step.Settings.Length + data.Length];
                    Buffer.BlockCopy(step.Settings, 0, joined, 0, step.Settings.Length);
                    Buffer.BlockCopy(data, 0, joined, step.Settings.Length, data.Length);
                    data = joined;
                }
            }
            else
            {
                return null;
            }
        }

        return data;
    }

    private static string DecodeText(byte[] data)
    {
        if (data.Length >= 2 && data[0] == 0xFF && data[1] == 0xFE)
        {
            return Encoding.Unicode.GetString(data, 2, data.Length - 2);
        }

        if (data.Length >= 2 && data[0] == 0xFE && data[1] == 0xFF)
        {
            return Encoding.BigEndianUnicode.GetString(data, 2, data.Length - 2);
        }

        return Encoding.UTF8.GetString(data);
    }

    private static bool TryReadVint(byte[] data, int offset, out ulong value, out int length, bool keepMarker)
    {
        value = 0;
        length = 0;
        if (offset >= data.Length)
        {
            return false;
        }

        var first = data[offset];
        if (first == 0)
        {
            return false;
        }

        var mask = 0x80;
        length = 1;
        while ((first & mask) == 0)
        {
            mask >>= 1;
            length++;
            if (length > 8)
            {
                return false;
            }
        }

        if (offset + length > data.Length)
        {
            return false;
        }

        value = keepMarker ? first : (ulong)(first & (mask - 1));
        for (var i = 1; i < length; i++)
        {
            value = (value << 8) | data[offset + i];
        }

        return true;
    }

    private static bool TryReadSignedVint(byte[] data, int offset, out int value, out int length)
    {
        value = 0;
        if (!TryReadVint(data, offset, out var raw, out length, keepMarker: false))
        {
            return false;
        }

        var bias = (1 << (7 * length - 1)) - 1;
        value = (int)raw - bias;
        return true;
    }

    private sealed class EbmlReader
    {
        private readonly Stream _stream;
        private readonly long _byteCap;
        private readonly byte[] _buffer = new byte[64 * 1024];
        private int _bufferStart;
        private int _bufferEnd;
        private long _bufferFileStart;

        public EbmlReader(Stream stream, long byteCap)
        {
            _stream = stream;
            _byteCap = byteCap;
        }

        public long Position { get; private set; }
        public long BytesRead { get; private set; }
        public bool HitCap => BytesRead >= _byteCap;
        public bool Eof { get; private set; }

        public bool TryPeekId(out uint id)
        {
            id = 0;
            var saved = Position;
            if (!TryReadId(out id))
            {
                return false;
            }

            var consumed = (int)(Position - saved);
            Position = saved;
            // Put bytes back by rewinding the buffer cursor if possible.
            _bufferStart -= consumed;
            if (_bufferStart < 0)
            {
                _stream.Position = saved;
                _bufferStart = 0;
                _bufferEnd = 0;
                _bufferFileStart = saved;
            }

            return true;
        }

        public bool TryReadElement(out uint id, out long size)
        {
            size = 0;
            if (!TryReadId(out id))
            {
                return false;
            }

            return TryReadSize(out size);
        }

        private bool TryReadId(out uint id)
        {
            id = 0;
            var first = ReadByte();
            if (first < 0)
            {
                return false;
            }

            var length = VintLength((byte)first);
            if (length is < 1 or > 4)
            {
                return false;
            }

            id = (uint)first;
            for (var i = 1; i < length; i++)
            {
                var b = ReadByte();
                if (b < 0)
                {
                    return false;
                }

                id = (id << 8) | (uint)b;
            }

            return true;
        }

        private bool TryReadSize(out long size)
        {
            size = 0;
            var first = ReadByte();
            if (first < 0)
            {
                return false;
            }

            var length = VintLength((byte)first);
            if (length is < 1 or > 8)
            {
                return false;
            }

            var mask = 0x80 >> (length - 1);
            ulong value = (uint)(first & (mask - 1));
            var allOnes = (first & (mask - 1)) == (mask - 1);
            for (var i = 1; i < length; i++)
            {
                var b = ReadByte();
                if (b < 0)
                {
                    return false;
                }

                allOnes &= b == 0xFF;
                value = (value << 8) | (uint)b;
            }

            size = allOnes ? -1 : (long)value;
            return true;
        }

        private static int VintLength(byte first)
        {
            if (first == 0)
            {
                return -1;
            }

            var length = 1;
            var mask = 0x80;
            while ((first & mask) == 0)
            {
                mask >>= 1;
                length++;
            }

            return length;
        }

        public void Skip(long count)
        {
            if (count <= 0)
            {
                return;
            }

            var remaining = count;
            while (remaining > 0 && !Eof)
            {
                if (_bufferStart < _bufferEnd)
                {
                    var take = (int)Math.Min(remaining, _bufferEnd - _bufferStart);
                    _bufferStart += take;
                    Position += take;
                    remaining -= take;
                    continue;
                }

                if (remaining > _buffer.Length)
                {
                    var target = Position + remaining;
                    _stream.Position = target;
                    Position = target;
                    BytesRead += remaining;
                    remaining = 0;
                    _bufferStart = 0;
                    _bufferEnd = 0;
                    _bufferFileStart = target;
                    continue;
                }

                Fill();
            }
        }

        public ulong ReadUInt(int count)
        {
            ulong value = 0;
            for (var i = 0; i < count; i++)
            {
                var b = ReadByte();
                if (b < 0)
                {
                    break;
                }

                value = (value << 8) | (uint)b;
            }

            return value;
        }

        public byte[] ReadBytes(int count)
        {
            if (count <= 0)
            {
                return [];
            }

            var data = new byte[count];
            var offset = 0;
            while (offset < count)
            {
                var b = ReadByte();
                if (b < 0)
                {
                    break;
                }

                data[offset++] = (byte)b;
            }

            if (offset == count)
            {
                return data;
            }

            return data[..offset];
        }

        private int ReadByte()
        {
            if (_bufferStart >= _bufferEnd)
            {
                Fill();
                if (_bufferStart >= _bufferEnd)
                {
                    Eof = true;
                    return -1;
                }
            }

            var value = _buffer[_bufferStart++];
            Position++;
            return value;
        }

        private void Fill()
        {
            if (BytesRead >= _byteCap)
            {
                Eof = true;
                return;
            }

            var want = (int)Math.Min(_buffer.Length, _byteCap - BytesRead);
            _stream.Position = Position;
            var read = _stream.Read(_buffer, 0, want);
            _bufferStart = 0;
            _bufferEnd = read;
            _bufferFileStart = Position;
            BytesRead += read;
            if (read == 0)
            {
                Eof = true;
            }
        }
    }
}
