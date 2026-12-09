// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Concurrent;
using System.Text;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Domain.Templates;
using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Application.Templates;

/// <summary>
/// The provisioned operational templates of every tenant, parsed: each is read from the <see cref="ITemplateStore"/> on its
/// first use and cached by tenant and template id (ordinal), so tenants never see each other's templates. A provisioned
/// template never changes and is never removed, so a cached entry never goes stale; an unknown template is not cached, so
/// one provisioned later is found. Thread-safe. It must share the template store's lifetime and state (the module
/// registers it as a single instance, like the store), since a cached entry is answered without asking the store.
/// </summary>
public sealed class TemplateCatalog(ITemplateStore templates)
{
    private readonly ITemplateStore _templates = templates ?? throw new ArgumentNullException(nameof(templates));
    private readonly ConcurrentDictionary<(TenantId TenantId, string TemplateId), OperationalTemplate> _parsed = new();

    /// <summary>Gets the tenant's template with <paramref name="templateId"/>, or null when the tenant has none.</summary>
    /// <exception cref="OperationalTemplateParseException">
    /// The stored OPT does not parse. Upload parsed it, so this means the store holds XML the parser no longer accepts.
    /// </exception>
    public async Task<OperationalTemplate?> GetAsync(TenantId tenantId, string templateId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(templateId);
        if (_parsed.TryGetValue((tenantId, templateId), out OperationalTemplate? cached))
        {
            return cached;
        }

        TemplateRecord? record = await _templates.GetAsync(tenantId, templateId, cancellationToken);
        return record is null ? null : _parsed.GetOrAdd((tenantId, templateId), Parse(record.OptXml));
    }

    /// <summary>Parses OPT 1.4 XML text, encoded as UTF-8, within the parser's default size limit.</summary>
    /// <exception cref="OperationalTemplateParseException">The text is not a syntactically valid OPT.</exception>
    internal static OperationalTemplate Parse(string optXml)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(optXml));
        return OperationalTemplateParser.Parse(stream);
    }
}
