// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Versioning;

namespace Ignixa.OpenEhr.Application.Ehrs;

/// <summary>An EHR with its latest EHR_STATUS version.</summary>
public sealed record EhrView(Guid EhrId, string SystemId, DateTimeOffset TimeCreated, VersionView EhrStatus);