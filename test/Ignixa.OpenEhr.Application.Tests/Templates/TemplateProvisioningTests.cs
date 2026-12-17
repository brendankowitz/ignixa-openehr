// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Diagnostics;
using System.Globalization;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Xml;
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Application.Tests.Templates;

/// <summary>
/// Template provisioning (<c>/definition/template/adl1.4</c>): upload, list and get, per tenant. Every valid CNF template
/// is accepted (the one the parser reads with a warning included) and every invalid one is rejected.
/// </summary>
public sealed class TemplateProvisioningTests
{
    private const string MinimalEvaluation = "valid_templates/minimal/minimal_evaluation.opt";
    private const string Marker = "Zq7Secret";
    // Tenants the harness provisions nothing in, so each test sees only the templates it uploads.
    private static readonly TenantId TenantA = new(3);
    private static readonly TenantId TenantB = new(4);
    private readonly ApplicationHarness _app = new();

    [Fact]
    public async Task GivenValidCnfTemplate_WhenUploading_ThenTheViewDescribesIt()
    {
        OpenEhrResult<TemplateView> result = await UploadAsync(TenantA, CnfFixtures.TemplateXml(MinimalEvaluation));

        result.Value.ShouldBe(new TemplateView(
            "minimal_evaluation.en.v1", "Minimal evaluation", "openEHR-EHR-COMPOSITION.minimal.v1", _app.Time.Now));
    }

    [Fact]
    public async Task GivenClockWithSubMillisecondTicks_WhenUploading_ThenTheCreatedTimestampIsWholeMilliseconds()
    {
        _app.Time.Now = new DateTimeOffset(2026, 12, 7, 10, 0, 0, TimeSpan.Zero).AddTicks(1234567);

        OpenEhrResult<TemplateView> result = await UploadAsync(TenantA, CnfFixtures.TemplateXml(MinimalEvaluation));

        DateTimeOffset expected = new DateTimeOffset(2026, 12, 7, 10, 0, 0, TimeSpan.Zero).AddTicks(1230000);
        result.Value.CreatedTimestamp.ShouldBe(expected);
        (result.Value.CreatedTimestamp.Ticks % TimeSpan.TicksPerMillisecond).ShouldBe(0);
        (await GetAsync(TenantA, result.Value.TemplateId)).Value.Template.CreatedTimestamp.ShouldBe(expected);
    }

    [Theory]
    [MemberData(nameof(CnfFixtures.ValidTemplateNames), MemberType = typeof(CnfFixtures))]
    public async Task GivenEveryValidCnfTemplate_WhenUploading_ThenItIsProvisioned(string name)
    {
        OpenEhrResult<TemplateView> result = await UploadAsync(TenantA, CnfFixtures.TemplateXml(name));

        TemplateDocument stored = (await GetAsync(TenantA, result.Value.TemplateId)).Value;
        stored.Template.ShouldBe(result.Value);
    }

    [Fact]
    public void GivenTestOutput_WhenEnumeratingCnfTemplates_ThenEveryVendoredTemplateIsPresent()
    {
        CnfFixtures.ValidTemplates.Count.ShouldBe(CnfFixtures.ValidTemplateCount);
        CnfFixtures.InvalidTemplates.Count.ShouldBe(CnfFixtures.InvalidTemplateCount);
    }

