// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt;

/// <summary>
/// A finding about a web template: a non-fatal warning in <see cref="WebTemplate.Issues"/>, or the reason a
/// generation or serialization was refused.
/// </summary>
/// <param name="Path">
/// The archetype path where the issue arose (<c>/</c> for the template as a whole), clipped to
/// <see cref="MaxPathLength"/> UTF-16 code units: a longer path ends with <c>...</c>.
/// </param>
/// <param name="Code">A stable identifier for the kind of issue, such as <c>missing-term</c>.</param>
/// <param name="Message">A fixed description that never contains text from the operational template.</param>
public sealed record WebTemplateIssue(string Path, string Code, string Message)
{
    /// <summary>The longest <see cref="Path"/>, in UTF-16 code units, including a trailing <c>...</c>.</summary>
    public const int MaxPathLength = 512;

    /// <summary>Gets the archetype path where the issue arose (<c>/</c> for the template as a whole), clipped to <see cref="MaxPathLength"/>.</summary>
    public string Path { get; } = WebTemplateDiagnostics.ClipPath(Path);
}
