// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Collections.Frozen;
using Ignixa.OpenEhr.FhirConnect;

namespace Ignixa.OpenEhr.Application.FhirIntegration;

/// <summary>
/// One tenant's FHIR Connect engine as a bootstrap built it (see <see cref="BootstrapFhirConnectHandler"/>), with the
/// template ids it can map FHIR to. Immutable, so a request that read it keeps a consistent engine and template set even
/// while a reload replaces it in the <see cref="FhirConnectEngineRegistry"/>.
/// </summary>
public sealed class FhirConnectTenantEngine
{
    /// <summary>Initializes a new instance of the <see cref="FhirConnectTenantEngine"/> class.</summary>
    /// <param name="engine">The engine, built over the tenant's mappings and bootstrapped templates.</param>
    /// <param name="templateIds">The template ids the engine maps to; copied, compared ordinally.</param>
    public FhirConnectTenantEngine(FhirConnectEngine engine, IEnumerable<string> templateIds)
    {
        ArgumentNullException.ThrowIfNull(engine);
        ArgumentNullException.ThrowIfNull(templateIds);
        Engine = engine;
        TemplateIds = templateIds.ToFrozenSet(StringComparer.Ordinal);
    }

    /// <summary>Gets the engine. It keeps no state between calls, so requests share it.</summary>
    public FhirConnectEngine Engine { get; }

    /// <summary>
    /// Gets the ids (ordinal) of the templates the engine maps FHIR to: each is an OPT bootstrapped for the tenant that a
    /// loaded root context of the tenant's mappings names (ruling 2). A bootstrapped OPT no root context names is given to
    /// the engine but is not listed, since no conversion can produce it.
    /// </summary>
    public IReadOnlySet<string> TemplateIds { get; }
}
