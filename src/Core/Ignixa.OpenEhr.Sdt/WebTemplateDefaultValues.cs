// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Frozen;
using System.Globalization;
using System.Text;
using System.Xml;
using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Sdt;

/// <summary>
/// Maps template-level default values (<see cref="OperationalTemplate.DefaultValues"/>) of simple data value types onto
/// the inputs of the node they apply to (design C.3). A default that cannot be mapped, or only in part, is reported as
/// <c>unrepresented-constraint</c> at its path (<see cref="Preset"/>).
/// </summary>
internal static class WebTemplateDefaultValues
{
    /// <summary>The deepest element nesting read from a default value, counting <c>default_value</c> itself as 1 (the parser's limit).</summary>
    public const int MaxXmlDepth = 64;

    /// <summary>The longest default value read, in UTF-16 code units; a scalar default is far smaller.</summary>
    private const int MaxXmlCharacters = 1024 * 1024;

    /// <summary>The leaf elements read per RM type, by path below <c>default_value</c>, and the input each one presets.</summary>
    private static readonly FrozenDictionary<string, (string Leaf, string? Suffix, WebTemplateScalarKind Kind)[]> Fields =
        new Dictionary<string, (string, string?, WebTemplateScalarKind)[]>(StringComparer.Ordinal)
        {
            ["DV_TEXT"] = [("value", null, WebTemplateScalarKind.Text)],
            ["DV_CODED_TEXT"] = [("defining_code/code_string", "code", WebTemplateScalarKind.Text)],
            ["DV_ORDINAL"] = [("symbol/defining_code/code_string", null, WebTemplateScalarKind.Text)],
            ["DV_QUANTITY"] = [("magnitude", "magnitude", WebTemplateScalarKind.RealNumber), ("units", "unit", WebTemplateScalarKind.Text)],
            ["DV_COUNT"] = [("magnitude", null, WebTemplateScalarKind.WholeNumber)],
            ["DV_BOOLEAN"] = [("value", null, WebTemplateScalarKind.Boolean)],
            ["DV_PROPORTION"] = [("numerator", "numerator", WebTemplateScalarKind.RealNumber), ("denominator", "denominator", WebTemplateScalarKind.RealNumber)],
            ["DV_DATE"] = [("value", null, WebTemplateScalarKind.Text)],
            ["DV_TIME"] = [("value", null, WebTemplateScalarKind.Text)],
            ["DV_DATE_TIME"] = [("value", null, WebTemplateScalarKind.Text)],
        }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>The longest leaf path a field reads (<c>symbol/defining_code/code_string</c>); a longer path is never built.</summary>
    private static readonly int MaxLeafPathLength = Fields.Values.SelectMany(fields => fields).Max(field => field.Leaf.Length);

    /// <summary>
    /// Returns the canonical aqlPath of the value <paramref name="value"/> presets: its differential path without the
    /// leading root archetype predicate (<c>[openEHR-EHR-COMPOSITION.encounter.v1]</c>), then <c>/</c> and the RM attribute;
    /// or <see langword="null"/>, without building it, when it is longer than any node's aqlPath may be
    /// (<see cref="WebTemplatePaths.Key"/>), so it presets no node.
    /// </summary>
    public static string? CanonicalPath(TemplateDefaultValue value) => WebTemplatePaths.Key(Relative(value), value.RmAttributeName);

    /// <summary>Returns the canonical path of <paramref name="value"/> as an issue locates it (<see cref="WebTemplatePaths.Location"/>).</summary>
    public static string CanonicalLocation(TemplateDefaultValue value) => WebTemplatePaths.Location(Relative(value), value.RmAttributeName);

    /// <summary>
    /// Returns <paramref name="inputs"/> with the parts of a default they can carry preset, and reports
    /// <c>unrepresented-constraint</c> at <paramref name="path"/> when the default could not be mapped
    /// (<paramref name="mapping"/> is <see langword="null"/>) or applied (the inputs are returned unchanged) or holds
    /// fields the inputs do not carry (what maps is still applied).
    /// </summary>
    /// <param name="inputs">The inputs of the node whose path the default's <see cref="CanonicalPath"/> matched.</param>
    /// <param name="mapping">The default's <see cref="Map"/> for the node's RM type.</param>
    /// <param name="context">The generation context.</param>
    /// <param name="path">The node's path, which is the default's path.</param>
    public static IReadOnlyList<WebTemplateInput> Preset(
        IReadOnlyList<WebTemplateInput> inputs, WebTemplateDefaultMapping? mapping, WebTemplateGenerationContext context, string path)
    {
        var preset = mapping is null ? null : Apply(inputs, mapping.Defaults, context, path);
        if (preset is null || mapping!.Incomplete)
        {
            context.Warn(path, WebTemplateIssueCodes.UnrepresentedConstraint, WebTemplateIssueCodes.UnrepresentedConstraintMessage);
        }

        return preset ?? inputs;
    }

