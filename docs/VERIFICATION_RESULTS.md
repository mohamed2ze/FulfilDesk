# Implementation verification

This report records local verification of the working files. The dates below are the original check dates. The portfolio commit sequence was assembled afterward.

## Review fixes — 2026-11-28

Run with installed .NET SDK 10.0.115 and ASP.NET/.NET runtime 10.0.15. All SQLite checks used test-owned databases.

Locked restore and local EF tool restore passed. The Release build reported zero warnings and errors. The full isolated xUnit suite passed 154 tests with zero failures or skips. The standalone symlink run passed both cases. The NuGet audit reported no known vulnerable direct or transitive packages for either project. EF reported no pending model changes.

```bash
dotnet restore FulfilDesk.slnx --locked-mode
dotnet tool restore
dotnet build FulfilDesk.slnx -c Release --no-restore
dotnet test tests/FulfilDesk.Tests/FulfilDesk.Tests.csproj -c Release --no-build --filter FullyQualifiedName~Private_storage_rejects_existing_and_dangling_symlinks
dotnet test FulfilDesk.slnx -c Release --no-build
dotnet list FulfilDesk.slnx package --vulnerable --include-transitive
dotnet ef migrations has-pending-model-changes --project src/FulfilDesk.Web --configuration Release --no-build
```

| Area | Evidence |
| --- | --- |
| Native form POSTs and dispatch downloads (F1, F8) | Chromium 156.0.8078.4 used its own Origin and Referer headers. Fictional roster upload, preview confirmation, token entry, availability, refresh, assignment, picking, both line checks and packing completed. Two acknowledged CSV downloads from one handoff page left the button enabled and wrote two audit rows. A native POST with its antiforgery field removed and a native POST from another origin both returned 400. HTTP tests separately reject invalid antiforgery and cross-origin requests carrying valid antiforgery. |
| Refresh and export (F2, F3) | Two-order tests exercise a known cancellation or detail 404 followed by a later 500. The previous complete snapshot, last-success time, assignment and checks survive. The affected order is excluded on the handoff page and in CSV. Concurrent refreshes exercise older failed observations against newer results. A reversed replay with advancing page metadata fails, and overlapping pages/statuses still deduplicate. |
| Board, order detail and roster (F4, F6) | Real SQLite HTTP tests check the 53-row backlog across two pages, date-preserving links, workload counts, destination-date choices, current-owner eligibility, historical handoff ownership and the date-independent timeline. A 204-change roster preview gives missing and newly ineligible employees priority and shows all changes across five read-only pages before confirmation. |
| Storage and credentials (F5, F7, F9) | Explicit migration checks source ownership using read-only SQLite before schema updates. Byte comparisons cover rejection with pending schema work, missing ownership and a newer marker in an uncheckpointed WAL. SQLite can create WAL bookkeeping files while reading. Fresh and same-source migrations succeed. The independent symlink test passed for both existing and dangling targets. Delayed 401/403/429 responses leave replacement credentials usable, and current-generation responses still clear or throttle. |
| Read-only demo | A fresh Release publish contained 47 files with no runtime data files. The packaged app passed all 50 local HTTP smoke checks. The full suite also exercises the demo's SQLite read-only boundary and fail-on-use outbound transport. |

The browser reported zero JavaScript errors. It used a separate Kestrel instance and a fictional HTTP server on loopback. The production NexaCart transport issued eight GETs to the fixture. The xUnit form tests used TestServer and a controlled outbound message handler. The checks did not contact NexaCart or Emplyo. Both source repositories retained their earlier HEAD and porcelain status.

**Live authenticated workflow remains unverified.** The remaining checks require a genuine Emplyo export, operator-entered NexaCart credential, and suitable real order. External HTTPS deployment and physical print output were outside this run.

## Original operational implementation — 2026-11-13

This records the original operational implementation. Subsequent portfolio-mode work and its 137-test suite are recorded separately in [DEMO_VERIFICATION.md](DEMO_VERIFICATION.md). No public deployment is claimed by either local test suite.

The MVP is implemented, not just scaffolded. **111 tests passed, zero failed/skipped**, with real migrated SQLite and explicitly labelled fictional outbound HTTP test doubles. Release build completed with **zero warnings/errors**. This is isolated implementation evidence, **not** proof of a live connection.

## Acceptance matrix

