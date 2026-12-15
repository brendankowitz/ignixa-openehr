// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Ignixa.OpenEhr.Web.Logging;

/// <summary>
/// A structured log state with redacted values in place of the originals. Its message is rendered from the event's
/// <c>{OriginalFormat}</c> template and these values, never by the original formatter, so it holds only what the
/// properties hold; a value is rendered as Microsoft.Extensions.Logging renders it (<c>(null)</c> for null).
/// </summary>
internal sealed partial class RedactedLogState : IReadOnlyList<KeyValuePair<string, object?>>
{
    private const string OriginalFormatKey = "{OriginalFormat}";
    private const string NoTemplateMessage = $"{LogRedaction.Marker} (the event has no message template)";

    private readonly KeyValuePair<string, object?>[] _properties;
    private readonly string _message;

    private RedactedLogState(KeyValuePair<string, object?>[] properties)
    {
        _properties = properties;
        _message = Render(properties);
    }

    public int Count => _properties.Length;

    public KeyValuePair<string, object?> this[int index] => _properties[index];

    /// <summary>The state with every value the redaction replaces replaced, or null when it replaces none.</summary>
    public static RedactedLogState? Redact(IReadOnlyList<KeyValuePair<string, object?>> state, LogRedaction redaction)
    {
        KeyValuePair<string, object?>[] properties = new KeyValuePair<string, object?>[state.Count];
        bool redacted = false;
        for (int i = 0; i < properties.Length; i++)
        {
            KeyValuePair<string, object?> property = state[i];
            string? replacement = property.Key == OriginalFormatKey ? null : redaction.RedactValue(property.Key, property.Value);
            redacted |= replacement is not null;
            properties[i] = replacement is null ? property : new(property.Key, replacement);
        }

        return redacted ? new RedactedLogState(properties) : null;
    }

    public override string ToString() => _message;

    public IEnumerator<KeyValuePair<string, object?>> GetEnumerator() => ((IEnumerable<KeyValuePair<string, object?>>)_properties).GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    private static string Render(KeyValuePair<string, object?>[] properties)
    {
        if (Array.Find(properties, property => property.Key == OriginalFormatKey).Value is not string template)
        {
            return NoTemplateMessage;
        }

        return Hole().Replace(template, match => match.Value switch
        {
            "{{" => "{",
            "}}" => "}",
            _ => Format(Array.Find(properties, property => property.Key == match.Groups["name"].Value).Value, match.Groups["format"]),
        });
    }

    private static string Format(object? value, Group format) => value switch
    {
        null => "(null)",
        IFormattable formattable => formattable.ToString(format.Success ? format.Value : null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? "(null)",
    };

    // A message template hole, {Name}, {Name,alignment} or {Name:format}, or an escaped brace.
    [GeneratedRegex(@"\{\{|\}\}|\{(?<name>[^{}:,]+)(?:,[^{}:]*)?(?::(?<format>[^{}]*))?\}", RegexOptions.CultureInvariant)]
    private static partial Regex Hole();
}
