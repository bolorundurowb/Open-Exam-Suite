using OpenExamSuite.Shared.Utilities;
using OmniAssert;
using Xunit;

namespace OpenExamSuite.Shared.Tests;

/// <summary>
/// Tests for the clean-room VCE v4 framing parser.
///
/// These tests use <em>synthetic</em> VCE byte streams built in memory by
/// <see cref="VceTestFile"/>. No real .vce files are checked into the
/// repository, to avoid shipping any third-party copyrighted exam content.
/// </summary>
public class VceReaderTests
{
    private readonly VceReader _reader = new();

    // ---------------------------------------------------------------------
    //  Header validation
    // ---------------------------------------------------------------------

    [Fact]
    public void FromStream_WithValidMagic_ReturnsSuccess()
    {
        var bytes = VceTestFile.Minimal();
        using var stream = new MemoryStream(bytes);

        var result = _reader.FromStream(stream);

        result.Success.Must().BeTrue();
        result.Error.Must().Be(VceParseError.None);
    }

    [Fact]
    public void FromStream_WithWrongMagic_ReturnsBadMagic()
    {
        var bytes = VceTestFile.Minimal();
        bytes[0] = 0x00; // corrupt the magic
        bytes[1] = 0x00;
        using var stream = new MemoryStream(bytes);

        var result = _reader.FromStream(stream);

        result.Success.Must().BeFalse();
        result.Error.Must().Be(VceParseError.BadMagic);
    }

    [Fact]
    public void FromStream_WithVersion4_ParsesVersion()
    {
        var bytes = VceTestFile.Minimal();
        using var stream = new MemoryStream(bytes);

        var result = _reader.FromStream(stream);

        result.Success.Must().BeTrue();
        result.Header.Version.Must().Be(4);
    }

    [Fact]
    public void FromStream_WithSubVersion_ParsesSubVersion()
    {
        var bytes = VceTestFile.WithSubVersion(0xEA);
        using var stream = new MemoryStream(bytes);

        var result = _reader.FromStream(stream);

        result.Success.Must().BeTrue();
        result.Header.SubVersion.Must().Be(0xEA);
    }

    [Fact]
    public void FromStream_TooSmall_ReturnsStreamTooSmall()
    {
        // 8 bytes is enough to contain the magic but smaller than the 13-byte
        // minimum header length.
        var bytes = new byte[] { 0x85, 0xA8, 0x06, 0x02, 0x04, 0x00, 0x00, 0x00 };
        using var stream = new MemoryStream(bytes);

        var result = _reader.FromStream(stream);

        result.Success.Must().BeFalse();
        result.Error.Must().Be(VceParseError.StreamTooSmall);
    }

    [Fact]
    public void FromStream_HeaderButNoKeyMaterial_ReturnsTruncatedHeader()
    {
        // 13 bytes is enough for the fixed header but not the 51-byte key material.
        var bytes = new byte[]
        {
            0x85, 0xA8, 0x06, 0x02, // magic
            0x04, 0x00, 0x00, 0x00, // version 4
            0xEA,                    // sub-version
            0x00, 0x05, 0x02, 0x07  // sub-header
        };
        using var stream = new MemoryStream(bytes);

        var result = _reader.FromStream(stream);

        result.Success.Must().BeFalse();
        result.Error.Must().Be(VceParseError.TruncatedHeader);
    }

    [Fact]
    public void FromStream_KeyMaterial_Has51Bytes()
    {
        var bytes = VceTestFile.Minimal();
        using var stream = new MemoryStream(bytes);

        var result = _reader.FromStream(stream);

        result.Success.Must().BeTrue();
        result.Header.KeyMaterial.Length.Must().Be(51);
    }

    // ---------------------------------------------------------------------
    //  Record enumeration
    // ---------------------------------------------------------------------

