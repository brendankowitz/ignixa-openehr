// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;
using System.Xml;

namespace Ignixa.OpenEhr.Serialization;

/// <summary>
/// An RM object graph cannot be written as canonical XML. <see cref="XmlPath"/> locates the offending value.
/// </summary>
/// <remarks>
/// The message is a fixed <see cref="Reason"/> followed by the path: it may name RM vocabulary (RM type and attribute
/// names) but never a value, so it is safe to log even when the data is patient data.
/// </remarks>
[SuppressMessage("Design", "CA1032:Implement standard exception constructors", Justification = "Every instance must carry the XML path; the parameterless and message-only constructors would create one without it.")]
public sealed class OpenEhrXmlException : XmlException
{
    public OpenEhrXmlException(string reason, string xmlPath)
        : base(FormatMessage(reason, xmlPath))
    {
        Reason = reason;
        XmlPath = xmlPath;
    }

    /// <summary>
    /// The location of the offending value in XPath-like syntax, from the root element: <c>/composition</c>,
    /// <c>/composition/content[0]/data/events[1]/time</c>, <c>/composition/@archetype_node_id</c>. Repeated elements carry a
    /// 0-based index; <c>Hash</c> entries are indexed in order too, never by key.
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
