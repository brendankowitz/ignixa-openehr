// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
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
    /// 128 UTF-16 characters are kept, followed by <c>...[truncated, N characters]</c> when it was longer, and each backslash,
    /// control, format (such as a bidirectional override), line or paragraph separator and unpaired surrogate character is
    /// written as <c>\uXXXX</c>. No line break reaches a log line (a text sink renders a structured value as it is), and the
    /// escaping is unambiguous. A host that logs the id logs this value as it is.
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
        for (int i = 0; i < kept; i++)
        {
            char c = templateId[i];
            bool pairedHigh = char.IsHighSurrogate(c) && i + 1 < templateId.Length && char.IsLowSurrogate(templateId[i + 1]);
            bool pairedLow = char.IsLowSurrogate(c) && i > 0 && char.IsHighSurrogate(templateId[i - 1]);
            if (pairedHigh || pairedLow || !NeedsEscape(c))
            {
                logged.Append(c);
            }
            else
            {
                logged.Append(@"\u").Append(((int)c).ToString("X4", CultureInfo.InvariantCulture));
            }
        }

        if (kept < templateId.Length)
        {
            logged.Append(CultureInfo.InvariantCulture, $"...[truncated, {templateId.Length} characters]");
        }

        return logged.ToString();
    }

    private static bool NeedsEscape(char c) =>
        c == '\\'
        || char.IsControl(c)
        || char.IsSurrogate(c)
        || CharUnicodeInfo.GetUnicodeCategory(c) is UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator;
}
