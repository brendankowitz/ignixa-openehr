// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Sdt;

/// <summary>
/// Builds the inputs of a web template value node from its RM type and value constraint (design C.6). Every list item
/// is charged as a node, every object and list entry read as work, and every string copied from the template as text;
/// constraints the inputs cannot express are reported as <c>unrepresented-constraint</c>.
/// </summary>
internal static class WebTemplateInputBuilder
{
    private const string PartyProxy = "PARTY_PROXY";

    /// <summary>The <c>DV_PROPORTION.type</c> values 0 to 4, in order.</summary>
    private static readonly string[] ProportionKinds = ["ratio", "unitary", "percent", "fraction", "integer_fraction"];

    private static readonly (string Suffix, char Designator, bool TimeSide)[] DurationFields =
    [
        ("year", 'Y', false), ("month", 'M', false), ("day", 'D', false), ("week", 'W', false),
        ("hour", 'H', true), ("minute", 'M', true), ("second", 'S', true),
    ];

    private static readonly WebTemplateValueInputs NoInputs = new([], []);

    /// <summary>
    /// Returns the inputs (and, for <c>DV_PROPORTION</c>, the proportion types) of a value node. The constraints of a type
    /// without inputs are reported as unrepresented, except an interval's, whose bounds are child nodes.
    /// </summary>
    /// <param name="rmType">The value node's RM type, such as <c>DV_QUANTITY</c>, or <c>String</c> for an RM string attribute.</param>
    /// <param name="constraint">The effective value constraint, or <see langword="null"/> when the value is unconstrained.</param>
    /// <param name="owner">The archetype root whose terms label local codes.</param>
    /// <param name="path">The value node's aqlPath, where refusals and warnings are reported.</param>
    /// <param name="context">The generation context.</param>
    public static WebTemplateValueInputs Build(string rmType, CObject? constraint, CArchetypeRoot owner, string path, WebTemplateGenerationContext context)
    {
        // The switch hashes the whole RM type name, which the OPT supplies at any length. No case is longer than the
        // longest registered name, so a longer name (charged where the generator took its object) goes to the cases that
        // do not hash it.
        if (rmType.Length > WebTemplateRmTypes.MaxNameLength)
        {
            return Unlisted(rmType, constraint, path, context);
        }

        switch (rmType)
        {
            case "DV_TEXT":
                return Inputs(TextValue(constraint, path, context));
            case "DV_CODED_TEXT":
                return Inputs(WebTemplateCodedInputs.CodedText(constraint, owner, path, context, openList: false));
            case "DV_ORDINAL":
                return Inputs(WebTemplateCodedInputs.Ordinal(constraint, owner, path, context));
            case "CODE_PHRASE":
                return Inputs(WebTemplateCodedInputs.CodePhrase(constraint, owner, path, context));
            case "DV_QUANTITY":
                return Inputs(Quantity(constraint, owner, path, context));
            case "DV_COUNT":
                return Inputs(Count(constraint, path, context));
            case "DV_PROPORTION":
                return Proportion(constraint, path, context);
            case "DV_BOOLEAN":
                return Inputs(Boolean(constraint, path, context));
            case "DV_DATE":
                return Inputs(Temporal(WebTemplateInputType.Date, constraint, path, context));
            case "DV_TIME":
                return Inputs(Temporal(WebTemplateInputType.Time, constraint, path, context));
            case "DV_DATE_TIME":
                return Inputs(Temporal(WebTemplateInputType.DateTime, constraint, path, context));
            case "DV_DURATION":
                return Inputs(Duration(constraint, path, context));
            case "DV_IDENTIFIER":
                return Inputs(TextParts(constraint, path, context, "id", "type", "issuer", "assigner"));
            case "DV_URI" or "DV_EHR_URI" or "DV_MULTIMEDIA":
                return Inputs(TextParts(constraint, path, context, [null]));
            case "DV_PARSABLE":
                return Inputs(TextParts(constraint, path, context, "value", "formalism"));
            case "DV_STATE":
                return Inputs(TextParts(constraint, path, context, "code", "value"));
            case "String" or "STRING":
                return Inputs(StringValue(constraint, path, context));
            default:
                return Unlisted(rmType, constraint, path, context);
        }
    }

    /// <summary>The inputs of a type no case of <see cref="Build"/> names: an interval's (none), a party's, else none.</summary>
    private static WebTemplateValueInputs Unlisted(string rmType, CObject? constraint, string path, WebTemplateGenerationContext context)
    {
        if (WebTemplateRmTypes.IsInterval(rmType))
        {
            // The lower and upper constraints belong to its child nodes, which have the inputs (design C.6).
            return NoInputs;
        }

        if (IsPartyProxy(rmType))
        {
            return Inputs(TextParts(constraint, path, context, "id", "id_scheme", "id_namespace", "name"));
        }

        new WebTemplateValueConstraint(constraint, path, context).ReportUnread();
        return NoInputs;
    }

