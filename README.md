# FulfilDesk

A local, single-supervisor fulfillment board for NexaCart orders and an imported Emplyo roster. **Packed in FulfilDesk; NexaCart unchanged.** No source writebacks, payment handling, stock adjustments, shipping actions or employee accounts.

## Portfolio demo

`PortfolioDemo` mode runs the same Razor Pages application with six fictional people, twelve orders, printable pick lists and a labelled sample CSV. Tokens, uploads, source requests and mutations are disabled server-side. Each start creates a new SQLite database; browsing is read-only.

**The demo has been verified locally.** The repository includes Render Free Docker configuration for the fictional demo. Operational mode remains local and persistent. See [local preview and deployment](docs/PORTFOLIO_DEMO.md) and [demo verification](docs/DEMO_VERIFICATION.md).

- **Alongside NexaCart:** adds employee ownership, printable pick lists, validated picking and local packing progress.
- **Alongside Emplyo:** turns its exported staff directory into a daily work roster without duplicating HR administration, attendance or leave.
- **Availability is manual.** Active employment is not evidence of presence or approved leave. Same merchant/team is an assumption, not an integration discovery.

## Operational prerequisites and setup

Verified with .NET SDK **10.0.115** and ASP.NET/.NET runtime **10.0.15** on Linux. No Node build, database server, container or global tool installation is needed for local use. Dependencies are pinned in the [web](src/FulfilDesk.Web/FulfilDesk.Web.csproj) and [test](tests/FulfilDesk.Tests/FulfilDesk.Tests.csproj) projects, with lock files included.

From the `FulfilDesk/` directory:

```bash
dotnet restore FulfilDesk.slnx --locked-mode
dotnet tool restore
dotnet build FulfilDesk.slnx -c Release --no-restore
dotnet test FulfilDesk.slnx -c Release --no-build
dotnet list FulfilDesk.slnx package --vulnerable --include-transitive
```

Create the credential-free configuration without overwriting an existing file (GNU/Linux `cp`):

```bash
cp --update=none .env.example .env
set -a
source ./.env
set +a
dotnet run --project src/FulfilDesk.Web --no-launch-profile -- migrate
dotnet run --project src/FulfilDesk.Web --no-launch-profile
```

Open **http://127.0.0.1:5090**. If FulfilDesk is already running, use it rather than starting a second listener. Stop only this application's process before maintenance/backup; Ctrl+C in its terminal is sufficient.

**ASP.NET Core does not load `.env` automatically.** Source only the trusted project-local file you created; never source an untrusted downloaded file. No token, password, source connection string, JWT signing secret or User Secrets configuration is required or supported. Do not put credentials in `.env`.

| Configuration | Default / behavior |
| --- | --- |
| `ASPNETCORE_ENVIRONMENT` | Template uses `Production`; safe errors also apply in Development |
| `FulfilDesk__Mode` | `Operational` when absent; only explicit `PortfolioDemo` selects the isolated fictional demo |
| `ASPNETCORE_URLS` | `http://127.0.0.1:5090`; one strict loopback origin only |
| `FulfilDesk__NexaCartBaseUrl` | `http://127.0.0.1:8080`; GET-only source |
| `FulfilDesk__DataDirectory` | `App_Data`, relative to the **web content root**, not your shell directory |

Source/listener URLs accept only HTTP(S) with exact `localhost`, literal `127.0.0.1` or bracketed `::1`, a valid port, and no userinfo, query, fragment or base path. Kestrel endpoint/HTTP_PORTS overrides and wildcard/multiple listeners are rejected. HTTPS needs an already configured, valid local certificate; this project does not install/trust one.

Default operational SQLite: `src/FulfilDesk.Web/App_Data/fulfildesk.db`, never under `wwwroot`. Operational data directories must remain private descendants of this solution's `src/FulfilDesk.Web` content root; external, symlinked and content-root override paths are rejected. Run operational mode in this solution, not a copied deployment outside it. Directory/file permissions are restricted on Unix. No operational seeding or startup migration occurs. **Only the explicit `migrate` command applies operational FulfilDesk migrations**, non-destructively; it never contacts a source system. The project-local EF tool is for schema development, not a reason to run source migrations. The separately documented demo bootstraps only new fictional storage and supports published output.

