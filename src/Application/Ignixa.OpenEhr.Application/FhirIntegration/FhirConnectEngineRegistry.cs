// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using Ignixa.OpenEhr.Domain;

namespace Ignixa.OpenEhr.Application.FhirIntegration;

/// <summary>
/// The FHIR Connect engine of each tenant (ruling 8): at most one <see cref="FhirConnectTenantEngine"/> per tenant, which
/// <see cref="BootstrapFhirConnectHandler"/> installs at startup and on reload. A single instance shared by every request
/// (the module registers it so). Thread-safe and lock-free: an install replaces the tenant's snapshot in one atomic step,
/// so a reader gets the old snapshot or the new one, never a mix, and keeps the one it read for its whole request.
/// </summary>
/// <remarks>
/// Installs are ordered by the ticket each bootstrap takes when it starts (<see cref="NextTicket"/>): a bootstrap installs
/// its result only when no bootstrap of the tenant that started later has installed one, so two overlapping reloads
/// cannot leave the result of the one that read the files first. A failed bootstrap installs nothing and keeps the
/// engine in place.
/// </remarks>
public sealed class FhirConnectEngineRegistry
{
    private readonly ConcurrentDictionary<TenantId, Entry> _entries = new();
    private long _lastTicket;

    /// <summary>Gets the engine of <paramref name="tenantId"/>, if a bootstrap installed one.</summary>
    public bool TryGet(TenantId tenantId, [NotNullWhen(true)] out FhirConnectTenantEngine? engine)
    {
        engine = _entries.TryGetValue(tenantId, out Entry? entry) ? entry.Engine : null;
        return engine is not null;
    }

    /// <summary>Takes the ticket of a bootstrap that is starting: greater than every ticket taken before it.</summary>
    internal long NextTicket() => Interlocked.Increment(ref _lastTicket);

    /// <summary>
    /// Installs <paramref name="engine"/> for <paramref name="tenantId"/>, or removes the tenant's engine when it is null,
    /// unless a bootstrap with a later ticket has already installed its result.
    /// </summary>
    /// <returns>False, changing nothing, when a later bootstrap's result is installed.</returns>
    internal bool TryInstall(TenantId tenantId, long ticket, FhirConnectTenantEngine? engine)
    {
        var installed = new Entry(ticket, engine);
        while (true)
        {
            if (!_entries.TryGetValue(tenantId, out Entry? current))
            {
                if (_entries.TryAdd(tenantId, installed))
                {
                    return true;
                }
            }
            else if (current.Ticket > ticket)
            {
                return false;
            }
            else if (_entries.TryUpdate(tenantId, installed, current))
            {
                return true;
            }
        }
    }

    // A null engine records a bootstrap that found no configuration for the tenant, so an older bootstrap finishing later
    // cannot reinstate the engine it built.
    private sealed record Entry(long Ticket, FhirConnectTenantEngine? Engine);
}
