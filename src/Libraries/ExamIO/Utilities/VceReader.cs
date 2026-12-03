using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace OpenExamSuite.Shared.Utilities;

/// <summary>
/// Clean-room parser for Avanset VCE v4 exam files.
///
/// This parser extracts the file's <em>framing</em> only: the magic header,
/// key-material block, and the sequence of TLV records delimited by the
/// markers <c>[TAG] 01 02 07 ... 01 02 07</c>. The payload bytes inside each
/// record are encrypted or compressed and are <b>not</b> decoded here.
///
/// The specification this parser implements lives in
/// <c>docs/vce-format.md</c>. The legal basis and clean-room methodology are
/// documented in <c>docs/VCE_FORMAT_RESEARCH.md</c>.
/// </summary>
public sealed class VceReader
{
    /// <summary>Constant 4-byte magic signature at the start of every VCE v4 file.</summary>
    public static readonly byte[] Magic = [0x85, 0xA8, 0x06, 0x02];

    /// <summary>Expected value of the 4-byte version field at offset 4 (little-endian).</summary>
    public const int ExpectedVersion = 4;

    /// <summary>Constant 4-byte sub-header at offset 9.</summary>
    public static readonly byte[] SubHeader = [0x00, 0x05, 0x02, 0x07];

    /// <summary>Size of the opaque key-material block at offset 13.</summary>
    public const int KeyMaterialSize = 51;

    private const int OpeningMarkerLength = 4;

    private readonly ILogger<VceReader> _logger;

    public VceReader(ILogger<VceReader>? logger = null)
    {
        _logger = logger ?? NullLogger<VceReader>.Instance;
    }

    /// <summary>
    /// Parses a VCE file from disk. The file is opened read-only and never
    /// written to.
    /// </summary>
    public VceParseResult FromFile(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            throw new ArgumentException("Empty filepath", nameof(filePath));

        if (!File.Exists(filePath))
            return Fail(VceParseError.FileNotFound);

        try
        {
            using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            return FromStream(stream);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to open VCE file '{FilePath}'.", filePath);
            return Fail(VceParseError.UnrecoverableIo);
        }
    }

    /// <summary>
    /// Parses a VCE file from a readable stream. The stream is read but not
    /// disposed. Non-seekable streams are buffered into memory first.
    /// </summary>
    public VceParseResult FromStream(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);

        if (!stream.CanRead)
            return Fail(VceParseError.UnrecoverableIo);

        // Buffer non-seekable streams so we can scan freely.
        var buffered = stream.CanSeek ? stream : BufferToMemory(stream);
        var startPosition = buffered.Position;

