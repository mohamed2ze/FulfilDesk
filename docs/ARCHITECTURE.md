# Architecture

ASP.NET Core .NET 10 Razor Pages handle HTTP and render the board. Services enforce fulfillment rules, EF Core persists state in SQLite, CsvHelper handles roster CSV, and the NexaCart client reads order snapshots over loopback HTTP. [Web project](../src/FulfilDesk.Web/FulfilDesk.Web.csproj)

| Area | Code |
| --- | --- |
| Forms and startup | [Pages](../src/FulfilDesk.Web/Pages), [Program.cs](../src/FulfilDesk.Web/Program.cs) |
| Workflow, refresh, exports, and local sessions | [Services](../src/FulfilDesk.Web/Services) |
| HTTP adapter and destination validation | [Integrations](../src/FulfilDesk.Web/Integrations) |
| Domain records, SQLite schema, and paths | [Domain](../src/FulfilDesk.Web/Domain), [Data](../src/FulfilDesk.Web/Data) |
| Fictional snapshots and demo ingress | [Demo](../src/FulfilDesk.Web/Demo) |
| Isolated SQLite and HTTP tests | [FulfilDesk.Tests](../tests/FulfilDesk.Tests) |

## Persistence and concurrency

- Each source UUID has one lifetime work record. Lines retain local IDs and checks keyed by exact SKU within an order. A work date has one batch and an employee has one availability record per date.
- Assignments retain their recorded employee name and number. Reassignment records old and new owners and dates with a reason. Roster replacements preserve historical names and past availability.
- Services perform external GETs before starting a short SQLite write transaction. They revalidate eligibility and application-managed versions inside it, and commit work changes with their activity events. SQLite uniqueness and foreign keys enforce invariants across concurrent requests.
- Batch assignment validates selected versions and reads details outside the write transaction. Inside it, the service rechecks order versions, source observations and owner eligibility. All assignments and ownership events commit together. A source rejection can persist a blocker without advancing local work.
- The single-order and bulk pick actions share the same version, eligibility and source reconciliation checks. Bulk confirmation writes a timestamp only to previously unchecked lines.
- SQLite filters order search, roster, work records and activity before paging. Assignment and workload totals use the full selected work date. The shift print view reads saved Assigned and Picking work and marks source or owner blockers as holds.
- A refresh logs its outcome, number of completed detail reads, and staging duration. It advances the snapshot and last-success time only after a complete read and validation. Known source blockers observed before a later failure are recorded separately. Observation time and snapshot version keep an older result from overwriting a newer one. [Source contract](INTEGRATIONS.md#nexacart-order-reads)

## Storage and time

The application resolves operational storage under this checkout's web content root and outside `wwwroot`. It rejects external paths, symlinks, and content-root overrides. Unix data directories and database files have private permissions. The explicit `migrate` command verifies existing source ownership through a read-only connection before applying schema changes.

Work dates use `DateOnly` and default to UTC today. Source, export, and activity events store UTC instants. The application makes no organization time zone assumption. See the [operational guide](PRODUCT.md) for setup and backup.

## Local security boundary

- The listener and NexaCart URL accept HTTP(S) on exact `localhost`, `127.0.0.1`, or `[::1]` with a valid port and no userinfo, extra path, query, or fragment. Operational mode requires one listener with no Kestrel or HTTP_PORTS overrides. HTTPS uses an already configured local certificate.
- The HTTP client checks resolved destinations and disables proxies, redirects, and cookies. The adapter uses only the allowed order GETs. Its token stays in server memory for at most 30 minutes or an earlier expiry hint. Disconnect, expiry, current-token 401/403, and restart clear access. Expired entries are swept every 15 seconds.
- The server checks Host, scheme, and same-origin unsafe requests, and requires antiforgery on all POSTs. It uses a same-origin referrer policy, no-store responses, same-origin CSP, frame denial, and nosniff. Razor encodes imported text. Safe diagnostics omit credentials and raw upstream or upload data.
- The local session cookie carries an opaque identifier and uses HttpOnly and SameSite=Strict. The server holds at most 16 sessions with a 30-minute idle expiry, and one validated, 10-minute preview per session. Antiforgery keys are ephemeral.
- The loopback health endpoint returns a minimal status without opening a local session. The offline workspace check and Connection diagnostics expose only non-secret status and aggregates. Loopback limits network exposure. Operational use relies on a trusted OS user and workstation. Only the isolated [portfolio demo](PORTFOLIO_DEMO.md) supports public hosting.
