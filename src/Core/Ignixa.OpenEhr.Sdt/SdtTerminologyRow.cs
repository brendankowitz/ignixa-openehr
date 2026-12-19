// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt;

/// <summary>
/// One term of a terminology group in one language, for resolving a context short form (a code or its display text) to
/// a coded value and back, such as participation mode <c>193</c> / <c>not specified</c>.
/// </summary>
/// <param name="Group">The terminology group or terminology id, such as <c>participation mode</c>.</param>
/// <param name="Language">The language of <paramref name="Display"/>, such as <c>en</c>.</param>
/// <param name="Code">The code within the group.</param>
/// <param name="Display">The display text of the code in <paramref name="Language"/>.</param>
/// <exception cref="ArgumentException">An argument is <see langword="null"/> or empty.</exception>
public sealed record SdtTerminologyRow(string Group, string Language, string Code, string Display)
{
    /// <summary>Gets the terminology group or terminology id.</summary>
    public string Group { get; } = Required(Group, nameof(Group));

    /// <summary>Gets the language of <see cref="Display"/>.</summary>
    public string Language { get; } = Required(Language, nameof(Language));

    /// <summary>Gets the code within the group.</summary>
    public string Code { get; } = Required(Code, nameof(Code));

    /// <summary>Gets the display text of the code.</summary>
    public string Display { get; } = Required(Display, nameof(Display));

    private static string Required(string value, string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(value, name);
        return value;
    }
}
