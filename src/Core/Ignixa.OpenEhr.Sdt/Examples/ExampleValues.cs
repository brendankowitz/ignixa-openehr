// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.RegularExpressions;
using Ignixa.OpenEhr.Sdt.Formats.Fields;
using Ignixa.OpenEhr.Sdt.Formats.Values;
using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Sdt.Examples;

/// <summary>
/// Chooses the fields of one example value from its web template node and the source constraint of its value branch:
/// the template's legal default where it has one, else its first admissible listed value, else the value nearest to zero
/// in its range, else fixed synthetic text where the constraint allows it. Every choice is charged before it is built.
/// A value with no admissible choice is refused (<see cref="ExampleIssueCodes"/>, <c>unresolved-term</c>); nothing is
/// guessed. Call-local.
/// </summary>
internal sealed class ExampleValues(SdtLedger ledger, ExampleTerms terms, DateTime now)
{
    /// <summary>The synthetic text of a free text value.</summary>
    public const string SyntheticText = "Example text";

    /// <summary>The synthetic name of the composer.</summary>
    public const string SyntheticComposer = "Example composer";

    /// <summary>The synthetic name of any other party the template requires (a provider, a performer).</summary>
    public const string SyntheticParty = "Example party";

    private const string SyntheticIdentifier = "example-identifier";
    private const string SyntheticUri = "https://example.org/example";
    private const string SyntheticEhrUri = "ehr://example/example";
    private const string SyntheticMediaType = "text/plain";
    private const string SyntheticFormalism = "text/plain";
    private const string OtherSuffix = "other";

    private static readonly string[] ProportionKinds = ["ratio", "unitary", "percent", "fraction", "integer_fraction"];

    // The whole-string matcher of each text pattern met so far, or null for a pattern the validator rejects (see Admits).
    private readonly Dictionary<string, Regex?> _patterns = new(StringComparer.Ordinal);

    /// <summary>Gets how many pattern compilations have started (the pattern alone, then wrapped); a test seam.</summary>
    internal int PatternCompilations { get; private set; }

    /// <summary>Gets how many pattern matches have started; a test seam.</summary>
    internal int PatternMatches { get; private set; }

    /// <summary>Returns the fields of <paramref name="node"/>'s value; <paramref name="group"/> names the openEHR rows a coded value may come from.</summary>
    public IReadOnlyList<ExampleLeaf> Choose(WebTemplateNode node, string? group)
    {
        // Dispatching on the RM type hashes its whole name, which the template supplies: charged by its length too.
        ledger.ChargeWork(1 + node.Inputs.Count + SdtLedger.ScanUnits(node.RmType.Length));
        return node.RmType switch
        {
            "DV_TEXT" or "STRING" => [Bare(Text(node, null))],
            "DV_CODED_TEXT" => CodedText(node, group),
            "CODE_PHRASE" => CodePhrase(node),
            "DV_QUANTITY" => Quantity(node),
            "DV_COUNT" => [Bare(SdtValueToken.Integral(Count(node)))],
            "DV_ORDINAL" => Ordinal(node),
            "DV_BOOLEAN" or "BOOLEAN" => [Bare(SdtValueToken.Bool(Boolean(node)))],
            "DV_DATE" or "DV_TIME" or "DV_DATE_TIME" => [Bare(String(ExampleTemporals.Point(node.RmType, Primitive(node) as CTemporal, TextDefault(node), now, ledger)))],
            "DV_DURATION" => [Bare(String(ExampleTemporals.Duration(Primitive(node) as CDuration, ledger)))],
            "DV_PROPORTION" => Proportion(node),
            "DV_IDENTIFIER" => [new ExampleLeaf(null, "id", String(Text(node, "id", SyntheticIdentifier)))],
            "DV_URI" => [Bare(String(SyntheticUri))],
            "DV_EHR_URI" => [Bare(String(SyntheticEhrUri))],
            "DV_PARSABLE" => [Bare(String(SyntheticText)), new ExampleLeaf(null, "formalism", String(SyntheticFormalism))],
            "DV_MULTIMEDIA" => [Bare(String(SyntheticUri)), new ExampleLeaf(null, "mediatype", String(SyntheticMediaType)), new ExampleLeaf(null, "size", SdtValueToken.Integral(0))],
            "PARTY_SELF" => [new ExampleLeaf(null, "_type", String("PARTY_SELF"))],
            "PARTY_PROXY" or "PARTY_IDENTIFIED" or "PARTY_RELATED" => [new ExampleLeaf(null, "name", String(SyntheticParty))],
            _ when node.RmType.StartsWith("DV_INTERVAL", StringComparison.Ordinal) => Interval(node),
            _ => throw ExampleIssueCodes.Refuse(ExampleIssueCodes.UnsupportedBranch),
        };
    }

