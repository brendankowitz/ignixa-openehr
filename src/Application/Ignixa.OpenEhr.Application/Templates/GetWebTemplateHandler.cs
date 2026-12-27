// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Sdt;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Sdt;
using Medino;

namespace Ignixa.OpenEhr.Application.Templates;

/// <summary>
/// Handles <see cref="GetWebTemplateQuery"/>: the web template of the tenant's current revision of the template, generated
/// from the parse the <see cref="TemplateCatalog"/> holds and serialized to complete UTF-8 bytes on every request, with the
/// generation's warnings counted by code (never their text or paths); nothing
/// generated is kept between requests. An unknown template id (compared ordinally) is <see cref="OpenEhrProblem.NotFound"/>,
/// whose message does not repeat the id. A template whose web template cannot be generated or written (a limit is
/// exceeded, a reference does not resolve, a node id is no path predicate) is <see cref="OpenEhrProblem.Unprocessable"/>
/// with one fixed message that quotes neither the template nor the generator's exception, unless the request was canceled
/// meanwhile. Cancellation (observed up to the moment the document is complete), and a stored
/// template that no longer parses (<see cref="StoredTemplateUnparseableException"/>, a server fault), propagate as they
/// do for every catalog lookup.
/// </summary>
public sealed class GetWebTemplateHandler(TemplateCatalog catalog, SdtFormatOptionsFactory sdtOptions)
    : IRequestHandler<GetWebTemplateQuery, OpenEhrResult<WebTemplateDocument>>
{
    /// <summary>The message of the <see cref="OpenEhrProblem.Unprocessable"/> for a template that has no web template.</summary>
    internal const string NotExpressible = "The template cannot be expressed as a web template.";

    private readonly TemplateCatalog _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
    private readonly SdtFormatOptionsFactory _sdtOptions = sdtOptions ?? throw new ArgumentNullException(nameof(sdtOptions));

    public async Task<OpenEhrResult<WebTemplateDocument>> HandleAsync(GetWebTemplateQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        TenantId.ThrowIfDefault(request.TenantId);
        ArgumentNullException.ThrowIfNull(request.TemplateId);
        CatalogTemplate? template = await _catalog.GetWithRevisionAsync(request.TenantId, request.TemplateId, cancellationToken);
        if (template is null)
        {
            return new OpenEhrProblem.NotFound(GetTemplateHandler.NoSuchTemplate);
        }

        // Generation observes the request's token at every charge; serialization is synchronous and takes no token. The
        // token is also checked between and after them, so that a request canceled meanwhile is never answered with a
        // document, nor with a problem its cancellation caused.
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            WebTemplate webTemplate = WebTemplateGenerator.Generate(template.Template, _sdtOptions.CreateWebTemplate(cancellationToken));
            cancellationToken.ThrowIfCancellationRequested();
            using var utf8 = new MemoryStream();
            WebTemplateJson.Serialize(webTemplate, utf8);
            cancellationToken.ThrowIfCancellationRequested();
            return new WebTemplateDocument(WebTemplateJson.MediaType, utf8.ToArray(), SdtWarningCount.Of([], webTemplate.Issues));
        }
        catch (WebTemplateGenerationException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return new OpenEhrProblem.Unprocessable([NotExpressible]);
        }
    }
}
