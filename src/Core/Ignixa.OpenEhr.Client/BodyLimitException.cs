// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
namespace Ignixa.OpenEhr.Client;

/// <summary>
/// Stops a copy into a <see cref="BoundedBody"/> that is full. Not an <see cref="IOException"/>, which
/// <see cref="HttpContent"/> would wrap as a transport failure. It never leaves the client.
/// </summary>
internal sealed class BodyLimitException() : InvalidOperationException("The body is longer than its limit.");