One canonical NexaCart URL is associated with each database. Startup requires a matching source. Explicit migration checks the stored source before applying schema changes to an existing database and stops if ownership is missing or mismatched. Changing instances requires separately approved, separate storage. The API cannot conclusively detect a replacement source database behind the same URL.

## Workflow

1. **Team roster:** in Emplyo, use HR/Administrator → Reports → Employee directory (`GET /Reports/ExportEmployees`) with **no department/status filters**. Upload the full UTF-8 CSV. Review missing and newly ineligible employees first, then page through additions and updates. Confirm both the preview and that the export is full/unfiltered. The file cannot prove this itself. Preview commits are session-bound, expiring and atomic; no posted employee records are trusted. Missing employees are retained, not inferred terminated.
2. **Connection:** ensure your existing NexaCart instance is running independently. Obtain an ADMIN access token using its own supported client. Enter it only in the local password-style Connection form, **never in chat**. Holding a token is not proof of connectivity; a successful refresh is. Tokens live only in bounded server memory, at most 30 minutes or an earlier untrusted `exp` hint. Source authorization is always decided by its response. Expiry, disconnect, 401/403 and restart clear access; no refresh/login/logout request is sent. Expired cached objects are also swept every 15 seconds.
3. **Daily board:** choose an explicit work date (UTC today by default), create/open its batch, and mark suitable staff available. Backlog navigation keeps the selected date and shows the full unassigned count. Availability is false unless manually declared. Only current-import **Active + available for that date** staff can own/advance work. New/reactivated staff default unavailable; imports clear current/future plans for missing/ineligible staff, preserving past history.
4. **Refresh NexaCart:** reads every CONFIRMED/PROCESSING list page, then details, plus tracked nonterminal orders, including locally packed work. Deduplicates overlapping UUIDs and rejects a repeated page ID set within a status. A valid complete refresh replaces the snapshot. If a later read fails, blockers already observed for known orders are saved separately. The prior snapshot, local work and last-success time are preserved. Previously known cancelled/delivered records remain in history; shipped records can be rechecked through delivery. `404` retains an unavailable, blocked record, never fabricated picking lines.
5. **Assign → start picking → check every full line quantity → complete local packing.** Each mutation first reads the order's detail outside a SQLite transaction, then revalidates local version/employee eligibility in a short transaction. Stale tabs cannot overwrite newer work. An order has one lifetime work record across all dates. Source status, SKU/name/quantity drift, unrelated lines, unchecked packing, skipped states and repeat packing are rejected. A terminal/ineligible observation is saved without advancing local progress.
6. **Move/reassign unfinished work** on its order page: choose the destination date, show that date's available team, select the owner and provide a reason. Checklist progress carries over visibly; historical old/new ownership and reason are saved. Packed work cannot reopen or move. A changed roster never rewrites historical assignment-name snapshots.
7. **Print** the per-order pick list using the print view. It includes source-check time, work date, owner, SKU, product and quantity, not customer/address/payment data. Paper checks are not app updates.
8. **Handoff & history:** select the work date, inspect exclusions and acknowledge the stale/unverified snapshot warning before downloading CSV. Only locally packed orders with last-known CONFIRMED/PROCESSING status and no unavailable/conflict marker qualify. CSV includes source-check, packed and export UTC times. **It is not shipping authorization or a live carrier manifest**, even while connected. Offline exports are historical snapshots. All dates have an independent, paged persistent activity timeline.

Employee numbers are the only imported identity boundary. A renamed number is a new identity; number reuse cannot reliably be detected. Case-only identity changes are rejected for operator resolution. Names/emails are never used to infer continuity, and protective/literal apostrophes are not stripped.

## Limits and security

