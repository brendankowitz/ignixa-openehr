// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt;

/// <summary>A code's terms in every template language.</summary>
/// <param name="Text">The text in the default language, or <see langword="null"/> when that language has none.</param>
/// <param name="Texts">The texts per language that has one: the default language first, then the others in ordinal order.</param>
/// <param name="Descriptions">The descriptions per language that has one, ordered like <paramref name="Texts"/>.</param>
/// <param name="Comment">
/// The <c>comment</c> item in the default language, or <see langword="null"/>. Unlike the maps it is not charged as text:
/// only a node writes it, so the caller charges it when it does.
/// </param>
internal sealed record WebTemplateLocalizedTerm(
    string? Text,
    WebTemplateOrderedMap<string> Texts,
    WebTemplateOrderedMap<string> Descriptions,
    string? Comment);
