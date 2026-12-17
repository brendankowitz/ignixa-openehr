// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Sdt;

/// <summary>Builds the inputs of coded values: coded text, ordinals and code phrases (design C.6).</summary>
internal static class WebTemplateCodedInputs
{
    private const string Local = "local";
    private const string OpenEhr = "openehr";
    private const string DefiningCode = "defining_code";

    /// <summary>
    /// Returns the inputs of a <c>DV_CODED_TEXT</c> from its <c>defining_code</c>: a <c>code</c> list when the codes are
    /// listed, otherwise free-text <c>code</c> and <c>value</c>. <paramref name="openList"/> (or an open <c>value</c> string
    /// list) opens a listed <c>code</c>; free text has no list to open, so it never carries <c>listOpen</c>.
    /// </summary>
    public static WebTemplateInput[] CodedText(CObject? constraint, CArchetypeRoot owner, string path, WebTemplateGenerationContext context, bool openList)
    {
        var value = new WebTemplateValueConstraint(constraint, path, context);
        var definingCode = value.Child(DefiningCode);
        var text = value.Primitive<CString>("value");
        value.ReportUnread();
        if (text is { List.Count: > 0 } or { Pattern: not null } or { AssumedValue: not null })
        {
            value.Unrepresented("value");
        }

        var (code, freeText) = Code(definingCode, owner, path, WebTemplatePaths.Location(path, DefiningCode), context);
        if ((openList || text?.ListOpen == true) && code.List.Count > 0)
        {
            code = code.With(listOpen: true);
        }

        return freeText is null ? [code] : [code, freeText];
    }

    /// <summary>Returns the <c>code</c> input of a <c>CODE_PHRASE</c>, or none when it is unconstrained.</summary>
    public static WebTemplateInput[] CodePhrase(CObject? constraint, CArchetypeRoot owner, string path, WebTemplateGenerationContext context)
    {
        if (constraint is CCodePhrase or ConstraintRef)
        {
            return [Code(constraint, owner, path, path, context).Code];
        }

        new WebTemplateValueConstraint(constraint, path, context).ReportUnread();
        return [];
    }

    /// <summary>Returns the ordinal input: one coded item per row with its ordinal and local labels, and no terminology.</summary>
    public static WebTemplateInput[] Ordinal(CObject? constraint, CArchetypeRoot owner, string path, WebTemplateGenerationContext context)
    {
        if (constraint is not CDvOrdinal ordinal)
        {
            new WebTemplateValueConstraint(constraint, path, context).ReportUnread();
            return [new WebTemplateInput(WebTemplateInputType.CodedText)];
        }

        var items = new List<WebTemplateInputValue>(ordinal.List.Count);
        foreach (var row in ordinal.List)
        {
            context.ChargeWork(1, path);
            context.ChargeNodes(1, path);
            var item = LocalItem(row.Symbol.CodeString, owner, path, context);
            items.Add(new WebTemplateInputValue(item.Value)
            {
                Label = item.Label,
                Ordinal = row.Value,
                LocalizedLabels = item.LocalizedLabels,
                LocalizedDescriptions = item.LocalizedDescriptions,
            });
        }

        return
        [
            new WebTemplateInput(WebTemplateInputType.CodedText)
            {
                List = items,
                DefaultValue = Default(ordinal.AssumedValue?.Symbol, path, context),
            },
        ];
    }

    /// <summary>
    /// Returns the <c>code</c> input for a <c>defining_code</c> constraint and, when the codes are not listed, the free-text
    /// <c>value</c> input that goes with it.
    /// </summary>
    /// <param name="definingCode">The code constraint, or <see langword="null"/>.</param>
    /// <param name="owner">The archetype root whose terms label local codes.</param>
    /// <param name="path">The value node's path, where charges are refused and missing terms reported.</param>
    /// <param name="constraintPath">The code constraint's path, where an unrepresented constraint is reported.</param>
    /// <param name="context">The generation context.</param>
    private static (WebTemplateInput Code, WebTemplateInput? Value) Code(
        CObject? definingCode, CArchetypeRoot owner, string path, string constraintPath, WebTemplateGenerationContext context)
    {
        switch (definingCode)
        {
            case null:
                return FreeText(null, null, path, context);
            case CCodePhrase { ReferenceSetUri: { } uri } reference:
                if (reference.CodeList.Count > 0)
                {
                    context.Warn(constraintPath, WebTemplateIssueCodes.UnrepresentedConstraint, WebTemplateIssueCodes.UnrepresentedConstraintMessage);
                }

                if (reference.Reference is null)
                {
                    context.Warn(constraintPath, WebTemplateIssueCodes.UnrecognisedCodeReference, WebTemplateIssueCodes.UnrecognisedCodeReferenceMessage);
                }

                return FreeText(reference.Reference?.Name ?? uri, reference.AssumedValue, path, context);
            case CCodePhrase { CodeList.Count: 0 } phrase:
                return FreeText(phrase.TerminologyId, phrase.AssumedValue, path, context);
            case CCodePhrase phrase:
                return (CodeList(phrase, owner, path, context), null);
            default:
                // A CONSTRAINT_REF names an external constraint this library cannot express; any other object is unexpected here.
                context.Warn(constraintPath, WebTemplateIssueCodes.UnrepresentedConstraint, WebTemplateIssueCodes.UnrepresentedConstraintMessage);
                return FreeText(null, null, path, context);
        }
    }

