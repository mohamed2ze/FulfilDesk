# Testing

FulfilDesk uses layered verification. Each layer answers a different question, and none replaces the layer above it. [Verification commands](VERIFICATION.md) · [Live integration guide](INTEGRATION_GUIDE.md) · [Observed results](VERIFICATION_RESULTS.md)

## Test layers

| Layer | What it proves | Where | Command | Hosted CI |
| --- | --- | --- | --- | --- |
| Domain, contracts, parser, security helpers | Rules for eligible source orders, strict NexaCart response validation, CSV parsing, loopback/token limits | `tests/FulfilDesk.Tests/ContractTests.cs`, `RosterTests.cs`, `NetworkAndTokenTests.cs` | `dotnet test` | Yes |
| Real SQLite persistence and workflow | Schema constraints, migrations, revisions, transactions, picking/packing, refresh staging, restart state | `PersistenceAndExportTests.cs`, `WorkflowTests.cs`, `RefreshTests.cs`, `StartupTests.cs`, `OperationalWorkbenchTests.cs`, `DemoTests.cs` | `dotnet test` | Yes |
| Rendered forms and HTTP workflow | Antiforgery, Origin/Host checks, rendered pages and forms, download responses against real SQLite and a labelled fictional loopback handler | `HttpWorkflowTests.cs`, `OperationalWorkbenchTests.cs` | `dotnet test` | Yes |
| Captured sibling contract fixtures | The real NexaCart page/detail envelopes and the real Emplyo directory CSV stay compatible with the strict client, parser, and import | `LiveContractFixtureTests.cs`, `Fixtures/` | `dotnet test` | Yes |
| Published portfolio demo smoke | 54 checks on the Release-published fictional demo: pages, read-only enforcement (405), no leaks, honest failure responses | `scripts/verify-demo.py` | Publish + run script | Yes |
| Local stack startup smoke | All three loopback services are reachable with expected health and security headers; no credentials used | `scripts/verify-stack.py` | `python3 scripts/verify-stack.py` | No (services not present) |
| Full three-service workflow | Genuine Emplyo export → FulfilDesk import; real NexaCart admin token, orders, refresh; assign/pick/pack; handoff CSV; restart; failure and source-change handling | Manual browser steps in [INTEGRATION_GUIDE.md](INTEGRATION_GUIDE.md) | Follow the guide | No (recorded manually) |

The xUnit suite contains **169 tests** (167 before the two captured-contract tests). All run offline with no sibling repositories, containers, credentials, or network access.

## Run the automated suite and CI steps locally

Run from the repository root with the SDK selected by [global.json](../global.json):

```bash
dotnet restore FulfilDesk.slnx --locked-mode
dotnet build FulfilDesk.slnx -c Release --no-restore
dotnet test tests/FulfilDesk.Tests/FulfilDesk.Tests.csproj -c Release --no-build
dotnet list FulfilDesk.slnx package --vulnerable --include-transitive
```

The test command targets the test project directly; `dotnet test FulfilDesk.slnx --no-build` does not apply `--no-build` correctly. `TreatWarningsAsErrors` and `NuGetAuditMode=all` are set in [Directory.Build.props](../Directory.Build.props), so warnings fail the build.

To run the same demo smoke check as CI:

```bash
dotnet publish src/FulfilDesk.Web/FulfilDesk.Web.csproj -c Release --no-restore \
  -o artifacts/publish-demo /p:UseAppHost=false
ASPNETCORE_ENVIRONMENT=Production FulfilDesk__Mode=PortfolioDemo ASPNETCORE_URLS=http://127.0.0.1:5091 \
  dotnet artifacts/publish-demo/FulfilDesk.Web.dll --contentRoot "$PWD/artifacts/publish-demo" &
demo_pid=$!
# Wait for GET http://127.0.0.1:5091/healthz to return 200, then:
python3 scripts/verify-demo.py --allow-local http://127.0.0.1:5091
kill "$demo_pid"
```

The script exits non-zero and prints the failed check on any mismatch. `--allow-local` is restricted to literal `127.0.0.1`; the public demo check uses its HTTPS origin without that flag.

## Captured sibling contract fixtures

[tests/FulfilDesk.Tests/Fixtures](../tests/FulfilDesk.Tests/Fixtures) contains four files recorded from the sibling projects' labelled fictional development data on December 27, 2026. [The fixture README](../tests/FulfilDesk.Tests/Fixtures/README.md) records the exact capture request and source commit for each file.

