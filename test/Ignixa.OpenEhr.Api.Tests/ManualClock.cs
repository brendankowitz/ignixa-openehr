// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Autofac;

namespace Ignixa.OpenEhr.Api.Tests;

/// <summary>
/// A clock the test sets, registered in place of the Application layer's <see cref="TimeProvider"/> so commit times
/// (and the <c>Last-Modified</c> and <c>time_committed</c> values built from them) are literal. Do not combine with
/// JwtBearer hosts: token lifetimes are checked against the real time.
/// </summary>
internal sealed class ManualClock(DateTimeOffset now) : TimeProvider
{
    /// <summary>The time every commit gets until it is changed.</summary>
    public DateTimeOffset Now { get; set; } = now;

    public override DateTimeOffset GetUtcNow() => Now;

    /// <summary>Registers this clock as the container's <see cref="TimeProvider"/>.</summary>
    public void Register(ContainerBuilder builder) => builder.RegisterInstance(this).As<TimeProvider>();
}
