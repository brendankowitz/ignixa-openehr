// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Text.RegularExpressions;

namespace Ignixa.OpenEhr.E2ETests;

/// <summary>
/// Projects under <c>src/</c> link vendored files (for example the FHIR Connect schemas, embedded as resources) from
/// <c>vendor/</c> by wildcard. A wildcard that matches nothing is not a build error, so a Docker build context without
/// those files builds an image that fails only at run time. These read the committed files and need no stack, so they
/// are not E2E tests and run in CI. The Dockerfile is read as the instructions the builder executes
/// (<see cref="DockerfileInstructions"/>), so a commented-out <c>COPY</c> does not count, and a heredoc or an
/// <c>escape</c> directive, which that reader does not parse, fails the guard.
/// </summary>
public sealed partial class DeployDockerBuildContextTests
{
    private const string SchemasFolder = "fhirconnect-spec/schemas";
    private const string SchemasCopy = "COPY vendor/fhirconnect-spec/schemas/ vendor/fhirconnect-spec/schemas/";
    private const string SyntaxDirective = "# syntax=docker/dockerfile:1";

    // The folder below vendor/ of an item a project links, such as fhirconnect-spec\schemas from
    // Include="$(MSBuildThisFileDirectory)..\..\..\vendor\fhirconnect-spec\schemas\*.schema.json".
    [GeneratedRegex(@"Include=""[^""]*?[\\/]vendor[\\/](?<folder>[^""*]+?)[\\/][^""\\/]*""")]
    private static partial Regex VendoredItem();

    [Fact]
    public void GivenSrcProjects_WhenTheyLinkVendoredFiles_ThenTheDockerBuildLetsInAndCopiesEachFolder()
    {
        string[] folders = [.. VendoredFolders()];
        string[] ignoreRules = File.ReadAllLines(RepoFile("deploy", "Dockerfile.dockerignore"));

        folders.ShouldNotBeEmpty("the FhirConnect project embeds the vendored FHIR Connect schemas");
        folders.ShouldContain(SchemasFolder);
        foreach (string folder in folders)
        {
            ignoreRules.ShouldContain(rule => rule.StartsWith($"!vendor/{folder}/", StringComparison.Ordinal), $"vendor/{folder} is not let into the build context");
        }

        FoldersNotCopied(RealDockerfile(), folders).ShouldBeEmpty("each vendored folder needs an executed `COPY vendor/<folder>/ vendor/<folder>/`");
    }

    // In-memory mutations of the real Dockerfile: each changes only how the one schemas COPY is written.
    [Theory]
    [InlineData("# " + SchemasCopy)]
    [InlineData("    #" + SchemasCopy)]
    [InlineData("RUN echo \\\n    " + SchemasCopy)]
    [InlineData("RUN true\n# \\\n" + SchemasCopy + " --chmod=0444")]
    public void GivenSchemasCopyNotExecuted_WhenChecked_ThenTheFolderIsReportedNotCopied(string replacement)
    {
        string dockerfile = Mutate(RealDockerfile(), SchemasCopy, replacement);

        FoldersNotCopied(dockerfile, [SchemasFolder]).ShouldBe([SchemasFolder]);
    }

    [Theory]
    [InlineData("COPY vendor/fhirconnect-spec/schemas/ \\\n    vendor/fhirconnect-spec/schemas/")]
    [InlineData("COPY \\\n    # a comment line inside the continuation is dropped\n    vendor/fhirconnect-spec/schemas/ \\  \n\n    vendor/fhirconnect-spec/schemas/")]
    [InlineData("copy   vendor/fhirconnect-spec/schemas/\tvendor/fhirconnect-spec/schemas/")]
    [InlineData("COPY vendor/fhirconnect-spec/schemas/ vendor/fhirconnect-spec/sche\\\nmas/")]
    public void GivenSchemasCopyWrittenDifferently_WhenChecked_ThenItStillCounts(string replacement)
    {
        string dockerfile = Mutate(RealDockerfile(), SchemasCopy, replacement);

        FoldersNotCopied(dockerfile, [SchemasFolder]).ShouldBeEmpty();
    }

