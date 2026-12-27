// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt.Examples;

/// <summary>A chosen coded value: code, display and terminology from one source, never mixed.</summary>
internal sealed record ExampleCoded(string Code, string Display, string Terminology);
