# Operational verification results

## November 28, 2026

The locked restore, local EF tool restore, and Release build passed on .NET SDK 10.0.115 and ASP.NET/.NET runtime 10.0.15. The build had zero warnings and errors. **154 xUnit tests passed** with zero failures or skips. An independent run passed both symlink cases. NuGet reported no known direct or transitive vulnerabilities at check time, and EF reported no pending model changes. [Commands](VERIFICATION.md)

| Area | Observed result |
| --- | --- |
| Browser workflow | Native Chromium forms completed roster preview, availability, refresh, assignment, picking, and packing. Two acknowledged CSV downloads created two audit rows from one page. Cross-origin and missing-antiforgery POSTs returned 400, and Chromium reported zero JavaScript errors. |
| Refresh and handoff | Known cancellation or detail 404 followed by a later 500 preserved the previous snapshot and checks but blocked handoff. Concurrent refreshes rejected older observations. Replayed pages failed and overlapping pages deduplicated. |
| Board and roster | Rendered forms covered a 53-order backlog, destination-date choices, historical ownership, and five pages of a 204-change roster preview. |
| Storage and credentials | Tests checked source ownership before migration, including an uncheckpointed WAL, and confirmed that delayed 401/403/429 responses left a replacement credential usable. |
| Demo | A fresh Release publish passed all 50 local HTTP smoke checks. The suite covered the demo's SQLite read-only boundary and zero outbound calls. |

Browser checks used Kestrel, isolated SQLite, a fictional directory, and a loopback HTTP fixture. The NexaCart transport sent eight GETs to that fixture. HTTP integration tests used TestServer and a controlled outbound handler. Both source repositories retained their baseline HEAD and working-tree status.

Live authenticated NexaCart reads, a genuine Emplyo roster import, a real-order handoff, external HTTPS deployment, and physical print output remain unverified.

## Earlier results

The original November 13, 2026 operational release passed 111 tests, used real SQLite and fictional HTTP responses, and compared both source repositories before and after. The [original A1–A20 evidence and test commands](https://github.com/mohamed2ze/FulfilDesk/blob/57051eb1a7022fa0eee1084df16410e126e5da1b/docs/VERIFICATION_RESULTS.md#original-operational-implementation--2026-11-13) remain available in Git history. Separate [demo verification](DEMO_VERIFICATION.md) covers the container and portfolio mode.
