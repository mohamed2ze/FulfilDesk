# Technical design

Architecture of the local MVP. See [VERIFICATION_RESULTS.md](VERIFICATION_RESULTS.md) for test results and live limitations.

`PortfolioDemo` is a startup branch in the same web project. `Demo/DemoHosting.cs` validates configuration and the allowed origin; `Demo/PortfolioDemo.cs` creates fictional snapshots in a new database. Request contexts open demo SQLite read-only; EF, service and request guards reject writes, tokens, uploads and source reads. Public browsing is stateless, and sample exports do not record activity. See [PORTFOLIO_DEMO.md](PORTFOLIO_DEMO.md); the operational rules below are unchanged.

## Stack and rationale

- **.NET 10 / ASP.NET Core Razor Pages:** already installed and familiar from Emplyo; suitable for a single server-rendered local application.
- **EF Core 10 with SQLite:** durable relational storage, uniqueness constraints and migrations without another database server, container or credentials.
- **Built-in HttpClient / System.Text.Json:** GET-only NexaCart list and detail requests.
- **Plain local CSS and minimal local JavaScript:** usable responsive/print interfaces without a Node build pipeline, CDN or copied source-project assets.
- **xUnit plus ASP.NET Core testing:** domain/service tests and real HTTP form-flow tests against actual SQLite.

The EF Core SQLite provider, EF Core design package and project-local EF tool are pinned at 10.0.15. The ASP.NET Core MVC Testing package is pinned at 10.0.14. The reviewed suite ran on ASP.NET Core runtime 10.0.15. CsvHelper 33.1.0 handles strict CSV parsing. The .NET 10 TextFieldParser reference warns against untrusted input.

## Layout

Layout (runtime data and build/test artifacts are ignored):

```text
FulfilDesk/
  README.md
  docs/
  FulfilDesk.slnx
  src/FulfilDesk.Web/
    Program.cs
    Domain/          small domain types and local workflow policies
    Data/            EF context, configurations and owned migrations
    Demo/            fictional snapshots and demo hosting checks
    Services/        roster, availability, refresh, assignment, packing, export
    Integrations/    typed NexaCart GET client and transport DTOs
    Pages/           Razor Pages and dedicated input/view models
    wwwroot/         local CSS, minimal JavaScript and print styling
    App_Data/        private runtime data; ignored, not publicly served
  tests/FulfilDesk.Tests/
  .env.example
  .gitignore
```

One web project and one test project are sufficient. Keep rules in services/domain policies and use dependency injection for the clock, outbound HTTP and persistence. Avoid copying Emplyo's full four-project layering or coupling to either source's assemblies.

`DeskWriter` serializes short local writes and increments an application-managed metadata revision; work/availability also have integer concurrency tokens. Refresh stages HTTP results outside this boundary and refuses to overwrite concurrent local changes. Database constraints enforce identity, line uniqueness and foreign keys.

## Data flow and ownership

```text
Emplyo → operator downloads full CSV → validated preview/confirm ─┐
                                                               ├→ private SQLite
NexaCart → GET-only server adapter → validated order snapshots ──┘
                                                                    │
                                 daily availability → assignments → picking → packing
                                                                    │
                                                         print / safe handoff CSV
```

FulfilDesk owns only its imports/snapshots, availability declarations, batches, work records and history. Source systems remain authoritative for employee attributes and actual order status. There is no shared database, distributed transaction, automatic writeback or implicit service account.

## Persistence model

The table summarizes the invariants. The implementation combines source snapshot and lifetime local fulfillment work in `OrderWork`, rather than duplicating them across two tables; `SourceProblem` keeps blockers observed during failed refreshes or actions separate from the saved snapshot.

| Record | Essential contents and constraints |
| --- | --- |
| Local source metadata | Canonical configured NexaCart URL; prevents silently mixing instances in a nonempty database |
| Roster import | Local ID, imported-at UTC, confirmed full-directory counts; previews are expiring memory only, with no raw file or credentials retained |
| Employee snapshot | Local immutable ID, exported employee-number key/display value, name, department, position, source status, current-import membership, import reference; unique employee-number key |
| Daily availability | Employee ID + selected work date unique; explicitly available flag and update time; default false |
| Daily batch | Local ID and unique selected work date |
| Order snapshot | Source UUID unique, source status, created/updated/check times, availability/conflict marker if needed; no customer, payment or address data |
| Fulfillment work | One lifetime record per order snapshot, local state, nullable batch/employee before assignment, assignment-name/number snapshot, packed-at UTC, application concurrency version |
| Order lines/checks | Persistent local ID, order ID, exact SKU unique within order, name, required quantity, local checked state/time; preserve IDs and checks across refresh |
| Activity event | Local ID, UTC time, action, affected record IDs, bounded non-secret old/new ownership/status data and reason when required |
| Refresh attempt | Attempt time, success/failure outcome and safe diagnostic/count summary; last successful snapshot time advances only on success; token connection state stays in memory |
| Source problem | Separate per-order ineligible status, unavailable detail or compatibility diagnostic, guarded by observation time and snapshot version. Blocks export while retaining the prior snapshot. |

### Core invariants

