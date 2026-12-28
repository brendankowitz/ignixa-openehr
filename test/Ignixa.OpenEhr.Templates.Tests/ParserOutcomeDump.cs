// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Xml;

namespace Ignixa.OpenEhr.Templates.Tests;

/// <summary>
/// Renders everything a caller can observe from one parse as deterministic, line-oriented text: the refusal (exception
/// type, reason, message, line, position and the inner exceptions), or, for an accepted template, every issue, every
/// default value (its XML verbatim) and the whole public model graph of the template. Strings are quoted with every
/// line break, control character and non-ASCII character escaped, so each value is one ASCII line whatever the
/// platform's line endings or the file's encoding. The parse and the rendering run under the invariant culture, so
/// framework messages and number formats do not follow the machine's settings; the texts of framework exceptions
/// (<see cref="XmlException"/>, <see cref="FormatException"/>) can still change between runtime versions, and a baseline
/// regenerated on another runtime may differ in them alone.
/// </summary>
internal static class ParserOutcomeDump
{
    /// <summary>A model dump up to this many lines is kept in the baseline; a longer one is kept as its SHA-256.</summary>
    public const int InlineModelLineLimit = 400;

    // Dumped in full in their own sections, so the model section leaves them out.
    private static readonly HashSet<string> SectionProperties = new(StringComparer.Ordinal)
    {
        nameof(OperationalTemplate.Issues),
        nameof(OperationalTemplate.DefaultValues),
    };

    /// <summary>Parses with <paramref name="parse"/> and renders the outcome, both under the invariant culture.</summary>
    /// <returns>
    /// The baseline form, whose model section is inline or hashed per <see cref="InlineModelLineLimit"/>, and the full
    /// form, whose model section is always inline.
    /// </returns>
    public static (string Baseline, string Full) Render(Func<OperationalTemplate> parse)
    {
        var (culture, uiCulture) = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;
        try
        {
            return RenderInvariant(parse);
        }
        finally
        {
            (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture) = (culture, uiCulture);
        }
    }