- CSV: 5 MiB, 10,000 rows; all ten exact named headers once, in any order. Strict UTF-8/RFC CSV parsing; no empty/header-only replacements. Employee number ≤128 characters; name/department/position ≤256; any CSV field ≤16,384. Oversize input is rejected, never truncated. Raw uploads remain bounded in memory and are discarded; unnecessary HR fields are not persisted.
- HTTP: 100 rows/page, 100 pages/status, 5,000 distinct tracked/eligible orders/refresh, 2 MiB/response, 10 seconds/request and a 120-second deadline for the refresh's source reads. Local SQLite commits and failure recording use their own timing. Details: 1–1,000 unique exact SKUs, SKU ≤256, product name ≤512, positive 32-bit quantities and checked 64-bit workload sums. Limits are fixed in this MVP, not silently disabled. Source errors/bodies and authorization headers are not logged. `429` sets a bounded 1–120 second local cooldown for the credential that made the request. Late 401/403/429 responses leave a replacement credential usable. No automatic retries are sent.
- Sessions: at most 16, 30-minute inactivity expiry; at most one validated 10-minute preview/session. Only an opaque random identifier is in the app-specific HttpOnly/SameSite=Strict session cookie. No credentials in cookies, HTML, URLs, configuration, SQLite or browser storage. Antiforgery uses separate opaque framework cookies; its keys are ephemeral across restart.
- Operational mode: loopback-only listener, exact Host/scheme and same-origin unsafe-request checks, a `same-origin` referrer policy for native forms, antiforgery on all POSTs (including tokens/import/export), HTML encoding, no-store, restrictive same-origin CSP, frame denial and nosniff. All assets are local. Outbound proxying, cookies and redirects are disabled; socket destinations are checked as loopback, including DNS resolution. There is no general-purpose HTTP proxy or source-write route.
- Operational safeguards are **not authentication or isolation from other local OS users/processes**. Operational mode is a trusted-workstation, single-supervisor application, not suitable for public or multi-user deployment. Only the isolated fictional read-only demo may be public. Work dates are `DateOnly`; event/source instants are UTC. No organization time zone is inferred.
- Neither offset pagination nor a fresh GET is an atomic transaction with NexaCart. A source order may change immediately afterwards. CONFIRMED can be unpaid. FulfilDesk cannot independently verify payment/inventory or authorize shipment.

## Backup and troubleshooting

For backup, stop **only FulfilDesk**, confirm its process exited cleanly, and copy its private data directory (including any SQLite sidecars) to an approved secure location. Do not copy a live SQLite main file and assume it is a consistent backup. Backups contain employee names and work history; protect them accordingly. Never delete/reset an existing database to fix a migration issue.

| Symptom | Action |
| --- | --- |
| Schema absent/outdated | Stop FulfilDesk, load the same trusted configuration, run its explicit `migrate`, then restart |
| Port in use | Do not stop an unknown process; choose another approved loopback port in `ASPNETCORE_URLS`, reload configuration and reopen that exact URL |
| Host/origin rejected | Use the exact configured scheme/host/port, not an alternate localhost alias or reverse proxy |
| CSV rejected | Use the full unfiltered directory, exact documented headers, valid UTF-8/quotes/status/date; row numbers/schema errors are shown; prior roster remains |
| Preview stale/expired | Upload again; another local change invalidates the preview rather than overwriting it |
| 401/403/disconnected | Obtain a valid ADMIN token locally and reconnect; no data was lost |
| Refused connection/5xx/timeout | Check the independently managed NexaCart service; FulfilDesk will not start it or simulate a connection |
| Blocked work | Inspect separate source status/conflict; refresh/reconnect, restore eligible availability or reassign unfinished work as appropriate; do not edit SQLite to bypass checks |
| Unexpected changed item snapshot | Existing lines/checks are preserved, and a separate compatibility diagnostic blocks export; resolve the upstream contract/data discrepancy and refresh |
| Stale form | Reload and retry deliberately; newer state is never overwritten |
| Form rejected after restart | Reload before posting: session and antiforgery keys are intentionally ephemeral; old tabs/cookies cannot authorize new actions |

## Verification and integration evidence

The 2026-11-28 verification used real isolated SQLite and fictional source responses. The Release build completed with zero warnings and errors, and all 154 xUnit tests passed with zero skips. Native Chromium forms completed the workflow from roster preview through local packing, including two CSV downloads from one handoff page and two audit entries. See the [current verification results](docs/VERIFICATION_RESULTS.md) for full suite counts, fixture boundaries, and the published demo checks.

**Live authenticated workflow remains unverified.** The browser used a fictional directory and a controlled loopback HTTP source. A genuine Emplyo export, authenticated NexaCart reads and a real-order handoff remain live checks. Physical print output has yet to be inspected.

See [product scope](docs/PRODUCT.md), [integration contracts and source references](docs/INTEGRATIONS.md), [architecture](docs/ARCHITECTURE.md) and [acceptance criteria](docs/VERIFICATION.md).
