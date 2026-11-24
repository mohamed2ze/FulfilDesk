# Integration contracts and inspected evidence

Source code was inspected on **2026-11-11**; routes, DTOs, security and CSV implementations were rechecked on **2026-11-13**. This is not authenticated live verification; see [VERIFICATION_RESULTS.md](VERIFICATION_RESULTS.md). Source working trees may change independently.

## Evidence map

The source paths are relative to the roots of the NexaCart and Emplyo projects. FulfilDesk ships its own integration code separately.

| Evidence | What it establishes |
| --- | --- |
| NexaCart API guide (`NexaCart/docs/API.md`) | `/api/v1`, bearer authentication, page envelope, status filters, errors and default JWT lifetime |
| AdminOrderController (`NexaCart/src/main/java/com/nexacart/order/controller/AdminOrderController.java`) | ADMIN-only order list/detail endpoints, pagination limits, and write routes that FulfilDesk must not call |
| AdminOrderSummaryResponse (`NexaCart/src/main/java/com/nexacart/order/dto/AdminOrderSummaryResponse.java`) | List summaries do not contain picking lines |
| OrderResponse (`NexaCart/src/main/java/com/nexacart/order/dto/OrderResponse.java`) and OrderItemResponse (`NexaCart/src/main/java/com/nexacart/order/dto/OrderItemResponse.java`) | Detail fields, snapshots, SKU/quantity and nullable product ID |
| PageResponse (`NexaCart/src/main/java/com/nexacart/common/response/PageResponse.java`) | Actual JSON pagination contract |
| OrderStateMachine (`NexaCart/src/main/java/com/nexacart/order/service/OrderStateMachine.java`) | Source lifecycle and terminal states |
| SecurityConfig (`NexaCart/src/main/java/com/nexacart/config/SecurityConfig.java`) | Admin requirement, bearer security and browser CORS configuration |
| NexaCart initial schema (`NexaCart/src/main/resources/db/migration/V1__initial_schema.sql`) | UUID orders, stored item snapshots and unique product SKU; recheck subsequent migrations too |
| Emplyo ReportsController (`Emplyo/src/Emplyo.Web/Controllers/ReportsController.cs`) | HR/admin-only directory CSV route, exact headers and aggregated attendance export |
| Emplyo ReportService (`Emplyo/src/Emplyo.Application/Reporting/ReportService.cs`) | Directory projection and attendance aggregation semantics |
| Emplyo Csv (`Emplyo/src/Emplyo.Web/Services/Csv.cs`) | UTF-8 BOM, CRLF, CSV escaping and formula-prefix protection |
| Emplyo enums (`Emplyo/src/Emplyo.Domain/Enums/Enums.cs`) | Exact employment-status names |
| Emplyo EmployeeService (`Emplyo/src/Emplyo.Application/Employees/EmployeeService.cs`) | Employee numbers are trimmed and can be edited; they are not immutable internal IDs |
| Emplyo Program (`Emplyo/src/Emplyo.Web/Program.cs`) | Cookie authentication, antiforgery and MVC routing; no dedicated roster integration API found in the inspected application |

No usable order-to-staff webhook or live HR availability API was found. Do not manufacture one or change either source to add it.

The approved [portfolio demo](PORTFOLIO_DEMO.md) has **no source connection**, token intake or CSV import. Its authored fictional snapshots are not responses from an adapter or evidence of live connectivity. Operational contracts below remain unchanged; no source repository/service needs to be deployed for the demo.

## 1. Emplyo: manual directory import

### Obtaining the file

The operator starts/uses Emplyo under its own existing setup, signs in as an Administrator or HR Manager, then uses **Reports → Employee directory**. The supported route is:

```text
GET /Reports/ExportEmployees
```

Optional `departmentId` and `status` filters exist, but FulfilDesk requires a **full, unfiltered** directory snapshot. The operator must confirm this because the file does not contain reliable filter metadata. Do not fetch it with copied cookies or automate login.

### Exact exported columns

```csv
EmployeeNumber,Name,WorkEmail,Department,Position,Manager,Type,Status,HireDate,Location
```

- UTF-8 with a byte-order mark, CRLF row endings and normal quoted fields; commas, doubled quotes and embedded line breaks are possible.
- `Status`: `Pending`, `Active`, `OnLeave`, `Suspended`, `Terminated`.
- `HireDate`: `yyyy-MM-dd`.
- `Type` is a UI label, not a stable enum serialization. FulfilDesk does not need to interpret it.
- No immutable internal employee ID, source-generated timestamp, live clock-in state or dated leave calendar is included.
- Source strings beginning with `=`, `+`, `-`, `@`, tab, CR or LF are prefixed with an apostrophe by Emplyo's CSV writer. Do not indiscriminately strip leading apostrophes: literal source apostrophes and protective prefixes cannot always be distinguished.

### Import rules

