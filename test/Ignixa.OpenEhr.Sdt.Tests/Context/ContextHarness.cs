// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections;
using System.Text.Json;
using Ignixa.OpenEhr.Sdt.Formats.Binding;
using Ignixa.OpenEhr.Sdt.Formats.Context;
using Ignixa.OpenEhr.Sdt.Formats.Fields;
using Ignixa.OpenEhr.Serialization;

namespace Ignixa.OpenEhr.Sdt.Tests.Context;

/// <summary>
/// Stages a FLAT document and resolves its context, rendering each default as one literal line:
/// <c>target-path attribute-path source canonical-json</c>, and each warning as <c>code path ordinal</c>.
/// </summary>
internal static class ContextHarness
{
    /// <summary>The clock the harness uses unless a test gives its own: 2026-12-18T03:35:35.346Z.</summary>
    public static readonly DateTimeOffset Now = new(2026, 12, 18, 3, 35, 35, 346, TimeSpan.Zero);

    /// <summary>The clock snapshot of <see cref="Now"/>, as the resolver writes it.</summary>
    public const string NowText = "2026-12-18T03:35:35.3460000Z";

    public static ContextOutcome Resolve(WebTemplate template, string flat, SdtFormatOptions? options = null)
    {
        var clock = new CountingClock(Now);
        options = (options ?? new SdtFormatOptions()) with { Clock = options?.Clock is CountingClock given ? given : clock };
        using JsonDocument document = JsonDocument.Parse(flat);
        SdtStagingResult staged = SdtStaging.Flat(document.RootElement, template, options);
        if (!staged.IsSuccess)
        {
            return new ContextOutcome(null, [], staged.Issue, null, (CountingClock)options.Clock);
        }

        try
        {
            SdtContextPlan plan = SdtContextResolver.Resolve(staged.Document, staged.Ledger);
            string[] lines = [.. plan.Targets.SelectMany(target => target.Defaults.Select(value => Line(target.Path, value, staged.Ledger)))];
            string[] warnings = [.. plan.Warnings.Select(warning => $"{warning.Code} {warning.Path} {warning.FieldOrdinal?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "-"}")];
            return new ContextOutcome(lines, warnings, null, plan, (CountingClock)options.Clock);
        }
        catch (SdtRefusalException refusal)
        {
            return new ContextOutcome(null, [], refusal.Issue, null, (CountingClock)options.Clock);
        }
    }

    /// <summary>An error issue with a fixed message.</summary>
    public static SdtIssue Issue(string code, string message, string path = "/", int? ordinal = null, SdtIssueKind? kind = null, (int Start, int Length)? span = null) =>
        new(path, code, message, SdtIssueSeverity.Error, kind, span is { } s ? new SdtSpan(s.Start, s.Length) : null, ordinal);

    public static string Json(object value) => value switch
    {
        string text => JsonSerializer.Serialize(text),
        IList list => "[" + string.Join(",", list.Cast<object>().Select(Json)) + "]",
        _ => OpenEhrJson.Serialize(value),
    };

    private static string Line(string target, SdtContextDefault value, SdtLedger ledger)
    {
        object first = value.Create(ledger);
        object second = value.Create(ledger);
        if (first is not string)
        {
            first.ShouldNotBeSameAs(second);
        }

        return $"{target} {string.Join('/', value.Path)} {value.Source} {Json(first)}";
    }
}
