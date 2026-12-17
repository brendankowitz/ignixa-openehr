// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Serialization.Tests;

/// <summary>
/// Pins the behaviour the XSD acceptance tests rely on: <see cref="ItsXmlSchemas.Validate(string)"/> really
/// validates the root, including roots that have no global element declaration (validated through their
/// <c>xsi:type</c>), and counts an element without schema information as a failure.
/// </summary>
public class ItsXmlSchemasTests
{
    private const string Header = "xmlns=\"http://schemas.openehr.org/v2\" xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\"";

    private const string AuditDetailsContent =
        "<system_id>s</system_id>"
        + "<committer xsi:type=\"PARTY_IDENTIFIED\"><name>n</name></committer>"
        + "<time_committed><value>2020-01-01T10:00:00Z</value></time_committed>"
        + "<change_type><value>creation</value><defining_code><terminology_id><value>openehr</value></terminology_id><code_string>249</code_string></defining_code></change_type>";

    private const string VersionedObjectContent =
        "<uid><value>u1</value></uid><owner_id><id xsi:type=\"HIER_OBJECT_ID\"><value>e1</value></id><namespace>local</namespace><type>EHR</type></owner_id>"
        + "<time_created><value>2020-01-01T10:00:00Z</value></time_created><total_version_count>0</total_version_count><extract_version_count>0</extract_version_count>";

    [Fact]
    public void GivenTheVendoredSchemas_WhenTheTestsAreBuilt_ThenEveryXsdIsCopiedToTheOutput()
    {
        ItsXmlSchemas.NotCopied().ShouldBeEmpty();
    }

    [Fact]
    public void GivenAValidRootWithoutAGlobalElementButWithXsiType_WhenValidated_ThenThereAreNoErrors()
    {
        var xml = $"<audit_details {Header} xsi:type=\"AUDIT_DETAILS\">{AuditDetailsContent}</audit_details>";

        var errors = ItsXmlSchemas.Validate(xml);

        errors.ShouldBeEmpty();
    }

    [Fact]
    public void GivenARootWithoutAGlobalElementButWithXsiType_WhenItsContentIsInvalid_ThenTheContentErrorIsReported()
    {
        // The .NET validator assesses an undeclared root strictly against its xsi:type, so no wrapper schema is needed.
        var xml = $"<audit_details {Header} xsi:type=\"AUDIT_DETAILS\">{AuditDetailsContent}<bogus/></audit_details>";

        var errors = ItsXmlSchemas.Validate(xml);

        errors.ShouldHaveSingleItem().ShouldContain("invalid child element 'bogus'");
    }

    [Fact]
    public void GivenARootWithoutAGlobalElementOrXsiType_WhenValidated_ThenItFails()
    {
        var xml = $"<audit_details {Header}>{AuditDetailsContent}</audit_details>";

        var errors = ItsXmlSchemas.Validate(xml);

        errors.ShouldNotBeEmpty();
        errors[0].ShouldContain("is not declared");
    }

    [Fact]
    public void GivenAnElementOutsideTheSchemaNamespace_WhenValidated_ThenTheMissingSchemaInformationIsAFailure()
    {
        var errors = ItsXmlSchemas.Validate("<composition xmlns=\"http://schemas.openehr.org/v1\"/>");

        errors.ShouldHaveSingleItem().ShouldContain("Could not find schema information");
    }

    [Fact]
    public void GivenARootWhoseTypeHasADeclaredGlobalElement_WhenItIsNamedOtherwise_ThenTheWrongRootNameIsAnError()
    {
        // The content is valid for the xsi:type, so the schema validator alone accepts it: an undeclared root is assessed
        // against its xsi:type only. documents/Extract.xsd declares versioned_object for X_VERSIONED_OBJECT and its subtypes.
        var xml = $"<x_versioned_composition {Header} xsi:type=\"X_VERSIONED_COMPOSITION\">{VersionedObjectContent}</x_versioned_composition>";

        var errors = ItsXmlSchemas.Validate(xml);

        errors.ShouldBe(["Error at 1:2: The root element 'x_versioned_composition' is not 'versioned_object', the global element documents/*.xsd declare for X_VERSIONED_COMPOSITION"]);
    }