    /// <summary>The constraint of the node's first value branch (or its own object), after internal references are resolved.</summary>
    private static CObject? Constraint(WebTemplateNode node) =>
        node.ValueBranches.Count > 0 ? node.ValueBranches[0].Effective : node.Route.Count > 0 ? node.Route[^1].Effective : null;

    /// <summary>The primitive constraint of a data value's <c>value</c> attribute, or of a primitive node itself.</summary>
    private CPrimitive? Primitive(WebTemplateNode node) => Primitive(Constraint(node));

    /// <summary>
    /// The primitive constraint of <paramref name="constraint"/>'s <c>value</c> attribute, or of a primitive object itself.
    /// The template may list any number of attributes before <c>value</c>, and objects within it, and a value is chosen
    /// once per occurrence, so each attribute and object visited is charged one unit before it is read.
    /// </summary>
    private CPrimitive? Primitive(CObject? constraint)
    {
        if (constraint is CPrimitiveObject primitive)
        {
            return primitive.Item;
        }

        foreach (CAttribute attribute in constraint?.Children ?? [])
        {
            ledger.ChargeWork(1);
            if (attribute.RmAttributeName != "value")
            {
                continue;
            }

            foreach (CObject child in attribute.Children)
            {
                ledger.ChargeWork(1);
                if (child is CPrimitiveObject item)
                {
                    return item.Item;
                }
            }

            return null;
        }

        return null;
    }

    private static ExampleLeaf Bare(SdtValueToken value) => new(null, null, value);

    /// <summary>The text default of a node's own input: a template-level default where the template sets one, else its constraint's assumed value.</summary>
    private static string? TextDefault(WebTemplateNode node) =>
        Input(node, null)?.DefaultValue is { Kind: WebTemplateScalarKind.Text } preset ? preset.TextValue : null;

    private static WebTemplateInput? Input(WebTemplateNode node, string? suffix) => node.Inputs.FirstOrDefault(input => input.Suffix == suffix);

    private SdtValueToken String(string text)
    {
        ledger.ChargeText(text.Length);
        return SdtValueToken.String(text);
    }

    private SdtValueToken Text(WebTemplateNode node, string? suffix) => String(Text(node, suffix, SyntheticText));

    /// <summary>The text a node's text input admits (see <see cref="SelectText{T}"/>); <paramref name="synthetic"/> when it has no input.</summary>
    private string Text(WebTemplateNode node, string? suffix, string synthetic) =>
        Input(node, suffix) is { } input
            ? SelectText(input.DefaultValue is { Kind: WebTemplateScalarKind.Text } preset ? preset.TextValue : null, input.List, item => item.Value, input.ListOpen, Pattern(node, input), synthetic)
            : synthetic;

    /// <summary>
    /// The pattern of a text input: its validation's, else, for the node's own value, an explicit empty pattern of its
    /// source <c>C_STRING</c>. The web template writes no empty pattern (a validation keeps none), but the template
    /// validator keeps it and admits only the empty text against it, so the example must too.
    /// </summary>
    private string? Pattern(WebTemplateNode node, WebTemplateInput input) =>
        input.Validation?.Pattern ?? (input.Suffix is null && Primitive(node) is CString { Pattern: "" } ? string.Empty : null);

