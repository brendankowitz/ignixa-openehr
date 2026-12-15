// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.E2ETests;

/// <summary>
/// The outcome of resolving and probing the stack address. At most one of <paramref name="SkipReason"/> (no stack is
/// there: the tests are skipped) and <paramref name="FailureReason"/> (the tests run and fail with it) is set; neither
/// means a healthy stack.
/// </summary>
/// <param name="BaseUri">The server root without a trailing slash, or null when the configured address is unusable.</param>
/// <param name="SkipReason">Why the stack cannot be reached.</param>
/// <param name="FailureReason">Why the stack, the probe or the configured address is broken: the URL and what was seen, or the variable.</param>
internal sealed record StackTarget(Uri? BaseUri, string? SkipReason, string? FailureReason);
