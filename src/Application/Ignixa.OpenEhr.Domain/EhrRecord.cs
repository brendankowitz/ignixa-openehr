// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Domain;

/// <summary>An EHR as stored. <paramref name="EhrStatusUid"/> is the versioned-object uid of its single EHR_STATUS.</summary>
public sealed record EhrRecord(Guid EhrId, string SystemId, DateTimeOffset TimeCreated, Guid EhrStatusUid);
