// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Sdt.Formats.Context;
using Ignixa.OpenEhr.Sdt.Formats.Fields;
using Ignixa.OpenEhr.Sdt.Formats.Values;

namespace Ignixa.OpenEhr.Sdt.Examples;

/// <summary>
/// Chooses the coded values of an example. A code comes only from the template's list or, for an openEHR group the
/// template leaves unlisted, from the caller's terminology rows in ordinal code order; its display comes from the
/// template's label in the composition's language, else the caller's row for that code, else the one pair Simplified
/// Formats 6.16 states (setting <c>238</c>, <c>other care</c>). Code, display and terminology are always taken together
/// from one source; a code without a display is never used. Call-local.
/// </summary>
internal sealed class ExampleTerms(SdtLedger ledger, string language, string defaultLanguage)
{
    private const string CodeSuffix = "code";

    private readonly SdtTerminologyIndex _rows = new(ledger);

    // Whether the composition is in the template's default language, compared once, charged by the characters it reads.
    private readonly bool _inDefaultLanguage = ExampleMatch.Equal(ledger, language, defaultLanguage);

    /// <summary>The openEHR group of a coded RM attribute whose codes the caller's rows may supply, or <see langword="null"/>.</summary>
    public static string? GroupOf(string ownerRmType, string attribute) => (ownerRmType, attribute) switch
    {
        ("COMPOSITION", "category") => "composition category",
        ("EVENT_CONTEXT", "setting") => SdtContextTerms.SettingGroup,
        ("ISM_TRANSITION", "current_state") => SdtContextTerms.StateGroup,
        ("PARTICIPATION", "mode") => "participation mode",
        _ => null,
    };

    /// <summary>
    /// Returns the coded value of <paramref name="node"/>: its default when listed, else the first listed code with a
    /// display, else (unlisted) the first row of <paramref name="group"/>. Refuses <c>unresolved-term</c> when a code has
    /// no display or a group has no row, and <c>missing-evidence</c> when nothing names a code.
    /// </summary>
    public ExampleCoded Choose(WebTemplateNode node, string? group)
    {
        if (node.Inputs.FirstOrDefault(input => input.Suffix == CodeSuffix && input.List.Count > 0) is { } input)
        {
            string terminology = input.Terminology ?? SdtTerms.Local;
            foreach (WebTemplateInputValue item in Candidates(input))
            {
                ledger.ChargeWork(1);
                if (Display(item, terminology, group) is { } display)
                {
                    return Coded(item.Value, display, terminology);
                }
            }

            throw ExampleIssueCodes.Refuse(SdtIssueCodes.UnresolvedTerm);
        }

        if (group is null)
        {
            throw ExampleIssueCodes.Refuse(ExampleIssueCodes.MissingEvidence);
        }

        return Unlisted(group);
    }

    /// <summary>
    /// The coded value of an openEHR <paramref name="group"/> the template leaves unlisted: the caller's row of the group
    /// in the composition's language with the ordinally first code, else (setting only) the stated pair <c>238</c> /
    /// <c>other care</c>. Refuses <c>unresolved-term</c> when neither exists.
    /// </summary>
    public ExampleCoded Unlisted(string group) => FirstRow(group) ?? Stated(group) ?? throw ExampleIssueCodes.Refuse(SdtIssueCodes.UnresolvedTerm);

    /// <summary>The ordinal input (no suffix) of an ordinal node: its default when listed, else its first row with a display.</summary>
    public (WebTemplateInputValue Item, string Display) Ordinal(WebTemplateNode node)
    {
        WebTemplateInput input = node.Inputs.FirstOrDefault(candidate => candidate.Suffix is null && candidate.List.Count > 0)
            ?? throw ExampleIssueCodes.Refuse(ExampleIssueCodes.MissingEvidence);
        foreach (WebTemplateInputValue item in Candidates(input))
        {
            ledger.ChargeWork(1);
            if (item.Ordinal is not null && Label(item) is { } display)
            {
                return (item, Charged(display));
            }
        }

        throw ExampleIssueCodes.Refuse(SdtIssueCodes.UnresolvedTerm);
    }

