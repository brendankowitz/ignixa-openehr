// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Templates;

namespace Ignixa.OpenEhr.Application.Tests.Templates;

/// <summary>The re-upload policy of <see cref="TemplateUploadOptions"/>: its default, and named policies only.</summary>
public sealed class TemplateUploadOptionsTests
{
    [Fact]
    public void GivenNewOptions_WhenReadingTheReuploadPolicy_ThenItReplacesUnreferencedTemplates()
    {
        new TemplateUploadOptions().Reupload.ShouldBe(TemplateReuploadPolicy.ReplaceUnreferenced);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(-1)]
    public void GivenAValueThatIsNotANamedPolicy_WhenSettingTheReuploadPolicy_ThenItIsRejected(int value)
    {
        var options = new TemplateUploadOptions();

        Should.Throw<ArgumentOutOfRangeException>(() => options.Reupload = (TemplateReuploadPolicy)value);
        options.Reupload.ShouldBe(TemplateReuploadPolicy.ReplaceUnreferenced);
        options.Reupload = TemplateReuploadPolicy.Reject;
        options.Reupload.ShouldBe(TemplateReuploadPolicy.Reject);
    }
}