    /// <summary>
    /// The one text selector of ordinary text and of a merged coded text's <c>|other</c>: <paramref name="preset"/> when it
    /// is legal (the list is empty or open, or lists it, and the pattern admits it), else the first listed value the
    /// pattern admits, else <paramref name="synthetic"/> where neither a closed list nor the pattern forbids it; otherwise
    /// <c>unsatisfiable-constraint</c>. Each listed value is charged before it is compared, and the comparison by the
    /// characters it reads (<see cref="ExampleMatch"/>).
    /// </summary>
    private string SelectText<T>(string? preset, IReadOnlyList<T> list, Func<T, string> valueOf, bool open, string? pattern, string synthetic)
    {
        bool closed = list.Count > 0 && !open;
        if (preset is not null && (!closed || Listed(list, valueOf, preset)) && Matches(pattern, preset))
        {
            return preset;
        }

        foreach (T item in list)
        {
            ledger.ChargeWork(1);
            string value = valueOf(item);
            if (Matches(pattern, value))
            {
                return value;
            }
        }

        return !closed && Matches(pattern, synthetic) ? synthetic : throw ExampleIssueCodes.Refuse(ExampleIssueCodes.UnsatisfiableConstraint);
    }

    /// <summary>
    /// Whether the template's whole-string pattern admits <paramref name="text"/>, decided exactly as the template
    /// validator decides it (<c>ConstraintValue.TryCompilePattern</c>, private to the Templates package, so mirrored here):
    /// the pattern must compile on its own and then wrapped as a whole-string non-backtracking match. A pattern that
    /// compiles only inside the wrapper (<c>a)(b</c>) admits no text, since the validator rejects every text against it.
    /// Both compilations and the match are charged at every call, before they run; the compiled matcher (or the pattern's
    /// rejection) is kept per pattern for the rest of the generation, so a pattern is compiled once however many texts it
    /// is matched against. Templates keeps its own prepared matcher per <see cref="CString"/>, but a web template input
    /// carries only the pattern's text, not the constraint it came from.
    /// </summary>
    private bool Admits(string pattern, string text)
    {
        ledger.ChargeWork(1 + (2 * SdtLedger.ScanUnits(pattern.Length)) + SdtLedger.ScanUnits(text.Length));

        // Compiling (twice) and matching are opaque and their cost follows the pattern's structure, not only its charged
        // length: each is polled immediately before it starts (a poll cannot interrupt them), so an operation that expires
        // during one never starts the next, whether the pattern is compiled now or its matcher is cached; and as soon as
        // the last returns. A matcher is cached only once both compilations have completed.
        if (!_patterns.TryGetValue(pattern, out Regex? matcher))
        {
            matcher = Compile(pattern);
            _patterns.Add(pattern, matcher);
        }

        ledger.Poll();
        bool admits = matcher is not null && Match(matcher, text);
        ledger.Poll();
        return admits;
    }

    /// <summary>
    /// The whole-string matcher of <paramref name="pattern"/>, or <see langword="null"/> when the validator rejects its
    /// syntax. Each compilation is polled immediately before it starts.
    /// </summary>
    private Regex? Compile(string pattern)
    {
        ledger.Poll();
        if (!TryCompile(pattern, RegexOptions.CultureInvariant, out _))
        {
            return null;
        }

        ledger.Poll();
        return TryCompile(@"\A(?:" + pattern + @")\z", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking, out Regex? wrapped) ? wrapped : null;
    }

    private bool TryCompile(string pattern, RegexOptions options, [NotNullWhen(true)] out Regex? compiled)
    {
        PatternCompilations++;
        try
        {
            compiled = new Regex(pattern, options, Regex.InfiniteMatchTimeout);
            return true;
        }
        catch (ArgumentException)
        {
            compiled = null;
            return false;
        }
        catch (NotSupportedException)
        {
            compiled = null;
            return false;
        }
    }

    private bool Match(Regex matcher, string text)
    {
        PatternMatches++;
        return matcher.IsMatch(text);
    }