    [Theory]
    [InlineData("xsi:type=\" X_VERSIONED_COMPOSITION \"")]
    [InlineData("xsi:type=\"&#9;oe:X_VERSIONED_COMPOSITION&#10;\" xmlns:oe=\"http://schemas.openehr.org/v2\"")]
    public void GivenAWhitespacePaddedOrPrefixedXsiType_WhenTheRootIsNamedOtherwise_ThenTheWrongRootNameIsStillAnError(string typeAttribute)
    {
        // XSD collapses whitespace in a QName and resolves its prefix in scope, so the validator accepts both forms as the type.
        var xml = $"<x_versioned_composition {Header} {typeAttribute}>{VersionedObjectContent}</x_versioned_composition>";

        var errors = ItsXmlSchemas.Validate(xml);

        errors.ShouldBe(["Error at 1:2: The root element 'x_versioned_composition' is not 'versioned_object', the global element documents/*.xsd declare for X_VERSIONED_COMPOSITION"]);
    }

    [Fact]
    public void GivenAnXsiTypeWhosePrefixIsInAnotherNamespace_WhenTheRootIsValidated_ThenNoOpenEhrRootNameIsDemanded()
    {
        // f:COMPOSITION names a type in urn:f, not the openEHR COMPOSITION, so the root-name rule does not apply (the schema
        // validator reports the unknown type itself).
        var xml = $"<items {Header} xmlns:f=\"urn:f\" xsi:type=\"f:COMPOSITION\" archetype_node_id=\"at1\"/>";

        var errors = ItsXmlSchemas.Validate(xml);

        errors.ShouldNotContain(error => error.Contains("is not 'composition'", StringComparison.Ordinal));
    }

    [Fact]
    public void GivenADeclaredRootWhoseXsiTypeHasAMoreSpecificGlobalElement_WhenValidated_ThenTheWrongRootNameIsAnError()
    {
        // Structure.xsd's items is typed LOCATABLE, so the schema accepts a COMPOSITION under it; composition is its element.
        var xml = $"<items {Header} xsi:type=\"COMPOSITION\" archetype_node_id=\"at1\"/>";

        var errors = ItsXmlSchemas.Validate(xml);

        errors.ShouldContain("Error at 1:2: The root element 'items' is not 'composition', the global element documents/*.xsd declare for COMPOSITION");
    }

    [Theory]
    [InlineData("COMPOSITION", "composition")]
    [InlineData("ORIGINAL_VERSION", "version")]
    [InlineData("IMPORTED_VERSION", "version")]
    [InlineData("ITEM_TREE", "items")]
    [InlineData("EXTRACT", "extract")]
    [InlineData("EXTRACT_REQUEST", "extract_request")]
    [InlineData("X_VERSIONED_OBJECT", "versioned_object")]
    [InlineData("X_VERSIONED_PARTY", "versioned_object")]
    [InlineData("EHR_STATUS", null)]
    [InlineData("AUDIT_DETAILS", null)]
    public void GivenAnXsdType_WhenItsDeclaredRootIsLookedUp_ThenTheNearestGlobalElementIsFound(string typeName, string? expected)
    {
        ItsXmlSchemas.DeclaredRootElement(typeName).ShouldBe(expected);
    }
    [Fact]
    public void GivenTheV2Schemas_WhenCompiled_ThenTheResourceSchemaIsNotPartOfTheSet()
    {
        // Resource.xsd models the BASE 1.2.0 AOM resource types (TERMINOLOGY_CODE lifecycle_state and so on), which no
        // RM schema includes; RM 1.1.0's RESOURCE_DESCRIPTION and TRANSLATION_DETAILS have no XSD complexType.
        ItsXmlSchemas.ComplexTypeNames().ShouldNotContain("RESOURCE_DESCRIPTION");
        ItsXmlSchemas.ComplexTypeNames().ShouldContain("COMPOSITION");
    }
}
