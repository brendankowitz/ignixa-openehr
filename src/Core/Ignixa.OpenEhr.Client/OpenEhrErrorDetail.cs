// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
namespace Ignixa.OpenEhr.Client;

/// <summary>One error the server reported: its text and, when the server coded it, the code string.</summary>
public sealed record OpenEhrErrorDetail(string Message, string? Code);
