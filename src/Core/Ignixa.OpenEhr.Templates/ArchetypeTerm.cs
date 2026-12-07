// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates;

/// <summary>A term definition (AOM <c>ARCHETYPE_TERM</c>): an at-code and its items, such as text and description.</summary>
/// <param name="Code">The at-code.</param>
/// <param name="Items">The items by id (ordinal), such as <c>text</c> and <c>description</c>.</param>
public sealed record ArchetypeTerm(string Code, IReadOnlyDictionary<string, string> Items)
{
    /// <summary>Gets the <c>text</c> item, or <see langword="null"/> when the term has none.</summary>
    public string? Text => Items.GetValueOrDefault("text");
}