    // A COPY inside a heredoc is the heredoc's text, not an instruction; the reader does not parse heredocs, so it
    // refuses the file rather than count the COPY. The builder joins continuation lines with nothing in between, so an
    // operator split across them (`<\` then `<EOF`, also with a dropped comment line between) is a heredoc as well.
    [Theory]
    [InlineData("RUN <<EOF\n" + SchemasCopy + "\nEOF")]
    [InlineData("RUN cat > /tmp/notes <<-'EOF'\n" + SchemasCopy + "\nEOF")]
    [InlineData("COPY <<EOF /tmp/notes\n" + SchemasCopy + "\nEOF")]
    [InlineData("RUN true \\\n    && cat <<\"EOF\"\n" + SchemasCopy + "\nEOF")]
    [InlineData("RUN cat <\\\n<EOF\n" + SchemasCopy + "\nEOF")]
    [InlineData("RUN cat <\\  \n# a comment line inside the continuation is dropped\n<EOF\n" + SchemasCopy + "\nEOF")]
    public void GivenSchemasCopyInsideAHeredoc_WhenChecked_ThenTheReaderRefusesTheDockerfile(string replacement)
    {
        string dockerfile = Mutate(RealDockerfile(), SchemasCopy, replacement);

        Should.Throw<NotSupportedException>(() => FoldersNotCopied(dockerfile, [SchemasFolder]))
            .Message.ShouldBe(DockerfileInstructions.HeredocNotSupported);
    }

    // An escape directive changes the continuation character, so the reader's line joining would be wrong.
    [Theory]
    [InlineData("# escape=`")]
    [InlineData("#ESCAPE = \\")]
    [InlineData("  #  Escape=`")]
    public void GivenAnEscapeParserDirective_WhenChecked_ThenTheReaderRefusesTheDockerfile(string directive)
    {
        string dockerfile = Mutate(RealDockerfile(), SyntaxDirective, SyntaxDirective + "\n" + directive);

        Should.Throw<NotSupportedException>(() => FoldersNotCopied(dockerfile, [SchemasFolder]))
            .Message.ShouldBe(DockerfileInstructions.EscapeDirectiveNotSupported);
    }

    private static IEnumerable<string> FoldersNotCopied(string dockerfile, IEnumerable<string> folders)
    {
        IReadOnlyList<string> instructions = DockerfileInstructions.Parse(dockerfile);
        return folders.Where(folder => !instructions.Contains($"COPY vendor/{folder}/ vendor/{folder}/", StringComparer.Ordinal));
    }

    private static IEnumerable<string> VendoredFolders()
        => Directory.EnumerateFiles(RepoFile("src"), "*.csproj", SearchOption.AllDirectories)
            .SelectMany(project => VendoredItem().Matches(File.ReadAllText(project)))
            .Select(match => match.Groups["folder"].Value.Replace('\\', '/'))
            .Distinct(StringComparer.Ordinal);

    private static string RealDockerfile() => File.ReadAllText(RepoFile("deploy", "Dockerfile"));

    // Replaces the one occurrence of oldText; a mutation that matched nothing (or several places) would test nothing.
    private static string Mutate(string text, string oldText, string newText)
    {
        int first = text.IndexOf(oldText, StringComparison.Ordinal);
        first.ShouldBeGreaterThanOrEqualTo(0, $"the mutation target is not in the Dockerfile: {oldText}");
        text.IndexOf(oldText, first + 1, StringComparison.Ordinal).ShouldBe(-1, $"the mutation target occurs more than once: {oldText}");
        return text.Replace(oldText, newText, StringComparison.Ordinal);
    }

    private static string RepoFile(params string[] relativePath)
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "All.slnx")))
        {
            directory = directory.Parent;
        }

        return Path.Combine([directory?.FullName ?? throw new InvalidOperationException("The repository root (All.slnx) was not found above the test output."), .. relativePath]);
    }
}
