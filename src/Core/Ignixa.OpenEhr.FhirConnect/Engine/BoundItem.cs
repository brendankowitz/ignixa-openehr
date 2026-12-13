// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Engine;

// PathReader emits an ordinal for every container element, counted among siblings with the same emitted id.
// This identifies an occurrence even for a non-Locatable element or a primitive boxed anew on each read.
internal readonly record struct BoundItem(string? NodeId, int Ordinal);