    [Fact]
    public void FromStream_WithOneQuestionRecord_ReturnsSingleRecord()
    {
        var bytes = VceTestFile.WithRecords(
            (VceTags.Question, new byte[10]));
        using var stream = new MemoryStream(bytes);

        var result = _reader.FromStream(stream);

        result.Success.Must().BeTrue();
        result.RecordCount.Must().Be(1);
        result.Records[0].Tag.Must().Be(VceTags.Question);
        result.Records[0].TagName.Must().Be("QUESTION");
        result.Records[0].Payload.Length.Must().Be(10);
    }

    [Fact]
    public void FromStream_WithFiveQuestionRecords_CountsFiveQuestions()
    {
        var bytes = VceTestFile.WithRecords(
            (VceTags.Question, new byte[20]),
            (VceTags.Question, new byte[20]),
            (VceTags.Question, new byte[20]),
            (VceTags.Question, new byte[20]),
            (VceTags.Question, new byte[20]));
        using var stream = new MemoryStream(bytes);

        var result = _reader.FromStream(stream);

        result.Success.Must().BeTrue();
        result.QuestionCount.Must().Be(5);
        result.RecordCount.Must().Be(5);
    }

    [Fact]
    public void FromStream_WithMixedTags_RecordsPreserveOrder()
    {
        var bytes = VceTestFile.WithRecords(
            (VceTags.OptionOrMeta, new byte[5]),
            (VceTags.Question, new byte[15]),
            (VceTags.SectionOrOption, new byte[8]),
            (VceTags.Question, new byte[15]));
        using var stream = new MemoryStream(bytes);

        var result = _reader.FromStream(stream);

        result.Success.Must().BeTrue();
        result.RecordCount.Must().Be(4);
        result.Records[0].Tag.Must().Be(VceTags.OptionOrMeta);
        result.Records[1].Tag.Must().Be(VceTags.Question);
        result.Records[2].Tag.Must().Be(VceTags.SectionOrOption);
        result.Records[3].Tag.Must().Be(VceTags.Question);
        result.QuestionCount.Must().Be(2);
    }

    [Fact]
    public void FromStream_NoRecordsFound_ReturnsNoRecordsError()
    {
        var bytes = VceTestFile.HeaderOnly();
        using var stream = new MemoryStream(bytes);

        var result = _reader.FromStream(stream);

        result.Success.Must().BeFalse();
        result.Error.Must().Be(VceParseError.NoRecordsFound);
    }

    // ---------------------------------------------------------------------
    //  Sub-closings inside payloads
    // ---------------------------------------------------------------------

    [Fact]
    public void FromStream_PayloadWithSubClosing_DetectsSubClosing()
    {
        // Payload: 5 plain bytes + a sub-closing `04 02 07` + 3 more bytes
        var payload = new byte[]
        {
            0xAA, 0xBB, 0xCC, 0xDD, 0xEE,
            0x04, 0x02, 0x07,
            0x11, 0x22, 0x33
        };
        var bytes = VceTestFile.WithRecords((VceTags.Question, payload));
        using var stream = new MemoryStream(bytes);

        var result = _reader.FromStream(stream);

        result.Success.Must().BeTrue();
        result.Records[0].SubClosings.Count.Must().Be(1);
        result.Records[0].SubClosings[0].Tag.Must().Be((byte)0x04);
        result.Records[0].SubClosings[0].OffsetInPayload.Must().Be(5);
    }

    // ---------------------------------------------------------------------
    //  Offset accounting
    // ---------------------------------------------------------------------

    [Fact]
    public void FromStream_RecordOffsets_AreMonotonicAndNonOverlapping()
    {
        var bytes = VceTestFile.WithRecords(
            (VceTags.Question, new byte[10]),
            (VceTags.OptionOrMeta, new byte[5]),
            (VceTags.Question, new byte[20]));
        using var stream = new MemoryStream(bytes);

        var result = _reader.FromStream(stream);

        result.Success.Must().BeTrue();
        for (int i = 0; i < result.Records.Count; i++)
        {
            var r = result.Records[i];
            (r.ClosingOffset > r.Offset).Must().BeTrue();
            r.TotalSize.Must().Be(r.Payload.Length + 4);
            if (i > 0)
                (result.Records[i].Offset >= result.Records[i - 1].ClosingOffset).Must().BeTrue();
        }
    }

