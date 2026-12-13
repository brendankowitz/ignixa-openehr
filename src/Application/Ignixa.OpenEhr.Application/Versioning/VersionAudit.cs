// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
namespace Ignixa.OpenEhr.Application.Versioning;

/// <summary>A version's resolved commit audit and its lifecycle state code.</summary>
internal sealed record VersionAudit(ResolvedAudit Audit, string LifecycleState);