| ID | Result and evidence |
| --- | --- |
| A1 | Contract-shaped fixtures pass BOM/CRLF/reordered headers, quoted commas/doubled quotes/embedded newlines, trimmed keys and literal/protective apostrophes (`RosterTests`). Matched against the current Emplyo export/writer; a genuine operator-exported file was not supplied. |
| A2 | Parser rejects missing/extra/duplicate headers, invalid UTF-8/quoting/status/hire date, ambiguous/duplicate/missing keys, empty data and byte/row/field bounds. Invalid imports retain packed work and the previous roster (`RosterTests`, `PersistenceAndExportTests`). |
| A3 | Preview makes no database change; confirmation requires session ownership, exact opaque preview ID, unfiltered-directory acknowledgment, unexpired preview and unchanged metadata revision. Atomic writer transaction; tamper/expiry/session mismatch exercised through services and actual forms. Preview/session memory bounds and sweeping tested. |
| A4 | Active + current-import + manually available on the selected date enforced in services. All four ineligible statuses, missing staff, false-default/new staff, reactivation and current/future availability clearing versus past-history retention tested. Current roster renames do not rewrite assignment snapshots (`WorkflowTests`). |
| A5 | Two-page/status traversal, UUID deduplication, detail reads and previously tracked/packed-order rechecks pass. Repeating/wrong page metadata, size/pages/orders limits fail explicitly. Summaries never manufacture picking lines (`RefreshTests`, `ContractTests`). |
| A6 | 500, timeout, malformed JSON/detail, wrong UUID, unknown status, item drift, oversized bodies and pagination failures preserve prior snapshot fields/versions/checks/last-success time. Failure attempt is separate. A separate compatibility diagnostic can block export without replacing that snapshot. Known/new `404` retains blocked records without fabricated lines. In-flight concurrent local changes reject refresh (`RefreshTests`). |
| A7 | Fresh PENDING/CANCELLED/SHIPPED/DELIVERED observations persist but reject packing. Unknown statuses and changed SKU/name/quantity block work/export; item reorder and null product IDs preserve line identities/checks. Filtered-list absence triggers detail reads, not assumed cancellation (`WorkflowTests`, `RefreshTests`). |
| A8 | One source UUID is the primary key of its one lifetime work record. Duplicate primary key rejected by real SQLite. Concurrent two-scope/date assignments produce one owner/event; packed work cannot acquire a new date/record (`WorkflowTests`, `PersistenceAndExportTests`). |
| A9 | Cannot start unassigned work, skip picking, check unrelated lines, pack unchecked work, pack twice, or edit/move packed work. Failures retain consistent state; fresh source GETs are used by all supported mutations (`WorkflowTests`). |
| A10 | Available/eligible destination owner/date and reason required. Reassignment retains local Picking/checks, records old/new ownership/date plus reason, and rechecks the source (`WorkflowTests`). UI explicitly says checks carry over. |
| A11 | Independent service scopes/connections race assignment and packing; only one succeeds, without duplicate events. Separate SQLite contexts reject stale integer-version writes. Form/service stale versions and availability versions reject overwrites (`WorkflowTests`, `PersistenceAndExportTests`). |
| A12 | Actual HTTP workflow disposes/reopens the application over the same real SQLite file; roster, availability, assigned work, picked lines, packed UTC timestamp and event count persist. Token/session memory does not (`HttpWorkflowTests`). |
| A13 | Selected-date qualifying packed rows, conflict/404/terminal exclusions, preserved owner-name snapshots, UTC/invariant formatting, BOM/quoting and hostile formula cells tested, including another culture. Actual print route contains items/owner/date/source-check warning and no customer fields. Print CSS is implemented; physical printer/PDF output was not visually inspected (`PersistenceAndExportTests`, `HttpWorkflowTests`). |
| A14 | Tokens stay in expiring server memory. Disconnect, expiry hints/retention cap, 401/403, another session and process-memory replacement tested. Actual responses/SQLite/log capture checked for the fictional credential; session cookie is opaque HttpOnly/Strict. No browser token storage or configuration/credential-store reads (`NetworkAndTokenTests`, `HttpWorkflowTests`). |
| A15 | Adapter requests assert GET and exact allowed loopback paths/query. Unsafe/nonliteral/remote/userinfo/path/query/fragment URLs and mixed/nonloopback DNS results rejected. Production handler proxy/redirect/cookie settings asserted; redirect/rate-limit/timeout/error cases tested without forwarding. No generic remote route exists (`NetworkAndTokenTests`, `ContractTests`, `RefreshTests`). |
| A16 | Actual HTTP checks Host/origin rejection, antiforgery absence, encoded hostile names, no-store, CSP-safe validation markup and session-isolated previews/tokens. Subprocess tests prove wildcard listener, Kestrel/content-root overrides, absent/outdated schema and mismatched database source fail startup before listening/migrating. Storage cannot escape into an original project by overriding the content root (`HttpWorkflowTests`, `StartupTests`, `NetworkAndTokenTests`). |
| A17 | Actual rendered forms complete upload → preview → confirm → availability → refresh → assign → start → line checks → pack → CSV. Antiforgery remains enabled. SQLite is real; only outbound HTTP is a labelled fictional test double (`HttpWorkflowTests`). |
| A18 | Both original HEAD/status snapshots compared before/after. Both unchanged by these comparisons; NexaCart's existing dirty tree retained, Emplyo clean. Additional 143 NexaCart / 261 Emplyo tracked-source hashes unchanged. No source edits, builds, tests, migrations, seeds, service management or HTTP requests performed. Details below. |
| A19 | **Live authenticated workflow not verified.** No token, genuine roster export or suitable existing order was supplied. No operational test/demo mode, fake source connection, source seeding or fixture-backed live claim exists. |
| A20 | README/configuration/migration/startup/test instructions checked against implementation and executed commands. Credential-free `.env.example` is explicitly shell-loaded, not automatically read. Documentation updated from handoff-only state; local Markdown links checked. |

