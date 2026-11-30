# API reference

This reference covers FulfilDesk's public interfaces: services, domain records, data and settings, the NexaCart adapter, Razor page models, and the portfolio-demo entry points. It is for contributors who need to understand purpose, inputs, outputs, defaults, and errors before changing code.

Read [docs/ARCHITECTURE.md](ARCHITECTURE.md) for how the layers fit together and [docs/INTEGRATIONS.md](INTEGRATIONS.md) for the external CSV and HTTP contracts.

## Services

### DeskQueries

Read-only query model for boards, orders, roster, history, and diagnostics. Constructed with `DeskDb` and `ExportService`. All methods take a `CancellationToken ct`.

| Member | Purpose | Inputs | Output | Errors |
| --- | --- | --- | --- | --- |
| `Board(date, backlogPage, filter, ct)` | Daily board: employees, backlog, assigned work, blockers, triage | work `DateOnly`, backlog page, optional `BoardFilter` | `BoardView` | `DeskException` when schema or metadata is missing |
| `Order(id, ct)` | Single order view with lines and source observation | order `Guid` | `OrderView` | `DeskException("Order not found.")` |
| `AvailableEmployees(date, ct)` | Current Active staff explicitly available for a date | `DateOnly` | `AvailableEmployee[]` | none |
| `OwnerEligible(employeeId, date, ct)` | Whether an employee may own work on a date | `int`, `DateOnly` | `bool` | none |
| `BatchPrint(date, employeeId, ct)` | Shift pick list: Assigned and Picking work with hold reasons | `DateOnly`, optional employee `int?` | `BatchPrintView` | none |
| `ShiftOwners(date, ct)` | Employees owning Assigned/Picking work on a date | `DateOnly` | `AvailableEmployee[]` | none |
| `Roster(filter, ct)` | Paged, filterable employee roster with import metadata | `RosterFilter` | `RosterListView` | none |
| `History(date, filter, ct)` | Handoff orders and activity timeline for a date | `DateOnly`, `HistoryFilter` | `HistoryView` | none |
| `Diagnostics(ct)` | Workspace aggregates: source, migrations, refreshes, counts | — | `DiagnosticsView` | `DeskException` when metadata is missing |

`BoardFilter`, `RosterFilter`, and `HistoryFilter` each expose `HasAny`/`HasOrderFilter`/`HasEventFilter` to tell views whether a filter is active. View-model records (`OrderView`, `EmployeeView`, `LineView`, `HandoffOrder`, `BlockedOrderSummary`, `RosterEmployee`, `AvailableEmployee`, `ShiftPickOrder`, `BatchPrintView`) carry computed helpers such as `OrderView.Units` (checked 64-bit sum) and `OrderView.SourceEligible`.

### WorkflowService

Enforces fulfillment state transitions and assignment. Constructed with `DeskDb`, `DeskWriter`, `NexaCartClient`, `RefreshService`, `TimeProvider`, and `DeskSettings`. Requires operational mode (throws in the portfolio demo).

| Member | Purpose | Inputs | Output | Errors |
| --- | --- | --- | --- | --- |
| `OpenBatch(date, ct)` | Opens/creates the work-date batch | `DateOnly` | `Task<bool>` | `DeskException` |
| `SetAvailability(employeeId, date, available, version, ct)` | Marks an employee available/unavailable for a date | `int`, `DateOnly`, `bool`, `long` | `Task<bool>` | `DeskException` when not found, ineligible, or stale version |
| `Change(change, session, ct)` | Applies one work action to an order | `WorkChange`, `LocalSession` | `Task` | `DeskException` or `SourceFailure` |
| `BatchAssign(items, employeeId, date, session, ct)` | Assigns up to 50 eligible orders in one transaction | `BatchAssignItem[]`, `int`, `DateOnly`, `LocalSession` | `int` (assigned count) | `DeskException` or `SourceFailure` |

`WorkChange` carries `OrderId`, `Version`, `WorkAction` (`Assign`, `Start`, `Check`, `CheckAll`, `Pack`), plus optional `EmployeeId`, `Date`, `Reason`, `LineId`, `Checked`. `BatchAssignItem` carries `OrderId` and `Version`. `MaxBatchAssign` is 50.

Key semantics: external `NexaCartClient` detail GETs complete before the write transaction opens; inside it, versions, eligibility, and source observations are revalidated. `Packed` local work is final and cannot be repacked or reassigned. Reassignment of unfinished work requires a reason and preserves line checks.