    [Theory]
    [MemberData(nameof(CnfFixtures.InvalidTemplateNames), MemberType = typeof(CnfFixtures))]
    public async Task GivenEveryInvalidCnfTemplate_WhenUploading_ThenInvalidAndNothingIsStored(string name)
    {
        OpenEhrResult<TemplateView> result = await UploadAsync(TenantA, CnfFixtures.TemplateXml(name));

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldHaveSingleItem().ShouldNotBeNullOrWhiteSpace();
        (await ListAsync(TenantA)).Value.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenMalformedXml_WhenUploading_ThenTheErrorNamesTheLineAndPosition()
    {
        OpenEhrResult<TemplateView> result = await UploadAsync(TenantA, "<template xmlns=\"http://schemas.openehr.org/v1\">\n  <concept>");

        string error = result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldHaveSingleItem();
        error.ShouldStartWith("The template is not a valid OPT 1.4 document (line 2, position ");
    }

    // The parser's reason quotes the document: an element it did not expect or did not find closed, a value it could not
    // read, the root's name, an xsi:type. None of that may reach the client; only the position does.
    [Theory]
    [InlineData("unclosed element")]
    [InlineData("unexpected element")]
    [InlineData("malformed value")]
    [InlineData("foreign root")]
    [InlineData("unknown xsi:type")]
    public async Task GivenInvalidOptQuotingAMarker_WhenUploading_ThenTheErrorHasOnlyThePosition(string defect)
    {
        string xml = CnfFixtures.TemplateXml(MinimalEvaluation);
        string invalid = defect switch
        {
            "unclosed element" => $"<template xmlns=\"http://schemas.openehr.org/v1\"><{Marker}>",
            "unexpected element" => OptText.ReplaceFirst(xml, "</concept>", $"</concept><{Marker}/>"),
            "malformed value" => OptText.ReplaceFirst(xml, "<lower>1</lower>", $"<lower>{Marker}</lower>"),
            "foreign root" => $"<{Marker} xmlns=\"http://schemas.openehr.org/v1\"/>",
            _ => OptText.ReplaceFirst(xml, "xsi:type=\"C_SINGLE_ATTRIBUTE\"", $"xsi:type=\"{Marker}\""),
        };

        OpenEhrResult<TemplateView> result = await UploadAsync(TenantA, invalid);

        string error = result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldHaveSingleItem();
        error.ShouldMatch(@"^The template is not a valid OPT 1\.4 document \(line [1-9][0-9]*, position [1-9][0-9]*\)\.$");
        error.ShouldNotContain(Marker);
    }

    // The parser's resource limits (F52): the namespaces in scope of a retained default value, the characters retained
    // for all default values, the number of parser warnings, and the parser's diagnostic text. Each fails the parse with
    // a reason that can quote the document; the error names only the position, and nothing is stored.
    [Theory]
    [InlineData("default value namespaces")]
    [InlineData("default value characters")]
    [InlineData("parser warning count")]
    [InlineData("parser diagnostic text")]
    public async Task GivenOptBeyondAParserLimit_WhenUploading_ThenInvalidWithOnlyThePositionAndNothingIsStored(string limit)
    {
        string xml = limit switch
        {
            "default value namespaces" => WithConstraints(
                string.Concat(Enumerable.Range(0, 129).Select(i => string.Create(CultureInfo.InvariantCulture, $" xmlns:{Marker}{i}=\"urn:{Marker}:{i}\""))),
                DefaultValue($"<value>{Marker}</value>")),
            "default value characters" => WithConstraints(
                string.Empty,
                DefaultValue($"<value>{Marker}{new string('a', 2 * 1024 * 1024)}</value>") + DefaultValue($"<value>{Marker}{new string('b', 2 * 1024 * 1024)}</value>")),
            "parser warning count" => UnaddressableChildren(1025, $"DV_TEXT_{Marker}"),
            _ => UnaddressableChildren(1000, $"DV_TEXT_{Marker}{new string('Q', 111)}"),
        };

        OpenEhrResult<TemplateView> result = await UploadAsync(TenantA, xml);

        string error = result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldHaveSingleItem();
        error.ShouldMatch(@"^The template is not a valid OPT 1\.4 document \(line [1-9][0-9]*, position [1-9][0-9]*\)\.$");
        error.ShouldNotContain(Marker);
        (await ListAsync(TenantA)).Value.ShouldBeEmpty();
    }

    // A DOCTYPE is refused, not processed (guard: the parser already did this before this change). Whether its DTD is
    // internal or names an external entity, nothing is read, the error quotes nothing (it names a position only when the
    // reader has one, which it has not for a prohibited DTD), and nothing is stored.
    [Theory]
    [InlineData("internal DTD", "<!DOCTYPE template [<!ELEMENT template ANY>]>", "Minimal evaluation")]
    [InlineData("internal entity", "<!DOCTYPE template [<!ENTITY " + Marker + " \"" + Marker + "\">]>", "&" + Marker + ";")]
    [InlineData("external entity", "<!DOCTYPE template [<!ENTITY x SYSTEM \"file:///c:/windows/win.ini\">]>", "&x;")]
    [InlineData("external DTD", "<!DOCTYPE template SYSTEM \"file:///c:/windows/win.ini\">", "Minimal evaluation")]
    public async Task GivenOptWithADoctype_WhenUploading_ThenInvalidWithOnlyThePositionAndNothingIsStored(string kind, string doctype, string concept)
    {
        string xml = WithDeclaration(CnfFixtures.TemplateXml(MinimalEvaluation), "<?xml version=\"1.0\" encoding=\"utf-8\"?>" + doctype)
            .Replace("<concept>Minimal evaluation</concept>", $"<concept>{concept}</concept>", StringComparison.Ordinal);

        OpenEhrResult<TemplateView> result = await UploadAsync(TenantA, xml);

        string error = result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldHaveSingleItem();
        error.ShouldMatch(@"^The template is not a valid OPT 1\.4 document( \(line [1-9][0-9]*, position [1-9][0-9]*\))?\.$", kind);
        error.ShouldNotContain("ENTITY", Case.Insensitive);
        error.ShouldNotContain("DOCTYPE", Case.Insensitive);
        error.ShouldNotContain("win.ini");
        error.ShouldNotContain(Marker);
        (await ListAsync(TenantA)).Value.ShouldBeEmpty();
        (await GetAsync(TenantA, "minimal_evaluation.en.v1")).Problem.ShouldBeOfType<OpenEhrProblem.NotFound>();
    }

    [Theory]
    [InlineData("")]
    [InlineData("<?xml version=\"1.0\"?>")]
    public async Task GivenDocumentWithoutRootElement_WhenUploading_ThenTheErrorNamesNoPosition(string xml)
    {
        OpenEhrResult<TemplateView> result = await UploadAsync(TenantA, xml);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe(["The template is not a valid OPT 1.4 document."]);
    }

    // The command carries decoded text, so the encoding the declaration names says nothing about it: the template is read
    // as an XML reader over the text reads it, and what is read is what is stored and returned.
    [Theory]
    [InlineData("<?xml version=\"1.0\" encoding=\"UTF-16\"?>")]
    [InlineData("<?xml version='1.0' encoding='ISO-8859-1' standalone='yes'?>")]
    [InlineData("<?xml version=\"1.0\"\n  encoding=\"windows-1252\"\n?>")]
    [InlineData("<?xml version=\"1.0\" encoding=\"utf-8\"?>")]
    [InlineData("\uFEFF<?xml version=\"1.0\" encoding=\"UTF-16\"?>")]
    public async Task GivenDocumentDeclaringAnyEncoding_WhenUploadingAndGettingIt_ThenItsCharactersAreReadStoredAndReturnedUnchanged(string declaration)
    {
        const string concept = "Évaluation minimale ✓ 😀";
        string xml = WithDeclaration(CnfFixtures.TemplateXml(MinimalEvaluation), declaration)
            .Replace("<concept>Minimal evaluation</concept>", $"<concept>{concept}</concept>", StringComparison.Ordinal);

        OpenEhrResult<TemplateView> result = await UploadAsync(TenantA, xml);

        result.IsSuccess.ShouldBeTrue(result.IsSuccess ? null : ((OpenEhrProblem.Invalid)result.Problem).Errors[0]);
        result.Value.Concept.ShouldBe(concept);
        TemplateDocument stored = (await GetAsync(TenantA, "minimal_evaluation.en.v1")).Value;
        stored.OptXml.ShouldBe(xml);
        stored.Template.Concept.ShouldBe(concept);
    }

    // The declared encoding is blanked rather than removed, so a position the parser reports is the text's own.
    [Theory]
    [InlineData("<?xml version=\"1.0\" encoding=\"UTF-16\"?><template xmlns=\"http://schemas.openehr.org/v1\"><concept>x</concpt></template>")]
    [InlineData("<?xml version=\"1.0\"\r\n encoding=\"UTF-16\"\r\n?>\r\n<template xmlns=\"http://schemas.openehr.org/v1\">\n <concept>x</concpt></template>")]
    public async Task GivenMalformedDocumentDeclaringAnEncoding_WhenUploading_ThenThePositionIsTheTextsOwn(string xml)
    {
        XmlException expected = Should.Throw<XmlException>(() =>
        {
            using var reader = XmlReader.Create(new StringReader(xml));
            while (reader.Read())
            {
            }
        });

        OpenEhrResult<TemplateView> result = await UploadAsync(TenantA, xml);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe([string.Create(
            CultureInfo.InvariantCulture,
            $"The template is not a valid OPT 1.4 document (line {expected.LineNumber}, position {expected.LinePosition}).")]);
    }

    // A lone surrogate is no character, so no XML can contain it; encoding it would replace it, and the template then
    // read would not be the one stored. That holds inside the XML declaration too, whose encoding name the parse ignores.
    [Theory]
    [InlineData(0xD800, false)]
    [InlineData(0xDC00, false)]
    [InlineData(0xD800, true)]
    [InlineData(0xDC00, true)]
    public async Task GivenDocumentWithAnUnpairedSurrogate_WhenUploading_ThenInvalidAndNothingIsStored(int surrogate, bool inDeclaredEncoding)
    {
        // The code unit is passed as a number: test case serialization would replace a lone surrogate in a string.
        string xml = inDeclaredEncoding
            ? WithDeclaration(CnfFixtures.TemplateXml(MinimalEvaluation), $"<?xml version=\"1.0\" encoding=\"UTF-{(char)surrogate}8\"?>")
            : CnfFixtures.TemplateXml(MinimalEvaluation)
                .Replace("<concept>Minimal evaluation</concept>", $"<concept>Minimal{(char)surrogate}evaluation</concept>", StringComparison.Ordinal);

        OpenEhrResult<TemplateView> result = await UploadAsync(TenantA, xml);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors
            .ShouldBe(["The template is not a valid OPT 1.4 document: it has an unpaired surrogate, which is not a character."]);
        (await ListAsync(TenantA)).Value.ShouldBeEmpty();
    }

    // The declaration is validated as it is stored, though the encoding it names is ignored: a malformed one is not
    // hidden by ignoring its encoding name.
    [Theory]
    [InlineData("<?xml version=\"1.0\" encoding=\"UTF&amp;8\"?>")]
    [InlineData("<?xml version=\"1.0\" encoding=\"UTF&8\"?>")]
    [InlineData("<?xml version=\"1.0\" encoding=\"UTF-8\" encoding=\"UTF-8\"?>")]
    [InlineData("<?xml version=\"1.0\" encoding=\"UTF-8\"standalone=\"yes\"?>")]
    [InlineData("<?xml version=\"1.0\" encoding=\"\"?>")]
    [InlineData("<?xml version=\"1.0\" encoding=\"UTF 8\"?>")]
    public async Task GivenDocumentWithAMalformedDeclaration_WhenUploading_ThenInvalidAndNothingIsStored(string declaration)
    {
        OpenEhrResult<TemplateView> result = await UploadAsync(TenantA, WithDeclaration(CnfFixtures.TemplateXml(MinimalEvaluation), declaration));

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldHaveSingleItem()
            .ShouldMatch(@"^The template is not a valid OPT 1\.4 document \(line 1, position [1-9][0-9]*\)\.$");
        (await ListAsync(TenantA)).Value.ShouldBeEmpty();
    }

    // A reader over text does not check the encoding name; the upload does, and names where the name starts.
    [Theory]
    [InlineData("<?xml version=\"1.0\"\r\n  encoding=\"UTF 8\"?>", 2, 13)]
    [InlineData("\uFEFF<?xml version=\"1.0\" encoding=''?>", 1, 31)]
    public async Task GivenDeclarationWithAMalformedEncodingName_WhenUploading_ThenTheErrorNamesItsPosition(
        string declaration, int line, int position)
    {
        OpenEhrResult<TemplateView> result = await UploadAsync(TenantA, WithDeclaration(CnfFixtures.TemplateXml(MinimalEvaluation), declaration));

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe([string.Create(
            CultureInfo.InvariantCulture, $"The template is not a valid OPT 1.4 document (line {line}, position {position}).")]);
    }

    [Theory]
    [InlineData("<value>minimal_evaluation.en.v1</value>", "<value>   </value>")]
    [InlineData("<concept>Minimal evaluation</concept>", "<concept> </concept>")]
    public async Task GivenBlankTemplateIdOrConcept_WhenUploading_ThenInvalid(string original, string blank)
    {
        string xml = CnfFixtures.TemplateXml(MinimalEvaluation);
        xml.ShouldContain(original);

        OpenEhrResult<TemplateView> result = await UploadAsync(TenantA, xml.Replace(original, blank, StringComparison.Ordinal));

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldHaveSingleItem();
        (await ListAsync(TenantA)).Value.ShouldBeEmpty();
    }

    // The get route addresses a template by its id as one path segment, and some ids cannot round-trip as one (see
    // TemplateIdPathSegment): such a template would be listed but never readable, so it is refused, with a message that
    // does not quote the id, and nothing is stored. A control character XML allows is written as a character reference.
    [Theory]
    [InlineData("a/b")]
    [InlineData("a\\b")]
    [InlineData(".")]
    [InlineData("..")]
    [InlineData("a\u007Fb")]
    [InlineData("a\u0085b")]
    [InlineData("a\u009Fb")]
    [InlineData("a\tb")]
    public async Task GivenTemplateIdThatCannotBeOnePathSegment_WhenUploading_ThenInvalidWithAFixedMessageAndNothingIsStored(string templateId)
    {
        OpenEhrResult<TemplateView> result = await UploadAsync(TenantA, WithTemplateId(CnfFixtures.TemplateXml(MinimalEvaluation), templateId));

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors
            .ShouldBe(["The template id cannot be used as a single URL path segment."]);
        (await ListAsync(TenantA)).Value.ShouldBeEmpty();
        (await GetAsync(TenantA, templateId)).Problem.ShouldBeOfType<OpenEhrProblem.NotFound>();
        (await _app.Templates.GetAsync(TenantA, templateId, CancellationToken.None)).ShouldBeNull();
    }

    // XML 1.0 forbids the other C0 controls even as character references, so such an id never reaches that check: the
    // document is not well-formed, and refused as any such document is.
    [Fact]
    public async Task GivenTemplateIdWithAControlCharacterXmlForbids_WhenUploading_ThenInvalidAsNotWellFormedAndNothingIsStored()
    {
        string xml = WithTemplateId(CnfFixtures.TemplateXml(MinimalEvaluation), "a\u0001b");

        OpenEhrResult<TemplateView> result = await UploadAsync(TenantA, xml);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldHaveSingleItem()
            .ShouldMatch(@"^The template is not a valid OPT 1\.4 document \(line [1-9][0-9]*, position [1-9][0-9]*\)\.$");
        (await ListAsync(TenantA)).Value.ShouldBeEmpty();
    }

    // Every other id round-trips percent-encoded, so it is accepted and can be read back by it.
    [Theory]
    [InlineData("a b")]
    [InlineData("a%2Fb")]
    [InlineData("a?b#c")]
    [InlineData("é")]
    [InlineData("\uD83D\uDE00")]
    public async Task GivenTemplateIdThatIsOnePathSegment_WhenUploading_ThenItIsProvisioned(string templateId)
    {
        OpenEhrResult<TemplateView> result = await UploadAsync(TenantA, WithTemplateId(CnfFixtures.TemplateXml(MinimalEvaluation), templateId));

        result.IsSuccess.ShouldBeTrue(result.IsSuccess ? null : ((OpenEhrProblem.Invalid)result.Problem).Errors[0]);
        result.Value.TemplateId.ShouldBe(templateId);
        (await GetAsync(TenantA, templateId)).Value.Template.ShouldBe(result.Value);
    }

    // The id's UTF-8 byte length is bounded by OpenEhrApplicationOptions.TemplateIdMaxUtf8Bytes, which the get route reads
    // too. Bytes, not characters: "éééé" is 4 characters and 8 bytes. A refusal is a fixed message that does not quote the
    // id, before the store write and before the catalog is warmed.
    [Theory]
    [InlineData("abcdefgh")]
    [InlineData("éééé")]
    [InlineData("ab\uD83D\uDE00\u00E9")]
    public async Task GivenTemplateIdOfExactlyTheByteLimit_WhenUploading_ThenItIsProvisioned(string templateId)
    {
        Encoding.UTF8.GetByteCount(templateId).ShouldBe(8);
        var (upload, catalog) = UploadHandlerWithTemplateIdLimit(8);

        OpenEhrResult<TemplateView> result = await upload.HandleAsync(
            new UploadTemplateCommand(TenantA, WithTemplateId(CnfFixtures.TemplateXml(MinimalEvaluation), templateId)), CancellationToken.None);

        result.IsSuccess.ShouldBeTrue(result.IsSuccess ? null : ((OpenEhrProblem.Invalid)result.Problem).Errors[0]);
        result.Value.TemplateId.ShouldBe(templateId);
        (await GetAsync(TenantA, templateId)).Value.Template.ShouldBe(result.Value);
        (await catalog.GetAsync(TenantA, templateId, CancellationToken.None)).ShouldNotBeNull();
    }

    [Theory]
    [InlineData("abcdefghi")]
    [InlineData("ééééé")]
    [InlineData("abcdefg\u00E9")]
    [InlineData("abcdef\uD83D\uDE00")]
    public async Task GivenTemplateIdOverTheByteLimit_WhenUploading_ThenInvalidWithAFixedMessageAndNothingIsStoredOrWarmed(string templateId)
    {
        Encoding.UTF8.GetByteCount(templateId).ShouldBeGreaterThan(8);
        var (upload, catalog) = UploadHandlerWithTemplateIdLimit(8);

        OpenEhrResult<TemplateView> result = await upload.HandleAsync(
            new UploadTemplateCommand(TenantA, WithTemplateId(CnfFixtures.TemplateXml(MinimalEvaluation), templateId)), CancellationToken.None);

        string error = result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldHaveSingleItem();
        error.ShouldBe("The template id is longer than the server accepts.");
        error.ShouldNotContain(templateId);
        (await ListAsync(TenantA)).Value.ShouldBeEmpty();
        (await GetAsync(TenantA, templateId)).Problem.ShouldBeOfType<OpenEhrProblem.NotFound>();
        (await catalog.GetAsync(TenantA, templateId, CancellationToken.None)).ShouldBeNull();
    }

    [Fact]
    public async Task GivenDefaultOptions_WhenUploadingTemplateIdsAroundTheDefaultByteLimit_ThenOnly256BytesAreAccepted()
    {
        string atTheLimit = new('a', 256);
        string overTheLimit = new('a', 257);

        OpenEhrResult<TemplateView> refused = await UploadAsync(TenantA, WithTemplateId(CnfFixtures.TemplateXml(MinimalEvaluation), overTheLimit));
        OpenEhrResult<TemplateView> accepted = await UploadAsync(TenantA, WithTemplateId(CnfFixtures.TemplateXml(MinimalEvaluation), atTheLimit));

        refused.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors
            .ShouldBe(["The template id is longer than the server accepts."]);
        (await _app.Templates.GetAsync(TenantA, overTheLimit, CancellationToken.None)).ShouldBeNull();
        accepted.Value.TemplateId.ShouldBe(atTheLimit);
        (await ListAsync(TenantA)).Value.ShouldHaveSingleItem().TemplateId.ShouldBe(atTheLimit);
    }

    // The parser refuses a template id with surrounding whitespace, at its <value>'s position (line 39, position 6 of the
    // fixture), rather than trimming it: the id stored would not be the one the document names. The error quotes no id.
    [Theory]
    [InlineData(" vitals")]
    [InlineData("vitals ")]
    [InlineData("\tvitals\n")]
    public async Task GivenTemplateIdWithSurroundingWhitespace_WhenUploading_ThenInvalidAtItsValuesPositionAndNothingIsStored(string templateId)
    {
        OpenEhrResult<TemplateView> result = await UploadAsync(TenantA, WithTemplateId(CnfFixtures.TemplateXml(MinimalEvaluation), templateId));

        string error = result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldHaveSingleItem();
        error.ShouldBe("The template is not a valid OPT 1.4 document (line 39, position 6).");
        error.ShouldNotContain("vitals");
        (await ListAsync(TenantA)).Value.ShouldBeEmpty();
        (await GetAsync(TenantA, "vitals")).Problem.ShouldBeOfType<OpenEhrProblem.NotFound>();
    }

    [Fact]
    public async Task GivenUploadedTemplateAndTheRejectPolicy_WhenUploadingTheSameTemplateIdAgain_ThenAlreadyExistsAndTheFirstIsKept()
    {
        _app.UploadOptions.Reupload = TemplateReuploadPolicy.Reject;
        string first = CnfFixtures.TemplateXml(MinimalEvaluation);
        string second = first.Replace("<concept>Minimal evaluation</concept>", "<concept>Second</concept>", StringComparison.Ordinal);
        await UploadAsync(TenantA, first);

        OpenEhrResult<TemplateView> result = await UploadAsync(TenantA, second);

        result.Problem.ShouldBe(new OpenEhrProblem.AlreadyExists("A template with this template id already exists in the tenant."));
        TemplateDocument stored = (await GetAsync(TenantA, "minimal_evaluation.en.v1")).Value;
        stored.OptXml.ShouldBe(first);
        stored.Template.Concept.ShouldBe("Minimal evaluation");
    }

    [Fact]
    public async Task GivenCanceledToken_WhenUploadingValidTemplate_ThenCanceledAndNothingIsStored()
    {
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(() => _app.UploadTemplate.HandleAsync(
            new UploadTemplateCommand(TenantA, CnfFixtures.TemplateXml(MinimalEvaluation)), cancellation.Token));

        (await ListAsync(TenantA)).Value.ShouldBeEmpty();
    }

    // Malformed text is Invalid when it is parsed, so being canceled instead shows that the parse did not run.
    [Fact]
    public async Task GivenCanceledToken_WhenUploadingMalformedXml_ThenCanceledWithoutParsingIt()
    {
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(() => _app.UploadTemplate.HandleAsync(
            new UploadTemplateCommand(TenantA, "<template>"), cancellation.Token));

        (await ListAsync(TenantA)).Value.ShouldBeEmpty();
    }

    // The parse is synchronous and has no seam, so the token is canceled from inside it. The parser reads an internal
    // reference whose target path does not start with '/' by catching the FormatException it throws (the template is
    // accepted and the reference left unresolved); that exception, first raised on the thread running the upload,
    // cancels the token. The check before the parse has passed by then, so only the check after it keeps the template
    // from being stored. Exceptions on other threads (tests running in parallel) are ignored.
    [Fact]
    public async Task GivenTokenCanceledDuringTheParse_WhenUploadingValidTemplate_ThenCanceledAndNothingIsAdded()
    {
        string xml = OptText.TestTemplate(
            "ignixa_canceled_during_parse.en.v1",
            $"<attributes xsi:type=\"C_SINGLE_ATTRIBUTE\"><rm_attribute_name>context</rm_attribute_name><existence>{OptText.Interval(0, 1)}</existence>"
            + "<children xsi:type=\"ARCHETYPE_INTERNAL_REF\"><rm_type_name>EVENT_CONTEXT</rm_type_name>"
            + $"<occurrences>{OptText.Interval(0, 1)}</occurrences><node_id/><target_path>context</target_path></children></attributes>");
        var store = new CountingTemplateStore(_app.Store);
        var upload = new UploadTemplateHandler(store, _app.Store, _app.Time, new TemplateCatalog(store, _app.Options), _app.Options, _app.UploadOptions);
        using var cancellation = new CancellationTokenSource();
        int uploadThread = Environment.CurrentManagedThreadId;
        bool canceledDuringParse = false;
        void CancelOnTheParseThread(object? sender, FirstChanceExceptionEventArgs e)
        {
            if (Environment.CurrentManagedThreadId == uploadThread && e.Exception is FormatException && !cancellation.IsCancellationRequested)
            {
                canceledDuringParse = true;
                cancellation.Cancel();
            }
        }

        Task<OpenEhrResult<TemplateView>> uploading;
        AppDomain.CurrentDomain.FirstChanceException += CancelOnTheParseThread;
        try
        {
            uploading = upload.HandleAsync(new UploadTemplateCommand(TenantA, xml), cancellation.Token);
        }
        finally
        {
            AppDomain.CurrentDomain.FirstChanceException -= CancelOnTheParseThread;
        }

        await Should.ThrowAsync<OperationCanceledException>(() => uploading);
        canceledDuringParse.ShouldBeTrue();
        store.Adds.ShouldBeEmpty();
        (await ListAsync(TenantA)).Value.ShouldBeEmpty();
        (await upload.HandleAsync(new UploadTemplateCommand(TenantA, xml), CancellationToken.None)).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task GivenUploadedTemplates_WhenListing_ThenTheyAreOrderedByTemplateIdOrdinally()
    {
        await UploadAsync(TenantA, CnfFixtures.TemplateXml("valid_templates/minimal/minimal_observation.opt"));
        await UploadAsync(TenantA, CnfFixtures.TemplateXml(MinimalEvaluation));
        await UploadAsync(TenantA, CnfFixtures.TemplateXml("valid_templates/all_types/Test_all_types_v2.opt"));

        IReadOnlyList<TemplateView> listed = (await ListAsync(TenantA)).Value;

        // Ordinal: upper case sorts before lower case.
        listed.Select(t => t.TemplateId).ShouldBe(["Test_all_types_v2", "minimal_evaluation.en.v1", "minimal_observation.en.v1"]);
    }

    [Fact]
    public async Task GivenUploadedTemplate_WhenGetting_ThenTheViewAndTheXmlAsUploadedAreReturned()
    {
        string xml = CnfFixtures.TemplateXml(MinimalEvaluation);
        TemplateView uploaded = (await UploadAsync(TenantA, xml)).Value;

        TemplateDocument document = (await GetAsync(TenantA, "minimal_evaluation.en.v1")).Value;

        document.Template.ShouldBe(uploaded);
        document.OptXml.ShouldBe(xml);
    }

    [Fact]
    public async Task GivenUnknownTemplateId_WhenGetting_ThenNotFoundWithoutTheId()
    {
        OpenEhrResult<TemplateDocument> result = await GetAsync(TenantA, Marker);

        result.Problem.ShouldBe(new OpenEhrProblem.NotFound("The tenant has no template with this template id."));
    }

    [Fact]
    public async Task GivenTemplateInTenantA_WhenTenantBListsGetsAndUploadsIt_ThenTenantBDoesNotSeeTenantAsTemplate()
    {
        string xml = CnfFixtures.TemplateXml(MinimalEvaluation);
        await UploadAsync(TenantA, xml);

        (await ListAsync(TenantB)).Value.ShouldBeEmpty();
        (await GetAsync(TenantB, "minimal_evaluation.en.v1")).Problem.ShouldBeOfType<OpenEhrProblem.NotFound>();
        (await UploadAsync(TenantB, xml)).Value.TemplateId.ShouldBe("minimal_evaluation.en.v1");
        (await ListAsync(TenantA)).Value.ShouldHaveSingleItem();
    }

    // The parser's element depth limit, compared with the parser itself: the root is at depth 1 and only an element deeper
    // than the limit is refused. At the limit, the check while reading lets the document through, and it fails as the
    // parser alone fails it, for something else.
    [Fact]
    public void GivenDocumentNestedToTheParsersDepthLimit_WhenParsing_ThenTheDepthCheckLetsItThroughAndItFailsAsTheParserFailsIt()
    {
        string xml = Nested(OperationalTemplateParser.MaxElementDepth);
        OperationalTemplateParseException parser = Should.Throw<OperationalTemplateParseException>(() => ParseWithTheParserAlone(xml));
        parser.Reason.ShouldNotContain("depth");

        OperationalTemplateParseException parsed = Should.Throw<OperationalTemplateParseException>(() => TemplateCatalog.Parse(xml));

        parsed.Reason.ShouldBe(parser.Reason);
        (parsed.LineNumber, parsed.LinePosition).ShouldBe((parser.LineNumber, parser.LinePosition));
    }

    // One deeper, the check while reading refuses the element the parser refuses for its depth, at the same position,
    // without naming it.
    [Fact]
    public void GivenDocumentNestedOneDeeperThanTheParsersDepthLimit_WhenParsing_ThenTheDeepestElementIsRefusedWhereTheParserRefusesIt()
    {
        string xml = Nested(OperationalTemplateParser.MaxElementDepth + 1);
        OperationalTemplateParseException parser = Should.Throw<OperationalTemplateParseException>(() => ParseWithTheParserAlone(xml));
        parser.Reason.ShouldContain("depth");

        XmlException refused = Should.Throw<XmlException>(() => TemplateCatalog.Parse(xml));

        (refused.LineNumber, refused.LinePosition).ShouldBe((parser.LineNumber, parser.LinePosition));
        (refused.LineNumber, refused.LinePosition).ShouldBe(OptText.PositionOf(xml, Marker));
        refused.Message.ShouldNotContain(Marker);
    }

    [Fact]
    public async Task GivenDocumentNestedDeeperThanTheParserAllows_WhenUploading_ThenInvalidWithOnlyThePositionOfTheFirstElementTooDeep()
    {
        string xml = Nested(OperationalTemplateParser.MaxElementDepth + 1);
        (int line, int position) = OptText.PositionOf(xml, Marker);

        OpenEhrResult<TemplateView> result = await UploadAsync(TenantA, xml);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe([string.Create(
            CultureInfo.InvariantCulture, $"The template is not a valid OPT 1.4 document (line {line}, position {position}).")]);
        (await ListAsync(TenantA)).Value.ShouldBeEmpty();
    }

    // Both the check while reading and the parser's own stop at the first element past the limit, so a document nested far
    // deeper is refused at once, not after it is read whole. The bound is generous.
    [Fact]
    public async Task GivenDocumentNestedVeryDeeply_WhenUploading_ThenInvalidAtTheFirstElementTooDeepWithinSeconds()
    {
        const int depth = 200_000;
        const string root = "<template xmlns=\"http://schemas.openehr.org/v1\">";
        string xml = root + string.Concat(Enumerable.Repeat("<a>", depth - 1)) + string.Concat(Enumerable.Repeat("</a>", depth - 1)) + "</template>";

        // The root is at depth 1, so the first element too deep is the limit's "<a>"; its position is its name's.
        int firstTooDeep = root.Length + ((OperationalTemplateParser.MaxElementDepth - 1) * "<a>".Length) + 2;
        var elapsed = Stopwatch.StartNew();
        OpenEhrResult<TemplateView> result = await UploadAsync(TenantA, xml);
        elapsed.Stop();

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe([string.Create(
            CultureInfo.InvariantCulture, $"The template is not a valid OPT 1.4 document (line 1, position {firstTooDeep}).")]);
        elapsed.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(5));
    }

    // A template root (depth 1) holding a chain of elements, one per line, down to a Marker element at depth.
    private static string Nested(int depth) =>
        "<template xmlns=\"http://schemas.openehr.org/v1\">\n"
        + string.Concat(Enumerable.Repeat("<a>\n", depth - 2))
        + $"<{Marker}/>\n"
        + string.Concat(Enumerable.Repeat("</a>", depth - 2))
        + "</template>";

    private static OperationalTemplate ParseWithTheParserAlone(string xml)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        return OperationalTemplateParser.Parse(stream);
    }

