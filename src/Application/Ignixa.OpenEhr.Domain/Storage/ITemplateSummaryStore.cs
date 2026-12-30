// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain.Templates;

namespace Ignixa.OpenEhr.Domain.Storage;

/// <summary>
/// The listing of an <see cref="ITemplateStore"/>: a tenant's templates without their OPT bodies, so that a listing does
/// not read (or allocate) every template's XML. Every template store implements it, so the summaries and the records
/// always come from the same store and state.
/// </summary>
/// <remarks>
/// The same rules as <see cref="ITemplateStore"/> apply: tenant scoping, ordinal template ids (trailing whitespace
/// included), singleton lifetime and thread-safety.
/// </remarks>
public interface ITemplateSummaryStore
{
    /// <summary>
    /// Lists the tenant's templates ordered by template id (ordinal), each as <see cref="TemplateSummary.From"/> of
    /// the record <see cref="ITemplateStore.GetAsync"/> would get at the same moment. An implementation must not read the
    /// OPT bodies.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="tenantId"/> is the default value.</exception>
    Task<IReadOnlyList<TemplateSummary>> ListSummariesAsync(TenantId tenantId, CancellationToken cancellationToken);
}
