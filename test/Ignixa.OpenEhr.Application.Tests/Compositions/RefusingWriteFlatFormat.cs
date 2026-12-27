// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Text.Json;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Sdt;

namespace Ignixa.OpenEhr.Application.Tests.Compositions;

/// <summary>Reads FLAT, but refuses every write as unrepresentable, counting the writes.</summary>
public sealed class RefusingWriteFlatFormat : IFlatFormat
{
    private readonly FlatFormat _inner = new();

    public int Writes { get; private set; }

    public SdtReadResult Read(JsonElement input, WebTemplate webTemplate, SdtFormatOptions? options = null) =>
        _inner.Read(input, webTemplate, options);

    public JsonElement Write(Composition composition, WebTemplate webTemplate, SdtFormatOptions? options = null)
    {
        Writes++;
        throw new SdtWriteException(new SdtIssue("/", "unrepresentable", "No lossless field representation.", SdtIssueSeverity.Error));
    }
}
