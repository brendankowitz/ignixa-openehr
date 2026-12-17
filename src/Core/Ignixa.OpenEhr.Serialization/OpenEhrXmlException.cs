// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;
using System.Xml;

namespace Ignixa.OpenEhr.Serialization;

/// <summary>
/// The input is not canonical XML for the requested RM type (on read: malformed or forbidden XML, a budget exceeded, or XML
/// that does not describe a valid RM object), or an RM object graph cannot be written as canonical XML (on write).
/// <see cref="XmlPath"/> locates the offending value; on read, <see cref="XmlException.LineNumber"/> and
/// <see cref="XmlException.LinePosition"/> (1-based) locate it in the text where known.
/// </summary>
/// <remarks>
/// The message is a fixed <see cref="Reason"/> followed by the path (and, on read, the line and position): it may name RM
/// vocabulary (registered RM type names, matched attribute names) but never input text, so it is safe to log and to return
/// to a client even when the document is untrusted or holds patient data. A parser error is never kept as the inner
/// exception, since its message quotes the input.
/// </remarks>
[SuppressMessage("Design", "CA1032:Implement standard exception constructors", Justification = "Every instance must carry the XML path; the parameterless and message-only constructors would create one without it.")]
public sealed class OpenEhrXmlException : XmlException
{
    public OpenEhrXmlException(string reason, string xmlPath)
        : this(reason, xmlPath, 0, 0)
    {
    }

    /// <summary>
    /// An error at a known place in the text; <paramref name="lineNumber"/> and <paramref name="linePosition"/> are 1-based,
    /// and <see cref="XmlException"/> appends them to the message (0 means unknown and appends nothing).
    /// </summary>
    public OpenEhrXmlException(string reason, string xmlPath, int lineNumber, int linePosition)
        : base(FormatMessage(reason, xmlPath), null, lineNumber, linePosition)
    {
        Reason = reason;
        XmlPath = xmlPath;
    }

    /// <summary>
    /// The location of the offending value in XPath-like syntax: <c>/</c> for the document itself (malformed text, budgets),
    /// <c>/composition</c> for the root element, <c>/composition/content[0]/data/events[1]/time</c>,
    /// <c>/composition/@archetype_node_id</c>. Repeated elements carry a 0-based index; <c>Hash</c> entries are indexed in
    /// order too, never by key. On read, the root segment is the element name the writer uses for the requested type, and
    /// only matched RM attribute names follow it.
    /// </summary>
    public string XmlPath { get; }

    /// <summary>The message without the path; a fixed text that never contains a value.</summary>
    public string Reason { get; }

    private static string FormatMessage(string reason, string xmlPath)
    {
        ArgumentNullException.ThrowIfNull(reason);
        ArgumentNullException.ThrowIfNull(xmlPath);
        return $"{reason} at {xmlPath}.";
    }
}
