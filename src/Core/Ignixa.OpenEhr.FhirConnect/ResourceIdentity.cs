// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;

namespace Ignixa.OpenEhr.FhirConnect;

/// <summary>The identity a caller assigns to one top-level resource.</summary>
/// <param name="LogicalId">The resource <c>id</c>; it wins over an id a mapping writes. An invalid id is dropped with an issue.</param>
/// <param name="FullUrl">
/// The entry <c>fullUrl</c>; when null and <paramref name="LogicalId"/> is a UUID, the entry gets <c>urn:uuid:{id}</c>, otherwise none.
/// </param>
[SuppressMessage("Design", "CA1056:URI-like properties should not be strings", Justification = "A fullUrl is FHIR JSON uri text, validated by the Bundle builder.")]
public sealed record ResourceIdentity(string LogicalId, string? FullUrl);
