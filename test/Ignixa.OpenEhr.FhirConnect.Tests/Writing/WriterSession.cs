// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.FhirConnect.Model;
using Ignixa.OpenEhr.FhirConnect.Writing;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Writing;

/// <summary>One conversion's issue list plus helpers that write through the public writer contract.</summary>
internal sealed class WriterSession
{
    public static readonly FhirWriteOrigin Origin = new("mapping 'test'", new SourceLocation("test.yml", 3, 5));

    public List<FhirConnectIssue> Issues { get; } = [];

    public FhirTargetWriter Create(string resourceType) =>
        FhirTargetWriter.CreateResource(resourceType, Origin, Issues).ShouldNotBeNull();

    public FhirWriteTarget Resolve(FhirTargetWriter writer, FhirWriteTarget parent, string path, bool createNew = false) =>
        writer.Resolve(parent, path, createNew, Origin).ShouldNotBeNull();

    /// <summary>Resolves <paramref name="path"/> below <paramref name="parent"/> and writes <paramref name="text"/> as a manual constant.</summary>
    public void Write(FhirTargetWriter writer, FhirWriteTarget parent, string path, string text) =>
        writer.SetPrimitive(Resolve(writer, parent, path), text).ShouldBeTrue();

    public FhirConnectIssue SingleIssue() => Issues.ShouldHaveSingleItem();
}
