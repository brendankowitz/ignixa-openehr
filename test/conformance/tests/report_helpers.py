"""Builders shared by the report tests."""

from named_exceptions import NamedException
from report import CollectedTest, ReportInput

VENDOR = "vendor/openehr-cnf-robot/robot"


def named(id_: str, tests: tuple[str, ...], **overrides) -> NamedException:
    fields = dict(
        id=id_, title="Title", category="spec-deviation", reason="Because.",
        reference="docs/x.md", approval="approved", tests=tests,
    )
    fields.update(overrides)
    return NamedException(**fields)


def collected(test_id: str, status: str, message: str = "", vacuous: bool = False, not_run: tuple[str, ...] = ()) -> CollectedTest:
    name = test_id.split("::", 1)[1]
    return CollectedTest(
        id=test_id, name=name, file=f"{VENDOR}/{test_id.split('::', 1)[0]}", tags=["t"], status=status, message=message,
        vacuous=vacuous, not_run=not_run,
    )


def report_input(**overrides) -> ReportInput:
    fields = dict(
        generated_at="2026-12-14T00:00:00Z",
        cnf_repository="https://github.com/openEHR/specifications-CNF",
        cnf_commit="239dfb4ed2c634ca713aee95df074604a6f5ab56",
        vendor_path="vendor/openehr-cnf-robot",
        profile="CORE",
        server_commit="abc123",
        storage="InMemory",
        tenancy_mode="MultiTenant",
        base_url_template="/tenant/{tenantId}/openehr/v1",
        authentication="LocalDemo",
        aql_enabled=False,
        compatibility={},
        python="3.12.10",
        robot_framework="6.1.1",
        adaptations=[{"id": "RA-1", "description": "Variables."}],
        runner_checks=[{"id": "tenant-zero-unreachable", "status": "PASS", "detail": "ok"}],
        suites=[("I_EHR_SERVICE", "EHR", [collected("I_EHR_SERVICE/a.robot::A", "PASS")])],
    )
    fields.update(overrides)
    return ReportInput(**fields)
