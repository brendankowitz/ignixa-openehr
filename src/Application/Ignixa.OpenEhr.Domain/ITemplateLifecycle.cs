// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Domain.Templates;

namespace Ignixa.OpenEhr.Domain;

/// <summary>
/// Replaces and deletes a tenant's templates while no stored composition uses them and no owner protects them. An optional port of the store that
/// implements <see cref="ITemplateStore"/>: the application finds it on that store instance
/// (<c>templates as ITemplateLifecycle</c>), and refuses to replace or delete templates (and keeps refusing a re-upload of
/// a taken template id with different text) unless the store has it and its unit of work declares
/// <see cref="IEnforcesTemplateRevisions"/>. Implementations are singletons and must be thread-safe (see
/// <see cref="ITemplateStore"/>); data is tenant-scoped, so nothing one tenant stores blocks or changes another's
/// template. Template ids compare ordinally, trailing whitespace included, as for <see cref="ITemplateStore"/>.
/// </summary>
/// <remarks>
/// <para>
/// A template is <em>referenced</em> while some COMPOSITION version stored in the tenant, in any EHR and at any point of
/// its history (an older version of a composition since updated to another template, and the versions before the
/// deletion of a logically deleted composition, included), names its template id, ordinally, as
/// <c>archetype_details.template_id</c>. The store reads the id from its own snapshot of each version as it stored it,
/// never from the writer's objects. Only a physical delete (<see cref="IPhysicalDelete"/>) removes versions, so a
/// referenced template stays referenced until every COMPOSITION version naming it is physically deleted. Referenced is checked in the same lock or
/// transaction as the replacement or deletion, and that lock or transaction must also be serialised with
/// <see cref="IOpenEhrUnitOfWork.CommitAsync"/> for the tenant and template (see <see cref="IEnforcesTemplateRevisions"/>),
/// so a commit that stores a composition naming the template is either seen by the check or sees the change.
/// </para>
/// <para>
/// A template is also <em>protected</em> while some owner's protected set names it (<see cref="ProtectAsync"/>,
/// <see cref="ProvisionAsync"/>): the FHIR integration's bootstrap protects every template the tenant's FHIR Connect
/// engine was built over, so that nothing the engine depends on is replaced or deleted under it, and reserves the templates
/// a reload provisions for that reload from the moment they are stored. A protected template is refused exactly as a
/// referenced one: <see cref="TemplateChangeResult.Referenced"/> covers both, composition references and an owner's
/// protection, checked in the same lock or transaction. Protected sets are kept apart
/// from the references: releasing a protection never frees a template a stored composition names. A persistent store keeps
/// them across restarts, so its host must reconcile them at start: an owner whose dependency is gone (for the FHIR
/// integration, a served tenant without it, and any reload's pending owner a crash left) is released by the host, since
/// nothing else releases it.
/// </para>
/// <para>
/// It is not in the <c>Ignixa.OpenEhr.Domain.Storage</c> namespace, whose interfaces every storage provider registers: a
/// store implements it once it subscribes to the DataLayer test support's opt-in <c>TemplateLifecycleContractTests</c>
/// suite (the in-memory store does; the SQL Server store does not yet).
/// </para>
/// </remarks>
public interface ITemplateLifecycle
{
    /// <summary>
    /// Replaces the tenant's template with <paramref name="replacement"/>'s template id by <paramref name="replacement"/>
    /// (its text, metadata and <see cref="TemplateRecord.CreatedTimestamp"/>, which the caller sets) when it exists, its
    /// text differs, and it is not referenced. The text comparison is part of the same atomic decision, so concurrent
    /// replacements by one text write it once, and a later one by the same text succeeds even once a composition uses it.
    /// </summary>
    /// <returns>
    /// <see cref="TemplateChangeResult.Replaced"/> with the template as stored before; otherwise, with nothing changed,
    /// <see cref="TemplateChangeResult.NotFound"/> (the tenant has no such template),
    /// <see cref="TemplateChangeResult.Unchanged"/> with the template as stored (its text is ordinal-equal to the
    /// replacement's; the stored record, created timestamp included, is kept whether or not it is referenced) or
    /// <see cref="TemplateChangeResult.Referenced"/> (referenced or protected), checked in that order.
    /// </returns>
    /// <exception cref="ArgumentException"><paramref name="tenantId"/> is the default value.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="replacement"/> is null.</exception>
    Task<TemplateChangeResult> ReplaceAsync(TenantId tenantId, TemplateRecord replacement, CancellationToken cancellationToken);

