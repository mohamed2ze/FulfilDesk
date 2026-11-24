# Portfolio demo verification

## Outcome

The original local demo checks ran on November 13, 2026, against the working files before the portfolio commit sequence was assembled. They cover the local build, browser and container preview. External HTTPS verification is pending.

The original operational application is preserved alongside explicit `PortfolioDemo` mode. The historical [A1–A20 results](VERIFICATION_RESULTS.md) remain separate from this extension's checks.

## Executed evidence

| Requirement | Evidence/result |
| --- | --- |
| Build and operational regressions | Release build: zero warnings/errors. Full suite **137 passed, zero failed/skipped**, including all original 111 cases. Locked restore passed. Installed SDK 10.0.114 / runtime 10.0.14; no global upgrade. |
| Demo isolation and reset | Real migrated SQLite; random new owned directory/file per startup, source marker, 12 fictional orders / 6 fictional people. Restart leaves prior sample file and isolated operational test file unchanged (`DemoTests`). No real operational database opened. |
| Read-only boundary | Every operational POST handler plus additional methods returns 405; malformed multipart is rejected before form parsing. GET with body rejected. Direct roster/workflow/refresh/export/token/adapter calls blocked. EF saves blocked and raw SQL update fails with SQLite read-only error 8. Database hashes unchanged after browsing/export/rejected requests. |
| No source calls | Fail-on-use outbound transport receives zero requests. This is a negative boundary test, **not** a simulated connection or live verification. Demo credentials cannot be retained; upload service rejects before reading the stream. |
| Public browsing and headers | Actual Razor Pages via TestServer: all sample orders, board, roster, design, history and print routes succeed. No operational forms/password/file inputs or session cookies. 24 independent visitors succeed; forged Host rejected; forwarded Host cannot select origin. CSP/no-store/frame denial and bounded error/privacy-marker checks pass. Private data/source/PDB URLs return 404. Private HTTP proxy hop is simulated, not external TLS verification. |
| Print and sample CSV | Print markup carries fictional notice/items/checks. BOM CSV contains exactly the two qualifying packed sample records, per-row fictional classification and labelled filename; blocked/shipped/delivered/conflicting examples excluded. Download changes no revision/activity. Physical print/PDF layout still needs visual inspection. |
| Publishing | `dotnet publish` succeeded. Fresh output and final image inventory checked **47 files**, excluding runtime databases, private storage, exports, logs and environment files. Published output ran successfully from working directory `/tmp/opencode` with its explicit published content root. **50/50 HTTP smoke checks passed** on `127.0.0.1:5091`; this is local HTTP, not public deployment. |
| Package audit | `dotnet list FulfilDesk.slnx package --vulnerable --include-transitive`: no known vulnerable direct/transitive packages reported by NuGet at check time. Not a guarantee. |
| Container | Docker build passed with digest-pinned Microsoft SDK **10.0.404**, actual ASP.NET/.NET runtime **10.0.15**. Non-root `app`, no mounts, listener published only on `127.0.0.1`, **0.1 CPU / 512 MiB** limits verified. **50/50 HTTP smoke checks passed** on port 5092; an observed post-check memory sample was ~84 MiB, not a load guarantee. Local Render-style ingress on port 5093 passed root/health=200, operational POST=405 and forged Host=400. Operational-mode Render container startup also failed closed. No external TLS claim. |
| Key isolation | Container startup exposed the framework's unused key-ring warm-up despite the ephemeral payload provider. The warm-up repository is now in memory too; a fresh final container created no `/home/app/.aspnet/DataProtection-Keys` directory. Provider/repository types are asserted in tests. No existing key values were inspected or migrated. |
| Browser | Local Chromium inspected populated board/roster/design/history/picking/print pages and followed board → picking → print links. Final container board Lighthouse: **100 accessibility / 100 best practices / 100 SEO**, zero audit failures or console errors. Sample print contained two lines and a non-hidden fictional notice. Screenshot capture failed because no visible desktop tab was available; physical/PDF print appearance is not visually certified. |
| Schema | `dotnet ef migrations has-pending-model-changes --project src/FulfilDesk.Web --configuration Release --no-build`: no model changes since the existing migration. Design-time factory uses isolated in-memory SQLite; no operational database migration run. |
| External HTTPS | **Outside this local run.** External HTTPS, cold starts and hosting quotas were unverified for FulfilDesk. |

Commands actually run:

```bash
dotnet restore FulfilDesk.slnx --locked-mode
dotnet build FulfilDesk.slnx -c Release --no-restore
dotnet test FulfilDesk.slnx -c Release --no-restore --logger 'console;verbosity=minimal'
dotnet publish src/FulfilDesk.Web/FulfilDesk.Web.csproj -c Release --no-restore -o artifacts/publish-demo /p:UseAppHost=false
dotnet list FulfilDesk.slnx package --vulnerable --include-transitive
docker build --pull --tag fulfildesk-portfolio-demo:verified .
python3 scripts/verify-demo.py --allow-local http://127.0.0.1:5091
python3 scripts/verify-demo.py --allow-local http://127.0.0.1:5092
dotnet ef migrations has-pending-model-changes --project src/FulfilDesk.Web --configuration Release --no-build
```

The initial SDK `10.0.115` container tag was unavailable despite official release metadata listing that SDK. The published SDK 10.0.404 manifest was verified instead; local `global.json` was not upgraded. The first large image pull/build hit a 120-second tool timeout; the cached retry and final build completed successfully. The first image inventory depth limit omitted one nested runtime file; the complete recursive inventory above is the corrected check.

Documentation validation passed for nine Markdown files and 57 local links, including fences, final newlines and trailing whitespace; the Python smoke script's syntax was also checked. The unused in-memory framework key ring can still emit an XML-encryption warning; it does not indicate on-disk persistence.

## Original-project preservation

Read-only `git rev-parse HEAD` and `git status --porcelain=v1` showed matching results before and after demo verification for both source repositories. This comparison covered commit IDs and working-tree status.

## Remaining checks

- Link the reviewed FulfilDesk repository to a Render Hobby workspace and select Free compute.
- Verify the real externally hosted HTTPS origin, anonymous navigation, all sample/print/export views, blocked actions, console errors and absence of development diagnostics; execute `scripts/verify-demo.py` against that real origin.
- Observe the provider's actual cold start, inspect print preview and record the deploy identifier/commit/URL. Until then, do not present a public link or a successful deployment.
- The original operational authenticated source workflow remains unverified without operator-supplied local credentials/data. It is not required or substituted by this portfolio demo.

Follow the [local preview instructions](PORTFOLIO_DEMO.md#local-verification-and-preview) to run the demo at `http://127.0.0.1:5091`. The [hosting guide](PORTFOLIO_DEMO.md) also covers deployment, reset behavior and rollback.