        try
        {
            if (buffered.Length - buffered.Position < 13)
            {
                _logger.LogError("VCE stream too small to contain a 13-byte header.");
                return Fail(VceParseError.StreamTooSmall);
            }

            var headerResult = ParseHeader(buffered);
            if (headerResult.Header == null)
                return Fail(headerResult.Error);
            var header = headerResult.Header;

            buffered.Position = header.FirstRecordOffset;
            var records = ParseRecords(buffered);

            if (records.Count == 0)
            {
                _logger.LogWarning("VCE stream had no parseable records.");
                return new VceParseResult(header, false, VceParseError.NoRecordsFound, records);
            }

            return new VceParseResult(header, true, VceParseError.None, records);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to parse VCE stream.");
            return Fail(VceParseError.UnrecoverableIo);
        }
        finally
        {
            if (stream.CanSeek)
                stream.Position = startPosition;
        }
    }

    private static Stream BufferToMemory(Stream input)
    {
        var memory = new MemoryStream();
        input.CopyTo(memory);
        memory.Position = 0;
        return memory;
    }

    private (VceHeader? Header, VceParseError Error) ParseHeader(Stream stream)
    {
        var magicBuf = new byte[4];
        if (ReadExact(stream, magicBuf) != 4)
            return (null, VceParseError.TruncatedHeader);
        if (!magicBuf.AsSpan().SequenceEqual(Magic))
        {
            _logger.LogError("Bad VCE magic: expected {Expected}, got {Actual}.",
                Convert.ToHexString(Magic), Convert.ToHexString(magicBuf));
            return (null, VceParseError.BadMagic);
        }

        var versionBuf = new byte[4];
        if (ReadExact(stream, versionBuf) != 4)
            return (null, VceParseError.TruncatedHeader);
        int version = BitConverter.ToInt32(versionBuf);

        if (version != ExpectedVersion)
            _logger.LogWarning("Unexpected VCE version {Version} (expected {Expected}). Continuing.",
                version, ExpectedVersion);

        int subVersion = stream.ReadByte();
        if (subVersion < 0)
            return (null, VceParseError.TruncatedHeader);

        var subHeaderBuf = new byte[4];
        if (ReadExact(stream, subHeaderBuf) != 4)
            return (null, VceParseError.TruncatedHeader);
        if (!subHeaderBuf.AsSpan().SequenceEqual(SubHeader))
            _logger.LogWarning("VCE sub-header mismatch at offset 9: got {Actual}. Continuing.",
                Convert.ToHexString(subHeaderBuf));

        var keyMaterial = new byte[KeyMaterialSize];
        if (ReadExact(stream, keyMaterial) != KeyMaterialSize)
            return (null, VceParseError.TruncatedHeader);

        // Find the first opening marker from the current position (offset 64).
        // The 3.3K preamble between offset 64 and the first marker is opaque;
        // scanning rather than hardcoding 0x0D14 is robust to format variations.
        long firstRecordOffset = FindFirstOpeningMarker(stream, stream.Position);
        if (firstRecordOffset < 0)
        {
            _logger.LogError("No opening marker found in VCE stream after offset {Start}.", 64);
            return (null, VceParseError.NoRecordsFound);
        }

        return (new VceHeader(
            Magic: magicBuf,
            Version: version,
            SubVersion: (byte)subVersion,
            SubHeader: subHeaderBuf,
            KeyMaterial: keyMaterial,
            FirstRecordOffset: firstRecordOffset), VceParseError.None);
    }

    /// <summary>
    /// Reads exactly <paramref name="count"/> bytes into <paramref name="buffer"/>
    /// starting at offset 0. Returns the number of bytes read (0..count);
    /// returns less than count only at end of stream.
    /// </summary>
    private static int ReadExact(Stream stream, byte[] buffer)
    {
        int total = 0;
        while (total < buffer.Length)
        {
            int read = stream.Read(buffer, total, buffer.Length - total);
            if (read <= 0)
                break;
            total += read;
        }
        return total;
    }

    /// <summary>
    /// Scans the stream from <paramref name="start"/> looking for the first
    /// occurrence of <c>[TAG] 01 02 07</c> where TAG is one of the known tag
    /// bytes. Returns its offset, or -1 if not found.
    /// </summary>
    private static long FindFirstOpeningMarker(Stream stream, long start)
    {
        stream.Position = start;
        int b0 = stream.ReadByte();
        int b1 = stream.ReadByte();
        int b2 = stream.ReadByte();
        if (b0 < 0 || b1 < 0 || b2 < 0)
            return -1;

        long pos = start + 3;
        int b3;
        while ((b3 = stream.ReadByte()) >= 0)
        {
            if (b1 == 0x01 && b2 == 0x02 && b3 == 0x07 && IsKnownTag((byte)b0))
                return pos - 3;

            b0 = b1;
            b1 = b2;
            b2 = b3;
            pos++;
        }
        return -1;
    }

    private static bool IsKnownTag(byte b)
    {
        // Tags follow the pattern (N << 4) | 0x05 for N = 1..13 (0x15..0xD5).
        return (b & 0x0F) == 0x05 && b is >= 0x15 and <= 0xD5;
    }

    private List<VceRecord> ParseRecords(Stream stream)
    {
        var records = new List<VceRecord>();
        var window = new byte[4];

        while (stream.Position < stream.Length)
        {
            long openingOffset = stream.Position;
            if (ReadExact(stream, window) != 4)
                break;
            if (!IsKnownTag(window[0]) ||
                window[1] != 0x01 ||
                window[2] != 0x02 ||
                window[3] != 0x07)
            {
                // Skip one byte and retry — sometimes there is padding between records.
                stream.Position = openingOffset + 1;
                continue;
            }

            byte tag = window[0];

            // Payload starts right after the 4-byte opening marker.
            long payloadStart = openingOffset + OpeningMarkerLength;

            // The VCE format has NO separate closing markers. Each record is
            // just [TAG 01 02 07] + payload, and the NEXT opening marker
            // delimits the end of this payload. Scan for the next opening
            // to determine the payload boundary.
            long nextOpeningOffset = FindFirstOpeningMarker(stream, payloadStart);

            int payloadLength;
            long endOffset;
            if (nextOpeningOffset < 0)
            {
                // Last record — payload extends to end of stream.
                payloadLength = (int)(stream.Length - payloadStart);
                endOffset = stream.Length;
            }
            else
            {
                payloadLength = (int)(nextOpeningOffset - payloadStart);
                endOffset = nextOpeningOffset;
            }

            if (payloadLength < 0)
                break;

            var payload = new byte[payloadLength];
            if (payloadLength > 0)
            {
                stream.Position = payloadStart;
                if (ReadExact(stream, payload) != payloadLength)
                    break;
            }

            var subClosings = FindSubClosings(payload);

            // Advance to the next opening (or EOF) for the next iteration.
            stream.Position = endOffset;

            records.Add(new VceRecord(
                Offset: openingOffset,
                Tag: tag,
                Payload: payload,
                ClosingOffset: endOffset,
                SubClosings: subClosings));
        }

        return records;
    }

    /// <summary>
    /// Finds sub-closing markers <c>YY 02 07</c> (YY != 0x01) inside a payload.
    /// These are sub-field separators within the encrypted payload, not record
    /// boundaries.
    /// </summary>
    private static IReadOnlyList<VceSubClosing> FindSubClosings(byte[] payload)
    {
        var result = new List<VceSubClosing>();
        for (int i = 0; i < payload.Length - 2; i++)
        {
            if (payload[i] != 0x01 && payload[i + 1] == 0x02 && payload[i + 2] == 0x07)
            {
                result.Add(new VceSubClosing(i, payload[i]));
                i += 2;
            }
        }
        return result;
    }

    private static VceParseResult Fail(VceParseError error) =>
        new(null, false, error, Array.Empty<VceRecord>());
}
