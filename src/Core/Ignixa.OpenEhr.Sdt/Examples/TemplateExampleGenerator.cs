// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using System.Text.Json;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Sdt.Formats.Binding;
using Ignixa.OpenEhr.Sdt.Formats.Construction;
using Ignixa.OpenEhr.Sdt.Formats.Context;
using Ignixa.OpenEhr.Sdt.Formats.Fields;
using Ignixa.OpenEhr.Sdt.Formats.Values;

namespace Ignixa.OpenEhr.Sdt.Examples;

/// <summary>
/// Generates the required example of a template (ITS-REST <c>/example</c>, <c>type=input</c>,
/// <c>detail_level=required</c>): one composition with only what the template and the RM require, valid against the
/// source operational template, and committable as it is. Part of C-SDT@1.
/// </summary>
/// <remarks>
/// <para>
/// The example is not built by a second RM builder: generation plans typed fields (parsed key expressions and their
/// values) and feeds them to the same staging, context resolution and materialization a FLAT read uses, so the example is
/// exactly what reading those fields produces. The result is that read's: the composition and its warnings, or exactly one
/// refusal and no composition. A refusal is a fixed message and a stable code, never text from the template; see the
/// package README ("Examples") for the rules, the codes and the limits.
/// </para>
/// <para>
/// The limits are the lesser of the caller's <see cref="SdtFormatOptions"/> and the example caps below, for the whole
/// call; work and size are charged before repeats are expanded, alternatives scanned or values built. Every call is
/// independent and thread-safe; the composition is a fresh graph the caller owns. It has no uid and no patient data:
/// the composer is synthetic, the subject is the record's own (<c>PARTY_SELF</c>), and every time is the frozen
/// <see cref="SdtFormatOptions.Clock"/> in UTC (event times add the template's offsets to it).
/// </para>
/// </remarks>
public static class TemplateExampleGenerator
{
    /// <summary>The example cap on nesting (<c>depth-limit</c>).</summary>
    public const int MaxDepth = 64;

    /// <summary>The example cap on planned occurrences, staged objects and materialized RM objects together (<c>node-limit</c>).</summary>
    public const int MaxNodes = 10_000;

    /// <summary>The example cap on generated and copied text, in UTF-16 code units (<c>text-limit</c>).</summary>
    public const long MaxTextCharacters = 1024 * 1024;

    /// <summary>The example cap on work units (<c>work-limit</c>).</summary>
    public const int MaxWorkUnits = 1_000_000;

    /// <summary>The example cap on encoded bytes: the field values as UTF-8 JSON, and the bound a host renders the example within (<c>output-limit</c>).</summary>
    public const int MaxEncodedBytes = 10 * 1024 * 1024;

    /// <summary>
    /// Generates the required example of <paramref name="webTemplate"/>, a web template this package generated (it keeps
    /// its source operational template).
    /// </summary>
    /// <param name="webTemplate">The web template of the template.</param>
    /// <param name="options">
    /// The limits (capped as above), the clock read once for every time, the terminology rows a coded value of an
    /// openEHR group (category, setting, ISM state) takes its code or display from where the template has none, and the
    /// elapsed-time limit, work clock and token of <see cref="SdtFormatOptions.MaxElapsedTime"/>, measured from the
    /// start of this call across planning, staging and materialization.
    /// </param>
    /// <param name="cancellationToken">
    /// Observed on every charge (before the options token), between occurrences and pipeline stages, and before the
    /// example or a refusal is returned.
    /// </param>
    /// <returns>The example and its warnings, or one refusal; an expired elapsed time is the <c>work-limit</c> refusal.</returns>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    /// <exception cref="OperationCanceledException">
    /// <paramref name="cancellationToken"/> or <see cref="SdtFormatOptions.CancellationToken"/> was canceled; it carries that token.
    /// </exception>
    public static SdtReadResult Generate(WebTemplate webTemplate, SdtFormatOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(webTemplate);
        ArgumentNullException.ThrowIfNull(options);
        cancellationToken.ThrowIfCancellationRequested();
        var ledger = new SdtLedger(Capped(options), cancellationToken);
        SdtReadResult result;
        try
        {
            ledger.ThrowIfCanceled();

            // The reader's root rule: a template without its source, or one whose root is the context prefix, has no example.
            SdtRootAdmission.Admit(webTemplate, ledger);

            // The template validator reports a template's own parser warnings against every composition: none is valid.
            if (webTemplate.Source!.Issues.Count > 0)
            {
                throw SdtRefusals.Refuse(SdtIssueCodes.UnsupportedTemplate, SdtIssueCodes.UnsupportedTemplateMessage, ordinal: null);
            }

            IReadOnlyList<ExampleField> fields = new ExampleBuilder(webTemplate, ledger, cancellationToken).Build();
            cancellationToken.ThrowIfCancellationRequested();
            result = Read(webTemplate, fields, ledger, cancellationToken);
            ledger.Poll();
        }
        catch (SdtRefusalException refusal)
        {
            ledger.ThrowIfCanceled();

            // The refusal is about the template, not a field anyone supplied: no field ordinal or key span is reported,
            // and it is always at the root, since a reading path (an RM path, or a key built from the template's ids)
            // can quote the template.
            SdtIssue issue = refusal.Issue;
            result = new SdtReadResult(new SdtIssue(SdtIssueCodes.RootPath, issue.Code, issue.Message, issue.Severity, issue.Kind));
        }

        // Whichever stage decided last, the example or a refusal, a canceled request is not answered.
        cancellationToken.ThrowIfCancellationRequested();
        return result;
    }

