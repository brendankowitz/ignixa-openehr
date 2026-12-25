// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Compositions;
using Ignixa.OpenEhr.Application.Sdt;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Sdt;
using Ignixa.OpenEhr.Serialization;

namespace Ignixa.OpenEhr.Application.Tests.Sdt;

/// <summary>
/// <see cref="CompositionRenderer"/> bounds a canonical JSON or XML document only by a cap its caller passes explicitly
/// (exact size answered, one byte over refused), and leaves composition reads and writes, which pass none, unbounded.
/// </summary>
public sealed class CompositionRendererTests
{
    private static readonly Composition Example = new()
    {
        ArchetypeNodeId = "openEHR-EHR-COMPOSITION.renderer.v1",
        Name = new DvText { Value = "Renderer" },
    };

    public static TheoryData<string> Canonical() => ["json", "xml"];

    [Theory]
    [MemberData(nameof(Canonical))]
    public void GivenNoExplicitCap_WhenACanonicalDocumentIsRendered_ThenItIsAnsweredWhateverTheCodecLimit(string form)
    {
        // The overload composition reads and writes call.
        CompositionDocument? document = CompositionRenderer.Render(
            Example, webTemplate: null, Output(form), new FlatFormat(), new StructuredFormat(), new SdtFormatOptions { MaxOutputBytes = 1 }, CancellationToken.None);

        document.ShouldNotBeNull().Content.Length.ShouldBe(Size(form));
    }

    [Theory]
    [MemberData(nameof(Canonical))]
    public void GivenAnExplicitCap_WhenACanonicalDocumentIsRenderedAtItsSizeAndOneByteOver_ThenItIsAnsweredThenRefused(string form)
    {
        int size = Size(form);

        Render(form, new SdtFormatOptions(), maxCanonicalBytes: size).ShouldNotBeNull().Content.Length.ShouldBe(size);
        Render(form, new SdtFormatOptions(), maxCanonicalBytes: size - 1).ShouldBeNull();
    }

    private static int Size(string form) => form == "json"
        ? OpenEhrJson.SerializeToUtf8Bytes(Example).Length
        : OpenEhrXml.SerializeToUtf8Bytes(Example, OpenEhrXmlNamespace.V2).Length;

    private static CompositionOutput Output(string form) =>
        form == "json" ? new CompositionOutput.CanonicalJson() : new CompositionOutput.CanonicalXml(OpenEhrXmlNamespace.V2);

    private static CompositionDocument? Render(string form, SdtFormatOptions options, int? maxCanonicalBytes) =>
        CompositionRenderer.Render(
            Example,
            webTemplate: null,
            Output(form),
            new FlatFormat(),
            new StructuredFormat(),
            options,
            maxCanonicalBytes,
            CancellationToken.None);
}
