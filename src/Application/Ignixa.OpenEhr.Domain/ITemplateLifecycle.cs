// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Domain.Templates;

namespace Ignixa.OpenEhr.Domain;

/// <summary>
/// Replaces and deletes a tenant's templates while no stored composition uses them. An optional port of the store that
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
/// never from the writer's objects. Versions are never removed today, so a referenced template stays referenced: only a
/// physical delete of the compositions (a later capability) frees it. Referenced is checked in the same lock or
/// transaction as the replacement or deletion, and that lock or transaction must also be serialised with
/// <see cref="IOpenEhrUnitOfWork.CommitAsync"/> for the tenant and template (see <see cref="IEnforcesTemplateRevisions"/>),
/// so a commit that stores a composition naming the template is either seen by the check or sees the change.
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
    /// <see cref="TemplateChangeResult.Referenced"/>, checked in that order.
    /// </returns>
    /// <exception cref="ArgumentException"><paramref name="tenantId"/> is the default value.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="replacement"/> is null.</exception>
    Task<TemplateChangeResult> ReplaceAsync(TenantId tenantId, TemplateRecord replacement, CancellationToken cancellationToken);

    /// <summary>Deletes the tenant's template <paramref name="templateId"/> when it exists and is not referenced.</summary>
    /// <returns>
    /// <see cref="TemplateChangeResult.Deleted"/> with the template as stored before; otherwise, with nothing changed,
    /// <see cref="TemplateChangeResult.NotFound"/> or <see cref="TemplateChangeResult.Referenced"/>, checked in that order.
    /// </returns>
    /// <exception cref="ArgumentException"><paramref name="tenantId"/> is the default value.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="templateId"/> is null.</exception>
    Task<TemplateChangeResult> DeleteAsync(TenantId tenantId, string templateId, CancellationToken cancellationToken);
}
