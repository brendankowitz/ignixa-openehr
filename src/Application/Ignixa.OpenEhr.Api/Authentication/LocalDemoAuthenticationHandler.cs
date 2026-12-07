// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Security.Claims;
using System.Text.Encodings.Web;
using Ignixa.OpenEhr.Api.Configuration;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Ignixa.OpenEhr.Api.Authentication;

/// <summary>
/// Authenticates every request as the fixed <c>local-demo</c> principal. Startup validation limits LocalDemo mode to the
/// Development environment; as defense in depth the handler itself returns no result unless the mode is LocalDemo and the
/// host environment is Development, so naming this scheme explicitly cannot bypass authentication elsewhere.
/// </summary>
public sealed class LocalDemoAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IOptions<OpenEhrAuthenticationOptions> settings,
    IHostEnvironment environment)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    /// <summary>The name of the fixed principal.</summary>
    public const string PrincipalName = "local-demo";

    /// <inheritdoc />
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (settings.Value.Mode != OpenEhrAuthenticationMode.LocalDemo || !environment.IsDevelopment())
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        var identity = new ClaimsIdentity([new Claim(ClaimTypes.Name, PrincipalName)], Scheme.Name);
        var ticket = new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name);

        return Task.FromResult(AuthenticateResult.Success(ticket));
    }
}
