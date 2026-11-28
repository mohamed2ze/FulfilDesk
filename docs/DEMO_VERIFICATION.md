# Portfolio demo verification

## Local results

| Date | Evidence |
| --- | --- |
| November 28, 2026 | A fresh local Release publish passed 54/54 HTTP smoke checks. The checks include shift print and rejection of batch assignment, bulk picking, and source recheck POSTs. The full app suite passed all 165 tests. |
| November 13, 2026 | All 137 tests passed. Tests verified an isolated fictional snapshot per startup, SQLite read-only enforcement, zero outbound requests, 405 responses on operational methods, and browsing without visitor sessions. |
| November 13, 2026 | Published output contained 47 files without operational storage or secrets. The publish and non-root Docker preview each passed 50/50 local smoke checks. Docker ran at 0.1 CPU and 512 MiB, and local Render-style ingress accepted the configured Host and rejected a forged Host. |

The original report lists the commands, test outcomes, and environment details. [November 13 report](https://github.com/mohamed2ze/FulfilDesk/blob/57051eb1a7022fa0eee1084df16410e126e5da1b/docs/DEMO_VERIFICATION.md) · [Local preview and smoke check](PORTFOLIO_DEMO.md#local-verification-and-preview)

## Pending

External HTTPS, provider cold-start behavior, and physical print output remain unverified. See the [hosting guide](PORTFOLIO_DEMO.md#render-hosting) for the remaining checks.