    /// <summary>
    /// Returns the inputs of an element whose value is either coded text or text (Simplified Formats 4.7): the coded text
    /// inputs with a listed <c>code</c> open, then <c>other</c> for the free text. <c>other</c> is plain text, so any
    /// constraint of the text alternative is reported as unrepresented.
    /// </summary>
    /// <param name="codedConstraint">The <c>DV_CODED_TEXT</c> alternative, or <see langword="null"/> when unconstrained.</param>
    /// <param name="textConstraint">The <c>DV_TEXT</c> alternative, or <see langword="null"/> when unconstrained.</param>
    /// <param name="owner">The archetype root whose terms label local codes.</param>
    /// <param name="path">The value node's aqlPath, shared by both alternatives.</param>
    /// <param name="context">The generation context.</param>
    public static WebTemplateValueInputs BuildCodedTextOrText(
        CObject? codedConstraint, CObject? textConstraint, CArchetypeRoot owner, string path, WebTemplateGenerationContext context)
    {
        var coded = WebTemplateCodedInputs.CodedText(codedConstraint, owner, path, context, openList: true);
        var text = new WebTemplateValueConstraint(textConstraint, path, context);
        if (text.Primitive<CString>("value") is { List.Count: > 0 } or { Pattern: not null } or { AssumedValue: not null })
        {
            text.Unrepresented("value");
        }

        text.ReportUnread();
        return Inputs([.. coded, new WebTemplateInput(WebTemplateInputType.Text) { Suffix = "other" }]);
    }

    /// <summary>Returns a text input constrained by <paramref name="text"/>: its list, <c>list_open</c>, pattern and assumed value.</summary>
    public static WebTemplateInput StringInput(string? suffix, CString? text, string path, WebTemplateGenerationContext context)
    {
        if (text is null)
        {
            return new WebTemplateInput(WebTemplateInputType.Text) { Suffix = suffix };
        }

        var list = new List<WebTemplateInputValue>(text.List.Count);
        foreach (var entry in text.List)
        {
            context.ChargeWork(1, path);
            context.ChargeNodes(1, path);
            list.Add(new WebTemplateInputValue(context.ChargeText(entry, path)) { Label = context.ChargeText(entry, path) });
        }

        return new WebTemplateInput(WebTemplateInputType.Text)
        {
            Suffix = suffix,
            List = list,
            ListOpen = text.ListOpen == true,
            Validation = WebTemplateIntervals.Validation(null, pattern: Text(text.Pattern, path, context)),
            DefaultValue = text.AssumedValue is { } assumed ? WebTemplateScalar.FromText(context.ChargeText(assumed, path)) : null,
        };
    }

    private static WebTemplateValueInputs Inputs(IReadOnlyList<WebTemplateInput> inputs) => new(inputs, []);

    private static bool IsPartyProxy(string rmType) =>
        WebTemplateRmTypes.Find(rmType) is { } type && RmTypeConformance.ConformsTo(type, PartyProxy);

    private static string? Text(string? value, string path, WebTemplateGenerationContext context) =>
        value is null ? null : context.ChargeText(value, path);

    private static WebTemplateInput[] TextValue(CObject? constraint, string path, WebTemplateGenerationContext context)
    {
        var value = new WebTemplateValueConstraint(constraint, path, context);
        var text = value.Primitive<CString>("value");
        value.ReportUnread();
        return [StringInput(null, text, path, context)];
    }

    private static WebTemplateInput[] StringValue(CObject? constraint, string path, WebTemplateGenerationContext context)
    {
        if (constraint is not (null or CPrimitiveObject { Item: CString }))
        {
            context.Warn(path, WebTemplateIssueCodes.UnrepresentedConstraint, WebTemplateIssueCodes.UnrepresentedConstraintMessage);
        }

        return [StringInput(null, (constraint as CPrimitiveObject)?.Item as CString, path, context)];
    }

    private static WebTemplateInput[] TextParts(CObject? constraint, string path, WebTemplateGenerationContext context, params string?[] suffixes)
    {
        new WebTemplateValueConstraint(constraint, path, context).ReportUnread();
        return [.. suffixes.Select(suffix => new WebTemplateInput(WebTemplateInputType.Text) { Suffix = suffix })];
    }

