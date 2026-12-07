// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates;

/// <summary>
/// A constraint on a <c>CODE_PHRASE</c> (openEHR profile <c>C_CODE_PHRASE</c>, or <c>C_CODE_REFERENCE</c>
/// when <see cref="ReferenceSetUri"/> is set).
/// </summary>
public sealed class CCodePhrase : CObject
{
    internal CCodePhrase(
        string rmTypeName,
        string? nodeId,
        Interval<int> occurrences,
        string? terminologyId,
        IReadOnlyList<string> codeList,
        CodePhrase? assumedValue,
        string? referenceSetUri)
        : base(rmTypeName, nodeId, occurrences, [])
    {
        TerminologyId = terminologyId;
        CodeList = codeList;
        AssumedValue = assumedValue;
        ReferenceSetUri = referenceSetUri;
    }

    /// <summary>Gets the terminology the codes come from, or <see langword="null"/> when unconstrained.</summary>
    public string? TerminologyId { get; }

    /// <summary>Gets the allowed codes, in document order; empty when any code is allowed.</summary>
    public IReadOnlyList<string> CodeList { get; }

    /// <summary>Gets the assumed value, or <see langword="null"/>.</summary>
    public CodePhrase? AssumedValue { get; }

    /// <summary>Gets the reference set URI of a <c>C_CODE_REFERENCE</c>, or <see langword="null"/>.</summary>
    public string? ReferenceSetUri { get; }
}
