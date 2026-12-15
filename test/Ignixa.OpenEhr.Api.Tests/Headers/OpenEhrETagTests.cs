// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Api.Headers;

namespace Ignixa.OpenEhr.Api.Tests.Headers;

public sealed class OpenEhrETagTests
{
    [Theory]
    [InlineData("8849182c-82ad-4088-a07f-48ead4180515::openEHRSys.example.com::2", "W/\"8849182c-82ad-4088-a07f-48ead4180515::openEHRSys.example.com::2\"")]
    [InlineData("347a5490-55ee-4da9-b91a-9bba710f730e", "W/\"347a5490-55ee-4da9-b91a-9bba710f730e\"")]
    public void GivenAnIdentifier_WhenFormatted_ThenItIsAWeakQuotedEntityTag(string identifier, string expected)
    {
        OpenEhrETag.Weak(identifier).ShouldBe(expected);
    }

    [Theory]
    [InlineData("")]
    [InlineData("a\"b")]
    [InlineData("a b")]
    [InlineData("a\u007fb")]
    [InlineData("caf\u00e9")]
    public void GivenAnIdentifierThatIsNotAnEntityTagCharacterSequence_WhenFormatted_ThenThrows(string identifier)
    {
        Should.Throw<ArgumentException>(() => OpenEhrETag.Weak(identifier));
    }
}