    /// <summary>A coded text from its list or group; a merged coded and text node falls back to free text (<c>|other</c>).</summary>
    private IReadOnlyList<ExampleLeaf> CodedText(WebTemplateNode node, string? group)
    {
        bool merged = Input(node, OtherSuffix) is not null;
        ExampleCoded coded;
        try
        {
            coded = terms.Choose(node, group);
        }
        catch (SdtRefusalException refusal) when (merged && refusal.Issue.Kind != SdtIssueKind.Limit)
        {
            return [new ExampleLeaf(null, OtherSuffix, String(OtherText(node)))];
        }

        return
        [
            new ExampleLeaf(null, "code", SdtValueToken.String(coded.Code)),
            new ExampleLeaf(null, "value", SdtValueToken.String(coded.Display)),
            new ExampleLeaf(null, "terminology", SdtValueToken.String(coded.Terminology)),
        ];
    }

    /// <summary>
    /// The free text of a merged coded text (<c>|other</c>), which its <c>other</c> input does not constrain, so the text
    /// branch's own constraint decides, through the same selector as ordinary text (<see cref="SelectText{T}"/>).
    /// </summary>
    private string OtherText(WebTemplateNode node) =>
        Primitive(node.ValueBranches.FirstOrDefault(branch => branch.RmType == "DV_TEXT")?.Effective) is CString text
            ? SelectText(text.AssumedValue, text.List, item => item, text.ListOpen is true, text.Pattern, SyntheticText)
            : SyntheticText;

    /// <summary>Whether <paramref name="list"/> holds <paramref name="value"/>: each entry charged before it is visited, and its comparison by the characters it reads (<see cref="ExampleMatch"/>).</summary>
    private bool Listed<T>(IReadOnlyList<T> list, Func<T, string> valueOf, string value)
    {
        foreach (T item in list)
        {
            ledger.ChargeWork(1);
            if (ExampleMatch.Equal(ledger, valueOf(item), value))
            {
                return true;
            }
        }

        return false;
    }

    private bool Matches(string? pattern, string value) => pattern is null || Admits(pattern, value);

    /// <summary>A code phrase from its listed codes; an unlisted code phrase has no evidence.</summary>
    private IReadOnlyList<ExampleLeaf> CodePhrase(WebTemplateNode node)
    {
        WebTemplateInput input = node.Inputs.FirstOrDefault(candidate => candidate.Suffix == "code" && candidate.List.Count > 0)
            ?? throw ExampleIssueCodes.Refuse(ExampleIssueCodes.MissingEvidence);
        string code = input.DefaultValue is { Kind: WebTemplateScalarKind.Text } preset && ExampleTerms.Listed(ledger, input, preset.TextValue) is not null
            ? preset.TextValue
            : input.List[0].Value;
        string terminology = input.Terminology ?? SdtTerms.Local;
        return [new ExampleLeaf(null, "code", String(code)), new ExampleLeaf(null, "terminology", String(terminology))];
    }

    /// <summary>
    /// The template's assumed quantity when it is legal for a row (its units, a magnitude in the row's range, and a
    /// precision the row admits on whose grid the magnitude lies), else the first unit row with a representable value:
    /// the magnitude and precision solved together (<see cref="ExampleNumbers.Nearest(ExampleBounds, Interval{int}?)"/>),
    /// with the row's units and units system. A precision is written only where the row constrains it or the default has one.
    /// </summary>
    private IReadOnlyList<ExampleLeaf> Quantity(WebTemplateNode node)
    {
        if (Constraint(node) is not CDvQuantity { List.Count: > 0 } quantity)
        {
            throw ExampleIssueCodes.Refuse(Constraint(node) is CDvQuantity { Property: not null } ? ExampleIssueCodes.UnsatisfiableConstraint : ExampleIssueCodes.MissingEvidence);
        }

        if (quantity.AssumedValue is { } assumed)
        {
            foreach (CQuantityItem row in quantity.List)
            {
                ledger.ChargeWork(1 + ExampleNumbers.PrecisionCandidates);
                if (Assumed(assumed, row) is { } legal)
                {
                    return QuantityLeaves(row, legal.Magnitude, legal.Places);
                }
            }
        }

        foreach (CQuantityItem row in quantity.List)
        {
            ledger.ChargeWork(1 + ExampleNumbers.PrecisionCandidates);
            if (ExampleBounds.Of(row.Magnitude) is { } bounds && ExampleNumbers.Nearest(bounds, row.Precision) is { } chosen)
            {
                return QuantityLeaves(row, chosen.Value, chosen.Places);
            }
        }

        throw ExampleIssueCodes.Refuse(ExampleIssueCodes.UnsatisfiableConstraint);
    }

