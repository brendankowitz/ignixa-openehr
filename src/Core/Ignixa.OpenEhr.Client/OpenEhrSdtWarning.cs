// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
namespace Ignixa.OpenEhr.Client;

/// <summary>
/// One <c>code=count</c> pair of the <c>OpenEhr-Sdt-Warnings</c> response header: how many warnings of
/// <paramref name="Code"/> the server counted. The code is kept as received; see <see cref="OpenEhrSdtWarningCodes"/>.
/// </summary>
public sealed record OpenEhrSdtWarning(string Code, long Count);
