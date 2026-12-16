// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Web.Tests;

/// <summary>
/// The tests that run the FHIR sync job, or enable the process-wide HTTP EventSources the job refuses to run under: they
/// run one at a time and after every other test, so an EventSource one of them enables never pauses another's job.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ProcessWideHttpEventSources
{
    public const string Name = "FHIR sync job";
}
