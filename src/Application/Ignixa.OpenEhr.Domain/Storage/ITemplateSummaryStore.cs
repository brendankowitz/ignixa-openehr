// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain.Templates;

namespace Ignixa.OpenEhr.Domain.Storage;

/// <summary>
/// An optional capability of an <see cref="ITemplateStore"/>: listing a tenant's templates without their OPT bodies, so a
/// listing does not read (or allocate) every template's XML. Only a class that also implements
/// <see cref="ITemplateStore"/> implements it; callers discover it by a type check on the template store they already
/// hold, so the summaries and the records always come from the same store and state.
/// </summary>
/// <remarks>
/// The same rules as <see cref="ITemplateStore"/> apply: tenant scoping, ordinal template ids (trailing whitespace
/// included), singleton lifetime and thread-safety.
/// </remarks>
public interface ITemplateSummaryStore
{
    /// <summary>
    /// Lists the tenant's templates ordered by template id (ordinal): exactly what <see cref="ITemplateStore.ListAsync"/>
    /// would list at the same moment, each as <see cref="TemplateSummary.From"/> of its record. An implementation must
    /// not read the OPT bodies.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="tenantId"/> is the default value.</exception>
    Task<IReadOnlyList<TemplateSummary>> ListSummariesAsync(TenantId tenantId, CancellationToken cancellationToken);
}
