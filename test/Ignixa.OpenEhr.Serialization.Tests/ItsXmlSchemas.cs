// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Schema;

namespace Ignixa.OpenEhr.Serialization.Tests;

/// <summary>
/// The vendored openEHR ITS-XML schemas (<c>vendor/openehr-its-xml</c>, namespace <c>http://schemas.openehr.org/v2</c>),
/// compiled once from the copy beside the test assembly (<c>xsd/</c>, made by the csproj), and a strict validator
/// over them. Test-only: the library never uses <c>System.Xml.Schema</c>.
/// </summary>
/// <remarks>
/// <para>
/// The set holds every schema of the RM 1.1.0 release (<c>components/RM/Release-1.1.0/**</c>), which include the
/// BASE <c>BaseTypes.xsd</c> themselves. BASE <c>Resource.xsd</c> is deliberately left out: no RM schema includes it,
/// and it models the AOM 2 resource types (a <c>TERMINOLOGY_CODE</c> lifecycle state, annotations), not RM 1.1.0's
/// <c>AUTHORED_RESOURCE</c>, <c>RESOURCE_DESCRIPTION</c> or <c>TRANSLATION_DETAILS</c>, which therefore have no XSD
/// complexType.
/// </para>
/// <para>
/// <see cref="Validate(string)"/> reports errors <em>and</em> warnings, so an element the schemas do not describe
/// ("Could not find schema information", a warning in .NET) is a failure, not a silently skipped subtree. A root
/// with no global element declaration (<c>ehr_status</c>, <c>audit_details</c>) is validated through its
/// <c>xsi:type</c>: the .NET validator assesses such a root strictly against that type (pinned by
/// <c>ItsXmlSchemasTests</c>). Schema locations in instances are never followed.
/// </para>
/// </remarks>
internal static class ItsXmlSchemas
{
    public const string Namespace = "http://schemas.openehr.org/v2";

    private const string RmRelease = "components/RM/Release-1.1.0";

    private static readonly string CopyRoot = Path.Combine(AppContext.BaseDirectory, "xsd");
    private static readonly Lazy<XmlSchemaSet> Compiled = new(Compile);

    // XmlSchemaSet instance members are not documented as thread-safe; theories in different classes run in parallel.
    private static readonly Lock Gate = new();

    public static XmlSchemaSet Set => Compiled.Value;

    /// <summary>Every validation error and warning, with its line and position; empty when the document is valid.</summary>
    public static IReadOnlyList<string> Validate(string xml)
    {
        using var reader = new StringReader(xml);
        return Validate(reader);
    }

    /// <inheritdoc cref="Validate(string)"/>
    public static IReadOnlyList<string> Validate(byte[] utf8Xml) => Validate(Encoding.UTF8.GetString(utf8Xml));

    /// <summary>The names of the global complex types in the openEHR namespace.</summary>
    public static IReadOnlyList<string> ComplexTypeNames() =>
        [.. Set.GlobalTypes.Values.OfType<XmlSchemaComplexType>()
            .Where(type => type.QualifiedName.Namespace == Namespace)
            .Select(type => type.QualifiedName.Name)
            .Order(StringComparer.Ordinal)];

    /// <summary>The names of the global elements documents/*.xsd declare in the openEHR namespace.</summary>
    public static IReadOnlyList<string> GlobalElementNames() =>
        [.. Set.GlobalElements.Values.OfType<XmlSchemaElement>()
            .Where(element => element.QualifiedName.Namespace == Namespace)
            .Select(element => element.QualifiedName.Name)
            .Order(StringComparer.Ordinal)];