    /// <summary>The caller's options with each example cap applied.</summary>
    internal static SdtFormatOptions Capped(SdtFormatOptions options) => options with
    {
        MaxDepth = Math.Min(options.MaxDepth, MaxDepth),
        MaxNodes = Math.Min(options.MaxNodes, MaxNodes),
        MaxTextCharacters = Math.Min(options.MaxTextCharacters, MaxTextCharacters),
        MaxWorkUnits = Math.Min(options.MaxWorkUnits, MaxWorkUnits),
        MaxOutputBytes = Math.Min(options.MaxOutputBytes, MaxEncodedBytes),
    };

    /// <summary>Encodes the planned values once, then stages, resolves and materializes the fields as a FLAT read does.</summary>
    private static SdtReadResult Read(WebTemplate template, IReadOnlyList<ExampleField> fields, SdtLedger ledger, CancellationToken cancellationToken)
    {
        using JsonDocument values = Encode(fields, ledger);

        // Parsing the encoded values back is one opaque call over up to the output cap; it is polled once it returns.
        ledger.Poll();
        cancellationToken.ThrowIfCancellationRequested();
        var driver = new SdtStagingDriver(new SdtContext(template, SdtShape.Flat, ledger));
        int ordinal = 0;
        foreach (JsonElement value in values.RootElement.EnumerateArray())
        {
            driver.Stage(new SdtField(fields[ordinal].Key, value, ordinal));
            ordinal++;
        }

        SdtStagedDocument staged = driver.Complete();
        cancellationToken.ThrowIfCancellationRequested();
        SdtContextPlan plan = SdtContextResolver.Resolve(staged, ledger);
        cancellationToken.ThrowIfCancellationRequested();
        (Composition composition, ImmutableArray<SdtIssue> warnings) = SdtMaterializer.Materialize(staged, plan, ledger);
        return new SdtReadResult(composition, warnings);
    }

    /// <summary>
    /// Writes every value into one JSON array, refusing <c>output-limit</c> as soon as the encoded bytes pass
    /// <see cref="SdtFormatOptions.MaxOutputBytes"/> (each value is charged as text before it is written). A string is
    /// written in segments, each checked as it is written, into a buffer that never grows past the cap and 8 KiB, so
    /// one large value is refused before the buffer grows to its size.
    /// </summary>
    private static JsonDocument Encode(IReadOnlyList<ExampleField> fields, SdtLedger ledger)
    {
        int limit = ledger.Options.MaxOutputBytes;
        var buffer = new ExampleBuffer(limit);
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartArray();
            foreach (ExampleField field in fields)
            {
                ledger.ChargeWork(1);
                if (field.Value is { Kind: SdtValueTokenKind.String, Text: { } text })
                {
                    WriteSegmented(writer, text, limit);
                }
                else
                {
                    field.Value.WriteTo(writer, SdtIssueCodes.RootPath);
                }

                writer.Flush();
                CheckOutput(writer.BytesCommitted, limit);
            }

            writer.WriteEndArray();
            writer.Flush();
            CheckOutput(writer.BytesCommitted, limit);
        }

        // The decode is opaque: polled immediately before it starts, and by the caller as soon as it returns.
        ledger.Poll();
        return JsonDocument.Parse(buffer.WrittenMemory);
    }

    /// <summary>Writes <paramref name="text"/> as one JSON string, <see cref="ExampleBuffer.Segment"/> characters at a time, never splitting a surrogate pair.</summary>
    private static void WriteSegmented(Utf8JsonWriter writer, string text, int limit)
    {
        ReadOnlySpan<char> rest = text;
        do
        {
            int length = Math.Min(rest.Length, ExampleBuffer.Segment);
            if (length < rest.Length && char.IsHighSurrogate(rest[length - 1]))
            {
                length--;
            }

            writer.WriteStringValueSegment(rest[..length], isFinalSegment: length == rest.Length);
            rest = rest[length..];
            writer.Flush();
            CheckOutput(writer.BytesCommitted, limit);
        }
        while (!rest.IsEmpty);
    }

    private static void CheckOutput(long written, int limit)
    {
        if (written > limit)
        {
            throw SdtLedger.Exceeded(SdtIssueCodes.OutputLimit, ordinal: null);
        }
    }
}
