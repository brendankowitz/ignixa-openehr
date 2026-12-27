// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Templates;

namespace Ignixa.OpenEhr.Application.Versioning;

/// <summary>
/// The templates one attempt of a command uses, by template id (ordinal): each id is looked up in the
/// <see cref="TemplateCatalog"/> once, at its first use, and that entry (or its absence) is the answer for the rest of
/// the attempt, whatever the catalog publishes meanwhile. Everything the attempt does with a template (decoding a
/// simplified format, the <see cref="TemplateGate"/> check, the revisions stated to the store) therefore uses one text.
/// The distinct ids are bounded before a lookup: an id past <c>maxTemplates</c> is not looked up. Owned by one attempt
/// and used by it alone, one call at a time; not thread-safe. A new attempt gets new pins.
/// </summary>
internal sealed class TemplatePins(TemplateCatalog catalog, TenantId tenantId, int maxTemplates)
{
    private readonly TemplateCatalog _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
    private readonly Dictionary<string, CatalogTemplate?> _pinned = new(StringComparer.Ordinal);

    /// <summary>Gets the tenant whose templates are pinned.</summary>
    public TenantId TenantId { get; } = tenantId;

    /// <summary>
    /// Gets the revision of each pinned template the tenant has, by template id (ordinal): the texts the attempt used,
    /// which the committer states to the store.
    /// </summary>
    public IReadOnlyDictionary<string, TemplateRevision> Revisions =>
        _pinned
            .Where(entry => entry.Value is not null)
            .ToDictionary(entry => entry.Key, entry => entry.Value!.Revision, StringComparer.Ordinal);

    /// <summary>
    /// Returns the pinned template with <paramref name="templateId"/>, looking it up and pinning it at its first use (an
    /// unknown id is pinned as null, so it is not looked up again). <c>WithinLimit</c> is false, and nothing is looked
    /// up, when the id is not pinned and <c>maxTemplates</c> ids already are.
    /// </summary>
    /// <exception cref="OperationCanceledException">The lookup was canceled; nothing is pinned.</exception>
    /// <exception cref="StoredTemplateUnparseableException">The stored text does not parse; nothing is pinned.</exception>
    public async Task<(bool WithinLimit, CatalogTemplate? Template)> GetAsync(string templateId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(templateId);
        if (_pinned.TryGetValue(templateId, out CatalogTemplate? pinned))
        {
            return (true, pinned);
        }

        if (_pinned.Count >= maxTemplates)
        {
            return (false, null);
        }

        CatalogTemplate? template = await _catalog.GetWithRevisionAsync(TenantId, templateId, cancellationToken);
        _pinned.Add(templateId, template);
        return (true, template);
    }
}