1. `RosterParser` uses CsvHelper in strict RFC 4180 mode, preserving field whitespace and quoted line breaks. TextFieldParser was not selected because its [.NET 10 documentation](https://learn.microsoft.com/en-us/dotnet/api/microsoft.visualbasic.fileio.textfieldparser?view=net-10.0) warns against untrusted input.
2. Require all ten named headers exactly once; identify fields by header rather than position. Accept header reordering. Reject missing, duplicate or unexpected headers with an actionable schema-drift error rather than silently guessing a new schema.
3. Reject malformed quoting, invalid UTF-8, wrong row widths, unknown status values, missing employee number/name, duplicate exported employee numbers or ambiguous case-only duplicates. Remove a single leading BOM only from the start of the file, not arbitrary field text.
4. Trim outer whitespace on employee-number keys, preserve their exported spelling for display, and compare consistently. Do not silently merge case-only identity changes. Leave other display values as exported unless a documented validation rule requires rejection.
5. FulfilDesk limits input to **5 MiB** and **10,000 data rows** (employee number 128 characters; display name/department/position 256 each). These are application limits, not observed source limits. Reject over-limit input; do not truncate it.
6. Store only the fields needed: exported employee number, name, department, position, status, current-import membership and import time. Discard email, manager, type, hire date and location after structural validation; do not retain the raw file.
7. Stage a validated preview without replacing the roster. Display missing and newly ineligible employees first and paginate all changes. Keep previews bounded and tied to the current session. Confirmation requires the exact unexpired preview, unchanged database revision and full-directory acknowledgment.
8. Commit an import atomically. Missing employees become unavailable for new work, not deleted or inferred terminated. Clear current/future planned availability for missing/ineligible employees without rewriting past availability history; continuing active employees may retain explicitly set availability. Newly imported or reactivated staff default to unavailable.

If an employee number is renamed or reused upstream, the export cannot reliably prove continuity. Preserve old history, treat a new number as a new identity, and disclose this limitation. Never reconcile automatically using name/email. If identity ambiguity would change an actual assignment, ask the operator rather than guessing.

### Availability limitation

`/Reports/ExportAttendance` contains per-employee aggregate counts (`Present`, `Late`, `Absent`, `Remote`, `TotalHours`) for a requested range. It is not a live presence feed and does not identify each leave day. Leave-utilization exports are balances, not a dated availability calendar. Neither is part of this MVP.

## 2. NexaCart: GET-only order adapter

### Connection boundary

- Default source: `http://127.0.0.1:8080`.
- One source instance per local database. Store its canonical base URL as local metadata; refuse to silently combine a different configured source with nonempty storage. A replacement database behind the same URL cannot be identified conclusively through the inspected API.
- Allow only `http`/`https` URLs using literal `127.0.0.1`, literal `::1` or the exact name `localhost`, with a valid port and no userinfo, query, fragment or arbitrary base path. Ensure the actual connection destination is loopback, including `localhost` resolution; disable ambient HTTP proxies and automatic redirects for this client. This prevents sending the broad admin token to another destination.
- An operator obtains an existing ADMIN access token using NexaCart's own Swagger/UI/client and pastes it into FulfilDesk's password-style local form. Do not collect the account password or implement login/logout/refresh calls in the adapter.
- Keep the token only in bounded server-side session memory, never a client cookie, browser storage, URL, configuration file, database or log. The session cookie contains only a random identifier. Clear token memory on disconnect, expiry, authorization failure and process restart.
- Default token lifetime in the inspected source is 900 seconds; it is configurable and there is no refresh-token capability. Do not assume 15 minutes is the actual token lifetime. A decoded `exp`, if used for UI hints, is untrusted metadata; the server response decides authorization.

### Allowed outbound requests

```text
GET /api/v1/admin/orders?status=CONFIRMED&page=0&size=100
GET /api/v1/admin/orders?status=PROCESSING&page=0&size=100
GET /api/v1/admin/orders/{orderId}
Authorization: Bearer <operator-entered token>
```

Pages are zero-based; permitted `size` is 1–100. Additional pages use the returned envelope:

```json
{
  "content": [],
  "page": 0,
  "size": 100,
  "totalElements": 0,
  "totalPages": 0,
  "first": true,
  "last": true
}
```

Summaries contain `id`, `customerId`, `customerEmail`, `status`, `totalAmount`, `currency`, `createdAt`. FulfilDesk needs only order identity/status/time; it must fetch details for picking lines and must not persist customer email or financial fields.

Detail fields used by the MVP:

| JSON field | Interpretation |
| --- | --- |
| `id` | Order UUID; must match the requested/listed order |
| `status` | Exact uppercase source status |
| `createdAt`, `updatedAt` | ISO-8601 UTC instants; normalize to UTC |
| `items[].productId` | UUID or null; never require it as line identity |
| `items[].productName` | Immutable product-name snapshot |
| `items[].sku` | Immutable SKU snapshot used with order ID as local line identity |
| `items[].quantity` | Positive integer required for that line |

Ignore unrelated response fields, including address, customer ID, prices and totals. Do not store a raw response body. Each order must have nonempty, bounded lines with valid names/SKUs and positive quantities; reject overflow and duplicate SKU ambiguity instead of losing items. Compute workload sums using checked 64-bit integer arithmetic, not financial totals.

The detail API has no stable line ID and does not promise array ordering. Match existing lines by `(order UUID, exact SKU)`, not array index, and keep persistent local line IDs/checks. If the SKU/name/quantity item snapshot changes unexpectedly, reject the mutation/refresh, preserve existing work and report a source-contract conflict. Do not replace picked lines silently. A nullable `productId` alone is not item-snapshot drift.

### Source statuses and meaning

```text
PENDING → CONFIRMED → PROCESSING → SHIPPED → DELIVERED
PENDING / CONFIRMED / PROCESSING → CANCELLED
```

Only `CONFIRMED` and `PROCESSING` permit new/progressing local work. `PENDING`, `CANCELLED`, `SHIPPED` and `DELIVERED` block it. Unknown statuses fail closed with a compatibility error. Source status and local progress are always shown separately.

### Refresh and action checks

- Fetch both eligible-status lists, all pages, and details. Also fetch details for every previously tracked order whose last source state was not terminal, including locally packed orders awaiting a terminal source state. Absence from a filtered list is not proof of cancellation.
- Deduplicate order UUIDs across pages/statuses. Validate monotonically advancing page metadata and reject a repeated set of page IDs within one status regardless of ID order. Reject malformed pagination and page/order limit violations.
- Refresh limits: 5,000 distinct tracked/eligible orders, 100 pages per status, 2 MiB per HTTP response, 10 seconds per request and a 120-second deadline for source reads during a refresh. The deadline covers list and detail reads. SQLite snapshot commits and failure recording use their own timing. Exceeding a source limit fails the refresh.
- Stage/validate a complete refresh before committing snapshot updates in a short SQLite transaction. A failed refresh must leave the prior snapshot, assignments and checklist intact. Record the failed attempt separately without advancing the last-success time. Preserve blockers already observed for known orders, including ineligible statuses, detail 404s and compatibility conflicts. Their separate records block forward work and dispatch CSV. A stale observation cannot replace a newer source result.
- A `404` for a previously tracked order can be recorded as an unavailable-source result in an otherwise valid refresh; retain it and block work. Other request/contract failures abort the refresh. If a newly listed order immediately disappears, treat it as unavailable rather than inventing items.
- Do not replace immutable local lines, reset progress, reopen packed jobs or create duplicate work records during refresh.
- For each local work mutation, perform a fresh detail GET outside the local database transaction, then revalidate local concurrency/eligibility before applying the mutation. If the GET proves the source is now ineligible, persist that source observation and reject the requested local action.
- Offset pagination across a changing source is not an atomic snapshot. Deduplicate and disclose this; new orders that move across pages may require another refresh. The fresh per-order action check reduces stale decisions but cannot eliminate cross-system races.

### Error handling

| Condition | Required behavior |
| --- | --- |
| `401` | Clear the token if its generation is still current and request local reconnection. Preserve data. |
| `403` | Explain that ADMIN permission is required and clear the token if its generation is still current. |
| `404` detail | Retain known history, mark order unavailable, block forward work |
| `429` | Apply bounded `Retry-After` to the credential generation that made the request. Retry is manual. |
| Timeout, refused connection, `5xx` | Show unavailable/error state, preserve previous snapshot and last-success time |
| Redirect, non-JSON or oversized body | Do not follow/forward credentials; fail the request safely |
| Invalid fields, unknown status or item mismatch | Report compatibility conflict; do not guess or overwrite local work |

NexaCart errors normally include `status`, `code`, `message`, `timestamp`, `path` and optional `fieldErrors`. Sanitize/bound any displayed message; never log raw bodies or authorization headers. Do not automatically retry whole failed refreshes indefinitely.

The adapter must have no general-purpose remote-write route. In particular, never call the existing `PATCH /api/v1/admin/orders/{orderId}/status`, cart, payment, stock, user or auth mutation routes. Server-side requests mean no NexaCart CORS changes are needed.

## 3. Dispatch CSV and print boundary

Handoff columns, one row per qualifying packed order:

```csv
WorkDate,OrderId,EmployeeNumber,EmployeeName,LocalStatus,SourceStatus,SourceCheckedAtUtc,LineCount,UnitCount,PackedAtUtc,ExportedAtUtc
```

Use invariant numbers/dates, UTC timestamps, UTF-8 BOM and proper CSV quoting. Neutralize spreadsheet-formula prefixes in all string cells, including hostile leading whitespace/control characters before a formula marker. Never export credentials, customer contacts, addresses or payment fields. Use a server-generated filename, not an uploaded/source-provided path.

An offline export is explicitly a historical snapshot with the last source-check timestamp and a visible stale/unverified warning before download. A print view similarly shows its source-check time. Neither output claims shipment or guaranteed current source eligibility.

## 4. Live verification constraints

Test the adapter with controlled responses in tests. Label those as test doubles. A genuine live smoke check uses only existing orders and a token entered by the operator locally; never create source accounts/orders/payments or seed a source database to make a demo pass.

If a live token or suitable existing order is unavailable, finish isolated verification and report exactly what remains unverified. Do not scrape credentials or relabel a fixture-backed test as a working live connection.