    /// <summary>
    /// Returns the per-input defaults of <paramref name="value"/> for a node of <paramref name="targetRmType"/>, or
    /// <see langword="null"/> when it cannot be mapped: another or an unsupported RM type, malformed or oversized XML, a
    /// repeated or unparsable field, or none of the supported fields. Any other leaf element of the default makes the
    /// mapping <see cref="WebTemplateDefaultMapping.Incomplete"/>: that includes a coded value's text and terminology and an
    /// ordinal's value, which the inputs do not carry (only the code is preset; the template's text for it may differ
    /// from the list's label, so it is not taken as represented).
    /// </summary>
    /// <remarks>
    /// Parsing costs one work unit per KiB of XML, plus one, charged before the parser starts; the read is linear in the
    /// XML, since no leaf path longer than <see cref="MaxLeafPathLength"/> is built. <see cref="WebTemplateDefaultPresets"/>
    /// maps each default once per generation, however many nodes (one per name of a node) its canonical path matches.
    /// </remarks>
    /// <param name="value">The template default.</param>
    /// <param name="targetRmType">The RM type of the node whose path the default's canonical path matched.</param>
    /// <param name="context">The generation context.</param>
    /// <param name="path">The node's path, where the parsing charge is refused.</param>
    public static WebTemplateDefaultMapping? Map(TemplateDefaultValue value, string targetRmType, WebTemplateGenerationContext context, string path)
    {
        if (value.RmTypeName != targetRmType || !Fields.TryGetValue(targetRmType, out var fields))
        {
            return null;
        }

        context.ChargeWork((value.Xml.Length / 1024) + 1, path);
        if (ReadLeaves(value.Xml) is not var (leaves, unkeyed))
        {
            return null;
        }

        var defaults = new List<WebTemplateInputDefault>(fields.Length);
        foreach (var (leaf, suffix, kind) in fields)
        {
            if (!leaves.TryGetValue(leaf, out var text))
            {
                continue;
            }

            if (text is null || Parse(text, kind, temporal: targetRmType is "DV_DATE" or "DV_TIME" or "DV_DATE_TIME") is not { } scalar)
            {
                return null;
            }

            defaults.Add(new WebTemplateInputDefault(suffix, scalar));
        }

        // Each mapped field is one distinct leaf, so any further leaf is a field no input carries.
        return defaults.Count == 0 ? null : new WebTemplateDefaultMapping(defaults, unkeyed || leaves.Count > defaults.Count);
    }

    /// <summary>
    /// Returns <paramref name="inputs"/> with each default set on the input of its suffix (one work unit each, text
    /// defaults charged as text), or <see langword="null"/> when an input is missing or of another kind.
    /// </summary>
    public static IReadOnlyList<WebTemplateInput>? Apply(
        IReadOnlyList<WebTemplateInput> inputs, IReadOnlyList<WebTemplateInputDefault> defaults, WebTemplateGenerationContext context, string path)
    {
        var result = inputs.ToArray();
        foreach (var preset in defaults)
        {
            context.ChargeWork(1, path);
            var index = Array.FindIndex(result, input => input.Suffix == preset.Suffix);
            if (index < 0 || !Accepts(result[index].Type, preset.Value.Kind))
            {
                return null;
            }

            if (preset.Value.Kind == WebTemplateScalarKind.Text)
            {
                context.ChargeText(preset.Value.TextValue, path);
            }

            result[index] = result[index].With(defaultValue: preset.Value);
        }

        return result;
    }

    /// <summary>The differential path of <paramref name="value"/> without its leading root archetype predicate and trailing <c>/</c>, not copied.</summary>
    private static ReadOnlySpan<char> Relative(TemplateDefaultValue value)
    {
        var path = value.DifferentialPath.AsSpan();
        if (path.StartsWith('[') && path.IndexOf(']') is var close and >= 0)
        {
            path = path[(close + 1)..];
        }

        return path.TrimEnd('/');
    }

    private static bool Accepts(WebTemplateInputType type, WebTemplateScalarKind kind) => kind switch
    {
        WebTemplateScalarKind.WholeNumber => type == WebTemplateInputType.WholeNumber,
        WebTemplateScalarKind.RealNumber => type == WebTemplateInputType.RealNumber,
        WebTemplateScalarKind.Boolean => type == WebTemplateInputType.Boolean,
        _ => type is WebTemplateInputType.Text or WebTemplateInputType.CodedText
            or WebTemplateInputType.Date or WebTemplateInputType.Time or WebTemplateInputType.DateTime,
    };

