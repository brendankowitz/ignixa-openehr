// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using Ignixa.OpenEhr.Sdt.Examples;
using Ignixa.OpenEhr.Sdt.Tests.Context;

namespace Ignixa.OpenEhr.Sdt.Tests.Examples;

/// <summary>The fixed inputs example tests share: a frozen clock and an operator's terminology rows in the corpus languages.</summary>
internal static class ExampleHarness
{
    /// <summary>The frozen clock instant every example time derives from.</summary>
    public static readonly DateTimeOffset Now = new(2026, 12, 19, 2, 43, 17, 523, TimeSpan.Zero);

    /// <summary>The rows an operator configures: the openEHR groups the example needs, in each corpus language.</summary>
    public static readonly ImmutableArray<SdtTerminologyRow> Rows =
    [
        new("composition category", "en", "433", "event"),
        new("composition category", "en", "431", "persistent"),
        new("composition category", "es", "433", "evento"),
        new("composition category", "es", "431", "persistente"),
        new("composition category", "ru", "433", "событие"),
        new("composition category", "ru", "431", "постоянный"),
        new("composition category", "de", "433", "Ereignis"),
        new("composition category", "de", "431", "persistent"),
        new("setting", "en", "238", "other care"),
        new("instruction states", "en", "524", "initial"),
        new("instruction states", "en", "526", "planned"),
        new("instruction states", "en", "245", "active"),
        new("instruction states", "en", "532", "completed"),
        new("instruction states", "es", "524", "inicial"),
        new("instruction states", "es", "526", "planificado"),
        new("instruction states", "es", "245", "activo"),
        new("instruction states", "es", "532", "completado"),
    ];

    /// <summary>Options with the frozen clock and, unless <paramref name="rows"/> is given, the operator rows.</summary>
    public static SdtFormatOptions Options(ImmutableArray<SdtTerminologyRow>? rows = null, SdtFormatOptions? options = null) =>
        (options ?? new SdtFormatOptions()) with { Clock = new CountingClock(Now), TerminologyRows = rows ?? Rows };

    public static SdtReadResult Generate(WebTemplate template, SdtFormatOptions? options = null) =>
        TemplateExampleGenerator.Generate(template, options ?? Options(), CancellationToken.None);

    /// <summary>Returns the composition of a generated example, failing with its refusal otherwise.</summary>
    public static Rm.Composition Example(this SdtReadResult result) =>
        result.IsSuccess ? result.Composition : throw new ShouldAssertException("Refused: " + result.Issues[0]);

    /// <summary>Returns the refusal of a generation, failing if it produced an example.</summary>
    public static SdtIssue Refusal(this SdtReadResult result)
    {
        result.IsSuccess.ShouldBeFalse();
        return result.Issues.ShouldHaveSingleItem();
    }
}
