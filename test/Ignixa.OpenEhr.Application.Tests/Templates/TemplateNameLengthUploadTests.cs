// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.Domain;

namespace Ignixa.OpenEhr.Application.Tests.Templates;

/// <summary>
/// The template parser bounds every <c>rm_type_name</c> and <c>rm_attribute_name</c> at 256 characters as written, so an
/// upload with a longer one is not an OPT: it is refused at the name's position, and nothing is stored.
/// </summary>
public sealed class TemplateNameLengthUploadTests
{
    private const string TemplateId = "ignixa_name_length.en.v1";

    private readonly ApplicationHarness _app = new();

    [Fact]
    public async Task GivenAnAttributeNamePaddedToTheLimit_WhenUploaded_ThenItIsStored()
    {
        OpenEhrResult<TemplateView> result = await UploadAsync(PaddedUid(256));

        result.IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task GivenAnAttributeNamePaddedOnePastTheLimit_WhenUploaded_ThenItIsNotAnOptAtTheNamesPositionAndNothingIsStored()
    {
        string optXml = PaddedUid(257);
        int commits = _app.UnitOfWork.Commits.Count;

        OpenEhrResult<TemplateView> result = await UploadAsync(optXml);

        (int line, int position) = OptText.PositionOf(optXml, "rm_attribute_name> uid");
        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe([$"The template is not a valid OPT 1.4 document (line {line}, position {position})."]);
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    /// <summary>The test template whose composition constrains <c>uid</c>, its name padded with whitespace to <paramref name="length"/> characters.</summary>
    private static string PaddedUid(int length)
    {
        string name = " uid" + new string(' ', length - " uid".Length);
        return OptText.TestTemplate(
            TemplateId,
            $"<attributes xsi:type=\"C_SINGLE_ATTRIBUTE\"><rm_attribute_name>{name}</rm_attribute_name><existence>{OptText.Interval(0, 1)}</existence></attributes>");
    }

    private Task<OpenEhrResult<TemplateView>> UploadAsync(string optXml) =>
        _app.UploadTemplate.HandleAsync(new UploadTemplateCommand(ApplicationHarness.TenantA, optXml), CancellationToken.None);
}
