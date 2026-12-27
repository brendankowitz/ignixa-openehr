// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Sdt.Formats.Fields;
using Ignixa.OpenEhr.Sdt.Formats.Values;

namespace Ignixa.OpenEhr.Sdt.Formats.Context;

/// <summary>
/// Resolves a context short form, given as a code or as its display (<c>ctx/setting</c>,
/// <c>ctx/action_ism_transition_current_state</c>), and the code a template fixes uniquely (the category), to a coded
/// text. The sources, in order: the code list of the target's web template node (its codes and labels in the
/// composition's language), the caller's terminology rows of the openEHR group, then the one pair Simplified Formats
/// 6.16 states (setting <c>238</c> / <c>other care</c>). A code is never invented and a display never substituted by a
/// code: without a source the result is <see langword="null"/>, which the caller refuses as <c>unresolved-term</c>.
/// A template list without a terminology holds the archetype's own codes (the generator leaves <c>local</c> out), so a
/// term taken from it is <c>local</c> and reported as assumed, for the caller to warn <c>assumed-terminology</c> where
/// it applies the term.
/// </summary>
internal static class SdtContextTerms
{
    /// <summary>The openEHR group of composition settings.</summary>
    public const string SettingGroup = "setting";

    /// <summary>The openEHR group of instruction (ISM) states.</summary>
    public const string StateGroup = "instruction states";

    private const string CodeSuffix = "code";

    /// <summary>Gets the stated default setting: <c>openehr::238</c>, <c>other care</c>.</summary>
    public static (string Code, string Display) OtherCare { get; } = ("238", "other care");

    /// <summary>Resolves <paramref name="text"/>, a code or a display, through the sources in order.</summary>
    public static DvCodedText? Resolve(
        string text, WebTemplateNode? node, string group, (string Code, string Display)? stated, SdtValueScope scope, bool inDefaultLanguage, out bool assumedTerminology)
    {
        assumedTerminology = false;
        if (text.Length == 0)
        {
            return null;
        }

        if (CodeInput(node) is { } input)
        {
            // A template code is an identifier (at most SdtIdentifiers.MaxLength), so longer text can only be a display:
            // the code lookup is not made, though its unit and key are still paid.
            WebTemplateInputValue? item = (text.Length <= SdtIdentifiers.MaxLength
                    ? scope.Find(input, input.List, value => value.Value, text)
                    : Unmatched(text, scope))
                ?? scope.Find(input.List, input.List, value => Label(value, scope, inDefaultLanguage) ?? string.Empty, text);
            if (item is not null)
            {
                string terminology = input.Terminology ?? SdtTerms.Local;
                string? display = Label(item, scope, inDefaultLanguage) ?? RowDisplay(terminology, group, item.Value, stated, scope);
                assumedTerminology = display is not null && input.Terminology is null;
                return display is null ? null : Coded(terminology, item.Value, display);
            }
        }

        if (scope.Language is { } language)
        {
            if (scope.Terminology.ByCode(group, language, text) is { } byCode)
            {
                return Coded(SdtTerms.OpenEhr, byCode.Code, byCode.Display);
            }

            if (scope.Terminology.ByDisplay(group, language, text) is { } byDisplay)
            {
                return Coded(SdtTerms.OpenEhr, byDisplay.Code, byDisplay.Display);
            }
        }

        return stated is { } pair && (text == pair.Code || text == pair.Display) ? Coded(SdtTerms.OpenEhr, pair.Code, pair.Display) : null;
    }

    /// <summary>
    /// Returns the code <paramref name="node"/> lists as its only one, with its display, or <see langword="null"/> when the
    /// list is not a single code; <paramref name="unresolved"/> is set when it is but no display is known, and
    /// <paramref name="assumedTerminology"/> when the code is returned as <c>local</c> from a list without a terminology.
    /// </summary>
    public static DvCodedText? Fixed(WebTemplateNode? node, string group, SdtValueScope scope, bool inDefaultLanguage, out bool unresolved, out bool assumedTerminology)
    {
        unresolved = false;
        assumedTerminology = false;
        if (CodeInput(node) is not { List: [var item] } input)
        {
            return null;
        }

        string terminology = input.Terminology ?? SdtTerms.Local;
        string? display = Label(item, scope, inDefaultLanguage) ?? RowDisplay(terminology, group, item.Value, null, scope);
        unresolved = display is null;
        assumedTerminology = display is not null && input.Terminology is null;
        return display is null ? null : Coded(terminology, item.Value, display);
    }

    /// <summary>
    /// A coded text of a resolved term. The code and terminology may come from the caller's rows, which are trusted but not
    /// identifier-bounded: one past the identifier limit is refused (<c>value-limit</c>), as it would be read.
    /// </summary>
    public static DvCodedText Coded(string terminology, string code, string display)
    {
        SdtIdentifiers.CheckValue(terminology, ordinal: null);
        SdtIdentifiers.CheckValue(code, ordinal: null);
        return new() { Value = display, DefiningCode = new CodePhrase { TerminologyId = new TerminologyId { Value = terminology }, CodeString = code } };
    }

    private static WebTemplateInputValue? Unmatched(string text, SdtValueScope scope)
    {
        scope.Ledger.ChargeWork(1);
        scope.Ledger.ChargeKey(text);
        return null;
    }

    private static WebTemplateInput? CodeInput(WebTemplateNode? node) =>
        node?.Inputs.FirstOrDefault(input => input.Suffix == CodeSuffix && input.List.Count > 0);

    /// <summary>
    /// The label of a listed value in the scope's language, charged by the language's length before it is hashed; the
    /// unlocalized label stands for the template's default language, <paramref name="inDefaultLanguage"/> when the scope's
    /// language is that one (compared once per read, not per item).
    /// </summary>
    private static string? Label(WebTemplateInputValue item, SdtValueScope scope, bool inDefaultLanguage) =>
        scope.Localized(item.LocalizedLabels) ?? (inDefaultLanguage ? item.Label : null);

    private static string? RowDisplay(string terminology, string group, string code, (string Code, string Display)? stated, SdtValueScope scope)
    {
        if (terminology != SdtTerms.OpenEhr)
        {
            return null;
        }

        return (scope.Language is { } language ? scope.Terminology.ByCode(group, language, code)?.Display : null)
            ?? (stated is { } pair && pair.Code == code ? pair.Display : null);
    }
}