    /// <summary>
    /// The global element a document whose root has the XSD type <paramref name="typeName"/> must use: the element declared for the
    /// type or its nearest XSD base type (<c>versioned_object</c> for <c>X_VERSIONED_COMPOSITION</c>), or null when none is.
    /// </summary>
    /// <remarks>
    /// Structure.xsd's <c>items</c> is declared with type LOCATABLE, which would make it the element of every LOCATABLE. Its
    /// documents/README.adoc describes it as the element for ITEM documents, and the writer uses it for ITEM_STRUCTURE roots only
    /// (other LOCATABLEs are named by their type: <c>ehr_status</c>, <c>folder</c>), so it is applied to types derived from
    /// ITEM_STRUCTURE only.
    /// </remarks>
    public static string? DeclaredRootElement(string typeName)
    {
        var elementsByType = Set.GlobalElements.Values.OfType<XmlSchemaElement>()
            .Where(element => element.QualifiedName.Namespace == Namespace)
            .ToDictionary(element => element.ElementSchemaType!.QualifiedName.Name, element => element.QualifiedName.Name, StringComparer.Ordinal);
        var chain = new List<string>();
        for (var type = Set.GlobalTypes[new XmlQualifiedName(typeName, Namespace)] as XmlSchemaType; type is not null; type = type.BaseXmlSchemaType)
        {
            chain.Add(type.QualifiedName.Name);
        }

        return chain
            .Where(name => name != "LOCATABLE" || chain.Contains("ITEM_STRUCTURE"))
            .Select(name => elementsByType.GetValueOrDefault(name))
            .FirstOrDefault(name => name is not null);
    }

    /// <summary>Vendored schemas missing from the copy the tests read; empty when the csproj glob copies them all.</summary>
    public static IReadOnlyList<string> NotCopied() =>
        [.. Inventory(Path.Combine(RepoPaths.Root, "vendor", "openehr-its-xml")).Except(Inventory(CopyRoot))];

    private static IReadOnlyList<string> Validate(TextReader text)
    {
        var errors = new List<string>();
        var settings = new XmlReaderSettings
        {
            ValidationType = ValidationType.Schema,
            Schemas = Set,
            ValidationFlags = XmlSchemaValidationFlags.ReportValidationWarnings,
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
        };
        settings.ValidationEventHandler += (_, e) => errors.Add(string.Create(
            CultureInfo.InvariantCulture,
            $"{e.Severity} at {e.Exception.LineNumber}:{e.Exception.LinePosition}: {e.Message}"));

        lock (Gate)
        {
            using var reader = XmlReader.Create(text, settings);
            while (reader.Read())
            {
                if (reader is { NodeType: XmlNodeType.Element, Depth: 0 } && WrongRootName(reader) is { } wrongRoot)
                {
                    errors.Add(wrongRoot);
                }
            }
        }

        return errors;
    }

    /// <summary>
    /// The schema validator assesses an undeclared root against its <c>xsi:type</c> alone, and accepts a declared root whose
    /// <c>xsi:type</c> derives from the element's type, so neither catches a root named other than the global element declared for
    /// its type. This does, for roots in the openEHR namespace that carry an <c>xsi:type</c>.
    /// </summary>
    private static string? WrongRootName(XmlReader root)
    {
        if (root.NamespaceURI != Namespace || root.GetAttribute("type", XmlSchema.InstanceNamespace) is not { } xsiType)
        {
            return null;
        }

        // An xs:QName: XSD collapses its whitespace, and its prefix (none for the default namespace) resolves in scope.
        var qualifiedName = xsiType.Trim(' ', '\t', '\r', '\n');
        var colon = qualifiedName.IndexOf(':', StringComparison.Ordinal);
        var typeNamespace = root.LookupNamespace(colon < 0 ? string.Empty : qualifiedName[..colon]);
        var typeName = qualifiedName[(colon + 1)..];
        var lineInfo = (IXmlLineInfo)root;
        return typeNamespace == Namespace
            && Set.GlobalTypes.Contains(new XmlQualifiedName(typeName, Namespace))
            && DeclaredRootElement(typeName) is { } expected
            && expected != root.LocalName
            ? string.Create(
                CultureInfo.InvariantCulture,
                $"Error at {lineInfo.LineNumber}:{lineInfo.LinePosition}: The root element '{root.LocalName}' is not '{expected}', the global element documents/*.xsd declare for {typeName}")
            : null;
    }

    private static XmlSchemaSet Compile()
    {
        // The includes between the schemas are relative file paths; resolving local files is fine in tests only.
        var set = new XmlSchemaSet { XmlResolver = new XmlUrlResolver() };
        foreach (var file in Directory.EnumerateFiles(Path.Combine(CopyRoot, RmRelease), "*.xsd", SearchOption.AllDirectories))
        {
            set.Add(Namespace, file);
        }

        set.Compile();
        return set;
    }

    private static IEnumerable<string> Inventory(string directory) =>
        Directory.EnumerateFiles(directory, "*.xsd", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(directory, file).Replace('\\', '/'))
            .Order(StringComparer.Ordinal);
}
