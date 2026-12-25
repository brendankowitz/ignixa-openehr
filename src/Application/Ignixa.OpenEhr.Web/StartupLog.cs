// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Api.Configuration;
using Ignixa.OpenEhr.Web.Composition;

namespace Ignixa.OpenEhr.Web;

/// <summary>Startup messages about the effective authentication, storage, and purge key posture.</summary>
internal static partial class StartupLog
{
    /// <summary>Warns when the configured authentication mode cannot work or is not authenticating anyone.</summary>
    public static void LogAuthenticationPosture(ILogger logger, OpenEhrAuthenticationOptions options)
    {
        switch (options.Mode)
        {
            case OpenEhrAuthenticationMode.LocalDemo:
                AuthenticationDisabled(logger);
                break;
            case OpenEhrAuthenticationMode.JwtBearer when string.IsNullOrWhiteSpace(options.Authority):
                NoAuthority(logger);
                break;
        }
    }

    [LoggerMessage(
        EventId = 1,
        Level = LogLevel.Warning,
        Message = "OpenEhr:Authentication:Mode is JwtBearer but no Authority is configured: all bearer tokens will be rejected.")]
    private static partial void NoAuthority(ILogger logger);

    [LoggerMessage(
        EventId = 2,
        Level = LogLevel.Warning,
        Message = "OpenEhr:Authentication:Mode is LocalDemo: authentication is disabled and every request runs as 'local-demo'. Development only.")]
    private static partial void AuthenticationDisabled(ILogger logger);

    /// <summary>Warns when the configured store loses its data with the process.</summary>
    public static void LogStoragePosture(ILogger logger, OpenEhrStorageOptions options)
    {
        if (options.IsInMemory)
        {
            InMemoryStorage(logger);
        }
    }

    [LoggerMessage(
        EventId = 3,
        Level = LogLevel.Warning,
        Message = "OpenEhr:Storage:Provider is InMemory: the store is not durable, so every EHR, composition and template is lost when the process stops. Development and tests only.")]
    private static partial void InMemoryStorage(ILogger logger);

    [LoggerMessage(
        EventId = 4,
        Level = LogLevel.Information,
        Message = "Purge keys configured: {Configured}. Key count: {KeyCount}.")]
    internal static partial void PurgeKeyPosture(ILogger logger, bool configured, int keyCount);
}
