// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Buffers;
using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Ignixa.OpenEhr.Application.Templates;

/// <summary>
/// The text a tenant's template store holds for a template does not parse: it is not well-formed XML, is not a valid
/// OPT 1.4 document, or has an unpaired surrogate. Upload rejects such text, so the store holds text upload never
/// accepted, or the parser no longer accepts what it once did. Either way it is a server fault, not the client's:
/// task 18 maps it to a server error with a fixed message (F64), never to a 4xx.
/// </summary>
/// <remarks>
/// It carries where the parse failed (<see cref="LineNumber"/> and <see cref="LinePosition"/>), the id of the template
/// (<see cref="TemplateId"/>), which the host logs so an operator can find the stored text, and a fixed
/// <see cref="Exception.Message"/>. The reader's and parser's reasons quote the OPT, which is submitted data, so neither
/// they, the failure that carried them (there is no <see cref="Exception.InnerException"/>), nor any of the OPT's text
/// reach the message, <see cref="Exception.ToString"/> or a log; nor does the template id reach the message,
/// <see cref="Exception.ToString"/> or a response.
/// </remarks>
[SuppressMessage("Design", "CA1032:Implement standard exception constructors", Justification = "Every instance has the fixed message and no inner exception; only the catalog creates it.")]
public sealed class StoredTemplateUnparseableException : Exception
{
    /// <summary>The message of every instance.</summary>
    public const string FixedMessage = "A stored operational template could not be parsed.";

    private const int MaxLoggedIdLength = 128;

    // The bytes of the SHA-256 that tell two truncated ids apart: 16 hex digits.
    private const int DisambiguatorBytes = 8;

    internal StoredTemplateUnparseableException(string templateId, int lineNumber, int linePosition)
        : base(FixedMessage)
    {
        TemplateId = ForLog(templateId);
        LineNumber = lineNumber;
        LinePosition = linePosition;
    }

    /// <summary>
    /// Gets the id of the template whose stored text does not parse, for the server's log only, and written to be logged:
    /// the id is client-supplied text (and a store can hold one from before the limit on its length), so at most the first
    /// 128 UTF-16 characters are kept (never half a surrogate pair), followed, when it was longer, by
    /// <c>...[truncated, N characters, sha256 H]</c>, where <c>H</c> is the first 16 lowercase hex digits of the SHA-256 of
    /// the whole id's UTF-16 code units (little-endian), so two long ids that share their start and length are logged
    /// apart. The kept text is read as Unicode scalars: each backslash, control, format (such as a bidirectional override
    /// or a language tag, in or outside the Basic Multilingual Plane), line or paragraph separator scalar is written as
    /// <c>\uXXXX</c> per UTF-16 code unit, and so is each unpaired surrogate. No line break reaches a log line (a text sink
    /// renders a structured value as it is), and the escaping is unambiguous. A host that logs the id logs this value as it is.
    /// </summary>
    public string TemplateId { get; }

    /// <summary>Gets the 1-based line of the stored text where the parse failed, or 0 when unknown.</summary>
    public int LineNumber { get; }

    /// <summary>Gets the 1-based position within <see cref="LineNumber"/>, or 0 when unknown.</summary>
    public int LinePosition { get; }

    private static string ForLog(string templateId)
    {
        int kept = Math.Min(templateId.Length, MaxLoggedIdLength);
        if (kept < templateId.Length && char.IsHighSurrogate(templateId[kept - 1]) && char.IsLowSurrogate(templateId[kept]))
        {
            kept--;
        }

        var logged = new StringBuilder(kept);
        ReadOnlySpan<char> rest = templateId.AsSpan(0, kept);
        while (!rest.IsEmpty)
        {
            // An unpaired surrogate is invalid data, one code unit long, and always escaped.
            bool scalar = Rune.DecodeFromUtf16(rest, out Rune rune, out int consumed) == OperationStatus.Done;
            ReadOnlySpan<char> units = rest[..consumed];
            if (scalar && !NeedsEscape(rune))
            {
                logged.Append(units);
            }
            else
            {
                foreach (char unit in units)
                {
                    logged.Append(@"\u").Append(((int)unit).ToString("X4", CultureInfo.InvariantCulture));
                }
            }

            rest = rest[consumed..];
        }

        if (kept < templateId.Length)
        {
            logged.Append(CultureInfo.InvariantCulture, $"...[truncated, {templateId.Length} characters, sha256 {Disambiguator(templateId)}]");
        }

        return logged.ToString();
    }

    private static bool NeedsEscape(Rune rune) =>
        rune.Value == '\\'
        || Rune.IsControl(rune)
        || Rune.GetUnicodeCategory(rune) is UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator;

    // Hashes the code units themselves, unpaired surrogates included (an encoder would replace them, merging ids).
    private static string Disambiguator(string templateId)
    {
        byte[] units = new byte[templateId.Length * sizeof(char)];
        for (int i = 0; i < templateId.Length; i++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(units.AsSpan(i * sizeof(char)), templateId[i]);
        }

        return Convert.ToHexStringLower(SHA256.HashData(units).AsSpan(0, DisambiguatorBytes));
    }
}
