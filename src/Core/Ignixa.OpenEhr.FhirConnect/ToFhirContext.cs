// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Fhir.DataTypes;

namespace Ignixa.OpenEhr.FhirConnect;

/// <summary>The caller's settings for one <see cref="FhirConnectEngine.ToFhir"/> conversion. Immutable; derive variants with <c>with</c>.</summary>
public sealed record ToFhirContext
{
    /// <summary>Gets the data-type conversion policy; <see cref="ConversionOptions.Default"/> unless set. ToFhir accepts only R4.</summary>
    public ConversionOptions ConversionOptions
    {
        get;
        init => field = value ?? throw new ArgumentNullException(nameof(value));
    } = ConversionOptions.Default;

    /// <summary>
    /// Gets the source of top-level resource ids, or null for none (no resource gets an id and no entry a fullUrl). It is
    /// called once per top-level resource; returning null leaves that resource without an id. The engine never invents
    /// ids: the server supplies deterministic ones (ADR 2612 decision 10).
    /// </summary>
    public Func<ResourceIdRequest, ResourceIdentity?>? ResourceIdProvider { get; init; }

    /// <summary>Gets the token checked before each top-level resource is started.</summary>
    public CancellationToken CancellationToken { get; init; }
}
