// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates;

/// <summary>
/// The recognized form of a <c>C_CODE_REFERENCE</c> <c>referenceSetUri</c>, prepared once when the OPT is parsed.
/// </summary>
/// <remarks>
/// Two forms are recognized, both with a non-empty <see cref="Name"/> that has no whitespace, control character,
/// <c>?</c>, <c>&amp;</c>, <c>#</c> or <c>|</c>: <c>terminology:{id}</c> (the name is a terminology id such as
/// <c>SNOMED-CT</c>) and <c>ValueSet/$expand?url={canonical}</c> (the name is the value set's canonical URL).
/// Any other text is not a recognized reference.
/// </remarks>
public sealed class CodeReference
{
    private const string TerminologyPrefix = "terminology:";
    private const string ValueSetPrefix = "ValueSet/$expand?url=";

    private CodeReference(string text, string name, bool isValueSet)
    {
        Text = text;
        Name = name;
        IsValueSet = isValueSet;
    }

    /// <summary>Gets the whole reference text, trimmed, as written in the OPT.</summary>
    public string Text { get; }

    /// <summary>Gets the terminology id, or the value set's canonical URL when <see cref="IsValueSet"/> is true.</summary>
    public string Name { get; }

    /// <summary>Gets whether <see cref="Name"/> is a value set's canonical URL rather than a terminology id.</summary>
    public bool IsValueSet { get; }

    /// <summary>Returns the recognized reference, or <see langword="null"/> when <paramref name="text"/> has no recognized form.</summary>
    internal static CodeReference? Parse(string text)
    {
        var isValueSet = text.StartsWith(ValueSetPrefix, StringComparison.Ordinal);
        if (!isValueSet && !text.StartsWith(TerminologyPrefix, StringComparison.Ordinal))
        {
            return null;
        }

        var name = text[(isValueSet ? ValueSetPrefix : TerminologyPrefix).Length..];
        return name.Length != 0 && name.All(IsNameCharacter) ? new CodeReference(text, name, isValueSet) : null;
    }

    private static bool IsNameCharacter(char c) => !char.IsWhiteSpace(c) && !char.IsControl(c) && c is not ('?' or '&' or '#' or '|');
}