    private static WebTemplateInput[] Quantity(CObject? constraint, CArchetypeRoot owner, string path, WebTemplateGenerationContext context)
    {
        if (constraint is not CDvQuantity quantity)
        {
            new WebTemplateValueConstraint(constraint, path, context).ReportUnread();
            return
            [
                new WebTemplateInput(WebTemplateInputType.RealNumber) { Suffix = "magnitude" },
                new WebTemplateInput(WebTemplateInputType.Text) { Suffix = "unit" },
            ];
        }

        // UnitsSystem, UnitsDisplayName and the assumed value's precision have no place in the web template input shape.
        // Unit rows already constrain the measured dimension, so only a property with no rows is unrepresented.
        if (quantity.Property is not null && quantity.List.Count == 0)
        {
            context.Warn(WebTemplatePaths.Location(path, "property"), WebTemplateIssueCodes.UnrepresentedConstraint, WebTemplateIssueCodes.UnrepresentedConstraintMessage);
        }

        var units = new List<WebTemplateInputValue>(quantity.List.Count);
        foreach (var row in quantity.List)
        {
            context.ChargeWork(1, path);
            context.ChargeNodes(1, path);
            units.Add(new WebTemplateInputValue(context.ChargeText(row.Units, path))
            {
                Label = context.ChargeText(row.Units, path),
                LocalizedLabels = context.LocalizedTexts(owner, row.Units, path),
                Validation = WebTemplateIntervals.Validation(WebTemplateIntervals.Real(row.Magnitude), WebTemplateIntervals.Integer(row.Precision)),
            });
        }

        return
        [
            new WebTemplateInput(WebTemplateInputType.RealNumber)
            {
                Suffix = "magnitude",
                Validation = units.Count == 1 ? units[0].Validation : null,
                DefaultValue = quantity.AssumedValue is { } assumed ? WebTemplateScalar.FromDecimal(assumed.Magnitude) : null,
            },
            new WebTemplateInput(units.Count == 0 ? WebTemplateInputType.Text : WebTemplateInputType.CodedText)
            {
                Suffix = "unit",
                List = units,
                DefaultValue = quantity.AssumedValue is { } assumedUnits ? WebTemplateScalar.FromText(context.ChargeText(assumedUnits.Units, path)) : null,
            },
        ];
    }

    private static WebTemplateInput[] Count(CObject? constraint, string path, WebTemplateGenerationContext context)
    {
        var value = new WebTemplateValueConstraint(constraint, path, context);
        var magnitude = value.Primitive<CInteger>("magnitude");
        value.ReportUnread();
        var list = new List<WebTemplateInputValue>();
        foreach (var entry in magnitude?.List ?? [])
        {
            context.ChargeWork(1, path);
            context.ChargeNodes(1, path);
            list.Add(new WebTemplateInputValue(context.ChargeText(entry.ToString(CultureInfo.InvariantCulture), path)));
        }

        return
        [
            new WebTemplateInput(WebTemplateInputType.WholeNumber)
            {
                List = list,
                Validation = WebTemplateIntervals.Validation(WebTemplateIntervals.InclusiveInteger(magnitude?.Range)),
                DefaultValue = magnitude?.AssumedValue is { } assumed ? WebTemplateScalar.FromInteger(assumed) : null,
            },
        ];
    }

    private static WebTemplateValueInputs Proportion(CObject? constraint, string path, WebTemplateGenerationContext context)
    {
        var value = new WebTemplateValueConstraint(constraint, path, context);
        var numerator = value.Primitive<CReal>("numerator");
        var denominator = value.Primitive<CReal>("denominator");
        var type = value.Primitive<CInteger>("type");
        value.ReportUnread();

        // A type outside 0..4 or a type range names no proportion kind the web template can list.
        var kinds = new List<string>();
        var typeUnrepresented = type is { Range: not null };
        foreach (var entry in type?.List ?? [])
        {
            context.ChargeWork(1, path);
            if (entry is < 0 or >= 5)
            {
                typeUnrepresented = true;
            }
            else if (!kinds.Contains(ProportionKinds[entry]))
            {
                kinds.Add(ProportionKinds[entry]);
            }
        }

        if (typeUnrepresented)
        {
            value.Unrepresented("type");
        }

        if (kinds.Count == 0)
        {
            kinds.AddRange(ProportionKinds);
        }

        // Exactly one of unitary or percent fixes the denominator, replacing a different OPT denominator range.
        var templateDenominator = WebTemplateIntervals.Real(denominator?.Range);
        var fixedDenominator = kinds switch
        {
            ["unitary"] => WebTemplateIntervals.Fixed(1.0),
            ["percent"] => WebTemplateIntervals.Fixed(100.0),
            _ => null,
        };
        if (numerator is { List.Count: > 0 })
        {
            value.Unrepresented("numerator");
        }

        if (denominator is { List.Count: > 0 } || (fixedDenominator is not null && templateDenominator is not null && templateDenominator != fixedDenominator))
        {
            value.Unrepresented("denominator");
        }

        return new WebTemplateValueInputs(
            [
                RealPart("numerator", numerator, WebTemplateIntervals.Real(numerator?.Range)),
                RealPart("denominator", denominator, fixedDenominator ?? templateDenominator),
            ],
            kinds);
    }

