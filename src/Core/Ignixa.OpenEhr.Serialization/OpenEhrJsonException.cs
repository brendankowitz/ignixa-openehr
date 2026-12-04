// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;
using System.Text.Json;

namespace Ignixa.OpenEhr.Serialization;

/// <summary>
/// Canonical JSON does not describe a valid RM object (on read), or an RM object graph cannot be written
/// as canonical JSON (on write). <see cref="JsonPath"/> locates the offending value.
/// </summary>
/// <remarks>
/// Malformed JSON text (a syntax error) is reported by System.Text.Json's own <see cref="JsonException"/>
/// with line and byte position, not by this type. <see cref="JsonException.Path"/> is left unset, so when
/// an RM object is read through <see cref="OpenEhrJson.Options"/> System.Text.Json fills it with the path in
/// the containing document, while <see cref="JsonPath"/> stays relative to the RM object.
/// </remarks>
[SuppressMessage("Design", "CA1032:Implement standard exception constructors", Justification = "Every instance must carry the JSON path; the parameterless and message-only constructors would create one without it.")]
public sealed class OpenEhrJsonException : JsonException
{
    public OpenEhrJsonException(string reason, string jsonPath)
        : this(reason, jsonPath, null)
    {
    }

    public OpenEhrJsonException(string reason, string jsonPath, Exception? innerException)
        : base($"{reason} at {jsonPath}.", innerException)
    {
        ArgumentNullException.ThrowIfNull(jsonPath);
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
}