### RefreshService

Reads and reapplies the NexaCart backlog snapshot. Constructed with `DeskDb`, `DeskWriter`, `NexaCartClient`, `TimeProvider`, and `DeskSettings`. Requires operational mode.

| Member | Purpose | Inputs | Output | Errors |
| --- | --- | --- | --- | --- |
| `Refresh(session, ct)` | Full refresh: eligible IDs plus tracked nonterminal orders | `LocalSession` | `int` (orders checked) | `SourceFailure`, `DeskException` |
| `RefreshOrder(id, session, ct)` | Rechecks one tracked order's detail | `Guid`, `LocalSession` | `Task` | `SourceFailure`, `DeskException` |

A refresh reads details outside the transaction, stages observations, then commits snapshot updates, blocker records, and a `RefreshAttempt` atomically. Failed staged refreshes preserve the last complete snapshot and record observed blockers separately; an older result cannot overwrite a newer one. Retries are manual.

### RosterService

Imports and previews the Emplyo employee-directory CSV. Constructed with `DeskDb`, `DeskWriter`, `TimeProvider`, and `DeskSettings`. Requires operational mode.

| Member | Purpose | Inputs | Output | Errors |
| --- | --- | --- | --- | --- |
| `Preview(file, session, ct)` | Parses and previews a directory CSV without changing storage | `Stream`, `LocalSession` | `RosterPreview` | `DeskException` on schema/row errors |
| `Commit(session, previewId, fullDirectory, ct)` | Atomically replaces the roster from an unexpired preview | `LocalSession`, `string`, `bool` | `Task` | `DeskException` when preview is missing/expired/`fullDirectory` is false |

The preview is session-bound, expires after ten minutes, and commits against its original database revision. Missing or ineligible employees keep historical records; their current and future availability is cleared. Raw CSV fields beyond number, name, department, position, and status are discarded.

### ExportService

Produces the dispatch-handoff CSV and (demo only) a labelled sample. Constructed with `DeskDb`, `DeskWriter`, `TimeProvider`, and `DeskSettings`.

| Member | Purpose | Inputs | Output | Errors |
| --- | --- | --- | --- | --- |
| `Export(date, acknowledged, ct)` | Qualifying packed orders for a date as CSV bytes | `DateOnly`, `bool` | `Task<byte[]>` | `DeskException` when not acknowledged or in demo |
| `Sample(date, ct)` | Labelled fictional CSV sample (demo only) | `DateOnly` | `Task<byte[]>` | `DeskException` outside demo mode |

`Export` requires `acknowledged=true` (the snapshot is stale last-known data, not shipping authorization). `Qualifying(date)` returns packed, non-blocked, `CONFIRMED`/`PROCESSING` orders for a date. Cells are CSV-protected against formula injection; outputs omit customer contacts, addresses, payments, and credentials.

### DeskWriter

Scoped, gated write access to `DeskDb`. Constructed with `DeskDb`, `WriteGate`, `TimeProvider`, and `DeskSettings`.

| Member | Purpose | Inputs | Output | Errors |
| --- | --- | --- | --- | --- |
| `Run<T>(change, revision, ct)` | Commits a database change inside a single transaction with revision check | `Func<DeskMetadata, Task<T>>`, optional `long?` | `Task<T>` | `DeskException` on stale revision, concurrency conflict, or invalid update |
| `Event(action, orderId, detail)` | Records an activity event (not committed until `Run` saves) | `string`, `Guid?`, `string` | `void` | `DeskException` in demo mode |

`WriteGate` serializes writes with a `SemaphoreSlim(1, 1)`. Each commit bumps `DeskMetadata.Revision` as a concurrency token. `DeskException` wraps `DbUpdateConcurrencyException`, `DbUpdateException`, and SQLite busy/constraint/constraint errors as user-safe messages.

### LocalSessions / LocalSession / CurrentSession

In-memory, cookie-backed sessions for the single trusted supervisor. `LocalSessions` is a hosted service sweeping idle sessions every 15 seconds; at most 16 sessions with a 30-minute idle expiry.