## Executed commands

From `FulfilDesk/`:

```bash
dotnet restore FulfilDesk.slnx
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

Restore/build/tests passed; local EF 10.0.15 tool restored without global installation. NuGet audit (nuget.org) reported no known vulnerable direct/transitive packages in either project; this is a point-in-time advisory check, not a guarantee. Explicit migration ran repeatedly without resetting work. Only the owned loopback FulfilDesk process was stopped/restarted. The initial generated migration is included as owned project source under `src/FulfilDesk.Web/Data/Migrations/`; no Git commit was created. The additional command `dotnet ef migrations has-pending-model-changes --project src/FulfilDesk.Web --configuration Release --no-build` reported no model changes since that migration.

After the harness restart and final storage-boundary hardening, the build and 111 tests passed. FulfilDesk was restarted and returned HTTP 200 with `Cache-Control: no-cache, no-store` and zero inline styles. The listener was confirmed as `127.0.0.1:5090` only; private directory/database modes were `700`/`600`. The final documentation check passed 45 local Markdown links plus fences, newlines and whitespace. Original-project comparisons remained unchanged after the restart.

## Browser check

The real empty/disconnected application loaded on `http://127.0.0.1:5090`; navigation, labelled inputs, date selection and empty/snapshot disclosures were inspected in Chromium's accessibility tree. Keyboard Tab reached the skip link with a visible-focus outline. Lighthouse checks on the board, roster, connection and history pages each scored **100 accessibility / 100 best practices / 100 SEO**, with no reported audit failures after contrast/metadata fixes. The default Razor validation placeholder's CSP-blocked inline style was subsequently replaced with a CSP-safe summary, covered by tests; the final board DOM had zero inline styles and no browser console errors. An additional audit repeat was interrupted by a harness-server restart; the completed checks above were retained rather than relabelled as a new run.

This is not a full manual accessibility or physical print certification. The screenshot tool could not capture a non-visible desktop tab; no visual screenshot claim is made. Populated order/print behavior is covered by actual HTTP-form tests using fictional fixtures, not live source data.

## Original-project preservation

Read-only `git rev-parse HEAD` and `git status --porcelain=v1` showed matching results before and after verification for both source repositories. Hashes also matched for 143 tracked NexaCart files and 261 tracked Emplyo files. The comparison covered tracked file contents and working-tree status.

## Remaining operator verification and assumptions

- Same merchant/team and manually declared availability are assumptions. Work-date default is UTC; organization time zone is unknown.
- Obtain a full genuine Emplyo CSV locally. Enter an ADMIN token in FulfilDesk's own Connection form. No credential belongs in chat, configuration or a test fixture.
- If an eligible existing source order is available, perform the genuine assign/pick/pack/print/export workflow and compare its source status through GET. Restart only FulfilDesk and reconnect the ephemeral token. No source data should be created to make this check pass.
- Source port 8080 was already listening, but no authenticated source request was sent. A listener is not connectivity evidence. No independent live payment/inventory audit is claimed.
- GET checks and offset pagination cannot eliminate source races. Local packing is not shipment; offline exports always warn that they are historical, unverified snapshots.
- Source employee-number renaming/reuse and a replacement source database behind the same URL cannot reliably be detected. Resolve ambiguity with the operator rather than reconciling by name/email.
