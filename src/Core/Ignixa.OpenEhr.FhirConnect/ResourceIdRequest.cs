// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.FhirConnect;

/// <summary>What identifies one top-level resource a conversion produces, for <see cref="ToFhirContext.ResourceIdProvider"/>.</summary>
/// <remarks>For revision-stable exported FHIR ids, hash VersionedObjectUid + MappingName + OccurrenceKey, not the full version UID.</remarks>
/// <param name="CompositionUid">The composition's full <c>uid</c> value, unchanged; null when it has none. On a stored composition this identifies one revision.</param>
/// <param name="MappingName">
/// The qualified identity <c>context/effective-model/mapping-path</c>. A resource created by the model itself has an
/// empty mapping path. A reference entry's path includes its <c>followedBy</c> and <c>reference</c> ancestry.
/// </param>
/// <param name="OccurrenceKey">The indexed absolute source path followed by <c>#</c> and the one-based invocation ordinal for this mapping and path within the conversion.</param>
public sealed record ResourceIdRequest(string? CompositionUid, string MappingName, string OccurrenceKey)
{
    /// <summary>
    /// The revision-independent <see cref="ObjectVersionId.ObjectIdPart"/> of <see cref="CompositionUid"/>,
    /// or null when the full UID is absent or does not parse as an OBJECT_VERSION_ID.
    /// </summary>
    public string? VersionedObjectUid => ObjectVersionId.TryParse(CompositionUid, out var version) ? version.ObjectIdPart : null;
}
