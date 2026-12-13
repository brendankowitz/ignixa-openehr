// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Fhir.DataTypes;

namespace Ignixa.OpenEhr.FhirConnect.Reading;

/// <summary>
/// The issues of one source read, and of the openEHR write plan of the same conversion, in the order they were found,
/// and the worst fidelity they imply. Every message is a fixed text, every FHIR path is built from R4 schema names and
/// numeric indices, and every openEHR path is mapping-authored or built from template node ids, so no supplied text
/// reaches them. At
/// most <see cref="SourceLimits.MaxIssues"/> are listed: two slots are reserved, one for the summary saying that more
/// were found and one for the first limit failure (<c>input-limit</c> or <c>mapping-limit</c>) found once the others
/// are full, so a flood of earlier issues never hides why the source or a read was refused. The fidelity still counts
/// every issue, listed or not. The first fatal issue is always listed without exceeding the cap: once the list is full
/// it takes the place of the last ordinary issue, which the summary then counts, and later fatal issues are counted by
/// the summary only.
/// </summary>
/// <remarks>Owned by one conversion; not thread-safe.</remarks>
internal sealed class SourceDiagnostics
{
    private const string TruncatedMessage = "more issues were found than are listed; the fidelity still counts them";

    private readonly List<FhirConnectIssue> _issues = [];
    private bool _truncated;
    private bool _limitReserveUsed;
    private bool _fatalListed;
    private int _ordinary;

    public IReadOnlyList<FhirConnectIssue> Issues => _issues;

    /// <summary>Gets the worst fidelity reported: <see cref="Fidelity.Lossless"/> exactly when there is no issue.</summary>
    public Fidelity Fidelity { get; private set; } = Fidelity.Lossless;

    public bool HasFatal { get; private set; }

    /// <summary>Gets whether an ordinary issue added now would be listed (rather than only counted by the summary).</summary>
    public bool CanList => !_truncated && _issues.Count < SourceLimits.MaxIssues - 2;

    /// <summary>
    /// Counts an ordinary issue without listing it, so that its text never has to be built: the fidelity counts it, and
    /// the summary says that more issues were found than are listed. For issues reported last, when <see cref="CanList"/>
    /// is false or their details were not kept.
    /// </summary>
    public void CountUnlisted(Fidelity fidelity)
    {
        Fidelity = (Fidelity)Math.Max((int)Fidelity, (int)(fidelity == Fidelity.Lossless ? Fidelity.Lossy : fidelity));
        Summarize();
    }

    /// <summary>Records an issue. A fatal issue implies <see cref="Fidelity.Unmapped"/>.</summary>
    /// <param name="openEhrPath">The openEHR path the issue is about; defaults to the origin's.</param>
    /// <param name="dataTypeIssue">For a <c>data-type</c> issue, the converter's issue, already redacted by the caller.</param>
    public void Add(FhirConnectIssueSeverity severity, string code, string message, string? fhirPath, Fidelity fidelity, SourceReadOrigin? origin = null,
        string? openEhrPath = null, ConversionIssue? dataTypeIssue = null)
    {
        HasFatal |= severity == FhirConnectIssueSeverity.Fatal;
        fidelity = severity == FhirConnectIssueSeverity.Fatal ? Fidelity.Unmapped : fidelity;
        Fidelity = (Fidelity)Math.Max((int)Fidelity, (int)(fidelity == Fidelity.Lossless ? Fidelity.Lossy : fidelity));
        var issue = new FhirConnectIssue(
            severity,
            code,
            message,
            origin?.Location.File ?? string.Empty,
            origin?.Location.Line ?? 0,
            origin?.Location.Column ?? 0,
            string.Empty,
            FhirPath: fhirPath,
            OpenEhrPath: openEhrPath ?? origin?.OpenEhrPath,
            MappingName: origin?.MappingName,
            DataTypeIssue: dataTypeIssue);
        var fatal = severity == FhirConnectIssueSeverity.Fatal;
        if (!_truncated && _issues.Count < SourceLimits.MaxIssues - 2)
        {
            _issues.Add(issue);
            _ordinary = _issues.Count;
            _fatalListed |= fatal;
        }
        else if (fatal && !_fatalListed)
        {
            // Every slot is taken: the first fatal issue replaces the last ordinary one (never a fatal one, since none
            // is listed yet), and the summary counts the issue it replaced.
            _fatalListed = true;
            _issues[_ordinary - 1] = issue;
            Summarize();
        }
        else if (!fatal && !_limitReserveUsed && code is FhirConnectIssueCodes.InputLimit or FhirConnectIssueCodes.MappingLimit)
        {
            _limitReserveUsed = true;
            _issues.Add(issue);
        }
        else
        {
            Summarize();
        }
    }

    private void Summarize()
    {
        if (!_truncated)
        {
            _truncated = true;
            _issues.Add(new FhirConnectIssue(FhirConnectIssueSeverity.Warning, FhirConnectIssueCodes.InputLimit, TruncatedMessage, string.Empty, 0, 0, string.Empty));
        }
    }
}
