# Verification

Run the locked restore, Release build, and full test suite from the repository root.

```bash
dotnet restore FulfilDesk.slnx --locked-mode
dotnet build FulfilDesk.slnx -c Release --no-restore
dotnet test tests/FulfilDesk.Tests/FulfilDesk.Tests.csproj -c Release --no-build
```

The test command targets the test project directly; `dotnet test FulfilDesk.slnx --no-build` does not apply `--no-build` correctly and is not used here.

Run the dependency audit.

```bash
dotnet list FulfilDesk.slnx package --vulnerable --include-transitive
```

The test suite exercises fresh and upgraded SQLite schemas. The standalone EF CLI model-drift check requires `Microsoft.EntityFrameworkCore.Design` in the startup project. The current checkout uses the runtime EF provider for migrations.

## Acceptance checks

| Area | Required evidence |
| --- | --- |
| Roster and availability | Accept contract-shaped CSV and reject malformed or ambiguous rows without replacing the roster. Confirm only the session's unexpired preview. Require current Active status and manual availability. Preserve historical assignments. |
| Refresh | Validate pagination, deduplicate UUIDs, and recheck tracked details. Preserve the last complete snapshot on failure, record observed blockers, and reject forward work on unavailable or incompatible details. |
| Work and persistence | Enforce one lifetime record, valid picking and packing transitions, reasoned reassignment, and stale-form rejection. Verify atomic batch assignment and test that availability can change during source reads and is revalidated before assignment. Verify bulk confirmation requires full quantities and preserves earlier checks. Keep state and activity consistent under concurrent writes and after restart. |
| Filters and triage | Verify literal search, selection/date/filter retention across pagination, actionable blockers, and independent work-record and activity filters. |
| Diagnostics | Exercise `check` on absent, previous, and current schemas. Verify that an upgrade preserves historical rows and that Connection and health responses omit credentials. |
| Handoff and print | Export qualified rows for the selected date, preserve recorded owner, and protect CSV cells. Show timestamps and exclusions. Print shift lists for the full work date and one employee. Verify hold markers, exclusion of Packed work, and page breaks in Chromium print output. |
| Security and workflow | Verify loopback-only GETs, expiring memory-only tokens, Host/origin rules, antiforgery, and private storage. Exercise rendered forms from roster upload to handoff using real SQLite and labelled fictional HTTP responses. |
| Demo | Verify fresh fictional storage, HTTP and SQLite read-only enforcement, absence of source calls or visitor sessions, portable publishing, and clean packaging. Run the [demo smoke check](PORTFOLIO_DEMO.md#local-verification-and-preview). |

Use test-owned SQLite storage. Keep outbound test responses fictional and preserve the HTTP boundaries and antiforgery in form tests. [Operational results](VERIFICATION_RESULTS.md) · [Demo results](DEMO_VERIFICATION.md)

## Live checks

Run the local three-service stack and workflow following [INTEGRATION_GUIDE.md](INTEGRATION_GUIDE.md), and use `python3 scripts/verify-stack.py` for the read-only startup smoke check. The December 27, 2026 execution and its evidence are recorded in [Operational verification results](VERIFICATION_RESULTS.md#december-27-2026--live-nexacart--emplyo--fulfildesk-integration).

1. Record the original projects’ HEAD and worktree status. Ask the operator to use existing independently managed services, export the genuine full Emplyo directory, and enter an ADMIN token in FulfilDesk’s local form.
2. With an eligible existing order, assign, pick, pack, print, and export. Compare source status via GET and verify that FulfilDesk sent no writes. Source inventory and payment verification remain outside these endpoints.
3. Restart only FulfilDesk and verify persisted history. Inspect real print layout and compare both source repositories with the baseline.

If prerequisites are unavailable, report the specific live checks still outstanding.

## Continuous integration

[.github/workflows/ci.yml](../.github/workflows/ci.yml) runs locked restore, Release build, the full xUnit suite (including captured real contract fixtures), the NuGet vulnerability audit, and the published portfolio demo smoke check. It does not run sibling services or deploy. See [TESTING.md](TESTING.md#ci-workflow) for the rationale and local equivalents.