    /// <summary>
    /// The assumed quantity's magnitude and written precision when it is legal for <paramref name="row"/>, else
    /// <see langword="null"/>; the units are compared by the characters they read (<see cref="ExampleMatch"/>).
    /// </summary>
    private (double Magnitude, int? Places)? Assumed(QuantityValue assumed, CQuantityItem row)
    {
        if (!ExampleMatch.Equal(ledger, assumed.Units, row.Units) || ExampleBounds.Exact(assumed.Magnitude) is not { } magnitude
            || ExampleBounds.Of(row.Magnitude) is not { } bounds || !bounds.Contains(magnitude))
        {
            return null;
        }

        int? places = ExampleNumbers.PrecisionOf(magnitude, assumed.Precision, row.Precision);
        return places is null && (assumed.Precision is not null || row.Precision is not null) ? null : (assumed.Magnitude, places);
    }

    private List<ExampleLeaf> QuantityLeaves(CQuantityItem row, double magnitude, int? places)
    {
        List<ExampleLeaf> leaves =
        [
            new ExampleLeaf(null, "magnitude", SdtValueToken.Number(magnitude)),
            new ExampleLeaf(null, "unit", String(row.Units)),
        ];
        if (places is { } written)
        {
            leaves.Add(new ExampleLeaf(null, "precision", SdtValueToken.Integral(written)));
        }

        if (row.UnitsSystem is { } system)
        {
            leaves.Add(new ExampleLeaf(null, "units_system", String(system)));
        }

        return leaves;
    }

    /// <summary>
    /// A count's default when its constraint admits it, else its first listed value within its range (in list order, each
    /// entry charged before it is read), else, when it lists none, the whole number nearest to zero in its range. A list
    /// none of whose values is in range refuses <c>unsatisfiable-constraint</c>, as the template validator admits none.
    /// </summary>
    private long Count(WebTemplateNode node)
    {
        WebTemplateInput? input = Input(node, null);
        if (input?.DefaultValue is { Kind: WebTemplateScalarKind.WholeNumber } preset && AdmitsCount(input, preset.IntegerValue))
        {
            return preset.IntegerValue;
        }

        ExampleBounds? bounds = ExampleBounds.Of(input?.Validation?.Range);
        if (input is { List.Count: > 0 })
        {
            foreach (WebTemplateInputValue item in input.List)
            {
                ledger.ChargeWork(1);
                if (bounds is not null && long.TryParse(item.Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long listed) && bounds.Contains(listed))
                {
                    return listed;
                }
            }

            throw ExampleIssueCodes.Refuse(ExampleIssueCodes.UnsatisfiableConstraint);
        }

        return bounds is not null && ExampleNumbers.NearestWhole(bounds) is { } nearest
            ? nearest
            : throw ExampleIssueCodes.Refuse(ExampleIssueCodes.UnsatisfiableConstraint);
    }

    /// <summary>
    /// Whether a count's input admits <paramref name="whole"/> as the template validator reads its <c>C_INTEGER</c>: listed,
    /// when it lists any, and within its range. The listed values are the web template's own integers, each charged before
    /// it is read.
    /// </summary>
    private bool AdmitsCount(WebTemplateInput input, long whole)
    {
        bool listed = input.List.Count == 0;
        foreach (WebTemplateInputValue item in input.List)
        {
            ledger.ChargeWork(1);
            if (long.TryParse(item.Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long value) && value == whole)
            {
                listed = true;
                break;
            }
        }

        return listed && ExampleBounds.Of(input.Validation?.Range) is { } bounds && bounds.Contains(whole);
    }

    /// <summary>An ordinal's default row, else its first row: its code, label and ordinal together, the code charged as its label is.</summary>
    private IReadOnlyList<ExampleLeaf> Ordinal(WebTemplateNode node)
    {
        (WebTemplateInputValue item, string display) = terms.Ordinal(node);
        return
        [
            new ExampleLeaf(null, "code", String(item.Value)),
            new ExampleLeaf(null, "value", SdtValueToken.String(display)),
            new ExampleLeaf(null, "ordinal", SdtValueToken.Integral(item.Ordinal!.Value)),
        ];
    }

