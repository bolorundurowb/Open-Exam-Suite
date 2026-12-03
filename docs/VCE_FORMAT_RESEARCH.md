# VCE Format Research — Clean-Room Decision Record

**Status**: Accepted
**Date**: 2026-11-30
**Author**: Open-Exam-Suite contributor
**License**: This document and all derived code are GPLv3.

## 1. Purpose

Open-Exam-Suite wants to read Avanset's `.vce` (Visual CertExam) exam files so that
users who already own `.vce` files can open them in our Simulator without paying
for or installing the proprietary VCE Simulator Pro.

This document records the **legal and methodological decisions** that govern all
reverse-engineering work on the `.vce` format, before any code is written.

## 2. Goal and non-goals

### Goals

- Understand the **binary file format** of `.vce` v4 files.
- Implement a parser, in this repository, that can read `.vce` files into the
  `Exam` model used by Open-Exam-Suite.
- Allow users to import `.vce` files they already own into the Simulator.

### Non-goals (explicit exclusions)

- We will **not** defeat, bypass, or circumvent any licence check, registration
  check, or DRM of the VCE Simulator Pro software itself.
- We will **not** redistribute `.vce` files or any copyrighted exam content.
- We will **not** assist in piracy of Avanset's software or content.
- We will **not** use any code, binaries, or internal documentation from
  Avanset.

## 3. Legal basis

### 3.1 Interoperability exception

In most jurisdictions, including Costa Rica (Ley 6683) and the European Union
(Software Directive 2009/24/EC Art. 6), reverse engineering of software **for
the sole purpose of interoperability** with an independently created program is
permitted when:

1. The acts are performed by the lawful owner of a copy of the program.
2. The information necessary to achieve interoperability has not been readily
   available.
3. The acts are confined to the parts of the program necessary to achieve
   interoperability.

All three conditions are met here:

1. The user owns the `.vce` files they wish to open.
2. Avanset has not published a specification of the `.vce` format.
3. We only inspect the `.vce` files themselves (the data), not the VCE
   Simulator Pro binary, in this phase.

### 3.2 EULA considerations

Avanset's EULA may prohibit reverse engineering. Such clauses are generally
**unenforceable** when the reverse engineering is strictly for
interoperability with independently created software. We will not agree to
Avanset's EULA, and we will not run the VCE Simulator Pro software as part of
this work. Our analysis is performed only on data files the user already owns.

### 3.3 Anti-circumvention (DRM)

If the `.vce` format uses encryption to prevent access to copyrighted exam
content, circumventing that encryption may be restricted by anti-circumvention
laws in some jurisdictions. **For this reason, the initial contribution to
Open-Exam-Suite only parses the file framing (markers, lengths, record types)
and does not attempt to decrypt encrypted payloads.** A future, separate
analysis will determine whether decryption is required, and if so, the
contributor will consult legal counsel before merging any decryption code.

## 4. Clean-room methodology

This project follows a strict clean-room approach:

1. **Specification team** — analyses `.vce` files owned by the user, observes
   byte patterns, and writes a **textual specification** of the format. The
   specification contains no code derived from Avanset's software.
2. **Implementation team** — implements a parser in C# **from the
   specification only**, without ever looking at Avanset's source code or
   binary.

In this initial contribution, the same person performs both roles, but the
discipline is the same: the parser code in `VceReader.cs` is derived **only**
from observations written in `docs/vce-format.md`, never from running or
disassembling VCE Simulator Pro.

## 5. Scope of this contribution

This first pull request delivers:

- `docs/vce-format.md` — specification of the `.vce` v4 file framing.
- `src/Libraries/ExamIO/Utilities/VceReader.cs` — parser that extracts the
  file header and enumerates records. Does **not** decrypt payloads.
- `src/Libraries/ExamIO/Utilities/VceTypes.cs` — supporting data types.
- `src/Tests/Shared.Tests/VceReaderTests.cs` — tests using synthetic fixtures
  (no real `.vce` files are checked in).
- Modifications to `ExamFileLoader` and `ExamFileLoadError` to recognise
  `.vce` files and surface a clear "recognized but encrypted" status.

When a user opens a `.vce` file in the Simulator, the result will be:

- The file is **recognised** as a valid VCE v4 file.
- The header metadata (version, sub-version) is parsed.
- The record count and per-type statistics are computed.
- The user is informed that **payload decryption is not yet supported**.

## 6. Future work

A future pull request may add payload decryption if and only if:

1. A legal review confirms that decryption for interoperability with
   independently created software is permitted in the relevant jurisdiction.
2. The decryption key material is derived from the file itself (not from
   Avanset's binary or licence server).
3. The implementation does not require running VCE Simulator Pro or accepting
   its EULA.

## 7. References

- Costa Rica Ley 6683 (Copyright Law).
- EU Software Directive 2009/24/EC, Article 6 (Decompilation).
- US 17 USC §1201(f) (Reverse engineering for interoperability).
- Open-Exam-Suite `AGENTS.md` for project conventions.