    // The test template with a <constraints> section (declaring namespaces) holding the given default values of the
    // value attribute of /a.
    private static string WithConstraints(string namespaces, string defaultValues) => OptText.ReplaceFirst(
        OptText.TestTemplate("ignixa_limits.en.v1", string.Empty),
        "</definition>",
        $"</definition><constraints{namespaces}><attributes><rm_attribute_name>value</rm_attribute_name>{defaultValues}"
        + "<differential_path>/a</differential_path></attributes></constraints>");

    private static string DefaultValue(string content) => $"<children><default_value xsi:type=\"DV_TEXT\">{content}</default_value></children>";

    // The test template with count constraints of rmType outside any attribute, one per line: each is a parser warning.
    private static string UnaddressableChildren(int count, string rmType) => OptText.TestTemplate(
        "ignixa_limits.en.v1",
        string.Concat(Enumerable.Repeat(
            $"\n<children xsi:type=\"C_COMPLEX_OBJECT\"><rm_type_name>{rmType}</rm_type_name><occurrences>{OptText.Interval(1, 1)}</occurrences><node_id/></children>",
            count)));

    // Replaces the fixture's template id with templateId, escaped for XML: markup characters as entities, and control
    // characters as character references, so a reader's line-break normalisation leaves them as they are.
    private static string WithTemplateId(string xml, string templateId)
    {
        string escaped = string.Concat(templateId.Select(c => c switch
        {
            '<' => "&lt;",
            '>' => "&gt;",
            '&' => "&amp;",
            _ when char.IsControl(c) => string.Create(CultureInfo.InvariantCulture, $"&#x{(int)c:X};"),
            _ => new string(c, 1),
        }));
        return OptText.ReplaceFirst(xml, "<value>minimal_evaluation.en.v1</value>", $"<value>{escaped}</value>");
    }