    /// <summary>The listed default first (when it is listed), then every item in template order; each item compared with the default is charged first.</summary>
    private IEnumerable<WebTemplateInputValue> Candidates(WebTemplateInput input)
    {
        WebTemplateInputValue? preset = input.DefaultValue is { Kind: WebTemplateScalarKind.Text } value ? Listed(ledger, input, value.TextValue) : null;
        if (preset is not null)
        {
            yield return preset;
        }

        foreach (WebTemplateInputValue item in input.List)
        {
            if (!ReferenceEquals(item, preset))
            {
                yield return item;
            }
        }
    }

    /// <summary>
    /// The item of <paramref name="input"/>'s list whose value is <paramref name="value"/>: each entry charged before it is
    /// visited, and its comparison by the characters it reads (<see cref="ExampleMatch"/>).
    /// </summary>
    public static WebTemplateInputValue? Listed(SdtLedger ledger, WebTemplateInput input, string value)
    {
        foreach (WebTemplateInputValue item in input.List)
        {
            ledger.ChargeWork(1);
            if (ExampleMatch.Equal(ledger, item.Value, value))
            {
                return item;
            }
        }

        return null;
    }

    private string? Display(WebTemplateInputValue item, string terminology, string? group) =>
        Label(item)
        ?? (terminology == SdtTerms.OpenEhr && group is not null ? _rows.ByCode(group, language, item.Value)?.Display : null)
        ?? (terminology == SdtTerms.OpenEhr && group == SdtContextTerms.SettingGroup && item.Value == SdtContextTerms.OtherCare.Code ? SdtContextTerms.OtherCare.Display : null);

    private string? Label(WebTemplateInputValue item)
    {
        // The labels are keyed by language, so a lookup hashes the composition's language: charged by its length first.
        ledger.ChargeWork(SdtLedger.ScanUnits(language.Length));
        return item.LocalizedLabels.TryGetValue(language, out string? localized) ? localized : _inDefaultLanguage ? item.Label : null;
    }

    /// <summary>
    /// The row of <paramref name="group"/> in the composition's language with the ordinally first code that identifies one
    /// row, found in one pass rather than by sorting: the caller's rows are not length-bounded, so each row's language
    /// comparison, its code's lookup and its comparison with the first so far are each charged by what they read
    /// (<see cref="ExampleMatch"/>, <see cref="SdtTerminologyIndex"/>). The group is one of the fixed names of
    /// <see cref="GroupOf"/>, so comparing a row's group with it reads at most that name.
    /// </summary>
    private ExampleCoded? FirstRow(string group)
    {
        SdtTerminologyRow? first = null;
        foreach (SdtTerminologyRow row in ledger.Options.TerminologyRows)
        {
            ledger.ChargeWork(1);
            if (row.Group == group && ExampleMatch.Equal(ledger, row.Language, language)
                && _rows.ByCode(group, language, row.Code) is { } identified
                && (first is null || ExampleMatch.Precedes(ledger, identified.Code, first.Code)))
            {
                first = identified;
            }
        }

        return first is null ? null : Coded(first.Code, first.Display, SdtTerms.OpenEhr);
    }

    private ExampleCoded? Stated(string group) =>
        group == SdtContextTerms.SettingGroup ? Coded(SdtContextTerms.OtherCare.Code, SdtContextTerms.OtherCare.Display, SdtTerms.OpenEhr) : null;

    private ExampleCoded Coded(string code, string display, string terminology)
    {
        ledger.ChargeText((long)code.Length + display.Length + terminology.Length);
        return new ExampleCoded(code, display, terminology);
    }

    private string Charged(string text)
    {
        ledger.ChargeText(text.Length);
        return text;
    }
}
