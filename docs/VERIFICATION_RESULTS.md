# Operational verification results

## December 27, 2026 — live NexaCart + Emplyo + FulfilDesk integration

The complete warehouse workflow ran against real local instances of all three applications, not test doubles. No product-code defect was found in FulfilDesk, NexaCart, or Emplyo. Verification hardening was added instead: captured sibling contract fixtures with regression tests, a GitHub Actions CI workflow, a read-only stack smoke script, and this evidence with a reproduction guide.

**Components used.** FulfilDesk `aabd39e` plus this milestone's verification changes (`09c3c00`), built Release on .NET SDK 10.0.116, run in `Production` on `127.0.0.1:5090` with a fresh gitignored data directory (`App_Data/real-e2e-20261227`). NexaCart `3c49a8f` in its `dev` profile via Docker Compose project `fulfildesk-e2e` (`nexacart-app` + PostgreSQL 17-alpine, healthy). Emplyo `0bcdc32` in `Development` on `127.0.0.1:5076` against an isolated SQL Server 2022 container (`127.0.0.1:14330`, seeded fictional data: 20 employees, 17 Active, 1 OnLeave, 1 Pending, 1 Terminated). Per-run credentials were generated with `openssl` and kept only in mode-600 files under `/tmp/opencode/fulfildesk-stack`; none appear in the repository or this document. Sibling repositories were not modified.

**Real orders.** Four orders were created through NexaCart's public customer API (`customer1@nexacart.local`), each with an `Idempotency-Key` replay check, address, payment initiation, simulated `SUCCESS` payment (order moves to `CONFIRMED`), and one admin PATCH to move order C to `PROCESSING`:

| Label | Order ID | Lines / units | Source status at export | Owner | Local state at export | In first CSV |
| --- | --- | --- | --- | --- | --- | --- |
| A | `ea24cef2-30d7-40b1-94f8-d8831c5f4da4` | `NX-EL-001` ×2, `NX-EL-004` ×3 — 2 / 5 | `CONFIRMED` | EMP-0013 Aisha Bello | `Packed` | Yes |
| B | `02e2dd08-59b4-4a06-89a2-e413f1c0e97f` | `NX-BK-001` ×1 — 1 / 1 | `CONFIRMED` | EMP-0013 Aisha Bello | `Packed` | Yes |
| C | `08777068-76f9-4fdc-800a-3ba91a012c94` | `NX-HK-001` ×1, `NX-FT-001` ×4 — 2 / 5 | `PROCESSING` | EMP-0001 Amina Yusuf | `Packed` | Yes |
| D | `5f7d602e-de50-4db2-b04f-724b97a22035` | `NX-HK-002` ×2 — 1 / 2 | `CONFIRMED` | EMP-0013 Aisha Bello | `Assigned` | No (packing incomplete) |

**Workflow evidence.**

