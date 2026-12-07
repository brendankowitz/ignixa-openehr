// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Fhir.DataTypes;

/// <summary>
/// Proportion data: IG mapping <c>dv-proportion-to-ratio</c>, outbound only. A Ratio cannot say which
/// proportion kind it is, so the inbound direction is unmapped by the IG.
/// </summary>
/// <remarks>
/// Proportion kinds (<c>type</c>): 0 ratio, 1 unitary (denominator 1), 2 percent (denominator 100),
/// 3 fraction and 4 integer-and-fraction. The kind, and with it the fraction display directive of kinds 3
/// and 4, has no FHIR home and is reported as dropped rather than carried in an extension.
/// </remarks>
public sealed partial class DataTypeConverter
{
    private const string FhirRatio = "Ratio";
    private const string RmDvProportion = "DV_PROPORTION";
    private const string ProportionRow = "dv-proportion-to-ratio#dv-proportion.";

    private static ConversionResult<FhirValue> ProportionToFhir(DvProportion source, ConversionOptions options)
    {
        const string path = RmDvProportion;
        List<ConversionIssue> issues = [];
        if (!double.IsFinite(source.Numerator))
        {
            AddFatal(issues, $"{path}.numerator", ProportionRow + "numerator", $"numerator {source.Numerator} is not a finite number.");
        }

        if (!double.IsFinite(source.Denominator) || source.Denominator == 0)
        {
            AddFatal(issues, $"{path}.denominator", ProportionRow + "denominator", $"denominator {source.Denominator} is not a finite, non-zero number.");
        }
        else if ((source.Type == 1 && source.Denominator != 1) || (source.Type == 2 && source.Denominator != 100))
        {
            AddFatal(issues, $"{path}.denominator", ProportionRow + "denominator", $"A proportion of type {source.Type} requires denominator {(source.Type == 1 ? 1 : 100)}, not {source.Denominator}.");
        }

        if (source.Type is < 0 or > 4)
        {
            AddFatal(issues, $"{path}.type", ProportionRow + "type", $"type {source.Type} is not a proportion kind (0..4).");
        }
        else
        {
            var kindLoss = source.Type is 3 or 4 ? " Its fraction display directive has no FHIR home either and was not carried." : string.Empty;
            AddWarning(issues, $"{path}.type", ProportionRow + "type", $"Ratio cannot say which proportion kind it holds, so type {source.Type} was not carried.{kindLoss}");
        }

        if (source.Type is 3 or 4 && !(IsWhole(source.Numerator) && IsWhole(source.Denominator)))
        {
            AddFatal(issues, $"{path}.type[fraction]", ProportionRow + "type", "A fraction needs a whole numerator and denominator.");
        }

        if (source.Precision < -1)
        {
            AddFatal(issues, $"{path}.precision", ProportionRow + "precision", $"precision {source.Precision} is below -1, the RM's 'unlimited'.");
        }

        ReportQuantifiedDrops(source, path, accuracyRow: null, issues);
        ReportOrderedDrops(source, path, normalRangeRow: null, otherReferenceRangesRow: null, normalStatusRow: null, issues);
        return FhirOutcome(FhirRatio, options, issues, () =>
        {
            JsonObject numerator = new() { ["value"] = source.Numerator };
            if (source.Precision >= 0)
            {
                numerator["extension"] = new JsonArray(PrecisionExtension(source.Precision.Value));
            }

            return new JsonObject
            {
                ["numerator"] = numerator,
                ["denominator"] = new JsonObject { ["value"] = source.Denominator },
            };
        });
    }

    private static ConversionResult<object> ProportionToOpenEhr(FhirValue source) =>
        Fatal<object>(source.FhirType, ProportionRow + "type", "A Ratio does not say which DV_PROPORTION type it is, so no DV_PROPORTION can be produced.");

    private static bool IsWhole(double value) => double.IsFinite(value) && Math.Abs(value) < 9e15 && value == Math.Truncate(value);
}
