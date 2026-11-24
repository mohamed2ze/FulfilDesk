# Acceptance and verification plan

See [VERIFICATION_RESULTS.md](VERIFICATION_RESULTS.md) for the operational A1–A20 results, commands, source preservation and remaining live checks.

The portfolio extension also requires [DEMO_VERIFICATION.md](DEMO_VERIFICATION.md): isolated storage, no source/token/upload access, read-only HTTP/services/SQLite, stateless visitors, portable publishing, safe packaging and actual external HTTPS checks. Local tests cannot satisfy the last requirement. See [PORTFOLIO_DEMO.md](PORTFOLIO_DEMO.md) for reproducible deployment/redeployment/rollback.

## Acceptance matrix

| ID | Check | Required evidence |
| --- | --- | --- |
| A1 | Genuine Emplyo directory shape | Parser accepts BOM, CRLF, header reordering, quoted commas/doubled quotes/embedded newlines and protected apostrophe values without corrupting identity |
| A2 | Invalid imports | Missing/duplicate/extra headers, malformed quoting/encoding, invalid statuses, duplicate/ambiguous keys, missing values, empty data and size limits reject without replacing current data |
| A3 | Preview/commit | Preview changes no roster; commit is session-bound and atomic; a tampered/expired preview cannot import arbitrary posted rows |
| A4 | Staff eligibility | Only current-import Active staff manually available for the selected date qualify; missing/inactive staff keep history and block new/progressing work |
| A5 | Pagination and details | Multiple pages/statuses and tracked-order rechecks are handled; UUID duplicates deduplicate; invalid/repeating pagination fails explicitly; list summaries alone never become fabricated item details |
| A6 | Refresh safety | Request failures/malformed details/limits preserve previous snapshot and work; last-success time does not advance; `404` blocks affected known orders without deleting history |
| A7 | Live source changes | Cancelled/shipped/delivered/pending/unknown source states and changed item snapshots cannot be packed; stale filtered-list absence is never treated as cancellation |
| A8 | Assignment uniqueness | The same order cannot acquire two lifetime work records, including across dates, retries or concurrent requests |
| A9 | Workflow validation | Cannot skip picking, check unrelated lines, pack with unchecked lines, pack twice or mutate packed work; meaningful errors leave state consistent |
| A10 | Reassignment | Eligible new owner/date required; reason/history recorded; unfinished checklist carries over visibly; source status rechecked |
| A11 | Concurrency | Stale form versions and concurrent packing/assignment do not overwrite newer work or create duplicate state/events |
| A12 | Persistence | Reopening a real SQLite file/app preserves roster, availability, assignments, picked lines, packed timestamps and activity history |
| A13 | Export/print | Correct selected-date qualifying packed rows, source/local status distinction, UTC/source-check timestamps, invariant formatting, hostile-cell protection and usable print layout |
| A14 | Credentials | Token stays server-memory-only and clears on disconnect/expiry/401/403/restart; no token in database, cookies, HTML responses, URLs, configuration or logs |
| A15 | Network boundary | Every outbound adapter request is GET to the approved loopback base; reject remote/userinfo/unsafe URLs, non-loopback resolution, redirects and ambient proxy forwarding |
| A16 | Local UI boundary | Loopback listener/Host checks, CSRF, session isolation for previews/tokens, input validation, HTML encoding and no-store are exercised; unsafe requests without antiforgery fail |
| A17 | Full HTTP workflow | Through the actual forms: roster upload/preview/commit → availability → refresh → assign → start/check/pack → CSV; use real SQLite and labelled HTTP test doubles |
| A18 | Source protection | Original-project HEAD/status compared before/after; no source edits, builds, migration/seeding commands, source tests or source write requests executed |
| A19 | Honest integration status | Live GET verification distinguished from fixtures; missing token/orders/services recorded as limitations, never replaced by an unlabeled simulated connection |
| A20 | Documentation | README prerequisites/configuration/startup/usage match the implementation; `.env.example` has no credentials and its loading behavior is documented |

## Test design

