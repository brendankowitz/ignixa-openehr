// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Resolution;

/// <summary>One step of a position in a mapping tree.</summary>
/// <param name="Index">The index in the list the step descends into.</param>
/// <param name="InReference">
/// True when that list is the parent's <c>reference</c> mappings, false for its <c>followedBy</c> mappings
/// (and for the first step, which indexes the top-level list).
/// </param>
internal readonly record struct TreeStep(int Index, bool InReference);
