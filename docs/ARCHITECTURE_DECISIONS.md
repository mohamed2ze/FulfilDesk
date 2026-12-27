# Architecture decisions

Decisions recorded while verifying the first live NexaCart + Emplyo + FulfilDesk integration milestone on December 27, 2026. Each entry states the context, the choice, alternatives considered, and the trade-offs accepted. [Integration guide](INTEGRATION_GUIDE.md) · [Verification results](VERIFICATION_RESULTS.md)

## ADR-001: Protect sibling contracts with fixtures captured from real services

**Context.** FulfilDesk's automated tests used labelled fictional HTTP doubles and synthetic CSV input. The contracts in [INTEGRATIONS.md](INTEGRATIONS.md) matched the sibling source on inspection, but no test exercised the exact payloads the real NexaCart and Emplyo services emit. Hosted CI has no access to either service.

**Decision.** Capture payloads from locally running development instances and commit them as test fixtures under [tests/FulfilDesk.Tests/Fixtures](../tests/FulfilDesk.Tests/Fixtures):

- NexaCart `GET /api/v1/admin/orders?status=CONFIRMED&page=0&size=100`, the corresponding `PROCESSING` page, and a detail response for one listed order, captured from NexaCart `3c49a8f` in its `dev` profile.
- The unfiltered Emplyo employee-directory CSV exported from Emplyo `0bcdc32` seeded development data (20 fictional employees, 17 Active).

[LiveContractFixtureTests.cs](../tests/FulfilDesk.Tests/LiveContractFixtureTests.cs) replays the JSON through the real strict `NexaCartClient` (including pagination, deduplication, detail validation, GET-only request shape), and the CSV through `RosterParser` and a real SQLite roster import. Fixtures contain only fictional development seed data; [the fixture README](../tests/FulfilDesk.Tests/Fixtures/README.md) records provenance and capture requests.

**Alternatives.**

- *Run NexaCart and Emplyo inside CI:* rejected. It would couple FulfilDesk CI to a Java/PostgreSQL stack and SQL Server, require cross-repository builds and credentials, and add heavy, slow infrastructure for a small .NET app.
- *Optional live contract test that skips when services are absent:* rejected as the primary protection. Skips go unnoticed, and an operator still has to maintain tokens and running services. The live stack remains a documented manual verification.
- *Keep source-review-only contracts:* rejected. It does not catch field, envelope, or encoding drift.

**Trade-offs.** Fixtures pin a moment in time. Intentional contract changes require refreshing them, and they cannot prove authentication, listener behavior, or live network boundaries. They are paired with the documented live run and `scripts/verify-stack.py`. The repository `.gitignore` still ignores stray CSV files; an explicit negation tracks only fixture CSVs.

## ADR-002: Single-repository, sibling-free CI with a published demo smoke check

**Context.** The repository had no workflow automation. Verification depended on running commands manually. The sibling services cannot be treated as CI dependencies, and only the fictional `PortfolioDemo` mode is safe for public hosting automation.

**Decision.** Add [.github/workflows/ci.yml](../.github/workflows/ci.yml) triggered on pushes to `main`, pull requests, and manual dispatch, with read-only repository permission and action versions pinned by full commit SHA. The job runs:

1. locked restore (`dotnet restore FulfilDesk.slnx --locked-mode`),
2. Release build (`TreatWarningsAsErrors` is enabled in [Directory.Build.props](../Directory.Build.props)),
3. the full xUnit suite (including the captured real contract fixtures),
4. NuGet vulnerability audit with transitive packages,
5. Release publish of the fictional demo and `scripts/verify-demo.py --allow-local` against it.

**Alternatives.**

- *Add the three-service integration stack to CI:* rejected for the same cost and coupling reasons as ADR-001, and it would require managing SQL Server and Spring Boot images and per-run secrets in CI.
- *Use an unpinned action tag:* rejected to keep the workflow consistent with the project's supply-chain posture.
- *Run only `dotnet test` and omit the published demo smoke:* rejected. The demo publish path catches packaging, static asset, and configuration regressions that unit tests miss, at low cost.

**Trade-offs.** CI proves offline contract compatibility and demo smoke behavior, not live sibling interoperability. Live verification results are recorded in [VERIFICATION_RESULTS.md](VERIFICATION_RESULTS.md) instead of being implied by a green check. Hosted CI runs do not deploy: Vercel automatic Git deployments are disabled by `git.deploymentEnabled: false` in [vercel.json](../vercel.json), and publication of the demo remains a manual operator step.

## ADR-003: Read-only stack smoke script, separate from the full workflow

