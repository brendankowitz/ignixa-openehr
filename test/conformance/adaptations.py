"""The runner adaptations listed in the report (`runner.adaptations`): what differs from running upstream as is."""

from ignixa_variables import EHRBASE_ONLY_URLS
from layout_shim import ShimPlan

_EVIDENCE_FILE = "I_DEFINITION_ADL14/upload_opt/I_DEFINITION_ADL14.upload_opt-valid_opt.robot:39"
_EVIDENCE_IMPORT = "Resource ../_resources/keywords/template_opt1.4_keywords.robot"


def count_prerun_removals(log_lines: list[str]) -> int:
    return sum(1 for line in log_lines if line.strip())


def build_adaptations(
    cnf_repository: str,
    cnf_commit: str,
    shim_plan: ShimPlan | None,
    tenant_files: int,
    first_tenant_id: int,
    prerun_removals: int,
) -> list[dict]:
    """RA-1..RA-3 always; RA-4 only when the layout shim was enabled for the run."""
    adaptations = [
        {
            "id": "RA-1",
            "description": (
                "Robot variable file ignixa_variables.py (outranks the suite's sut_config import): no authentication "
                "header (LocalDemo), system id, CONTROL_MODE NONE (remote SUT), the data-set path variables, which "
                "upstream builds from a ${PROJECT_ROOT}/tests/robot/... path that is wrong after upstream's own "
                f"relocation, and the EHRbase-only URLs {', '.join(EHRBASE_ONLY_URLS)} pointed at hosts under the "
                "RFC 6761 reserved domain .invalid, which never resolve, so no request can reach any server."
            ),
        },
        {
            "id": "RA-2",
            "description": (
                "Pre-run modifier ignixa_prerun.py removes only the suite setups and teardowns `startup SUT` and "
                "`shutdown SUT`, which control EHRbase's docker and postgres and parse an EHRbase pom.xml."
            ),
            "removed": prerun_removals,
        },
        {
            "id": "RA-3",
            "description": (
                "Tenant per leaf suite file: each .robot file with tests runs against its own tenant "
                "(consecutive ids in sorted staged path order, starting at firstTenantId: 1 for the in-memory store, "
                "unique per run for SQL Server so no run sees an earlier run's data; defined in the file's own "
                "variable table by the pre-run modifier ignixa_tenants.py before any import, so libraries imported "
                "with ${BASE_URL} get it too), so the state left by one leaf cannot affect another. Upstream expects "
                "a fresh SUT per top-level run. Tests within a leaf still share its tenant; the shipped "
                "TemplateUpload:Reupload default (Reject) returns the 409 Conflict required by ITS-REST 1.1.0 "
                "for an existing ADL 1.4 template_id (see NE-010 and NE-013). The runner verifies from "
                "output.xml that no file sent a request to another tenant (check tenant-isolation)."
            ),
            "leafFiles": tenant_files,
            "firstTenantId": first_tenant_id,
        },
    ]
    if shim_plan is not None:
        adaptations.append(_layout_shim_entry(cnf_repository, cnf_commit, shim_plan))
    return adaptations


def _layout_shim_entry(cnf_repository: str, cnf_commit: str, plan: ShimPlan) -> dict:
    files = sorted({file for stub in plan.stubs for file in stub.files})
    entry = {
        "id": "RA-4",
        "description": (
            "Layout shim in the staged tree only: upstream moved the I_DEFINITION_ADL14 leaf files one directory "
            "deeper without fixing their `../_resources/...` Resource imports, so a forwarding stub is written at "
            "each missing path that imports the real resource file. Nothing is copied, vendor/ is never touched, and "
            "it applies only to suites in layoutShim.allowedSuites."
        ),
        "files": files,
        "evidence": (
            f"{cnf_repository} commit {cnf_commit}, {_EVIDENCE_FILE} (`{_EVIDENCE_IMPORT}`)"
        ),
    }
    if plan.unresolved:
        entry["unresolvedImports"] = [f"{u.file}: {u.resource}" for u in plan.unresolved]
    return entry