| Member | Purpose | Inputs | Output | Errors |
| --- | --- | --- | --- | --- |
| `LocalSessions.Get(context)` | Gets or creates the session for the current request | `HttpContext` | `LocalSession` | `DeskException` at the 16-session limit |
| `LocalSession.Connect(value)` | Holds a NexaCart ADMIN token in server memory (≤30 min) | `string` | `void` | `DeskException` on invalid/expired token or in demo |
| `LocalSession.Disconnect()` | Clears the held token | — | `void` | none |
| `LocalSession.Connected / TokenUntil / RetryAfter` | Session state for UI display | — | booleans/`DateTimeOffset?` | none |
| `CurrentSession.Value` | The session for the current request (read-only in demo) | — | `LocalSession` | none |

Tokens are never written to disk. `401`/`403` clear the credential; `429` applies a bounded 1–120 second cooldown.

## Domain records

Located in `FulfilDesk.Web.Domain`:

| Record | Purpose |
| --- | --- |
| `LocalState` enum | `Unassigned`, `Assigned`, `Picking`, `Packed` — one lifetime local work state per order |
| `Rules` | `Eligible(status)`, `Terminal(status)`, `Units(lines)`, `Stale`, `EmploymentStatuses`, `SourceStatuses` |
| `DeskException(message)` | Application error type surfaced safely to users |
| `DeskMetadata` | Source URL, schema revision, last refresh UTC |
| `RosterImport` | Import time, row count, added, updated, missing |
| `Employee` | Number (identity), key, name, department, position, status, current membership, import |
| `Availability` | One availability record per employee per date, with concurrency version |
| `Batch` | One batch per work date |
| `OrderWork` | One row per order: source snapshot + lifetime local work record, lines, version |
| `OrderLine` | SKU, name, quantity, checked state, checked-at UTC |
| `Activity` | Workflow event log: time, action, order, detail |
| `RefreshAttempt` | Refresh outcome, orders checked, duration, message |
| `SourceProblem` | Per-order observed source conflict or unavailability |

`Employee.IsEligible` is `IsCurrent && Status == "Active"`. `Rules.Eligible` is `CONFIRMED` or `PROCESSING`; `Rules.Terminal` is `CANCELLED` or `DELIVERED`.

## Data and settings

Located in `FulfilDesk.Web.Data`:

### DeskSettings

`DeskSettings(Uri Source, Uri Listener, string DataPath, bool IsDemo = false, Uri? PublicOrigin = null)`.

- `Origin` — public origin (`PublicOrigin` or `Listener`)
- `DefaultDate(clock)` — demo work date or UTC today
- `RequireOperational()` — throws `DeskException` in the portfolio demo

### Storage

Static path and ownership guards. `Resolve(contentRoot, relative)` validates that operational storage lives under the web content root, outside `wwwroot`, without symlinks, and sets private Unix permissions. `RequireSourceOwnership(path, source)` verifies the database's marker matches the configured source URL over a read-only connection before migrations run. `CreateDemoDirectory(contentRoot, useTemporaryStorage)` creates a fresh SQLite file in `.portfolio-demo/` or a private temporary directory. `Protect(path)` sets private file permissions.

### DeskDb

EF Core DbContext over SQLite. `DbSet`s: `Metadata`, `Employees`, `Imports`, `Availability`, `Batches`, `Orders`, `Lines`, `Activities`, `RefreshAttempts`, `SourceProblems`. `SaveChanges`/`SaveChangesAsync` reject writes in demo mode. `OnModelCreating` sets concurrency tokens, unique indexes, foreign keys with restrict delete, check constraints (`Quantity > 0`, ownership), and UTC `DateTime` conversion.

## Integrations

Located in `FulfilDesk.Web.Integrations`:

### NexaCartClient

`NexaCartClient(HttpClient http, DeskSettings settings, TimeProvider clock)`. Only two narrow read methods are exposed; no login, proxy, writes, or source database access.

| Member | Purpose | Inputs | Output | Errors |
| --- | --- | --- | --- | --- |
| `EligibleIds(session, ct)` | Eligible order UUIDs across `CONFIRMED`/`PROCESSING` pages | `LocalSession` | `HashSet<Guid>` | `SourceFailure` |
| `Detail(id, session, ct)` | One order's source detail snapshot | `Guid`, `LocalSession` | `SourceOrder?` | `SourceFailure` (nullable on 404) |

`MaxOrders` is 5,000; `MaxResponseBytes` is 2 MiB. Lists are zero-based, validated for pagination integrity, and deduplicated across statuses and pages. Details validate UUID, status, timestamps, and 1–1,000 unique SKUs with positive quantities. `SourceOrder` is `Id, Status, CreatedUtc, UpdatedUtc, SourceLine[] Lines, DateTime CheckedUtc`; `SourceLine` is `Sku, Name, Quantity`.

