// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Collections.Immutable;
using Ignixa.OpenEhr.Sdt;

namespace Ignixa.OpenEhr.Application.Sdt;

/// <summary>
/// The validated, immutable snapshot of <see cref="SdtOptions"/>. Constructing it validates the options with
/// <see cref="SdtOptionsValidator"/> and copies them, so later changes to the options have no effect.
/// <see cref="OpenEhrApplicationModule"/> constructs it when the container is built, so malformed configuration fails
/// startup. Thread-safe.
/// </summary>
public sealed class SdtSettings
{
    /// <summary>Initializes a new instance of the <see cref="SdtSettings"/> class.</summary>
    /// <exception cref="InvalidOperationException">
    /// The options are invalid. The message lists every failure, each naming the option by its index and field and
    /// never quoting a configured value.
    /// </exception>
    public SdtSettings(SdtOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        IReadOnlyList<string> failures = SdtOptionsValidator.Validate(options);
        if (failures.Count > 0)
        {
            throw new InvalidOperationException(
                "The Sdt options are invalid:" + Environment.NewLine + string.Join(Environment.NewLine, failures));
        }

        // Validated: every row is set and every field is non-null.
        TerminologyRows = [.. options.TerminologyRows.Select(r => new SdtTerminologyRow(r.Group!, r.Language!, r.Code!, r.Display!))];
        MaxElapsedTime = options.MaxElapsedTime;
    }

    /// <summary>
    /// Gets the operator's elapsed-time limit of one simplified-format operation, which every read, write, example and web
    /// template generation is given (<see cref="SdtFormatOptions.MaxElapsedTime"/>, <see cref="WebTemplateOptions.MaxElapsedTime"/>).
    /// </summary>
    public TimeSpan MaxElapsedTime { get; }

    /// <summary>
    /// Gets the operator's terminology rows, in configuration order, which every read and write of a simplified format
    /// resolves context short forms with (<see cref="SdtFormatOptions.TerminologyRows"/>). Empty when none is configured.
    /// </summary>
    public ImmutableArray<SdtTerminologyRow> TerminologyRows { get; }
}
