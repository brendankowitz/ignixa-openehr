// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain.Templates;

namespace Ignixa.OpenEhr.Domain.Tests;

public sealed class TemplateRecordTests
{
    [Theory]
    [InlineData("", "<template/>")]
    [InlineData("t1", "")]
    public void GivenEmptyIdOrXml_WhenConstructed_ThenThrows(string templateId, string optXml)
    {
        Should.Throw<ArgumentException>(
            () => new TemplateRecord(templateId, optXml, null, null, DateTimeOffset.UnixEpoch));
    }
}