### NetworkBoundary

Static loopback destination validation. `BaseUrl(value)` accepts only `http/https` on literal `localhost`, `127.0.0.1`, or `[::1]` with a valid port and no userinfo, path, query, or fragment. `Handler()` builds a `SocketsHttpHandler` that disables proxies, redirects, cookies, and decompression, and resolves each destination to loopback addresses only.

### SourceFailure

`SourceFailure(string message, Guid? orderId = null, bool compatibility = false)` — source-read failure with optional order ID and compatibility flag.

## Razor page models

Located in `FulfilDesk.Web.Pages`, all deriving from `DeskPage` (which adds `FormDate` and `SafeError`):

| Page model | Purpose | Bound route | Key inputs | Output |
| --- | --- | --- | --- | --- |
| `IndexModel` | Daily board: roster, backlog, assigned, availability, batch | `/Index` | `Date`, `BacklogPage`, `Search`, `SourceStatus`, `LocalState`, `Owner`, `BlockedOnly` | `BoardView`, `Confirmation` |
| `OrderModel` | Single order: start, check lines, check all, pack, assign, recheck | `/Order` | `Id`, `version`, `lineId`, `isChecked`, `confirmFullQuantities`, `employeeId`, `destination`, `reason` | `Work`, `Employees`, `OwnerEligible` |
| `HistoryModel` | Handoff orders, activity timeline, CSV export, demo sample | `/History` | `Date`, `OrderSearch`, `Eligibility`, `OrderPage`, `EventSearch`, `EventAction`, `EventFrom`, `EventTo`, `EventPage` | `Records`, `DateValue` |
| `PrintModel` | Single-order printable pick list | `/Print` | `id` | `Work` |
| `ShiftPrintModel` | Shift pick list for a date and optional employee | `/ShiftPrint` | `Date`, `EmployeeId` | `Owners`, `Shift`, `DateValue` |
| `RosterModel` | CSV roster preview, confirm, cancel, saved roster | `/Roster` | `PreviewPage`, `RosterPage`, `Search`, `Status`, `Membership`, `directory`, `previewId`, `fullDirectory` | `Saved`, `Preview`, `Changes`, `PreviewPages` |
| `ConnectionModel` | Token connect/disconnect, workspace readiness | `/Connection` | `accessToken` | `Connected`, `Until`, `RetryAfter`, `Diagnostics` |

Each `Routes(...)` helper builds link-preserving route values for pagination and filters. Forms include antiforgery tokens and are validated with `ModelState`.

## Demo entry points

Located in `FulfilDesk.Web.Demo`. Fictional snapshots, not simulated source connections.

| Type | Member | Purpose |
| --- | --- | --- |
| `PortfolioDemo` | `CreateDatabase(contentRoot, useTemporaryStorage)` | Creates a fresh fictional SQLite snapshot with staff, orders, history, and a sample refresh attempt |
| `PortfolioDemo` | `WorkDate`, `SnapshotUtc`, `SourceMarker`, `Classification`, `OrderId(number)` | Demo constants: work date `2026-11-13`, snapshot time, source URL marker, classification label, order-ID generator |
| `DemoHosting` | `IsEnabled(configuration)` | `true` only when `FulfilDesk:Mode=PortfolioDemo`. Requires demo mode on Vercel. |
| `DemoHosting` | `Validate(configuration)` | Validates the demo listener, port, and public origin. On Vercel, uses the assigned `vercel.app` production hostname over HTTPS. |

In demo mode, SQLite connections are read-only, all non-GET/HEAD requests are rejected with 405, tokens/uploads/mutations are disabled server-side, and storage regenerates on restart.

## Meaningful errors

Callers should handle these explicitly:

- `DeskException("This fictional portfolio demo is read-only...")` — any write attempted in demo mode.
- `DeskException(Rules.Stale)` — `This record changed in another request. Reload and retry.` — concurrent version conflict.
- `DeskException("Database belongs to a different NexaCart URL...")` — storage/source mismatch; use separately approved storage.
- `DeskException("Database source URL does not match configuration...")` — startup guard against mixing source instances.
- `SourceFailure(...)` with `Compatibility == true` — source detail incompatible with retained snapshot; work and export blocked pending resolution.
- `SourceFailure` on `401`/`403` — token cleared; reconnect locally. On `429` — bounded cooldown before retry.
