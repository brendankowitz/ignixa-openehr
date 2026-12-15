// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Diagnostics.CodeAnalysis;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Application.Templates;

/// <summary>
/// The code set membership source (<see cref="ICodeReferenceMembership"/>) of each tenant, which template validation
/// uses to decide a value-set <c>C_CODE_REFERENCE</c> (F94). A tenant has at most one, pinned for the registry's
/// lifetime: what <see cref="TryGet"/> answers for a tenant never changes, so every commit of the tenant is judged against
/// the same code sets. A tenant without one is validated fail-closed (<see cref="ValueSetMembershipPolicy.RequireProvider"/>):
/// a code under a value-set reference is an unsupported constraint, so the composition is not committed. A singleton;
/// implementations must be thread-safe.
/// </summary>
public interface ITenantCodeMembershipRegistry
{
    /// <summary>Gets the membership source pinned for <paramref name="tenantId"/>, if the tenant has one.</summary>
    bool TryGet(TenantId tenantId, [NotNullWhen(true)] out ICodeReferenceMembership? provider);
}
