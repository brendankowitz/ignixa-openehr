// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.E2ETests;

/// <summary>
/// The xUnit collection for tests that change a process-wide network setting (<c>HttpClient.DefaultProxy</c>). It runs
/// alone, so no other test sends a request while the setting is changed.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ProcessWideNetworkSettings
{
    public const string Name = "Process-wide network settings";
}
