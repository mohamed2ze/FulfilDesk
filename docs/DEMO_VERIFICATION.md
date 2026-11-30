# Portfolio demo verification

## Hosted verification

| Field | Result |
| --- | --- |
| Date | November 30, 2026 |
| Public HTTPS | [fulfildesk-demo.vercel.app](https://fulfildesk-demo.vercel.app), accessible anonymously |
| Platform | Vercel Hobby, Container runtime, manual deployment from `main` |
| Deployment | [`dpl_J7TZFCPweYSePf23yjuUSr9zzfNo`](https://vercel.com/mhmdwxz-s-projects/fulfildesk-demo/J7TZFCPweYSePf23yjuUSr9zzfNo), Ready and current |
| Application commit | [`d7f02f123f86560341417597ebb6a53c61aca2f0`](https://github.com/mohamed2ze/FulfilDesk/commit/d7f02f123f86560341417597ebb6a53c61aca2f0), GitHub Vercel status succeeded |
| Public smoke | **54/54** passed over HTTPS. `/healthz` returned HTTP 200 with the fictional read-only demo marker. |
| Browser | Chromium 156 at 1440 px and 390 px verified the board, order details, shift lists, history, and fictional CSV download with two qualifying rows. Both sessions had zero console warnings or errors and issued no cookies. The latest Vercel Visit link in a signed-in browser opened the public board through the redirect. |
| Print | Chromium-generated A4 output showed one order page and six shift pages with four HOLD markers. Packed work was excluded from the shift. |
| Response time | One anonymous `/healthz` request completed in 0.62 s. A controlled cold-start interval remains unmeasured. |

## Local results

| Date | Evidence |
| --- | --- |
| November 30, 2026 | On deployed commit `d7f02f1`, locked restore and Release build passed with zero warnings or errors. All **167 tests** passed with zero skips. The Release publish and clean-archive Docker preview each passed **54/54** local smoke checks. In the read-only-filesystem container, the configured deployment hostname redirected to the canonical board. A forged host and a POST to the deployment hostname both returned 400. |
| November 30, 2026 | On Vercel candidate `2ec2fd7`, locked restore and Release build passed with zero warnings or errors. All **166 tests** passed with zero skips. A fresh Release publish and a clean-archive Docker build each passed **54/54** local smoke checks. A second container with a read-only application filesystem and writable `/tmp` started as UID 1654, created SQLite under `/tmp`, returned 200 and HSTS for the configured host, and returned 400 for a forged host. |
| November 30, 2026 | For `c1ca615`, locked restore and Release build passed on SDK 10.0.115 with zero warnings or errors. All 165 tests passed with zero skips. NuGet reported no known vulnerabilities in either project. The standalone EF CLI check exited because the startup project lacks `Microsoft.EntityFrameworkCore.Design`. The test suite exercised fresh and upgraded SQLite schemas. |
| November 30, 2026 | Fresh Release publish and non-root Docker preview each passed **54/54 HTTP smoke checks** on loopback. The image was built from a clean archive of `c1ca615` and ran as UID 1654 with 0.1 CPU and 512 MiB RAM. The publish and image each contained 47 application files, with no operational database, CSV exports, `.env` files, or appsettings files. |
| November 30, 2026 | Chromium at 1440 px and 390 px opened the board, read-only order details, shift pick lists, and history. It downloaded the labelled fictional CSV with two qualifying rows. Both sessions had zero console warnings or errors and no cookies. Chromium's A4 PDF output showed one page for the order and six for the shift, with one order per page, four visible HOLD markers, and Packed work excluded from the shift. |
| November 28, 2026 | A fresh local Release publish passed 54/54 HTTP smoke checks. The checks include shift print and rejection of batch assignment, bulk picking, and source recheck POSTs. The full app suite passed all 165 tests. |
| November 13, 2026 | All 137 tests passed. Tests verified an isolated fictional snapshot per startup, SQLite read-only enforcement, zero outbound requests, 405 responses on operational methods, and browsing without visitor sessions. |
| November 13, 2026 | Published output contained 47 files without operational storage or secrets. The publish and non-root Docker preview each passed 50/50 local smoke checks. Docker ran at 0.1 CPU and 512 MiB, and the local ingress check accepted the configured host and rejected a forged host. |

[Local preview and smoke check](PORTFOLIO_DEMO.md#local-verification-and-preview)

## Pending

A controlled cold-start measurement and physical print output remain pending. [Public verification procedure](PORTFOLIO_DEMO.md#verify-the-public-demo)
