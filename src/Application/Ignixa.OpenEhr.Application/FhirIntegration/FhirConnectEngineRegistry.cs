// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Templates;

namespace Ignixa.OpenEhr.Application.FhirIntegration;

/// <summary>
/// The FHIR Connect engine of each tenant (ruling 8): at most one <see cref="FhirConnectTenantEngine"/> per tenant, which
/// <see cref="BootstrapFhirConnectHandler"/> installs at startup and on reload. A single instance shared by every request
/// (the module registers it so). Thread-safe and lock-free: an install replaces the tenant's snapshot in one atomic step,
/// so a reader gets the old snapshot or the new one, never a mix, and keeps the one it read for its whole request.
/// </summary>
/// <remarks>
/// <para>
/// Installs are ordered by the ticket each bootstrap takes when it starts (<see cref="NextTicket"/>): a bootstrap installs
/// its result only when no bootstrap of the tenant that started later has installed one, so two overlapping reloads
/// cannot leave the result of the one that read the files first. A failed bootstrap installs nothing and keeps the
/// engine in place.
/// </para>
/// <para>
/// Each installed engine is kept with the revisions of the templates it was built over (<see cref="InstalledTemplates"/>),
/// which the bootstrap keeps protected while the engine is installed; and the bootstraps of one tenant publish one at a
/// time (<see cref="PublicationGate"/>), so the protection a bootstrap changes always belongs to the engine installed.
/// </para>
/// </remarks>
public sealed class FhirConnectEngineRegistry
{
    private static readonly ImmutableDictionary<string, TemplateRevision> NoTemplates =
        ImmutableDictionary.Create<string, TemplateRevision>(StringComparer.Ordinal);

    private readonly ConcurrentDictionary<TenantId, Entry> _entries = new();

    // One per tenant that has bootstrapped, never disposed: the served tenants are a fixed, configured set.
    private readonly ConcurrentDictionary<TenantId, SemaphoreSlim> _publicationGates = new();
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
    /// Gets the gate the bootstraps of <paramref name="tenantId"/> hold, one at a time, from their check that they are not
    /// superseded (<see cref="IsSuperseded"/>) until their protection and installation are done.
    /// </summary>
    internal SemaphoreSlim PublicationGate(TenantId tenantId) =>
        _publicationGates.GetOrAdd(tenantId, static _ => new SemaphoreSlim(1, 1));

    /// <summary>Whether a bootstrap of <paramref name="tenantId"/> with a later ticket than <paramref name="ticket"/> has installed its result.</summary>
    internal bool IsSuperseded(TenantId tenantId, long ticket) =>
        _entries.TryGetValue(tenantId, out Entry? current) && current.Ticket > ticket;

    /// <summary>
    /// Gets the revisions (by template id, ordinal) of every template the tenant's installed engine was built over; none
    /// when the tenant has no engine.
    /// </summary>
    internal IReadOnlyDictionary<string, TemplateRevision> InstalledTemplates(TenantId tenantId) =>
        _entries.TryGetValue(tenantId, out Entry? current) ? current.Templates : NoTemplates;

    /// <summary>
    /// Installs <paramref name="engine"/> for <paramref name="tenantId"/>, or removes the tenant's engine when it is null,
    /// unless a bootstrap with a later ticket has already installed its result.
    /// </summary>
    /// <param name="tenantId">The tenant.</param>
    /// <param name="ticket">The bootstrap's ticket (<see cref="NextTicket"/>).</param>
    /// <param name="engine">The engine, or null for none.</param>
    /// <param name="templates">
    /// The revisions of the templates <paramref name="engine"/> was built over, by template id (copied); empty for no engine.
    /// </param>
    /// <returns>False, changing nothing, when a later bootstrap's result is installed.</returns>
    internal bool TryInstall(
        TenantId tenantId, long ticket, FhirConnectTenantEngine? engine, IReadOnlyDictionary<string, TemplateRevision> templates)
    {
        var installed = new Entry(ticket, engine, templates.ToImmutableDictionary(StringComparer.Ordinal));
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
    private sealed record Entry(long Ticket, FhirConnectTenantEngine? Engine, ImmutableDictionary<string, TemplateRevision> Templates);
}
