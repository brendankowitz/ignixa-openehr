// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
namespace Ignixa.OpenEhr.Application.Tags;

/// <summary>The success of <see cref="DeleteItemTagCommand"/>: how many tags it removed (one per target path the key had).</summary>
/// <param name="Count">The number of tags removed, at least one.</param>
public sealed record ItemTagsDeleted(int Count);