- A source order has at most one fulfillment work record, including after completion. Do not create a new packed job for the same order on a different day.
- Work state is `Unassigned → Assigned → Picking → Packed`. Ownership/date changes are allowed only before packed and recorded in history.
- Only currently imported `Active` employees manually available for the selected date may be assigned or progress work.
- Each picking check means the supervisor confirms the full required quantity for that line. Packing requires all lines checked; negative/partial quantities and empty orders cannot pass.
- A known terminal/ineligible/unavailable source status blocks progress without destroying the local record.
- A roster import, refresh snapshot, assignment, reassignment and packing operation each uses an appropriate short local transaction. Save the local event with its associated state change.
- External HTTP must complete outside a SQLite transaction. Check the local concurrency version again before committing; never hold a database lock while waiting on NexaCart.
- Use an application-managed integer concurrency token; do not copy SQL Server `rowversion` assumptions. Reject stale form updates with a reload-and-retry message, not last-writer-wins.
- Enforce uniqueness/foreign keys in SQLite as well as services. Exercise them in tests.
- Use checked 64-bit sums for unit workload. No money calculations or price persistence are needed.

Historical employee/assignment names must not be silently rewritten by later roster imports. Current roster attributes can update independently of the assignment/event snapshots used for history/export. A deliberate reassignment records the old snapshot before adopting the new owner's snapshot.

For roster identity, parsing and source-line identity, follow [INTEGRATIONS.md](INTEGRATIONS.md); do not introduce an email-based identity map or index-based line matching.

## Storage, migrations and time

- Default database: `<web content root>/App_Data/fulfildesk.db`, outside `wwwroot` and inside `FulfilDesk/`.
- Resolve relative data paths against the web content root, not the caller's working directory. Refuse paths into the original projects or arbitrary external directories unless separately approved.
- Derive the owned solution boundary from the application location and require its `src/FulfilDesk.Web` content root. A content-root override must not bypass the storage guard; copied deployments outside this local solution are not supported by this MVP.
- Apply only FulfilDesk's schema through an explicit `migrate` maintenance command. Read existing source ownership using a read-only SQLite connection before applying migrations. Normal web startup should fail with an actionable message if the owned schema is absent/outdated, not migrate/reset a source database.
- Never use drop/recreate as a migration strategy. Add schema migrations and preserve existing work.
- Event/source instants use UTC `DateTime` properties named `...Utc`; wire `DateTimeOffset` values are converted to UTC at the adapter boundary.
- Store work dates as `DateOnly` values, independent of timestamps. Default to the current UTC date with an explicit label; organization time zone is not synchronized.
- Use `TimeProvider` or a comparable clock abstraction for expiry and date-bound tests.
- Restrict private data-file permissions where supported. Document how to stop the app and copy its database for backup; do not claim SQLite backups are safe via an arbitrary live-file copy while writes are occurring.
- Ignore `.env`, `App_Data/`, `bin/`, `obj/`, test artifacts and local credentials in version control. Runtime files must never be static assets.

## Configuration contract

The implemented `.env.example` contains only non-secret defaults and comments:

```dotenv
ASPNETCORE_ENVIRONMENT=Production
ASPNETCORE_URLS=http://127.0.0.1:5090
FulfilDesk__NexaCartBaseUrl=http://127.0.0.1:8080
FulfilDesk__DataDirectory=App_Data
```

ASP.NET Core does not load `.env` files. Load local settings explicitly in the shell before starting the application.

No token/password/JWT-signing-secret variable belongs in this template. The app must not need NexaCart's signing secret, a source connection string or Emplyo User Secrets.

Document safety limits in the README. If made configurable, validate positive bounded values at startup. Do not turn off bounds to mask failing tests or large responses.

## Local security boundary

This is a **trusted-workstation, single-operator application**, not a publicly deployable multi-user system. The local process can access roster data; any other process with that OS user's privileges can also do so. Do not present loopback binding as full authentication or tenant isolation.

Required safeguards:

- Bind only to loopback. Reject non-loopback listening configuration instead of silently exposing personal data on `0.0.0.0`.
- Enforce a narrow Host/origin policy for the configured local listener, including protection against DNS rebinding. Keep same-origin checks and antiforgery validation on every unsafe form/action, including token entry and file confirmation.
- Give the local session an app-specific HttpOnly, SameSite=Strict cookie containing only an opaque identifier; keep credentials server-side and expiring. Do not share Emplyo cookies or NexaCart token storage.
- Handle import previews in bounded, expiring server memory tied to the session; avoid raw CSV fields/token leaks through cookies or hidden inputs.
- Apply no-store on data/token pages, restrictive same-origin CSP, frame denial, nosniff and a same-origin referrer policy for operational forms. Assets and fonts stay local.
- HTML-encode all source/imported text, use parameterized persistence, validate posted IDs and state server-side, and protect downloads against path traversal and CSV formula injection.
- Do not expose a generic HTTP proxy. Follow the GET-only destination/redirect/proxy rules in [INTEGRATIONS.md](INTEGRATIONS.md).
- Do not log Authorization headers, tokens, passwords, import bodies, full source bodies or personal data unnecessarily. Use bounded identifiers and safe failure classifications; production errors must not expose internals.
- Disconnect clears FulfilDesk's cached token only; it must not revoke the source token or call NexaCart logout.

## Official references

Version-matched .NET/EF 10 documentation:

- [ASP.NET Core Razor Pages (.NET 10)](https://learn.microsoft.com/en-us/aspnet/core/razor-pages/?view=aspnetcore-10.0)
- [ASP.NET Core integration tests (.NET 10)](https://learn.microsoft.com/en-us/aspnet/core/test/integration-tests?view=aspnetcore-10.0)
- [EF Core SQLite provider](https://learn.microsoft.com/en-us/ef/core/providers/sqlite/)
- [EF Core applying migrations](https://learn.microsoft.com/en-us/ef/core/managing-schemas/migrations/applying)
- [TextFieldParser (.NET 10)](https://learn.microsoft.com/en-us/dotnet/api/microsoft.visualbasic.fileio.textfieldparser?view=net-10.0)

Recheck package/runtime support and security advisories when changing dependencies.