    private static WebTemplateInput RealPart(string suffix, CReal? real, WebTemplateInterval? range) =>
        new(WebTemplateInputType.RealNumber)
        {
            Suffix = suffix,
            Validation = WebTemplateIntervals.Validation(range),
            DefaultValue = real?.AssumedValue is { } assumed ? WebTemplateScalar.FromDecimal(assumed) : null,
        };

    private static WebTemplateInput[] Boolean(CObject? constraint, string path, WebTemplateGenerationContext context)
    {
        var value = new WebTemplateValueConstraint(constraint, path, context);
        var boolean = value.Primitive<CBoolean>("value");
        value.ReportUnread();
        var list = new List<WebTemplateInputValue>();
        if (boolean is not null && boolean.TrueValid != boolean.FalseValid)
        {
            context.ChargeNodes(1, path);
            list.Add(new WebTemplateInputValue(context.ChargeText(boolean.TrueValid ? "true" : "false", path)));
        }

        return
        [
            new WebTemplateInput(WebTemplateInputType.Boolean)
            {
                List = list,
                DefaultValue = boolean?.AssumedValue is { } assumed ? WebTemplateScalar.FromBoolean(assumed) : null,
            },
        ];
    }

    private static WebTemplateInput[] Temporal(WebTemplateInputType type, CObject? constraint, string path, WebTemplateGenerationContext context)
    {
        var value = new WebTemplateValueConstraint(constraint, path, context);
        var temporal = value.Primitive<CTemporal>("value");
        value.ReportUnread();
        if (temporal?.TimezoneValidity is not null)
        {
            value.Unrepresented("value");
        }

        return
        [
            new WebTemplateInput(type)
            {
                // The text range is an extension: the specification's example has numeric ranges only.
                Validation = WebTemplateIntervals.Validation(
                    WebTemplateIntervals.Text(temporal?.Range, context, path),
                    pattern: Text(temporal?.Pattern, path, context)),
                DefaultValue = temporal?.AssumedValue is { } assumed ? WebTemplateScalar.FromText(context.ChargeText(assumed, path)) : null,
            },
        ];
    }

    private static WebTemplateInput[] Duration(CObject? constraint, string path, WebTemplateGenerationContext context)
    {
        var value = new WebTemplateValueConstraint(constraint, path, context);
        var duration = value.Primitive<CDuration>("value");
        value.ReportUnread();

        // A duration range or assumed value spans the fields; it is not decomposed into per-field constraints.
        if (duration is { Range: not null } or { AssumedValue: not null })
        {
            value.Unrepresented("value");
        }

        // Normalizing the pattern copies and scans it a fixed number of times: one unit per whole KiB beyond the duration's own.
        context.ChargeWork((duration?.Pattern?.Length ?? 0) / 1024, path);
        var (dateSide, timeSide) = DurationSides(duration?.Pattern);
        var nonNegative = WebTemplateIntervals.Validation(new WebTemplateInterval(WebTemplateScalar.FromInteger(0), true, null, false));
        return
        [
            .. DurationFields
                .Where(field => (field.TimeSide ? timeSide : dateSide) is not { } side || side.Contains(field.Designator, StringComparison.Ordinal))
                .Select(field => new WebTemplateInput(WebTemplateInputType.WholeNumber) { Suffix = field.Suffix, Validation = nonNegative }),
        ];
    }

    /// <summary>
    /// Splits an openEHR duration pattern (<c>P[Y][M][W][D][T[H][M][S]]</c>, case-insensitive) into its date and time
    /// designators; both are <see langword="null"/> when there is no pattern, which allows every field.
    /// </summary>
    private static (string? DateSide, string? TimeSide) DurationSides(string? pattern)
    {
        if (string.IsNullOrEmpty(pattern))
        {
            return (null, null);
        }

        var designators = pattern.ToUpperInvariant();
        var separator = designators.IndexOf('/', StringComparison.Ordinal);
        designators = separator < 0 ? designators : designators[..separator];
        var time = designators.IndexOf('T', StringComparison.Ordinal);
        return time < 0 ? (designators, string.Empty) : (designators[..time], designators[(time + 1)..]);
    }
}