**Context.** After starting NexaCart, Emplyo, and FulfilDesk locally, an operator needs a fast, safe confirmation that each loopback service is up with expected security headers. It must not need tokens, credentials, or write access to any service, and it should add no Python package dependency.

**Decision.** Add [scripts/verify-stack.py](../scripts/verify-stack.py). It accepts only credential-free `http://127.0.0.1` origins, bypasses proxies and redirects, bounds response size, and checks:

- FulfilDesk `/healthz` (`FulfilDesk operational`, no cookie, `no-store`, CSP/security headers), `/` (Daily board, no password field, CSP frame denial), `/Connection`, bad-Host rejection, and cross-origin POST rejection;
- NexaCart `/actuator/health` status `UP`;
- Emplyo `/health/live`, `/health/ready`, and the `/Account/Login` form with antiforgery token.

**Alternatives.**

- *Automate the entire browser workflow in the repository:* deferred. Reproducing login, roster upload, picking, packing, downloads, and source mutations would add Playwright/Node dependencies and sensitive test credentials to the project. The real workflow is documented step by step in [INTEGRATION_GUIDE.md](INTEGRATION_GUIDE.md) and was executed end to end with a temporary Playwright harness during verification.
- *Fold sibling checks into `verify-demo.py`:* rejected. That script verifies the fictional demo's read-only and no-outbound-call guarantees; mixing operational endpoints would blur the security modes.

**Trade-offs.** A passing stack smoke does not prove the full warehouse workflow; contract fixture tests and the documented live run cover that. It also intentionally rejects non-loopback origins, so it is a local development tool.

## ADR-004: Keep FulfilDesk product code and sibling repositories unchanged

**Context.** The live run exercised real roster export and import, real admin-token connection, refresh of four real orders, assignment, picking, packing, CSV handoff, restart persistence, rejected-token handling, and post-pack source status changes. No contract mismatch, data loss, wrong eligibility decision, or security boundary failure appeared.

**Decision.** Make no changes to `src/FulfilDesk.Web`, `NexaCart`, or `Emplyo` in this milestone. Changes are limited to FulfilDesk verification assets, CI, documentation, and the `.gitignore` exception needed for the captured CSV fixture. The existing safety properties are preserved as verified: loopback-only GET access to NexaCart, in-memory session token with expiry, local `Packed` remaining distinct from NexaCart status, and handoff exclusion of blocked or incomplete work.

**Alternatives.** Introducing refactors or speculative fixes without a reproduced defect was rejected as out of scope and riskier than leaving the verified code intact. Script selector failures during browser automation were defects in the temporary harness, not in the application, and did not justify product changes.

**Trade-offs.** No new product behavior was added, so the milestone's value is evidence, regression protection, and a repeatable local procedure. Sibling repositories remained clean at their audited commits.

## ADR-005: Isolated local stack and disposable storage for live verification

**Context.** The workstation already had stopped containers (`emplyo-web`, `mssql`) and an existing gitignored FulfilDesk database. Live verification needed realistic services without altering existing data, inspecting existing secrets, or binding FulfilDesk to an unintended source.

**Decision.**

- Run NexaCart from its existing Compose file under a separate project name (`fulfildesk-e2e`) with a private env file in `/tmp/opencode/fulfildesk-stack`.
- Run a fresh SQL Server container (`fulfildesk-mssql`, SQL Server 2022, host port `14330`, memory capped) with a new volume for Emplyo, and disable Emplyo's automatic container helper with `EMPLYO_SKIP_DB_CHECK=1`.
- Run FulfilDesk with explicit environment variables and a fresh `FulfilDesk__DataDirectory=App_Data/real-e2e-20261227` inside the web content root, leaving `src/FulfilDesk.Web/App_Data/fulfildesk.db` untouched.
- Generate per-run credentials with `openssl`, store them only in mode-600 files outside the repositories, and never place them in source, docs, fixtures, or command output.

**Alternatives.** Reusing the existing `mssql` or FulfilDesk databases was rejected because it risks existing user data and mixes verification state with prior work. Containerizing all three services was rejected as unnecessary scope; Emplyo documents source execution against SQL Server, and FulfilDesk runs natively as its operational mode expects.

**Trade-offs.** The procedure involves more explicit terminal steps than a single Compose file, all documented in [INTEGRATION_GUIDE.md](INTEGRATION_GUIDE.md). The Docker VM's memory limit means only the small isolated containers should run concurrently with the host processes. Any pre-existing containers that were stopped for port availability remain stopped with their volumes untouched and can be restarted by their owner.
