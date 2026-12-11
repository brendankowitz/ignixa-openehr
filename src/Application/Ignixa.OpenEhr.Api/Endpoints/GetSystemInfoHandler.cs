// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Medino;

namespace Ignixa.OpenEhr.Api.Endpoints;

/// <summary>Handles <see cref="GetSystemInfoQuery"/> with <see cref="OpenEhrSystemInfo.Current"/>.</summary>
public sealed class GetSystemInfoHandler : IRequestHandler<GetSystemInfoQuery, OpenEhrSystemInfo>
{
    /// <inheritdoc />
    public Task<OpenEhrSystemInfo> HandleAsync(GetSystemInfoQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        return Task.FromResult(OpenEhrSystemInfo.Current);
    }
}