    /// <summary>
    /// Deletes the tenant's template <paramref name="templateId"/> when it exists and is neither referenced nor protected.
    /// </summary>
    /// <returns>
    /// <see cref="TemplateChangeResult.Deleted"/> with the template as stored before; otherwise, with nothing changed,
    /// <see cref="TemplateChangeResult.NotFound"/> or <see cref="TemplateChangeResult.Referenced"/> (referenced or
    /// protected), checked in that order.
    /// </returns>
    /// <exception cref="ArgumentException"><paramref name="tenantId"/> is the default value.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="templateId"/> is null.</exception>
    Task<TemplateChangeResult> DeleteAsync(TenantId tenantId, string templateId, CancellationToken cancellationToken);

    /// <summary>
    /// Replaces <paramref name="owner"/>'s protected set of the tenant's templates by exactly the template ids of
    /// <paramref name="templates"/>, provided each exists with exactly the stated revision (<see cref="TemplateRevision.Of"/>
    /// of its stored text); otherwise nothing changes. Atomic, in the lock or transaction <see cref="ReplaceAsync"/> and
    /// <see cref="DeleteAsync"/> take, so a template is never changed between its check here and its protection, and
    /// idempotent: protecting the same set again changes nothing. An empty map releases the owner. Owners compare
    /// ordinally and are independent: a template stays protected while any owner's set names it. Calls for one tenant and
    /// owner replace the whole set one at a time, an empty release included (per-template locks alone do not serialise two
    /// calls naming disjoint templates), and each is serialised with the replacements and deletions of every template its
    /// old or new set names; a tenant-wide exclusive lock does both.
    /// </summary>
    /// <param name="tenantId">The tenant.</param>
    /// <param name="owner">The owner of the protected set, for example <c>fhir-connect</c>; not empty.</param>
    /// <param name="templates">The template ids (ordinal) to protect, with the revision each must have; read once.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>
    /// <see cref="TemplateProtectionResult.IsSuccess"/> when the set was replaced; otherwise, with nothing changed, the
    /// template ids the tenant has not or has with another revision, in ordinal order.
    /// </returns>
    /// <exception cref="ArgumentException">
    /// <paramref name="tenantId"/> is the default value, or <paramref name="owner"/> is empty.
    /// </exception>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="owner"/> or <paramref name="templates"/> is null, or a revision of <paramref name="templates"/> is.
    /// </exception>
    Task<TemplateProtectionResult> ProtectAsync(
        TenantId tenantId, string owner, IReadOnlyDictionary<string, TemplateRevision> templates, CancellationToken cancellationToken);

    /// <summary>
    /// Stores and reserves for <paramref name="owner"/>, in one atomic step, the templates an owner depends on and may have
    /// to add, so that none of them can be changed between its insertion and its use: for each record, in the lock or
    /// transaction <see cref="ReplaceAsync"/>, <see cref="DeleteAsync"/> and <see cref="ProtectAsync"/> take, a template
    /// the tenant does not have is stored (as <see cref="ITemplateStore.AddAsync"/> stores it) and its id added to the
    /// owner's protected set (<see cref="TemplateProvisionOutcome.Added"/>); one the tenant has with the revision of the
    /// record's text (<see cref="TemplateRevision.Of"/>) is added to the set, its stored record kept
    /// (<see cref="TemplateProvisionOutcome.Existing"/>); one the tenant has with another revision changes nothing
    /// (<see cref="TemplateProvisionOutcome.Differs"/>), so a template the tenant had before is never claimed unless it is
    /// the same text. The other records of the call apply whatever one of them answers: the caller that cannot use a
    /// partial result releases the owner (<see cref="ProtectAsync"/> with an empty map), which removes only that owner's
    /// reservation; the templates it added stay stored, protected afterwards only if another owner's set names them or a
    /// stored composition references them. The owner's set only grows here; <see cref="ProtectAsync"/> replaces or releases it, and the
    /// serialisation <see cref="ProtectAsync"/> requires per tenant and owner applies here too.
    /// </summary>
    /// <param name="tenantId">The tenant.</param>
    /// <param name="owner">The owner of the protected set; not empty.</param>
    /// <param name="templates">The templates (ids ordinal, each once); read once.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>One outcome per record, in the order of <paramref name="templates"/>.</returns>
    /// <exception cref="ArgumentException">
    /// <paramref name="tenantId"/> is the default value, <paramref name="owner"/> is empty, or two records of
    /// <paramref name="templates"/> have one template id; nothing changed.
    /// </exception>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="owner"/> or <paramref name="templates"/> is null, or a record of <paramref name="templates"/> is.
    /// </exception>
    Task<TemplateProvisionResult> ProvisionAsync(
        TenantId tenantId, string owner, IReadOnlyList<TemplateRecord> templates, CancellationToken cancellationToken);
}
