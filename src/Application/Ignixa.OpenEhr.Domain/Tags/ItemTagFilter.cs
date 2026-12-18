// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Domain.Tags;

/// <summary>
/// What <see cref="IItemTagStore.ListByEhrAsync"/> selects: each stated text must equal the tag's ordinally (case and
/// accents matter), and a null one matches any tag, so a tag with no value or no target path is never selected by a
/// filter on that attribute.
/// </summary>
/// <param name="Key">The tag key, or null for any.</param>
/// <param name="Value">The tag value, or null for any.</param>
/// <param name="TargetPath">The tag's target path, or null for any.</param>
public sealed record ItemTagFilter(string? Key, string? Value, string? TargetPath);
