// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Security.Cryptography;
using System.Text.Json;
using Ignixa.FhirPath.Parser;
using Ignixa.OpenEhr.FhirConnect.Reading;
using Ignixa.OpenEhr.FhirConnect.Tests.Writing;
using Ignixa.OpenEhr.FhirConnect.Writing;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Reading;

public sealed class SourceQueryCorpusTests
{
    [Fact]
    public void GivenVendoredMappingScalars_WhenCompiledForReading_ThenTheSameExpressionsAreAccepted()
    {
        var scalars = FhirPathCorpus.Scalars();
        var maxDepth = scalars.Max(PeakDepth);
        var accepted = scalars.Where(text => SourceQuery.TryCompile(text, out _, out _)).ToArray();
        var hash = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(accepted)));

        // Captured on the pre-change compiler at 6d284b8a, from both vendored YAML trees in ordinal order.
        (scalars.Count, maxDepth, accepted.Length, accepted.Max(PeakDepth), hash)
            .ShouldBe((1194, 1, 776, 1, "3DF2C4CB6D1C168AA0947DC356621E709E275498FC5A879CF9A4A02E9AB2ED2A"));
    }

    private static int PeakDepth(string text)
    {
        var tokens = PublishedFhirPathParser.SignificantTokenizer()(text);
        if (!tokens.HasValue)
        {
            return 0;
        }

        int depth = 0, peak = 0;
        foreach (var token in tokens.Value)
        {
            if (token.Kind is FhirPathTokenKind.LeftParen or FhirPathTokenKind.LeftBracket or FhirPathTokenKind.LeftBrace)
            {
                peak = Math.Max(peak, ++depth);
            }
            else if (token.Kind is FhirPathTokenKind.RightParen or FhirPathTokenKind.RightBracket or FhirPathTokenKind.RightBrace)
            {
                depth = Math.Max(0, depth - 1);
            }
        }

        return peak;
    }
}
