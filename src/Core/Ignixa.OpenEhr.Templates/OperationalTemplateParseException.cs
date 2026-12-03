// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates;

/// <summary>
/// Thrown when an OPT is not well-formed XML, contains a DTD, has a malformed lexical value, or has a
/// structure the parser does not model. <see cref="LineNumber"/> and <see cref="LinePosition"/> are
/// 1-based and come from the XML reader; both are 0 when it reports no position, as for input with no
/// root element (empty, whitespace only, or only an XML declaration) or input longer than the parser's
/// character limit.
/// </summary>
public sealed class OperationalTemplateParseException : Exception
{
    internal OperationalTemplateParseException(string reason, int lineNumber, int linePosition, Exception? innerException = null)
        : base($"Invalid operational template at line {lineNumber}, position {linePosition}: {reason}", innerException)
    {
        Reason = reason;
        LineNumber = lineNumber;
        LinePosition = linePosition;
    }

    /// <summary>Gets the reason without the position prefix.</summary>
    public string Reason { get; }

    /// <summary>Gets the 1-based line of the offending XML node, or 0 when unknown.</summary>
    public int LineNumber { get; }

    /// <summary>Gets the 1-based position within <see cref="LineNumber"/>, or 0 when unknown.</summary>
    public int LinePosition { get; }
}
