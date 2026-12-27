// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Diagnostics.CodeAnalysis;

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

    internal StoredTemplateUnparseableException(string templateId, int lineNumber, int linePosition)
        : base(FixedMessage)
    {
        TemplateId = templateId;
        LineNumber = lineNumber;
        LinePosition = linePosition;
    }

    /// <summary>Gets the id of the template whose stored text does not parse, for the server's log only.</summary>
    public string TemplateId { get; }

    /// <summary>Gets the 1-based line of the stored text where the parse failed, or 0 when unknown.</summary>
    public int LineNumber { get; }

    /// <summary>Gets the 1-based position within <see cref="LineNumber"/>, or 0 when unknown.</summary>
    public int LinePosition { get; }
}
