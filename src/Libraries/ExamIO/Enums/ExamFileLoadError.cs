namespace OpenExamSuite.Shared.Enums;

public enum ExamFileLoadError
{
    None,
    FileNotFound,
    EmptyOrInvalidJson,
    EmptyOrInvalidXml,
    InvalidXml,
    UnknownOrCorrupt,

    /// <summary>
    /// The file was recognised as a valid VCE v4 file (correct magic header
    /// and at least one record was parsed), but its payload contents cannot
    /// be decoded yet because the encryption scheme is not supported.
    ///
    /// Use <see cref="Utilities.VceReader"/> directly to inspect the file's
    /// framing and record statistics.
    /// </summary>
    VceEncryptedPayload
}
