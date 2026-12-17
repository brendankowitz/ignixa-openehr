// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Xml;
using System.Xml.Linq;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Serialization.Tests;

/// <summary>
/// Untrusted XML must not grow any process-wide name table. LINQ to XML interns every <see cref="XName"/> in its
/// <see cref="XNamespace"/>'s grow-only table, and the tables of <see cref="XNamespace.None"/>, <see cref="XNamespace.Xmlns"/>,
/// <see cref="XNamespace.Xml"/> and of any namespace a static or long-lived object roots (the openEHR and xsi namespaces) live as
/// long as the process; so the reader must not build a LINQ to XML tree, and each parse must get its own parser name table.
/// </summary>
public class XmlNameRetentionTests
{
    private const string V1 = OpenEhrXml.V1NamespaceUri;
    private const string V2 = OpenEhrXml.V2NamespaceUri;
    private const string Xsi = "http://www.w3.org/2001/XMLSchema-instance";

    [Fact]
    public void GivenDocumentsWithUniqueNames_WhenReadOrRejected_ThenNoNameIsInternedInARootedOrStaticNamespaceTable()
    {
        // Unique element, attribute, xml:*, xsi:* and xmlns prefix names, in documents that read and in documents that are
        // rejected. The namespaces are held here, so a table the reader adds to cannot be collected before it is inspected.
        var marker = "u" + Guid.NewGuid().ToString("N");
        XNamespace[] tables = [XNamespace.None, XNamespace.Xmlns, XNamespace.Xml, XNamespace.Get(Xsi), XNamespace.Get(V1), XNamespace.Get(V2)];
        string[] accepted =
        [
            $"<dv_text xmlns=\"{V2}\" xmlns:{marker}a=\"urn:unused\"><value>x</value></dv_text>",
            $"<{marker}b:dv_text xmlns:{marker}b=\"{V1}\"><{marker}b:value>x</{marker}b:value></{marker}b:dv_text>",
            $"<element xmlns=\"{V2}\" xmlns:xsi=\"{Xsi}\" xmlns:{marker}c=\"{V2}\" archetype_node_id=\"at1\"><value xsi:type=\"{marker}c:DV_BOOLEAN\"><value>true</value></value></element>",

            // The root's local name is not checked, so a unique root name reads.
            $"<{marker}i xmlns=\"{V1}\"/>",
        ];
        string[] rejected =
        [
            $"<dv_text xmlns=\"{V1}\"><{marker}d/></dv_text>",
            $"<dv_text xmlns=\"{V2}\"><{marker}e/></dv_text>",
            $"<dv_text xmlns=\"{V2}\" {marker}f=\"x\"><value>x</value></dv_text>",
            $"<dv_text xmlns=\"{V2}\" xml:{marker}g=\"x\"><value>x</value></dv_text>",
            $"<dv_text xmlns=\"{V2}\" xmlns:xsi=\"{Xsi}\" xsi:{marker}h=\"x\"><value>x</value></dv_text>",
        ];

        foreach (var xml in accepted)
        {
            OpenEhrXml.Deserialize(xml, xml.Contains("element", StringComparison.Ordinal) ? "ELEMENT" : "DV_TEXT");
        }

        foreach (var xml in rejected)
        {
            Should.Throw<OpenEhrXmlException>(() => OpenEhrXml.Deserialize<DvText>(xml));
        }

        var retained = tables.SelectMany(ns => InternedLocalNames(ns).Where(name => name.Contains(marker, StringComparison.Ordinal)).Select(name => $"{{{ns.NamespaceName}}}{name}")).ToList();
        retained.ShouldBeEmpty();
        GC.KeepAlive(tables);
    }

    [Fact]
    public void GivenTheProbe_WhenANameIsInterned_ThenItSeesIt()
    {
        // The probe reads XNamespace's internal table by reflection; this shows it is not vacuous on this runtime.
        var marker = "u" + Guid.NewGuid().ToString("N");
        var ns = XNamespace.Get(V1);

        _ = ns + marker;

        InternedLocalNames(ns).ShouldContain(marker);
    }

    [Fact]
    public void GivenTheSerializationAssembly_WhenItsTypeReferencesAreRead_ThenNoneIsInSystemXmlLinq()
    {
        // A metadata guard independent of runtime internals: the library references no LINQ to XML type at all.
        using var stream = File.OpenRead(typeof(OpenEhrXml).Assembly.Location);
        using var pe = new PEReader(stream);
        var metadata = pe.GetMetadataReader();

        var linqTypes = metadata.TypeReferences
            .Select(handle => metadata.GetTypeReference(handle))
            .Where(type => metadata.GetString(type.Namespace) == "System.Xml.Linq")
            .Select(type => metadata.GetString(type.Name))
            .ToList();

        linqTypes.ShouldBeEmpty();
    }

    [Fact]
    public void GivenTheReaderSettings_WhenTwoParsersAreCreated_ThenEachHasItsOwnNameTable()
    {
        // A shared NameTable would itself be a grow-only process-wide intern table for untrusted names.
        var settings = OpenEhrXml.CreateReaderSettings(OpenEhrXmlReaderOptions.Default);
        using var first = XmlReader.Create(new StringReader("<a/>"), settings);
        using var second = XmlReader.Create(new StringReader("<a/>"), OpenEhrXml.CreateReaderSettings(OpenEhrXmlReaderOptions.Default));

        settings.NameTable.ShouldBeNull();
        first.NameTable.ShouldNotBeSameAs(second.NameTable);
    }

    /// <summary>The local names interned in <paramref name="ns"/>'s internal name table (test-only reflection into LINQ to XML).</summary>
    private static List<string> InternedLocalNames(XNamespace ns)
    {
        const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
        var table = typeof(XNamespace).GetField("_names", Instance)!.GetValue(ns)!;
        var state = table.GetType().GetField("_state", Instance)!.GetValue(table)!;
        var entries = (Array)state.GetType().GetField("_entries", Instance)!.GetValue(state)!;
        var valueField = entries.GetType().GetElementType()!.GetField("Value")!;
        var names = new List<string>();

        // Every slot is inspected (the table starts at index 1); unused slots hold null.
        for (var i = 0; i < entries.Length; i++)
        {
            if (valueField.GetValue(entries.GetValue(i)) is XName name)
            {
                names.Add(name.LocalName);
            }
        }

        return names;
    }
}
