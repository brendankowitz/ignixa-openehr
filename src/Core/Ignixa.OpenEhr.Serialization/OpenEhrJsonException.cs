// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;

namespace Ignixa.OpenEhr.Serialization;

/// <summary>
/// The input is not canonical JSON for the requested RM type (on read: malformed JSON text, or JSON that
/// does not describe a valid RM object), or an RM object graph cannot be written as canonical JSON (on
/// write). <see cref="JsonPath"/> locates the offending value; for malformed text,
/// <see cref="JsonException.LineNumber"/> and <see cref="JsonException.BytePositionInLine"/> locate it too.
/// </summary>
/// <remarks>
/// The standalone <see cref="OpenEhrJson"/> methods report every input error as this type, so an endpoint
/// needs to handle only it. <see cref="JsonException.Path"/> is left unset, so when an RM object is read
/// through <see cref="OpenEhrJsonConverter"/> System.Text.Json fills it with the path in the containing
/// document, while <see cref="JsonPath"/> stays relative to the RM object.
/// </remarks>
[SuppressMessage("Design", "CA1032:Implement standard exception constructors", Justification = "Every instance must carry the JSON path; the parameterless and message-only constructors would create one without it.")]
public sealed class OpenEhrJsonException : JsonException
{
    public OpenEhrJsonException(string reason, string jsonPath)
        : this(reason, jsonPath, null)
    {
    }

    public OpenEhrJsonException(string reason, string jsonPath, Exception? innerException)
        : this(reason, jsonPath, null, null, innerException)
    {
    }

    /// <summary>
    /// An error at a known place in the text. <paramref name="lineNumber"/> and
    /// <paramref name="bytePositionInLine"/> are 0-based, as System.Text.Json reports them, and are appended
    /// to the message when present.
    /// </summary>
    public OpenEhrJsonException(string reason, string jsonPath, long? lineNumber, long? bytePositionInLine, Exception? innerException)
        : base(FormatMessage(reason, jsonPath, lineNumber, bytePositionInLine), null, lineNumber, bytePositionInLine, innerException)
    {
        Reason = reason;
        JsonPath = jsonPath;
    }

    /// <summary>
    /// The location of the offending value in JSONPath-like syntax, relative to the RM object root:
    /// <c>$</c>, <c>$.content[0].data.events[1].time</c>, <c>$.details['en']</c>.
    /// </summary>
    public string JsonPath { get; }

    /// <summary>The message without the path, e.g. <c>Unknown property 'foo'</c>.</summary>
    public string Reason { get; }

    private static string FormatMessage(string reason, string jsonPath, long? lineNumber, long? bytePositionInLine)
    {
        ArgumentNullException.ThrowIfNull(reason);
        ArgumentNullException.ThrowIfNull(jsonPath);
        return lineNumber is null
            ? $"{reason} at {jsonPath}."
            : string.Create(CultureInfo.InvariantCulture, $"{reason} at {jsonPath} (LineNumber: {lineNumber} | BytePositionInLine: {bytePositionInLine}).");
    }
}