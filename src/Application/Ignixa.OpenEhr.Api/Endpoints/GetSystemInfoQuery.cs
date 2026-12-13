// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Medino;

namespace Ignixa.OpenEhr.Api.Endpoints;

/// <summary>
/// Gets the system information document of <c>OPTIONS /</c>. It is an Api query, not an Application one: the document
/// lists the route groups this Api maps (see <see cref="OpenEhrSystemInfo"/>), which only the Api knows.
/// </summary>
public sealed record GetSystemInfoQuery : IRequest<OpenEhrSystemInfo>;
