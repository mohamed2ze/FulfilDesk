# Portfolio demo verification

## Local results

| Date | Evidence |
| --- | --- |
| November 30, 2026 | For `c1ca615`, locked restore and Release build passed on SDK 10.0.115 with zero warnings or errors. All 165 tests passed with zero skips. NuGet reported no known vulnerabilities in either project. The standalone EF CLI check exited because the startup project lacks `Microsoft.EntityFrameworkCore.Design`. The test suite exercised fresh and upgraded SQLite schemas. |
| November 30, 2026 | Fresh Release publish and non-root Docker preview each passed **54/54 HTTP smoke checks** on loopback. The image was built from a clean archive of `c1ca615` and ran as UID 1654 with 0.1 CPU and 512 MiB RAM. The publish and image each contained 47 application files, with no operational database, CSV exports, `.env` files, or appsettings files. |
| November 30, 2026 | Chromium at 1440 px and 390 px opened the board, read-only order details, shift pick lists, and history. It downloaded the labelled fictional CSV with two qualifying rows. Both sessions had zero console warnings or errors and no cookies. Chromium's A4 PDF output showed one page for the order and six for the shift, with one order per page, four visible HOLD markers, and Packed work excluded from the shift. |
| November 28, 2026 | A fresh local Release publish passed 54/54 HTTP smoke checks. The checks include shift print and rejection of batch assignment, bulk picking, and source recheck POSTs. The full app suite passed all 165 tests. |
| November 13, 2026 | All 137 tests passed. Tests verified an isolated fictional snapshot per startup, SQLite read-only enforcement, zero outbound requests, 405 responses on operational methods, and browsing without visitor sessions. |
| November 13, 2026 | Published output contained 47 files without operational storage or secrets. The publish and non-root Docker preview each passed 50/50 local smoke checks. Docker ran at 0.1 CPU and 512 MiB, and the local ingress check accepted the configured host and rejected a forged host. |

[Local preview and smoke check](PORTFOLIO_DEMO.md#local-verification-and-preview)

## Pending

Anonymous HTTPS smoke checks, the hosted browser walkthrough and print preview, and a provider cold-start measurement await publication. Physical print output is also pending. The local print evidence is Chromium-generated PDF output. [Public verification procedure](PORTFOLIO_DEMO.md#verify-the-public-demo)