- `nexacart-admin-orders-confirmed-page.json` — real paginated `CONFIRMED` list envelope with two order summaries.
- `nexacart-admin-orders-processing-page.json` — real empty paginated `PROCESSING` envelope.
- `nexacart-admin-orders-detail.json` — real detail response for the two-line order listed in the confirmed page (contains fictional customer/shipping fixture data that the adapter must discard).
- `emplyo-employee-directory.csv` — real unfiltered directory export (UTF-8 BOM, CRLF, 10 headers, 20 fictional employees, 17 Active).

`LiveContractFixtureTests` asserts that:

1. The strict `NexaCartClient` requests only `/api/v1/admin/orders?status=CONFIRMED&page=0&size=100`, `/api/v1/admin/orders?status=PROCESSING&page=0&size=100`, and `/api/v1/admin/orders/{id}` as GETs with a bearer token on `127.0.0.1`, deduplicates IDs across statuses, and maps the detail to two SKUs and five units (`NX-EL-001` ×2, `NX-EL-004` ×3).
2. `RosterParser` accepts the CSV's BOM, CRLF, and headers, returns 20 rows with the expected status split, and a real SQLite import stores 20 current employees, 17 Active/eligible, and the expected `EMP-0013` record.

Fixtures are copied to the test output by the `<None Update="Fixtures/**/*">` item in [FulfilDesk.Tests.csproj](../tests/FulfilDesk.Tests/FulfilDesk.Tests.csproj). Only fixture CSVs are exempted from the repository-wide `*.csv` ignore rule.

### Refresh the fixtures deliberately

When NexaCart or Emplyo intentionally changes its response shape:

1. Start the sibling development instances as described in [INTEGRATION_GUIDE.md](INTEGRATION_GUIDE.md), using only their labelled fictional seed data.
2. Capture the same requests shown in the fixture README with a temporary admin token. Never save tokens, authorization headers, real customer data, or logs into fixtures.
3. Save the JSON/CSV files over the existing fixtures, update the fixture README with the new sibling commit/date/request, and run the full test suite.
4. If the contract genuinely changed, update the adapter/parser and its tests together, and document the change in [INTEGRATIONS.md](INTEGRATIONS.md) and [VERIFICATION_RESULTS.md](VERIFICATION_RESULTS.md).

## Live stack startup smoke

With NexaCart on `:8080`, Emplyo on `:5076`, and FulfilDesk on `:5090` running:

```bash
python3 scripts/verify-stack.py
# Optional non-default loopback origins:
python3 scripts/verify-stack.py --fulfildesk http://127.0.0.1:5090 --nexacart http://127.0.0.1:8080 --emplyo http://127.0.0.1:5076
```

The script exits non-zero on failure and prints a JSON report on success. It rejects user-info, paths, queries, fragments, HTTPS, or non-`127.0.0.1` hosts; disables proxy inheritance and redirects; and caps each response at 1 MiB. It performs 9 checks and never submits credentials or mutates state.

It does **not** prove login, roster import, order refresh, picking, packing, CSV export, or source-change handling. Those are covered by the contract/service tests and the full workflow in [INTEGRATION_GUIDE.md](INTEGRATION_GUIDE.md).

## Rules for new tests

- Use real SQLite through `Scenario` (isolated per-test directories under `App_Data/tests/`); do not mock EF Core or substitute in-memory providers.
- Simulated NexaCart responses belong in labelled test doubles inside the test project. Never point automated tests at real sibling services or use fixtures as operational data.
- Keep NexaCart access GET-only in code and assertions, even though the admin token could do more.
- Exercise forms through rendered HTTP requests (TestServer) with Origin/Host headers and antiforgery tokens where relevant; do not bypass security middleware in tests whose claim is about form/security behavior.
- Add a focused regression test for each bug fix, asserting the user-visible or contract-level behavior that failed.
- Do not write tokens, passwords, or real personal data into test logs, fixtures, or assertions.

## CI workflow

[.github/workflows/ci.yml](../.github/workflows/ci.yml) runs on pushes to `main`, pull requests, and manual dispatch with `contents: read` permission. `actions/checkout` and `actions/setup-dotnet` are pinned by full commit SHA. Steps: locked restore, Release build, full test suite, NuGet vulnerability audit, Release demo publish, and `scripts/verify-demo.py --allow-local http://127.0.0.1:5091`.

CI does not deploy. Vercel automatic Git deployments are disabled in [vercel.json](../vercel.json); publishing the demo remains a manual owner action. CI also does not start NexaCart, Emplyo, or SQL Server; the live integration evidence is produced by the documented local workflow and recorded in [VERIFICATION_RESULTS.md](VERIFICATION_RESULTS.md).
