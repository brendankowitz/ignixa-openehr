# -------------------------------------------------------------------------------------------------
# Copyright (c) Ignixa Contributors. All rights reserved.
# Licensed under the MIT License. See LICENSE in the repo root for license information.
# -------------------------------------------------------------------------------------------------

<#
.SYNOPSIS
Regenerates LegacyPathStructures.cs from the legacy archetype path parser of a fixed commit.

.DESCRIPTION
Extracts -Commit (git archive) into -Scratch, a new directory outside the repository, and builds there a console
program that compiles the current ArchetypePathStructure.cs, PathVectors.cs and TemplatePathCorpus.cs against that
commit's Ignixa.OpenEhr.Paths and Ignixa.OpenEhr.Templates. The program parses every vector with that commit's
ArchetypePath.Parse - the legacy hand-written parser, the only one the commit has - and writes the fixture.

-Scratch must not exist: the script creates it and owns only what it creates. It refuses an existing path rather than
reuse or delete it, and refuses a path whose real location (links and junctions resolved) is inside the repository. It
leaves the scratch directory in place; remove it yourself when done.

Never point -Commit at a commit whose ArchetypePath.Parse runs the parser the fixture checks. The legacy parser has
been deleted from the tree since the grammar cutover, so the pinned commit is its only source.

.EXAMPLE
pwsh test/Ignixa.OpenEhr.Paths.Tests/Oracle/New-LegacyPathStructures.ps1

Uses a new, uniquely named scratch directory under the system temporary directory.
#>
#Requires -Version 7.2
param(
    [string] $Commit = '208a66210aa549fc91617100c113da3712df8216add73aed98e629d55ee57111',
    [string] $Scratch = (Join-Path ([IO.Path]::GetTempPath()) "paths-oracle-$([Guid]::NewGuid().ToString('N'))")
)

$ErrorActionPreference = 'Stop'

# The path with every existing link or junction along it replaced by its final target.
function Resolve-RealPath([string] $Path)
{
    $full = [IO.Path]::GetFullPath($Path)
    $real = [IO.Path]::GetPathRoot($full)
    foreach ($part in $full.Substring($real.Length).Split([IO.Path]::DirectorySeparatorChar, [StringSplitOptions]::RemoveEmptyEntries))
    {
        $real = Join-Path $real $part
        if ((Test-Path -LiteralPath $real) -and (Get-Item -LiteralPath $real -Force).LinkTarget)
        {
            $real = [IO.Path]::GetFullPath([IO.Directory]::ResolveLinkTarget($real, $true).FullName)
        }
    }

    return $real.TrimEnd([IO.Path]::DirectorySeparatorChar)
}

$oracle = $PSScriptRoot
$repository = (git -C $oracle rev-parse --show-toplevel).Trim()
$Commit = (git -C $repository rev-parse --verify "$Commit^{commit}").Trim()

$Scratch = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Scratch)
if (Test-Path -LiteralPath $Scratch)
{
    throw "Scratch '$Scratch' already exists. Pass a path that does not exist; this script never reuses or deletes one."
}

$comparison = if ($IsWindows) { [StringComparison]::OrdinalIgnoreCase } else { [StringComparison]::Ordinal }
$realRepository = Resolve-RealPath $repository
$realScratch = Resolve-RealPath $Scratch
if ($realScratch.Equals($realRepository, $comparison) -or $realScratch.StartsWith($realRepository + [IO.Path]::DirectorySeparatorChar, $comparison))
{
    throw "Scratch '$Scratch' resolves to '$realScratch', inside the repository '$realRepository'. Use a path outside it."
}

# New-Item fails if the directory appeared meanwhile, so the run never adopts a directory it did not create.
$Scratch = (New-Item -ItemType Directory -Path $Scratch).FullName
Write-Host "Scratch: $Scratch"
$archive = Join-Path $Scratch 'archive.tar'
git -C $repository archive --format=tar -o $archive $Commit
if ($LASTEXITCODE -ne 0) { throw "git archive $Commit failed" }
tar -xf $archive -C $Scratch
if ($LASTEXITCODE -ne 0) { throw 'tar failed' }
Remove-Item -LiteralPath $archive

