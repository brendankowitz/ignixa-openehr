// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Reading;

/// <summary>What a completed evaluation can establish, independently of its native matches.</summary>
internal enum SourceReadStatus
{
    Complete,
    UnresolvedReference,

    // The read reached a position admission dropped (SourceRejections): something was supplied there, so selecting
    // nothing is not absence. Like an unresolved reference, it rules out absence, not the matches it found.
    RejectedData,

    // Takes precedence over an unresolved reference and rejected data: none of the matches can authorize a write.
    SchemaMiss,
}
