// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text;
using System.Xml.Linq;

namespace Ignixa.OpenEhr.Templates.Tests;

/// <summary>
/// LINQ to XML interns every element, attribute and namespace-declaration name in a process-wide table per namespace,
/// and a namespace holds its names for as long as anything references it. The parser must not leave the names of a
/// document behind, so the Templates assembly does not use LINQ to XML at all: these tests check that it references
/// none of it and measure the managed heap around parses, running on their own (<see cref="XmlNameRetentionGroup"/>)
/// so that the heap they measure is theirs.
/// </summary>
[Collection(XmlNameRetentionGroup.Name)]
public class XmlNameRetentionTests
{
    private const string Xsi = "http://www.w3.org/2001/XMLSchema-instance";

    private const string OpenEhr = "http://schemas.openehr.org/v1";

    private const int Documents = 16;

    // Unique names per namespace per document: xsi and openEHR attributes, unprefixed attributes and xmlns prefixes.
    private const int NamesPerNamespace = 2048;

    // About 160 bytes stay behind per interned name (about 20 MiB here); a parser that keeps none stays far below this.
    private const long RetainedLimit = 4L * 1024 * 1024;

    [Fact]
    public void GivenTheTemplatesAssembly_WhenListingItsReferences_ThenLinqToXmlIsNotAmongThem()
    {
        var assembly = typeof(OperationalTemplate).Assembly;
        using var stream = File.OpenRead(assembly.Location);
        using var image = new PEReader(stream);
        var metadata = image.GetMetadataReader();

        // The compiler references LINQ to XML through the System.Xml.XDocument reference assembly; the others are its
        // facade and implementation names.
        assembly.GetReferencedAssemblies().Select(a => a.Name)
            .Where(name => name is "System.Xml.XDocument" or "System.Xml.XPath.XDocument" or "System.Xml.Linq" or "System.Private.Xml.Linq")
            .ShouldBeEmpty();
        metadata.TypeReferences.Select(handle => metadata.GetTypeReference(handle))
            .Where(type => metadata.GetString(type.Namespace) == "System.Xml.Linq")
            .Select(type => metadata.GetString(type.Name))
            .ShouldBeEmpty();
    }

    [Fact]
    public void GivenNamespacesHeldElsewhere_WhenParsingRefusedTemplatesWithUniqueNames_ThenTheNamesAreNotRetained()
    {
        // Held as overlapping parses or other components of the host (such as static XNames) would hold them.
        XNamespace[] held = [Xsi, OpenEhr, XNamespace.None, XNamespace.Xmlns];
        var run = Guid.NewGuid().ToString("N");

        // A first parse pays one-time costs before the baseline. Reading the same documents with an XmlReader alone, which
        // keeps no names, still leaves about 1 MiB behind on .NET 10, so the limit sits between that and the names.
        ParseRefused(Document($"{run}w", NamesPerNamespace));
        var before = RetainedBytes();
        for (var i = 0; i < Documents; i++)
        {
            ParseRefused(Document($"{run}m{i.ToString(CultureInfo.InvariantCulture)}", NamesPerNamespace));
        }

        var retained = RetainedBytes() - before;
        GC.KeepAlive(held);

        retained.ShouldBeLessThan(RetainedLimit, $"{retained} bytes stayed reachable after the parses.");
    }

    // The root is a valid openEHR template element carrying the unique names; its child <a/> is refused.
    private static string Document(string tag, int count)
    {
        var xml = new StringBuilder($"<template xmlns=\"{OpenEhr}\" xmlns:oe=\"{OpenEhr}\" xmlns:xsi=\"{Xsi}\"");
        for (var i = 0; i < count; i++)
        {
            xml.Append(CultureInfo.InvariantCulture, $" xsi:x{tag}{i}=\"1\" oe:o{tag}{i}=\"1\" n{tag}{i}=\"1\" xmlns:p{tag}{i}=\"urn:p\"");
        }

        return xml.Append("><a/></template>").ToString();
    }

    private static void ParseRefused(string xml)
    {
        Fixtures.ParseXmlFails(xml).Reason.ShouldBe("unexpected element 'a' in 'template'");
    }

    private static long RetainedBytes()
    {
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
        GC.WaitForPendingFinalizers();
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
        return GC.GetTotalMemory(forceFullCollection: false);
    }
}