    // Replaces the fixture's XML declaration, the text's first line.
    private static string WithDeclaration(string xml, string declaration)
    {
        xml.ShouldStartWith("<?xml version=\"1.0\" encoding=\"utf-8\"?>");
        return declaration + xml["<?xml version=\"1.0\" encoding=\"utf-8\"?>".Length..];
    }

    // An upload handler over the harness's store (so ListAsync and GetAsync see what it stores) and its own catalog, with
    // the template id limit set to bytes; the harness's own handler, which provisions its fixture, keeps the default.
    private (UploadTemplateHandler Upload, TemplateCatalog Catalog) UploadHandlerWithTemplateIdLimit(int bytes)
    {
        var options = new OpenEhrApplicationOptions { TemplateIdMaxUtf8Bytes = bytes };
        var catalog = new TemplateCatalog(_app.Store, options);
        return (new UploadTemplateHandler(_app.Store, _app.Store, _app.Time, catalog, options, _app.UploadOptions), catalog);
    }

    private Task<OpenEhrResult<TemplateView>> UploadAsync(TenantId tenantId, string optXml) =>
        _app.UploadTemplate.HandleAsync(new UploadTemplateCommand(tenantId, optXml), CancellationToken.None);

    private Task<OpenEhrResult<IReadOnlyList<TemplateView>>> ListAsync(TenantId tenantId) =>
        _app.ListTemplates.HandleAsync(new ListTemplatesQuery(tenantId), CancellationToken.None);

    private Task<OpenEhrResult<TemplateDocument>> GetAsync(TenantId tenantId, string templateId) =>
        _app.GetTemplate.HandleAsync(new GetTemplateQuery(tenantId, templateId), CancellationToken.None);
}