    // ---------------------------------------------------------------------
    //  File path overload
    // ---------------------------------------------------------------------

    [Fact]
    public void FromFile_WithMissingFile_ReturnsFileNotFound()
    {
        var result = _reader.FromFile(Path.Combine(Path.GetTempPath(), $"does-not-exist-{Guid.NewGuid():N}.vce"));
        result.Success.Must().BeFalse();
        result.Error.Must().Be(VceParseError.FileNotFound);
    }

    [Fact]
    public void FromFile_WithValidFile_ReturnsSuccess()
    {
        var path = Path.Combine(Path.GetTempPath(), $"oes-test-{Guid.NewGuid():N}.vce");
        try
        {
            File.WriteAllBytes(path, VceTestFile.Minimal());
            var result = _reader.FromFile(path);
            result.Success.Must().BeTrue();
            result.Header.Version.Must().Be(4);
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }
}

/// <summary>
/// Helper that builds synthetic VCE v4 byte streams in memory for tests.
/// No real .vce content is used.
/// </summary>
internal static class VceTestFile
{
    private static readonly byte[] Magic = [0x85, 0xA8, 0x06, 0x02];
    private static readonly byte[] VersionBytes = [0x04, 0x00, 0x00, 0x00];
    private static readonly byte[] SubHeader = [0x00, 0x05, 0x02, 0x07];

    /// <summary>
    /// Builds a minimal valid VCE stream: header + 51 bytes of key material +
    /// 64 bytes of preamble + one tiny QUESTION record.
    /// </summary>
    public static byte[] Minimal() => WithRecords((VceTags.Question, new byte[10]));

    public static byte[] WithSubVersion(byte subVersion)
    {
        var bytes = WithRecords((VceTags.Question, new byte[10]));
        bytes[8] = subVersion;
        return bytes;
    }

    public static byte[] HeaderOnly()
    {
        // Header + key material + preamble but no records.
        using var ms = new MemoryStream();
        WriteHeader(ms, subVersion: 0xEA);
        // 64 bytes of non-marker preamble (0xAA to avoid false openings).
        WriteBytes(ms, 0xAA, 64);
        return ms.ToArray();
    }

    /// <summary>Builds a VCE stream with the given records in order.</summary>
    public static byte[] WithRecords(params (byte tag, byte[] payload)[] records)
    {
        using var ms = new MemoryStream();
        WriteHeader(ms, subVersion: 0xEA);
        // 64 bytes of non-marker preamble (0xAA avoids accidental `XX 01 02 07`).
        WriteBytes(ms, 0xAA, 64);
        foreach (var (tag, payload) in records)
            WriteRecord(ms, tag, payload);
        return ms.ToArray();
    }

    private static void WriteHeader(MemoryStream ms, byte subVersion)
    {
        ms.Write(Magic);
        ms.Write(VersionBytes);
        ms.WriteByte(subVersion);
        ms.Write(SubHeader);
        // 51 bytes of "key material" — synthetic, doesn't need to be random.
        WriteBytes(ms, 0xCC, VceReader.KeyMaterialSize);
    }

    private static void WriteRecord(MemoryStream ms, byte tag, byte[] payload)
    {
        // VCE format: each record is [TAG 01 02 07] + payload.
        // NO separate closing marker — the next record's opening marker
        // delimits the end of this payload.
        ms.WriteByte(tag);
        ms.WriteByte(0x01);
        ms.WriteByte(0x02);
        ms.WriteByte(0x07);
        ms.Write(payload);
    }

    private static void WriteBytes(MemoryStream ms, byte value, int count)
    {
        var buf = new byte[count];
        Array.Fill(buf, value);
        ms.Write(buf);
    }
}
