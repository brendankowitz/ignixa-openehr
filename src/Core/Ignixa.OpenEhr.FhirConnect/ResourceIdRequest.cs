// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect;

/// <summary>What identifies one top-level resource a conversion produces, for <see cref="ToFhirContext.ResourceIdProvider"/>.</summary>
/// <param name="CompositionUid">The composition's <c>uid</c> value (a versioned-object uid on a stored composition); null when it has none.</param>
/// <param name="MappingName">
/// The qualified identity <c>context/effective-model/mapping-path</c>. A resource created by the model itself has an
/// empty mapping path. A reference entry's path includes its <c>followedBy</c> and <c>reference</c> ancestry.
/// </param>
/// <param name="OccurrenceKey">The indexed absolute source path followed by <c>#</c> and the one-based invocation ordinal for this mapping and path within the conversion.</param>
public sealed record ResourceIdRequest(string? CompositionUid, string MappingName, string OccurrenceKey);
