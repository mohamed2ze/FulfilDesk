# Operational verification results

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
