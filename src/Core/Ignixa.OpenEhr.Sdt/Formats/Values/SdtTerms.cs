// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;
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
    /// Derives the terminology of <paramref name="code"/> of a coded value from <paramref name="node"/>'s listed code input,
    /// and returns the item that lists it, whose label <see cref="Label"/> gives where the caller needs one (deriving only
    /// the terminology never looks the language up). Only local and openEHR lists derive anything; an external code's
    /// terminology and display are never inferred.
    /// </summary>
    /// <remarks>
    /// <paramref name="assumed"/> is true when the list names no terminology, so <c>local</c> is assumed: a caller that
    /// applies the derived terminology reports <c>assumed-terminology</c>, as context resolution does for its defaults.
    /// </remarks>
    public static bool TryCoded(
        WebTemplateNode? node, string code, SdtValueScope scope, out string terminology, [NotNullWhen(true)] out WebTemplateInputValue? listed, out bool assumed)
    {
        (terminology, listed, assumed) = (string.Empty, null, false);
        if (ListedInput(node, CodeSuffix) is not { } input)
        {
            return false;
        }

        string listedTerminology = input.Terminology ?? Local;
        if (listedTerminology is not (Local or OpenEhr) || scope.Find(input, input.List, item => item.Value, code) is not { } item)
        {
            return false;
        }

        (terminology, listed, assumed) = (listedTerminology, item, input.Terminology is null);
        return true;
    }

    /// <summary>Returns the row of a listed ordinal constraint whose symbol code is <paramref name="code"/>, if exactly one is.</summary>
    public static Ordinal? OrdinalRow(CObject? constraint, string code, SdtValueScope scope) =>
        constraint is CDvOrdinal { List.Count: > 0 } ordinal ? scope.Find(ordinal, ordinal.List, row => row.Symbol.CodeString, code) : null;

    /// <summary>True when <paramref name="constraint"/> lists ordinal rows, so a symbol's terminology comes from its row.</summary>
    public static bool ListsOrdinals(CObject? constraint) => constraint is CDvOrdinal { List.Count: > 0 };

    /// <summary>Returns the template's label of ordinal code <paramref name="code"/> in the scope's language, if exactly one row has it.</summary>
    public static string? OrdinalLabel(WebTemplateNode? node, string code, SdtValueScope scope) =>
        ListedInput(node, null) is { } input && scope.Find(input, input.List, item => item.Value, code) is { } item ? Label(item, scope) : null;

    /// <summary>
    /// The label of a listed value in the scope's language, <see langword="null"/> when the template has none in it; the
    /// unlocalized label without a language. The language is charged by its length before it is hashed
    /// (<see cref="SdtValueScope.Localized"/>): it is looked up once per value that needs a label.
    /// </summary>
    public static string? Label(WebTemplateInputValue item, SdtValueScope scope) =>
        scope.Language is null ? item.Label : scope.Localized(item.LocalizedLabels);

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
}
