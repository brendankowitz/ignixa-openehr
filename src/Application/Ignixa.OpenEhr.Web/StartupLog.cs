// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Api.Configuration;

namespace Ignixa.OpenEhr.Web;

/// <summary>Startup messages about the effective authentication posture.</summary>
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
}
