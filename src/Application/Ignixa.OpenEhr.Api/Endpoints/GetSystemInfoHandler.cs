// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Api.Configuration;
using Medino;
using Microsoft.Extensions.Options;

namespace Ignixa.OpenEhr.Api.Endpoints;

/// <summary>
/// Handles <see cref="GetSystemInfoQuery"/> with <see cref="OpenEhrSystemInfo.For"/>, from the same
/// <see cref="OpenEhrAqlOptions.Enabled"/> that decides whether the <c>/query</c> group is mapped.
/// </summary>
public sealed class GetSystemInfoHandler(IOptions<OpenEhrAqlOptions> aqlOptions) : IRequestHandler<GetSystemInfoQuery, OpenEhrSystemInfo>
{
    private readonly bool _aqlEnabled = (aqlOptions ?? throw new ArgumentNullException(nameof(aqlOptions))).Value.Enabled;

    /// <inheritdoc />
    public Task<OpenEhrSystemInfo> HandleAsync(GetSystemInfoQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        return Task.FromResult(OpenEhrSystemInfo.For(_aqlEnabled));
    }
}
