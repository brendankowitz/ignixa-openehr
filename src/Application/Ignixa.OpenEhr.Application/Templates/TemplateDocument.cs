// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
namespace Ignixa.OpenEhr.Application.Templates;

/// <summary>A provisioned operational template: its metadata and its OPT 1.4 XML exactly as uploaded.</summary>
public sealed record TemplateDocument(TemplateView Template, string OptXml);
