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
            }
        }

        return errors;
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
