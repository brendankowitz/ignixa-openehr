// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.E2ETests;

/// <summary>
/// The outcome of resolving and probing the stack address. At most one of <paramref name="SkipReason"/> (the tests are
/// skipped) and <paramref name="UnhealthyReason"/> (the tests run and fail with it) is set; neither means a healthy stack.
/// </summary>
/// <param name="BaseUri">The server root without a trailing slash, or null when the configured address is unusable.</param>
/// <param name="SkipReason">Why the stack cannot be reached or the address is unusable.</param>
/// <param name="UnhealthyReason">Why a stack that answered is not healthy: the URL and the status it returned.</param>
internal sealed record StackTarget(Uri? BaseUri, string? SkipReason, string? UnhealthyReason);
