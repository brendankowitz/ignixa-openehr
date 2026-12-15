// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Reading;

/// <summary>One <c>Bundle.entry</c> as its namespace sees it: what it claims to be, and whether its resource was read.</summary>
/// <param name="Index">The entry's index in the Bundle.</param>
/// <param name="Resource">The entry's resource, when it was read.</param>
/// <param name="FullUrl">The fullUrl as supplied when it is a string (still to be validated as a fullUrl): the admitted one, or the text of one whose element was not read.</param>
/// <param name="FullUrlUnreadable">Whether admission dropped the supplied fullUrl or part of its primitive metadata. Any surviving or recovered text is a negative claim only, never a target or resolution base.</param>
/// <param name="ClaimedType">For a resource that was not read: its resourceType text, when it has one.</param>
/// <param name="ClaimedId">For a resource that was not read: its id text, when it has one.</param>
/// <param name="IdentityUnknown">Whether the entry has a resource whose type or id cannot be read at all, so it could be anything.</param>
internal sealed record SourceEntry(int Index, SourceResource? Resource, string? FullUrl, bool FullUrlUnreadable, string? ClaimedType, string? ClaimedId, bool IdentityUnknown);
