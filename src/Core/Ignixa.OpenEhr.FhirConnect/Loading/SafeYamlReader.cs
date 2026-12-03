// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;

namespace Ignixa.OpenEhr.FhirConnect.Loading;

/// <summary>
/// Reads untrusted FHIR Connect YAML into a JSON tree without instantiating any type. Rejects (one
/// fatal issue, no tree) oversized files, nesting or node counts over the limits, anchors and aliases,
/// non-core tags, several documents, duplicate or non-string keys, empty files and syntax errors.
/// </summary>
internal static class SafeYamlReader
{
    public static YamlReadResult Read(string file, string content, FhirConnectLoadOptions options)
    {
        var bytes = Encoding.UTF8.GetByteCount(content);
        if (bytes > options.MaxFileBytes)
        {
            return YamlReadResult.Failed(new FhirConnectIssue(
                FhirConnectIssueSeverity.Fatal,
                FhirConnectIssueCodes.YamlLimit,
                $"the file is {bytes} bytes, over the limit of {options.MaxFileBytes} bytes",
                file,
                TextPosition.Start.Line,
                TextPosition.Start.Column,
                string.Empty));
        }

        return new YamlTreeBuilder(file, options).Build(content);
    }
}