    /// <summary>Free-text <c>code</c> and <c>value</c> inputs; a <c>local</c> terminology is left out, as for listed local codes.</summary>
    private static (WebTemplateInput Code, WebTemplateInput Value) FreeText(string? terminology, CodePhrase? assumed, string path, WebTemplateGenerationContext context)
    {
        var named = terminology is null or Local ? null : terminology;
        return (
            new WebTemplateInput(WebTemplateInputType.Text)
            {
                Suffix = "code",
                Terminology = named is null ? null : context.ChargeText(named, path),
                DefaultValue = Default(assumed, path, context),
            },
            new WebTemplateInput(WebTemplateInputType.Text)
            {
                Suffix = "value",
                Terminology = named is null ? null : context.ChargeText(named, path),
            });
    }

    private static WebTemplateInput CodeList(CCodePhrase phrase, CArchetypeRoot owner, string path, WebTemplateGenerationContext context)
    {
        // Codes without a terminology are taken as the archetype's own at-codes.
        var local = phrase.TerminologyId is null or Local;
        var items = new List<WebTemplateInputValue>(phrase.CodeList.Count);
        foreach (var code in phrase.CodeList)
        {
            context.ChargeWork(1, path);
            context.ChargeNodes(1, path);
            items.Add(
                local ? LocalItem(code, owner, path, context)
                : phrase.TerminologyId == OpenEhr ? OpenEhrItem(code, path, context)
                : new WebTemplateInputValue(context.ChargeText(code, path)));
        }

        return new WebTemplateInput(WebTemplateInputType.CodedText)
        {
            Suffix = "code",
            List = items,
            Terminology = local ? null : context.ChargeText(phrase.TerminologyId!, path),
            DefaultValue = Default(phrase.AssumedValue, path, context),
        };
    }

    /// <summary>An item for a local code, labelled from the owner's terms; a code without a default-language term keeps only its value.</summary>
    private static WebTemplateInputValue LocalItem(string code, CArchetypeRoot owner, string path, WebTemplateGenerationContext context)
    {
        var term = context.Localize(owner, code, path);
        var value = context.ChargeText(code, path);
        if (term.Text is null)
        {
            context.Warn(path, WebTemplateIssueCodes.MissingTerm, WebTemplateIssueCodes.MissingTermMessage);
            return new WebTemplateInputValue(value);
        }

        return new WebTemplateInputValue(value)
        {
            Label = context.ChargeText(term.Text, path),
            LocalizedLabels = term.Texts,
            LocalizedDescriptions = term.Descriptions,
        };
    }

    /// <summary>An item for an openEHR code, labelled only from the host's rubric source (the terminology is not bundled).</summary>
    private static WebTemplateInputValue OpenEhrItem(string code, string path, WebTemplateGenerationContext context)
    {
        string? label = null;
        var labels = new List<KeyValuePair<string, string>>();
        foreach (var language in context.Languages)
        {
            if (context.Rubric(code, language, path) is { } rubric)
            {
                labels.Add(context.Entry(language, rubric, path));
                if (language == context.DefaultLanguage)
                {
                    label = context.ChargeText(rubric, path);
                }
            }
        }

        return new WebTemplateInputValue(context.ChargeText(code, path)) { Label = label, LocalizedLabels = labels.ToReadOnlyMap() };
    }

    private static WebTemplateScalar? Default(CodePhrase? assumed, string path, WebTemplateGenerationContext context) =>
        assumed is null ? null : WebTemplateScalar.FromText(context.ChargeText(assumed.CodeString, path));
}
