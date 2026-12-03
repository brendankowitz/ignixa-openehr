// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Ignixa.OpenEhr.Api.Routing;

/// <summary>
/// Route constraint <c>openEhrTenantId</c>: accepts only a canonical positive integer (ASCII digits, no leading zero,
/// at least 1, fits an <see cref="int"/>). Tenant 0 and every non-canonical spelling of a tenant id never match a route.
/// </summary>
public sealed class OpenEhrTenantIdRouteConstraint : IRouteConstraint
{
    /// <summary>The name the constraint is registered under in <see cref="RouteOptions"/>.</summary>
    public const string Name = "openEhrTenantId";

    /// <inheritdoc />
    public bool Match(HttpContext? httpContext, IRouter? route, string routeKey, RouteValueDictionary values, RouteDirection routeDirection)
    {
        ArgumentNullException.ThrowIfNull(values);

        if (!values.TryGetValue(routeKey, out object? value))
        {
            return false;
        }

        string? text = Convert.ToString(value, CultureInfo.InvariantCulture);

        // NumberStyles.None still accepts trailing NULs, so explicitly require ASCII digits.
        return text is { Length: > 0 }
            && text[0] is >= '1' and <= '9'
            && int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out _)
            && text.All(char.IsAsciiDigit);
    }
}