    private static (string Baseline, string Full) RenderInvariant(Func<OperationalTemplate> parse)
    {
        OperationalTemplate template;
        try
        {
            template = parse();
        }
        catch (Exception e)
        {
            var refused = Refused(e);
            return (refused, refused);
        }

        var head = new List<string> { "outcome: accepted" };
        var path = new HashSet<object>(ReferenceEqualityComparer.Instance);
        Walk(head, path, "issues", template.Issues, 0, null);
        Walk(head, path, "default-values", template.DefaultValues, 0, null);

        var model = new List<string>();
        Walk(model, path, "model", template, 0, SectionProperties);
        var full = Join([.. head, .. model]);
        if (model.Count <= InlineModelLineLimit)
        {
            return (full, full);
        }

        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Join(model))));
        return (Join([.. head, $"model: sha256 {hash} ({model.Count} lines)"]), full);
    }

    /// <summary>Quotes <paramref name="value"/> as one line of ASCII, escaping as C# would.</summary>
    public static string Quote(string value)
    {
        var builder = new StringBuilder(value.Length + 2).Append('"');
        foreach (var c in value)
        {
            _ = c switch
            {
                '\\' => builder.Append(@"\\"),
                '"' => builder.Append("\\\""),
                '\r' => builder.Append(@"\r"),
                '\n' => builder.Append(@"\n"),
                '\t' => builder.Append(@"\t"),
                < ' ' or > '~' => builder.Append(CultureInfo.InvariantCulture, $"\\u{(int)c:X4}"),
                _ => builder.Append(c),
            };
        }

        return builder.Append('"').ToString();
    }

    private static string Refused(Exception exception)
    {
        var lines = new List<string> { "outcome: refused" };
        var label = "exception";
        for (var (e, depth) = (exception, 0); e is not null; (e, depth) = (e.InnerException, depth + 1))
        {
            var indent = new string(' ', 2 * depth);
            lines.Add($"{indent}{label}: {e.GetType().FullName}");
            switch (e)
            {
                case OperationalTemplateParseException parse:
                    lines.Add($"{indent}  Reason: {Quote(parse.Reason)}");
                    lines.Add($"{indent}  LineNumber: {parse.LineNumber.ToString(CultureInfo.InvariantCulture)}");
                    lines.Add($"{indent}  LinePosition: {parse.LinePosition.ToString(CultureInfo.InvariantCulture)}");
                    break;
                case XmlException xml:
                    lines.Add($"{indent}  LineNumber: {xml.LineNumber.ToString(CultureInfo.InvariantCulture)}");
                    lines.Add($"{indent}  LinePosition: {xml.LinePosition.ToString(CultureInfo.InvariantCulture)}");
                    break;
            }

            lines.Add($"{indent}  Message: {Quote(e.Message)}");
            label = "inner";
        }

        return Join(lines);
    }

    // A reflection walk over public instance properties in ordinal name order; lists in enumeration order, dictionaries in
    // ordinal key order. Only the objects on the current path are tracked, so a shared object is dumped at each use and a
    // cycle is cut.
    private static void Walk(List<string> lines, HashSet<object> path, string label, object? value, int depth, HashSet<string>? excluded)
    {
        var indent = new string(' ', 2 * depth);
        if (Scalar(value) is { } scalar)
        {
            lines.Add($"{indent}{label}: {scalar}");
            return;
        }

        var type = value!.GetType();
        var tracked = !type.IsValueType;
        if (tracked && !path.Add(value))
        {
            lines.Add($"{indent}{label}: cycle to {TypeName(type)}");
            return;
        }

        if (value is IEnumerable items)
        {
            var elements = items.Cast<object?>().ToList();
            if (IsDictionary(type))
            {
                // A dictionary's enumeration order is an implementation detail (a frozen dictionary has its own), so entries
                // are dumped by key; lists keep their order.
                elements = [.. elements.OrderBy(entry => KeyText(entry!), StringComparer.Ordinal)];
            }

            lines.Add($"{indent}{label}: [{elements.Count.ToString(CultureInfo.InvariantCulture)}]");
            for (var i = 0; i < elements.Count; i++)
            {
                Walk(lines, path, $"[{i.ToString(CultureInfo.InvariantCulture)}]", elements[i], depth + 1, null);
            }
        }
        else
        {
            lines.Add($"{indent}{label}: {TypeName(type)}");
            var properties = type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(p => p.GetIndexParameters().Length == 0 && excluded?.Contains(p.Name) != true)
                .OrderBy(p => p.Name, StringComparer.Ordinal);
            foreach (var property in properties)
            {
                Walk(lines, path, property.Name, property.GetValue(value), depth + 1, null);
            }
        }

        if (tracked)
        {
            path.Remove(value);
        }
    }

    private static bool IsDictionary(Type type) =>
        type.GetInterfaces().Any(i => i.IsGenericType &&
            (i.GetGenericTypeDefinition() == typeof(IReadOnlyDictionary<,>) || i.GetGenericTypeDefinition() == typeof(IDictionary<,>)));

    // The key of a KeyValuePair entry: its string itself, or its scalar rendering.
    private static string KeyText(object entry)
    {
        var key = entry.GetType().GetProperty(nameof(KeyValuePair<int, int>.Key))!.GetValue(entry);
        return key as string ?? Scalar(key) ?? throw new InvalidOperationException($"Unsupported dictionary key type {key!.GetType()}.");
    }

    private static string? Scalar(object? value) => value switch
    {
        null => "null",
        string s => Quote(s),
        char c => Quote(c.ToString()),
        bool b => b ? "true" : "false",
        Enum e => $"{e.GetType().Name}.{e}",
        double d => d.ToString("R", CultureInfo.InvariantCulture),
        float f => f.ToString("R", CultureInfo.InvariantCulture),
        IFormattable formattable when value.GetType().IsPrimitive || value is decimal => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => null,
    };

    private static string TypeName(Type type) =>
        type.IsGenericType
            ? $"{type.Name[..type.Name.IndexOf('`', StringComparison.Ordinal)]}<{string.Join(", ", type.GetGenericArguments().Select(TypeName))}>"
            : type.Name;

    private static string Join(IEnumerable<string> lines) => string.Join('\n', lines) + "\n";
}