    /// <summary>
    /// A boolean's default when its constraint admits it (the web template lists a boolean's only valid value), else its
    /// only valid value, else <see langword="true"/>. The web template lists nothing both when both values are valid and
    /// when neither is, so the source <c>C_BOOLEAN</c> tells them apart: neither refuses <c>unsatisfiable-constraint</c>.
    /// </summary>
    private bool Boolean(WebTemplateNode node)
    {
        if (Primitive(node) is CBoolean { TrueValid: false, FalseValid: false })
        {
            throw ExampleIssueCodes.Refuse(ExampleIssueCodes.UnsatisfiableConstraint);
        }

        WebTemplateInput? input = Input(node, null);
        bool? only = input?.List is [var valid] ? valid.Value == "true" : null;
        return input?.DefaultValue is { Kind: WebTemplateScalarKind.Boolean } preset && (only is null || only == preset.BooleanValue)
            ? preset.BooleanValue
            : only ?? true;
    }

    /// <summary>
    /// A proportion of its first allowed kind: a unitary or percent denominator is fixed (1, 100), any other is the nonzero
    /// value nearest to zero in its range; the numerator is the value nearest to zero, whole for the fraction kinds.
    /// </summary>
    private IReadOnlyList<ExampleLeaf> Proportion(WebTemplateNode node)
    {
        string kind = node.ProportionTypes.Count > 0 ? node.ProportionTypes[0] : ProportionKinds[0];
        int type = Array.IndexOf(ProportionKinds, kind);
        bool whole = type >= 3;
        double denominator = kind switch
        {
            "unitary" => 1d,
            "percent" => 100d,
            _ => Nonzero(ExampleBounds.Of(Input(node, "denominator")?.Validation?.Range), whole),
        };
        double numerator = ExampleBounds.Of(Input(node, "numerator")?.Validation?.Range) is { } bounds
            && ExampleNumbers.Nearest(bounds, whole) is { } nearest
                ? nearest
                : throw ExampleIssueCodes.Refuse(ExampleIssueCodes.UnsatisfiableConstraint);
        return
        [
            new ExampleLeaf(null, "numerator", SdtValueToken.Number(numerator)),
            new ExampleLeaf(null, "denominator", SdtValueToken.Number(denominator)),
            new ExampleLeaf(null, "type", SdtValueToken.Integral(type < 0 ? 0 : type)),
        ];
    }

    /// <summary>The value nearest to zero in <paramref name="bounds"/> that is not zero, as a denominator must be.</summary>
    private static double Nonzero(ExampleBounds? bounds, bool whole)
    {
        if (bounds is null)
        {
            throw ExampleIssueCodes.Refuse(ExampleIssueCodes.UnsatisfiableConstraint);
        }

        ExampleBounds positive = bounds.Lower is { Sign: > 0 } ? bounds : bounds with { Lower = ExampleEnd.ExcludedZero };
        if (ExampleNumbers.Nearest(positive, whole) is { } chosen)
        {
            return chosen;
        }

        ExampleBounds negative = bounds.Upper is { Sign: < 0 } ? bounds : bounds with { Upper = ExampleEnd.ExcludedZero };
        return ExampleNumbers.Nearest(negative, whole) ?? throw ExampleIssueCodes.Refuse(ExampleIssueCodes.UnsatisfiableConstraint);
    }

    /// <summary>An interval's first bound that has a value; the other bound is left unbounded.</summary>
    private IReadOnlyList<ExampleLeaf> Interval(WebTemplateNode node)
    {
        foreach (WebTemplateNode bound in node.Children)
        {
            ledger.ChargeWork(1);
            if (bound.Max == 0)
            {
                continue;
            }

            return [.. Choose(bound, null).Select(leaf => leaf with { Child = bound.Id })];
        }

        throw ExampleIssueCodes.Refuse(ExampleIssueCodes.UnsupportedBranch);
    }
}