- Use xUnit for domain/service tests and `WebApplicationFactory`/TestServer for forms and HTTP boundaries.
- Use the real EF SQLite provider, not EF InMemory, for relational constraints, transactions, migrations and concurrency tests. Keep an in-memory SQLite connection open for tests that need it; use an owned temporary file for reopen/persistence checks.
- Isolate every test database within FulfilDesk-owned artifacts or approved temporary storage. Never derive a test connection from Emplyo/NexaCart configuration or call their migration/seed helpers.
- Replace only the outbound NexaCart transport in isolated tests. Assert exact method/path/query and simulate page/detail responses, auth failures, terminal statuses, timeouts, redirects, invalid data and changing source records.
- Keep fixtures fictional and clearly named as test fixtures. Derive their contract from inspected DTOs/exports, not invented API behavior. No automatic operational demo mode or seeding is required.
- Run concurrency tests with independent scopes/connections against the same test SQLite database; a single fake repository is not evidence that a database constraint works.
- Use a deterministic clock for date/expiry cases and verify that source/local timestamps are not confused.
- Exercise antiforgery rather than disabling it to simplify the end-to-end form test. Inspect token-bearing responses/log output without printing the token into test results.
- A browser smoke test is useful if existing local browser tooling is available, but do not require a new global browser/dependency install. Real HTTP tests plus an explicitly reported manual/browser UI check are the minimum practical verification.

## Setup and checks

These commands were exercised from `FulfilDesk/`. GNU/Linux `cp --update=none` preserves an existing configuration file:

```bash
dotnet restore FulfilDesk.slnx --locked-mode
dotnet tool restore
dotnet build FulfilDesk.slnx -c Release --no-restore
dotnet test FulfilDesk.slnx -c Release --no-build
dotnet list FulfilDesk.slnx package --vulnerable --include-transitive
cp --update=none .env.example .env
set -a
source ./.env
set +a
dotnet run --project src/FulfilDesk.Web --no-launch-profile -- migrate
dotnet run --project src/FulfilDesk.Web --no-launch-profile
```

The explicit shell loading is necessary because standard ASP.NET Core configuration does not read `.env` automatically. `.env.example` must contain only shell-compatible non-secret defaults; warn users not to source untrusted downloaded files. The `migrate` command must affect only the new app's private SQLite schema and must not start either source system.

If the implementation changes a project filename or command interface, update every documented command, including this page, and rerun it. Test build/check commands should complete with no errors; fix project warnings rather than silently suppressing them. A dependency audit should be run and its actual result recorded when network/tooling permits.

## Live/manual workflow

1. Record a fresh read-only baseline for both original repositories; do not reset a dirty tree. Note that another process may change them concurrently.
2. Ask the operator to ensure their existing source services are running. Do not start/stop or migrate them automatically.
3. The operator downloads the full Emplyo roster as HR/admin and imports it through FulfilDesk. No credentials or real roster file need to be pasted into the AI chat.
4. The operator obtains a NexaCart ADMIN token using its own supported client, enters it locally, and selects refresh. The AI must not extract it from a secret file or inspect its value.
5. If an eligible existing order is available, mark a staff member available for an explicit date, assign the order, start picking, check every line and pack it.
6. Re-read the corresponding order through the GET-only adapter and compare its source status. Verify from adapter tests/request evidence that no source mutation was sent. The allowed order endpoints do not expose inventory, so do not claim an independent live inventory audit; unrelated users/processes may also change source data concurrently. Do not query source databases or create test orders to manufacture evidence.
7. Stop/restart only FulfilDesk, reconnect its ephemeral token if necessary, verify persistent history and download/inspect the safe handoff CSV. Check print layout and keyboard/form usability.
8. Compare the original repositories to the initial baseline. If HEAD/status changed externally, report that observation accurately instead of claiming an identical snapshot or reverting changes.

If no suitable source data or token is available, isolated HTTP/SQLite tests can still pass. Record **"live authenticated workflow not verified"** and identify the missing step. Never say both connections were validated when only test doubles were used.

## README checklist

Keep README aligned with the implementation. Include:

- Purpose, target user, benefit to each existing project and scope exclusions.
- Installed prerequisites versus packages to restore; exact setup/build/test/start commands.
- Configuration names, defaults, `.env` loading, data location, explicit migration command and non-destructive backup guidance.
- How to obtain the Emplyo full export and enter a NexaCart token locally; expiry/reconnect behavior.
- How to plan a date, declare availability, assign/reassign, pick, pack, print and export.
- Read-only source boundary, source/local status distinction, time/date handling, snapshot freshness and single-operator security limits.
- Troubleshooting for missing schema, port conflicts, bad CSV, auth/permission errors, unavailable source and blocked work.
- Actual verification results and remaining limitations. Cite source paths for integration claims that could drift.

## Required final implementation handoff

Use concise headings:

1. **Built:** what exists and the exact project path.
2. **Complements:** concrete value alongside NexaCart and Emplyo.
3. **Commands:** exact setup, configuration, migration, run and test commands actually verified.
4. **Verification:** checks run, results, original-project comparison and any checks not run.
5. **Limitations:** assumptions, unsupported connections, remaining live verification and clearly identified test doubles.

Do a final acceptance-matrix pass before responding. Do not weaken validation/tests or substitute mocks merely to claim completion.
