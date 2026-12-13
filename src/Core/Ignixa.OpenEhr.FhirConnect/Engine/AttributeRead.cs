// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Paths;

namespace Ignixa.OpenEhr.FhirConnect.Engine;

/// <summary>What one targetAttribute selects below one targetRoot occurrence.</summary>
internal sealed record AttributeRead(IReadOnlyList<RmSelection> Values, bool LinksCountAsPresent);
