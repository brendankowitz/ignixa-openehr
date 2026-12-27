// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Serialization;

namespace Ignixa.OpenEhr.Web.Tests.ClientRoundTrip;

/// <summary>
/// The vendored CNF templates and compositions, read from the repository's <c>vendor</c> folder (this project copies only
/// the FHIR Connect slice to its output), and the RM objects the round trips send.
/// </summary>
internal static class ClientFixtures
{
    public const string EvaluationTemplateId = "minimal_evaluation.en.v1";
    public const string ObservationTemplateId = "minimal_observation.en.v1";

    private static readonly Lazy<string> RepositoryRoot = new(FindRepositoryRoot);

    /// <summary>The repository root: the folder above the test output that holds <c>All.slnx</c>.</summary>
    public static string Root => RepositoryRoot.Value;

    /// <summary>The OPT of <see cref="EvaluationTemplateId"/>, which <see cref="Evaluation"/> and <see cref="EvaluationRevised"/> conform to.</summary>
    public static string EvaluationTemplate => ReadTemplate("minimal_evaluation.opt");

    /// <summary>The OPT of <see cref="ObservationTemplateId"/>, which no fixture composition uses.</summary>
    public static string ObservationTemplate => ReadTemplate("minimal_observation.opt");

    /// <summary>A COMPOSITION named <c>C_Minimal</c> holding a quantity of 78.5 kg.</summary>
    public static Rm.Composition Evaluation => ReadComposition("minimal_evaluation_1");

    /// <summary>A COMPOSITION named <c>D_Minimal</c> holding a quantity of 79.3 kg.</summary>
    public static Rm.Composition EvaluationRevised => ReadComposition("minimal_evaluation_2");

    /// <summary>An EHR_STATUS whose subject is <paramref name="subjectId"/> in the <c>examples</c> namespace.</summary>
    public static EhrStatus StatusWithSubject(string subjectId) =>
        OpenEhrJson.Deserialize<EhrStatus>(
            $$$"""
            {"_type":"EHR_STATUS","archetype_node_id":"openEHR-EHR-EHR_STATUS.generic.v1","name":{"_type":"DV_TEXT","value":"EHR status"},"subject":{"_type":"PARTY_SELF","external_ref":{"_type":"PARTY_REF","id":{"_type":"GENERIC_ID","value":"{{{subjectId}}}","scheme":"id_scheme"},"namespace":"examples","type":"PERSON"}},"is_queryable":true,"is_modifiable":true}
            """);

    /// <summary>The object id of a version uid (<c>uuid::system::version</c>).</summary>
    public static string ObjectIdOf(string versionUid) => versionUid[..versionUid.IndexOf("::", StringComparison.Ordinal)];

    private static string ReadTemplate(string fileName) =>
        File.ReadAllText(Path.Combine(RepositoryRoot.Value, "vendor", "openehr-cnf-templates", "valid_templates", "minimal", fileName));

    private static Rm.Composition ReadComposition(string name) =>
        OpenEhrJson.Deserialize<Rm.Composition>(
            File.ReadAllText(Path.Combine(RepositoryRoot.Value, "vendor", "openehr-cnf-compositions", "query", "data_load", "compositions", name + ".composition.json")));

    private static string FindRepositoryRoot()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "All.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException("The repository root (the folder holding All.slnx) is not above the test output.");
    }
}
