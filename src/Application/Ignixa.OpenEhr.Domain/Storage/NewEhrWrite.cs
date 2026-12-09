// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Domain.Storage;

/// <summary>
/// Creates the EHR row in the same transaction as its first contribution (EHR create = EHR row, EHR_STATUS
/// version 1 and the contribution).
/// </summary>
public sealed record NewEhrWrite(Guid EhrId, string SystemId, DateTimeOffset TimeCreated);
