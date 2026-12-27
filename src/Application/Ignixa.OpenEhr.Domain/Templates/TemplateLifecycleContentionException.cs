// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Domain.Templates;

/// <summary>The hosted template lifecycle could not acquire a tenant write lock.</summary>
public sealed class TemplateLifecycleContentionException()
    : TimeoutException("SQL template lifecycle could not acquire the tenant write lock.");