$generator = Join-Path $Scratch 'oracle-generator'
New-Item -ItemType Directory -Path $generator | Out-Null
@"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <IsPackable>false</IsPackable>
    <TreatWarningsAsErrors>false</TreatWarningsAsErrors>
    <RunAnalyzersDuringBuild>false</RunAnalyzersDuringBuild>
    <EnforceCodeStyleInBuild>false</EnforceCodeStyleInBuild>
    <NoWarn>`$(NoWarn);CS1574</NoWarn>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="..\src\Core\Ignixa.OpenEhr.Paths\Ignixa.OpenEhr.Paths.csproj" />
    <ProjectReference Include="..\src\Core\Ignixa.OpenEhr.Templates\Ignixa.OpenEhr.Templates.csproj" />
    <Compile Include="$oracle\ArchetypePathStructure.cs" Link="ArchetypePathStructure.cs" />
    <Compile Include="$oracle\PathVectors.cs" Link="PathVectors.cs" />
    <Compile Include="$oracle\TemplatePathCorpus.cs" Link="TemplatePathCorpus.cs" />
  </ItemGroup>
</Project>
"@ | Set-Content -Encoding utf8 (Join-Path $generator 'OracleGenerator.csproj')

@'
using System.Text;
using Ignixa.OpenEhr.Paths;
using Ignixa.OpenEhr.Paths.Tests.Oracle;

var (commit, templates, output) = (args[0], args[1], args[2]);

string Dump(string text) => ArchetypePathStructure.Canonical(text, ArchetypePath.Parse(text));

string Literal(string text)
{
    var builder = new StringBuilder("\"");
    foreach (var c in text)
    {
        _ = c switch
        {
            '"' => builder.Append("\\\""),
            '\\' => builder.Append("\\\\"),
            >= ' ' and <= '~' => builder.Append(c),
            _ => builder.Append("\\u").Append(((int)c).ToString("X4", System.Globalization.CultureInfo.InvariantCulture)),
        };
    }

    return builder.Append('"').ToString();
}

string Raw(string text)
{
    var run = 0;
    var longest = 0;
    foreach (var c in text)
    {
        run = c == '"' ? run + 1 : 0;
        longest = Math.Max(longest, run);
    }

    if (!text.Contains('\n') || text.StartsWith('"') || text.EndsWith('"') || text.Contains('\r'))
    {
        return Literal(text);
    }

    var quotes = new string('"', Math.Max(3, longest + 1));
    var indent = "            ";
    return quotes + "\n" + string.Join("\n", text.Split('\n').Select(line => line.Length == 0 ? line : indent + line)) + "\n" + indent + quotes;
}

void Table(StringBuilder file, string summary, string name, IEnumerable<(string Key, string Value)> rows)
{
    file.Append("    /// <summary>").Append(summary).Append("</summary>\n");
    file.Append("    public static readonly IReadOnlyDictionary<string, string> ").Append(name).Append(" = Rows(\n");
    var first = true;
    foreach (var (key, value) in rows)
    {
        file.Append(first ? string.Empty : ",\n");
        first = false;
        file.Append("        (").Append(Literal(key)).Append(",\n            ").Append(Raw(value)).Append(")");
    }

    file.Append(");\n\n");
}

var names = PathVectors.Named.Select(vector => vector.Name).ToList();
if (names.Distinct(StringComparer.Ordinal).Count() != names.Count)
{
    throw new InvalidOperationException("Duplicate vector names.");
}

var file = new StringBuilder();
file.Append("""
// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

// <auto-generated>
// Generated by New-LegacyPathStructures.ps1. Do not edit; regenerate only from a commit whose
// ArchetypePath.Parse runs the legacy hand-written parser.
// </auto-generated>

namespace Ignixa.OpenEhr.Paths.Tests.Oracle;

/// <summary>
/// Structural fixtures (<see cref="ArchetypePathStructure.Canonical"/>) of the legacy hand-written parser: the
/// <c>ArchetypePath.Parse</c> (<c>ArchetypePathParser.Parse</c>) of commit
""").Append("\n/// ").Append(commit).Append("""
, the only parser that commit has, whose
/// public result types are identical to the current ones. <c>New-LegacyPathStructures.ps1</c> wrote it by compiling
/// the current <see cref="ArchetypePathStructure"/>, <see cref="PathVectors"/> and <see cref="TemplatePathCorpus"/>
/// against that commit. Never regenerate it with the parser it exists to check.
/// </summary>
internal static class LegacyPathStructures
{

""");
file.Append("    /// <summary>The legacy commit the fixtures were generated from.</summary>\n");
file.Append("    public const string Commit = ").Append(Literal(commit)).Append(";\n\n");

Table(file, "<see cref=\"PathVectors.Named\"/>, by name: <see cref=\"ArchetypePathStructure.Compact\"/> of the dump.", "Named",
    PathVectors.Named.Select(vector => (vector.Name, ArchetypePathStructure.Compact(Dump(vector.Text)))));
Table(file, "<see cref=\"PathVectors.Callers\"/>, by text: <see cref=\"ArchetypePathStructure.Fingerprint\"/> of the dump.", "Callers",
    PathVectors.Callers.Select(text => (text, ArchetypePathStructure.Fingerprint(Dump(text)))));
Table(file, "<see cref=\"TemplatePathCorpus.Load\"/>, by template: <see cref=\"ArchetypePathStructure.CorpusDigest\"/> of its dumps.", "Templates",
    TemplatePathCorpus.Load(templates).Select(entry => (entry.Template, ArchetypePathStructure.CorpusDigest(entry.Paths.Select(Dump)))));

file.Append("""
    // Raw string literals take the line endings of this file's checkout; the dumps use '\n'.
    private static Dictionary<string, string> Rows(params (string Key, string Value)[] rows) =>
        rows.ToDictionary(row => row.Key, row => row.Value.Replace("\r\n", "\n", StringComparison.Ordinal), StringComparer.Ordinal);
}

""");
// This program's own literals take the line endings of the script's checkout.
var text = file.ToString().Replace("\r\n", "\n", StringComparison.Ordinal);
File.WriteAllText(output, text.Replace("\n", Environment.NewLine, StringComparison.Ordinal), new UTF8Encoding(false));
Console.WriteLine($"Named={PathVectors.Named.Count} Callers={PathVectors.Callers.Count}");
'@ | Set-Content -Encoding utf8 (Join-Path $generator 'Program.cs')

$templates = Join-Path $Scratch 'vendor/openehr-cnf-templates/valid_templates'
$output = Join-Path $oracle 'LegacyPathStructures.cs'
dotnet run --project (Join-Path $generator 'OracleGenerator.csproj') -c Release -- $Commit $templates $output
if ($LASTEXITCODE -ne 0) { throw 'generator failed' }
