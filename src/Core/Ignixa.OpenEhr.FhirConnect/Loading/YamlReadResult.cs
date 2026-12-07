// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;

namespace Ignixa.OpenEhr.FhirConnect.Loading;

/// <summary>Either the document read from YAML or the single fatal issue that stopped reading.</summary>
internal sealed class YamlReadResult
{
    private YamlReadResult(YamlDocument? document, FhirConnectIssue? failure)
    {
        Document = document;
        Failure = failure;
    }

    public YamlDocument? Document { get; }

    public FhirConnectIssue? Failure { get; }

    [MemberNotNullWhen(true, nameof(Document))]
    [MemberNotNullWhen(false, nameof(Failure))]
    public bool Succeeded => Document is not null;

    public static YamlReadResult Success(YamlDocument document) => new(document, null);

    public static YamlReadResult Failed(FhirConnectIssue failure) => new(null, failure);
}
