// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.E2ETests;

/// <summary>A server of the compose stack that the E2E gate resolves and probes.</summary>
/// <param name="Name">The server as the skip and failure reasons name it, for instance <c>openEHR stack</c>.</param>
/// <param name="Variable">The environment variable that sets its base address.</param>
/// <param name="DefaultUrl">The base address used only when <paramref name="Variable"/> is absent.</param>
/// <param name="ProbePath">The path below the base that answers 2xx when the server is up, starting with a slash.</param>
/// <param name="StartCommand">The command, from the repository root, that starts the server; a skip reason names it.</param>
internal sealed record E2EEndpoint(string Name, string Variable, string DefaultUrl, string ProbePath, string StartCommand);