- **Roster export and import.** The roster was downloaded through Emplyo's authenticated Reports → Employee directory page: suggested filename `employee-directory-20261227-0152.csv`, 2612 bytes, UTF-8 BOM, CRLF, exact 10-column header, 20 rows, 17 Active. FulfilDesk previewed 20 employees with no warnings, committed the full directory, and displayed `20 current · 17 active`.
- **Connection and refresh.** A real NexaCart ADMIN JWT issued at ~01:56 UTC was entered in FulfilDesk's Connection form and held locally (`Token held locally`). Refresh loaded all four orders. The latest complete refresh recorded in `check` checked 4 orders in 219 ms at `2026-12-27 01:59:27Z`.
- **Shift work.** A batch was opened for work date `2026-12-27`; Aisha Bello (EMP-0013) and Amina Yusuf (EMP-0001) were marked available. Orders A, B, D were assigned to Aisha Bello and C to Amina Yusuf. A was picked line by line then packed; B used bulk pick confirmation then packed; C was picked line by line then packed; D was left assigned. A second refresh preserved everything (stats: `Unassigned orders 0`, `Assigned for date 4`, `13 units`, `Packed locally 3`, `Available team 2`).
- **Handoff CSV.** History showed `3 qualifying packed orders`; D was marked `Packing incomplete or source ineligible`. After acknowledging the staleness warning, the browser downloaded `fulfildesk-handoff-20261227-20261227015928.csv` (864 bytes). Independent validation passed: UTF-8 BOM, CRLF, exact 11-column header, 3 rows (A, B, C; D excluded), literal `Packed in FulfilDesk; NexaCart unchanged`, recorded owners `EMP-0013 Aisha Bello` (A, B) and `EMP-0001 Amina Yusuf` (C), source statuses `CONFIRMED`/`CONFIRMED`/`PROCESSING`, line/unit counts 2/5, 1/1, 2/5, and UTC `Z` timestamps (`SourceCheckedAtUtc` 01:59:27Z, `PackedAtUtc` 01:59:10–11Z, `ExportedAtUtc` 01:59:28Z).
- **Persistence and restart.** Stopping FulfilDesk and running the offline `check` command reported `FulfilDesk operational check: OK`: 4 tracked orders, 0 unassigned, 0 blocked, 20 current employees (17 Active), 1 work-date batch, 30 activity events, last complete refresh `2026-12-27 01:59:27Z`, and latest attempt `Success` with 4 orders checked. After restart, a fresh browser session showed `Disconnected` with diagnostics (`4 tracked · 0 unassigned · 0 source blocked`, `17 Active of 20 current · 1 work dates`), persisted board counts (`Unassigned 0`, `Assigned 4`, `Packed 3`, `Available 2`), and **Connect** instead of **Refresh** — the in-memory token was gone by design.
- **Source changes after packing.** NexaCart admin PATCH changed C `PROCESSING → SHIPPED` and D `CONFIRMED → CANCELLED` (both HTTP 200). Refreshing FulfilDesk succeeded and blocked both orders: triage showed `Source SHIPPED blocks forward work and dispatch export.` (C, local `Packed`) and `Source CANCELLED blocks forward work and dispatch export.` (D, local `Assigned`). History dropped to `2 qualifying packed orders` with C and D marked excluded, and the re-downloaded CSV (629 bytes) passed validation with only rows A and B (`CONFIRMED`).
- **Rejected token.** Submitting an invalid token and refreshing produced: `Last refresh failed at 2026-12-27 02:01:15Z. NexaCart rejected the token used for this request. Reconnect locally. Previous data retained. The last complete snapshot is retained.` The session cleared the token (offering **Connect**) and retained all four tracked rows and local progress.

**Automated verification and fixes.**