    /// <summary>
    /// Parses a leaf's text as <paramref name="kind"/>. Numbers, booleans and <paramref name="temporal"/> values are
    /// trimmed (an empty temporal value is unparsable); other text is kept as written.
    /// </summary>
    private static WebTemplateScalar? Parse(string text, WebTemplateScalarKind kind, bool temporal)
    {
        var trimmed = text.Trim();
        return kind switch
        {
            WebTemplateScalarKind.RealNumber =>
                double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out var real) && double.IsFinite(real)
                    ? WebTemplateScalar.FromDecimal(real)
                    : null,
            WebTemplateScalarKind.WholeNumber =>
                long.TryParse(trimmed, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var whole) ? WebTemplateScalar.FromInteger(whole) : null,
            WebTemplateScalarKind.Boolean => trimmed switch
            {
                "true" or "1" => WebTemplateScalar.FromBoolean(true),
                "false" or "0" => WebTemplateScalar.FromBoolean(false),
                _ => null,
            },
            _ when temporal => trimmed.Length == 0 ? null : WebTemplateScalar.FromText(trimmed),
            _ => WebTemplateScalar.FromText(text),
        };
    }

    /// <summary>
    /// Reads the text of every leaf element below the root, keyed by its path of local names (<c>defining_code/code_string</c>);
    /// a path that occurs twice maps to <see langword="null"/>. A leaf whose path is longer than <see cref="MaxLeafPathLength"/>
    /// cannot be a field, so its path is never built: it only sets <c>Unkeyed</c>. That keeps the read linear in the XML
    /// however long its element names are or however many leaves share a long path. Returns <see langword="null"/> for
    /// malformed, oversized, too deeply nested XML or a document type declaration; no external resource is ever resolved.
    /// </summary>
    private static (Dictionary<string, string?> Keyed, bool Unkeyed)? ReadLeaves(string xml)
    {
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = MaxXmlCharacters,
            IgnoreComments = true,
            IgnoreProcessingInstructions = true,
        };
        var leaves = new Dictionary<string, string?>(StringComparer.Ordinal);
        var unkeyed = false;

        // The path of the open elements below the root, as far as it stays within MaxLeafPathLength.
        var path = new StringBuilder(MaxLeafPathLength);
        var open = new List<OpenElement>();
        try
        {
            using var reader = XmlReader.Create(new StringReader(xml), settings);
            while (reader.Read())
            {
                switch (reader.NodeType)
                {
                    case XmlNodeType.Element when reader.Depth >= MaxXmlDepth:
                        return null;
                    case XmlNodeType.Element:
                        open.Add(Open(open, path, reader.LocalName));
                        if (reader.IsEmptyElement)
                        {
                            unkeyed |= !Close(open, path, leaves);
                        }

                        break;
                    case XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.SignificantWhitespace or XmlNodeType.Whitespace:
                        // Outside the root only whitespace is well-formed; it belongs to no element.
                        if (open.Count > 0)
                        {
                            open[^1].Text.Append(reader.Value);
                        }

                        break;
                    case XmlNodeType.EndElement:
                        unkeyed |= !Close(open, path, leaves);
                        break;
                }
            }
        }
        catch (XmlException)
        {
            return null;
        }

        return (leaves, unkeyed);
    }

    /// <summary>Returns the element <paramref name="localName"/> opened below <paramref name="open"/>, appending it to <paramref name="path"/> when the path stays keyable.</summary>
    private static OpenElement Open(List<OpenElement> open, StringBuilder path, string localName)
    {
        if (open.Count == 0)
        {
            return new OpenElement(0, keyed: true);
        }

        open[^1].HasChildren = true;
        var start = path.Length;
        var separator = start == 0 ? 0 : 1;
        if (!open[^1].Keyed || start + separator + localName.Length > MaxLeafPathLength)
        {
            return new OpenElement(start, keyed: false);
        }

        if (separator == 1)
        {
            path.Append('/');
        }

        path.Append(localName);
        return new OpenElement(start, keyed: true);
    }

    /// <summary>Closes the innermost open element, recording it when it is a leaf below the root; returns <see langword="false"/> for a leaf whose path is not keyable.</summary>
    private static bool Close(List<OpenElement> open, StringBuilder path, Dictionary<string, string?> leaves)
    {
        var element = open[^1];
        open.RemoveAt(open.Count - 1);
        var isLeaf = !element.HasChildren && open.Count > 0;
        if (isLeaf && element.Keyed)
        {
            var key = path.ToString();
            leaves[key] = leaves.ContainsKey(key) ? null : element.Text.ToString();
        }

        path.Length = element.PathStart;
        return !isLeaf || element.Keyed;
    }

    /// <summary>An element being read: where its name starts in the path, whether the path includes it, its text so far and whether it has children.</summary>
    private sealed class OpenElement(int pathStart, bool keyed)
    {
        public int PathStart { get; } = pathStart;

        public bool Keyed { get; } = keyed;

        public StringBuilder Text { get; } = new();

        public bool HasChildren { get; set; }
    }
}
