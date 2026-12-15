// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Application.FhirSync;

/// <summary>What a history entry did to its resource.</summary>
internal enum FhirHistoryOperation
{
    /// <summary>A create or an update (<c>POST</c>, <c>PUT</c> or <c>PATCH</c>): the entry carries the resource version.</summary>
    Upsert,

    /// <summary>A delete (<c>DELETE</c>): the entry carries no resource.</summary>
    Delete,
}
