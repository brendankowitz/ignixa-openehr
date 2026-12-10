// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain;

namespace Ignixa.OpenEhr.Application.Tests;

/// <summary>
/// Answers each call with the next of the given system ids, whatever the tenant, and counts the calls: a provider whose
/// answer changes between two reads, as a reconfigured one could.
/// </summary>
public sealed class SequenceSystemIdProvider(params string[] systemIds) : ISystemIdProvider
{
    public int Calls { get; private set; }

    public string GetSystemId(TenantId tenantId) => systemIds[Math.Min(Calls++, systemIds.Length - 1)];
}
