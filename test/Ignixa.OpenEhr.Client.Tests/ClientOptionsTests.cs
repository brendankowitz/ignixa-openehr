// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Net;
using Ignixa.OpenEhr.Client.Tests.TestSupport;
using Ignixa.OpenEhr.Serialization;

namespace Ignixa.OpenEhr.Client.Tests;

public sealed class ClientOptionsTests
{
    [Fact]
    public void GivenNewOptions_WhenReadingDefaults_ThenJsonAndV2()
    {
        var options = new OpenEhrClientOptions();

        options.Format.ShouldBe(OpenEhrContentFormat.Json);
        options.XmlNamespace.ShouldBe(OpenEhrXmlNamespace.V2);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(2)]
    public void GivenUndefinedFormat_WhenCreatingOptions_ThenThrows(int format)
    {
        ArgumentOutOfRangeException exception = Should.Throw<ArgumentOutOfRangeException>(
            () => new OpenEhrClientOptions { Format = (OpenEhrContentFormat)format });

        exception.ParamName.ShouldBe("value");
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(2)]
    public void GivenUndefinedXmlNamespace_WhenCreatingOptions_ThenThrows(int ns)
    {
        ArgumentOutOfRangeException exception = Should.Throw<ArgumentOutOfRangeException>(
            () => new OpenEhrClientOptions { XmlNamespace = (OpenEhrXmlNamespace)ns });

        exception.ParamName.ShouldBe("value");
    }

    [Fact]
    public async Task GivenNullOptions_WhenCreatingClient_ThenBehavesAsJson()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.Created);
        var client = new OpenEhrClient(new HttpClient(handler), OpenEhrServiceAddress.SingleTenant(new Uri("https://ehr.example.org")), options: null);

        await client.CreateEhrAsync(Fixtures.EhrStatus(), OpenEhrReturn.Representation);

        handler.SingleRequest.Header("Content-Type").ShouldBe("application/json");
        handler.SingleRequest.Header("Accept").ShouldBe("application/json");
        handler.SingleRequest.Body.ShouldBe(Fixtures.EhrStatusJson);
    }

    // Binaries compiled against the three-parameter constructor bind to exactly that signature.
    [Fact]
    public void GivenTheFirstReleasesConstructor_WhenBound_ThenItStillExists()
    {
        typeof(OpenEhrClient).GetConstructor([typeof(HttpClient), typeof(OpenEhrServiceAddress), typeof(Func<CancellationToken, ValueTask<string?>>)])
            .ShouldNotBeNull();
    }

    [Fact]
    public async Task GivenTheThreeParameterConstructor_WhenTheRequestIsNotHttps_ThenTheTokenIsNotSent()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, "[]");
        var client = new OpenEhrClient(new HttpClient(handler), OpenEhrServiceAddress.SingleTenant(new Uri("http://ehr.example.org")), _ => ValueTask.FromResult<string?>("token"));

        await Should.ThrowAsync<InvalidOperationException>(() => client.ListTemplatesAsync());

        handler.Requests.ShouldBeEmpty();
    }
}
