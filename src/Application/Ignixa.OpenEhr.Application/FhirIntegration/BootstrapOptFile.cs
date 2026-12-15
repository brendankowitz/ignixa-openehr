// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Application.FhirIntegration;

/// <summary>An OPT file <see cref="BootstrapOptFiles"/> read: its name relative to the tenant folder (<c>templates/{file}</c>) and its text.</summary>
internal sealed record BootstrapOptFile(string Name, string Text);
