namespace OpenExamSuite.Shared.Utilities;

/// <summary>
/// Header of an Avanset VCE v4 file. The header occupies the first 13 bytes
/// of the file plus a 51-byte opaque block of key/IV material, followed by a
/// variable-length preamble before the first record.
///
/// See <c>docs/vce-format.md</c> for the clean-room derivation.
/// </summary>
public sealed record VceHeader(
    byte[] Magic,
    int Version,
    byte SubVersion,
    byte[] SubHeader,
    byte[] KeyMaterial,
    long FirstRecordOffset);

/// <summary>
/// One record in a VCE v4 file. Each record is a 4-byte opening marker
/// <c>[TAG] 01 02 07</c> followed by a variable-length payload. There are
/// NO separate closing markers — the payload extends until the next record's
/// opening marker (or EOF for the last record). The payload bytes are
/// encrypted/compressed and are returned as opaque bytes.
/// </summary>
public sealed record VceRecord(
    long Offset,
    byte Tag,
    byte[] Payload,
    long ClosingOffset,
    IReadOnlyList<VceSubClosing> SubClosings)
{
    /// <summary>Human-readable name inferred from the tag, or <c>UNKNOWN_0xNN</c>.</summary>
    public string TagName => VceTags.NameOf(Tag);

    /// <summary>Total byte length of this record (opening marker + payload).
    /// Equal to <c>ClosingOffset - Offset</c>.</summary>
    public int TotalSize => 4 + Payload.Length;
}

/// <summary>A sub-closing marker <c>YY 02 07</c> (YY != 0x01) found inside a record payload.</summary>
public sealed record VceSubClosing(int OffsetInPayload, byte Tag);

/// <summary>
/// Outcome of parsing a VCE v4 file. Mirrors the shape of <see cref="ExamReadResult"/>:
/// a nullable payload (<see cref="Header"/>), a success flag, and a typed failure
/// reason. <see cref="Records"/> is always non-null (empty on failure).
/// </summary>
public sealed record VceParseResult(
    VceHeader? Header,
    bool Success,
    VceParseError Error,
    IReadOnlyList<VceRecord> Records)
{
    /// <summary>Number of QUESTION records (tag 0x55) found in the file.</summary>
    public int QuestionCount => Records.Count(r => r.Tag == VceTags.Question);

    /// <summary>Total number of records (any tag).</summary>
    public int RecordCount => Records.Count;
}

/// <summary>Typed failure reason for a VCE parse attempt.</summary>
public enum VceParseError
{
    None,
    FileNotFound,
    StreamTooSmall,
    BadMagic,
    TruncatedHeader,
    NoRecordsFound,
    UnrecoverableIo
}

/// <summary>Constants for the known VCE record tag bytes.</summary>
public static class VceTags
{
    public const byte OptionOrMeta = 0x15;
    public const byte SectionOrOption = 0x25;
    public const byte LargeBlob = 0x35;
    public const byte MetaRare = 0x45;
    public const byte Question = 0x55;
    public const byte QuestionLong = 0x65;
    public const byte QuestionMed = 0x75;
    public const byte QuestionVar = 0x85;
    public const byte QuestionXLong = 0x95;
    public const byte QuestionXxLong = 0xA5;
    public const byte QuestionXxxLong = 0xB5;
    public const byte QuestionHuge = 0xC5;
    public const byte SectionHeader = 0xD5;

    /// <summary>Returns a human-readable name for a tag byte.</summary>
    public static string NameOf(byte tag) => tag switch
    {
        OptionOrMeta => "OPTION_OR_META",
        SectionOrOption => "SECTION_OR_OPTION",
        LargeBlob => "LARGE_BLOB",
        MetaRare => "META_RARE",
        Question => "QUESTION",
        QuestionLong => "QUESTION_LONG",
        QuestionMed => "QUESTION_MED",
        QuestionVar => "QUESTION_VAR",
        QuestionXLong => "QUESTION_XLONG",
        QuestionXxLong => "QUESTION_XXLONG",
        QuestionXxxLong => "QUESTION_XXXLONG",
        QuestionHuge => "QUESTION_HUGE",
        SectionHeader => "SECTION_HEADER",
        _ => $"UNKNOWN_0x{tag:x2}"
    };
}
