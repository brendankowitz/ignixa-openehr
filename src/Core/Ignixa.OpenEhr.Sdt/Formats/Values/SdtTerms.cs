// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Sdt.Formats.Values;

/// <summary>
/// What the template says about a code: the terminology and label of a listed local or openEHR code, the row of an
/// ordinal, the label of an ordinal row. Only a code the template lists exactly once identifies anything; lookups go
/// through the scope's per-call indexes, never a scan per value.
/// </summary>
internal static class SdtTerms
{
    public const string Local = "local";
    public const string OpenEhr = "openehr";

    private const string CodeSuffix = "code";

    /// <summary>
    /// Derives the terminology and label of <paramref name="code"/> of a coded value from <paramref name="node"/>'s listed
    /// code input. Only local and openEHR lists derive anything; an external code's terminology and display are never
    /// inferred. The label is <see langword="null"/> when the template has none in the scope's language.
    /// </summary>
    /// <remarks>
    /// <paramref name="assumed"/> is true when the list names no terminology, so <c>local</c> is assumed: a caller that
    /// applies the derived terminology reports <c>assumed-terminology</c>, as context resolution does for its defaults.
    /// </remarks>
    public static bool TryCoded(WebTemplateNode? node, string code, SdtValueScope scope, out string terminology, out string? label, out bool assumed)
    {
        (terminology, label, assumed) = (string.Empty, null, false);
        if (ListedInput(node, CodeSuffix) is not { } input)
        {
            return false;
        }

        string listed = input.Terminology ?? Local;
        if (listed is not (Local or OpenEhr) || scope.Index(input, input.List, item => item.Value).GetValueOrDefault(code) is not { } item)
        {
            return false;
        }

        (terminology, label, assumed) = (listed, Label(item, scope), input.Terminology is null);
        return true;
    }

    /// <summary>Returns the row of a listed ordinal constraint whose symbol code is <paramref name="code"/>, if exactly one is.</summary>
    public static Ordinal? OrdinalRow(CObject? constraint, string code, SdtValueScope scope) =>
        constraint is CDvOrdinal { List.Count: > 0 } ordinal ? scope.Index(ordinal, ordinal.List, row => row.Symbol.CodeString).GetValueOrDefault(code) : null;

    /// <summary>True when <paramref name="constraint"/> lists ordinal rows, so a symbol's terminology comes from its row.</summary>
    public static bool ListsOrdinals(CObject? constraint) => constraint is CDvOrdinal { List.Count: > 0 };

    /// <summary>Returns the template's label of ordinal code <paramref name="code"/> in the scope's language, if exactly one row has it.</summary>
    public static string? OrdinalLabel(WebTemplateNode? node, string code, SdtValueScope scope) =>
        ListedInput(node, null) is { } input && scope.Index(input, input.List, item => item.Value).GetValueOrDefault(code) is { } item ? Label(item, scope) : null;

    private static WebTemplateInput? ListedInput(WebTemplateNode? node, string? suffix)
    {
        if (node is null)
        {
            return null;
        }

        foreach (WebTemplateInput input in node.Inputs)
        {
            if (input.Suffix == suffix && input.List.Count > 0)
            {
                return input;
            }
        }

        return null;
    }

    private static string? Label(WebTemplateInputValue item, SdtValueScope scope) =>
        scope.Language is { } language ? item.LocalizedLabels.GetValueOrDefault(language) : item.Label;
}