| Check | Result |
| --- | --- |
| Locked restore + Release build | Succeeded, 0 warnings, 0 errors |
| xUnit suite | **169 passed**, 0 failed, 0 skipped (~44 s), including the two new captured real-contract tests |
| NuGet vulnerability audit | No vulnerable direct or transitive packages in either project |
| Published portfolio demo smoke | **54/54** checks passed |
| Stack startup smoke (`scripts/verify-stack.py`) | **PASS**, 9 checks |
| GitHub Actions workflow | Hosted run [52053984278](https://github.com/mohamed2ze/FulfilDesk/actions/runs/52053984278) on commit `09c3c00` succeeded in 49 s on SDK 10.0.116: all steps passed (build 0 warnings/errors, 169 tests, audit clean, publish + 54 demo smoke checks) |

Bugs and fixes: the live workflow exposed no FulfilDesk or sibling integration defects, so no product code was changed. Two selector mistakes in the temporary Playwright verification harness were corrected in that harness and did not affect the repository. Documentation that still described live authenticated verification as pending was updated with the observed results below.

**Verification status.**

| Status | Items |
| --- | --- |
| Implemented | Captured real contract fixtures + `LiveContractFixtureTests`; `.github/workflows/ci.yml`; `scripts/verify-stack.py`; [INTEGRATION_GUIDE.md](INTEGRATION_GUIDE.md), [TESTING.md](TESTING.md), [ARCHITECTURE_DECISIONS.md](ARCHITECTURE_DECISIONS.md), updated [INTEGRATIONS.md](INTEGRATIONS.md) and README/contributor links |
| Tested locally (automated) | 169 tests, Release build with warnings as errors, NuGet audit, published-demo 54-check smoke, local equivalent of every CI step |
| Tested against real sibling services | Full Emplyo export → FulfilDesk import; real NexaCart admin token, 4 real orders, refresh, assign/pick/pack, handoff CSV, restart persistence, rejected-token handling, post-pack source changes (all recorded above) |
| Verified in hosted CI | GitHub Actions CI run [52053984278](https://github.com/mohamed2ze/FulfilDesk/actions/runs/52053984278) on `09c3c00`: success — locked restore, Release build (0 warnings/errors), 169/169 tests, NuGet audit clean, published-demo 54/54 smoke checks |
| Not yet verified | Physical printer output and layout; natural 900-second JWT expiry, live 429 cooldown, pagination beyond 100 orders, live timeout/SKU drift, and live owner-ineligibility handling (covered only by offline tests); public Vercel demo redeployment (not performed; auto-deploy is disabled) |

Reproduction commands and expected outputs: [INTEGRATION_GUIDE.md](INTEGRATION_GUIDE.md). Contract detail: [INTEGRATIONS.md](INTEGRATIONS.md).

## December 3, 2026

The interface refresh passed the locked Release build with zero warnings or errors and all **167 tests** with no skips. NuGet reported no known vulnerable packages, and the published local portfolio demo passed all **54 HTTP smoke checks**.

- Chromium exercised roster import, availability, batch assignment, picking, packing, blocked orders, and CSV handoff against isolated SQLite and a fictional loopback source. The source received 24 GET requests.
- The board fit desktop and phone viewports from 320 to 1440 px. The desktop and mobile demo flows covered search, order navigation, print controls, and the labelled CSV download. Keyboard checks covered the skip link and horizontal table scrolling. Axe reported zero violations on the audited screens.
- Chromium printed the single sample order to one PDF page and the six-order shift to six pages, including four hold notices. Physical print and authenticated source checks remain pending.

## November 28, 2026

The locked Release build and all **165 xUnit tests** passed on .NET SDK 10.0.115 and ASP.NET/.NET runtime 10.0.15. The build produced zero warnings and errors. The test run recorded zero failures and skips. NuGet reported no known vulnerable direct or transitive packages in either project. EF reported no pending model changes. [Verification commands](VERIFICATION.md)

| Area | Observed result |
| --- | --- |
| Assignment and picking | Rendered forms rejected missing antiforgery tokens, malformed selections, and stale versions. In-flight source reads allowed a concurrent SQLite write. A newer order version, withdrawn availability, or rejected source order prevented every assignment in the batch. Bulk picking preserved earlier check times and required explicit full-quantity confirmation. |
| Board, history, and roster | SQL-backed filters found orders by item and local state, and triage opened source rechecks and unavailable-owner records. Rendered pagination retained roster, work-record, and activity filters. UTC date filtering and CSV qualification were verified independently. |
| Diagnostics and migration | Explicit migration upgraded the prior schema and preserved a refresh attempt written before metrics existed. The `check` command distinguished missing, outdated, and current schema. Connection exposed safe refresh counts, timing, and session state. The readiness response issued no session cookie. |
| Operational Chromium | At desktop and 390 px mobile widths, Chromium exercised real Kestrel forms and isolated SQLite. The flow imported a fictional roster, set dated availability, performed two batch assignments, checked quantities, packed an order, and rechecked a blocker. It sent 20 GETs to a labelled loopback HTTP fixture and logged zero browser errors. Keyboard focus and filter alignment passed. |
| Print and export | Chromium rendered a three-order shift as three pages with a visible HOLD, and a single-order list as one page. The employee filter returned two orders. HTTP tests verified the acknowledged CSV, recorded owner, qualifying rows, and source exclusion. |
| Optional preview | A fresh Release publish passed all 54 HTTP smoke checks. The suite also verified SQLite read-only enforcement, zero outbound calls, and rejection of operational POSTs before form parsing. |

The Chromium screenshots in the [README](../README.md#operational-workspace) show operational mode using fixture data. The automated HTTP tests used TestServer and a controlled outbound handler. NexaCart and Emplyo retained their original commit IDs and porcelain status output.

Authenticated NexaCart access, import of a genuine Emplyo roster, a real-order handoff, and physical printer output still require live verification.

## Earlier results

The preceding release verified 154 tests. The first operational release verified 111 tests and recorded the [original acceptance evidence](https://github.com/mohamed2ze/FulfilDesk/blob/57051eb1a7022fa0eee1084df16410e126e5da1b/docs/VERIFICATION_RESULTS.md#original-operational-implementation--2026-11-13). The [preview results](DEMO_VERIFICATION.md) track its separate container and hosting checks.
