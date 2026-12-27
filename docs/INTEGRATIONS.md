# Integration contracts

These contracts were rechecked against NexaCart and Emplyo source on November 28, 2026, and exercised live against local NexaCart `3c49a8f` and Emplyo `0bcdc32` instances on December 27, 2026. Real captured responses from those development instances are pinned as test fixtures in [tests/FulfilDesk.Tests/Fixtures](../tests/FulfilDesk.Tests/Fixtures) and replayed by [LiveContractFixtureTests.cs](../tests/FulfilDesk.Tests/LiveContractFixtureTests.cs). [Verification results](VERIFICATION_RESULTS.md#december-27-2026--live-nexacart--emplyo--fulfildesk-integration) · [Reproduction guide](INTEGRATION_GUIDE.md)

## Emplyo directory

An HR Manager or Administrator exports the full UTF-8 directory from **Reports → Employee directory** (`GET /Reports/ExportEmployees`). Leave the `departmentId` and `status` filters unset. Confirmation requires the operator to acknowledge a full export because the CSV does not carry filter metadata.

```csv
EmployeeNumber,Name,WorkEmail,Department,Position,Manager,Type,Status,HireDate,Location
```

- All ten case-sensitive headers are required exactly once, in any order. The parser accepts a UTF-8 BOM, CRLF, quoted commas, doubled quotes, and quoted line breaks. `HireDate` uses `yyyy-MM-dd`. Status is one of `Pending`, `Active`, `OnLeave`, `Suspended`, or `Terminated`.
- Imports reject malformed or empty files, wrong row widths, missing required fields, duplicate or case-ambiguous employee numbers, and files over 5 MiB or 10,000 rows. Employee number is limited to 128 characters. Name, department, and position are limited to 256 each. Each CSV field is limited to 16,384 characters.
- Trim outer whitespace from employee number keys and preserve exported spelling for display. Keep literal and CSV-protective apostrophes. Employee number is the identity boundary. A renamed number becomes a new identity, and number reuse may be undetectable.
- The import stores employee number, name, department, position, status, current membership, and import time. Other fields and the raw upload are discarded. The preview is session-bound, expires after ten minutes, and commits atomically against its original database revision.
- Missing or ineligible employees keep historical records. Their current and future availability is cleared, and new or reactivated staff start unavailable. Emplyo attendance aggregates and leave balances do not provide dated fulfillment availability.

The report queries the full matching directory in one operation. Department, position, and manager can be empty. See `Emplyo/src/Emplyo.Web/Controllers/ReportsController.cs`, `Emplyo/src/Emplyo.Web/Services/Csv.cs`, and `Emplyo/src/Emplyo.Application/Reporting/ReportService.cs`. [FulfilDesk roster service](../src/FulfilDesk.Web/Services/RosterService.cs)

Live check (December 27, 2026): the real unfiltered export from an HR Manager session was accepted and committed (20 fictional employees, 17 Active, BOM + CRLF, exact 10-column header). The captured CSV is the fixture `emplyo-employee-directory.csv`.

## NexaCart order reads

FulfilDesk accepts a locally entered ADMIN access token. The adapter sends that bearer token only on the following loopback requests. [Local credential rules](ARCHITECTURE.md#local-security-boundary)

```text
GET /api/v1/admin/orders?status=CONFIRMED&page=0&size=100
GET /api/v1/admin/orders?status=PROCESSING&page=0&size=100
GET /api/v1/admin/orders/{orderId}
```

Lists are zero-based and contain `content`, `page`, `size`, `totalElements`, `totalPages`, `first`, and `last`. Refresh traverses both eligible statuses and rechecks tracked nonterminal orders, including work already packed locally. A shipped order can be checked again through delivery. It deduplicates order UUIDs across statuses and pages, validates pagination, and rejects repeated ID sets within one status. NexaCart sorts by descending creation time without a secondary order-ID sort. Offset pagination can miss orders when data changes during a refresh or timestamps tie.

Order details provide a matching UUID, status, UTC-normalized creation and update timestamps, and a nonempty `items` array. Each line uses `sku`, `productName`, and a positive 32-bit `quantity`. `productId` can be null and line order can change. Match lines by order UUID and exact SKU. SKU, name, or quantity drift blocks work and handoff while preserving existing checks. Workload totals use checked 64-bit sums. Customer details, financial fields, and raw response bodies are discarded.

`CONFIRMED` and `PROCESSING` permit local work. `PENDING`, `CANCELLED`, `SHIPPED`, and `DELIVERED` block it. Unknown status fails validation. NexaCart can confirm unpaid orders. Each order-work mutation rechecks details before committing local progress. Batch assignment reads the detail of each selected order, up to 50 selections within a 120-second source-read window. Rechecking one order from triage updates its source observation without altering local progress.

| Limit | Value |
| --- | --- |
| Refresh | 100 rows/page, 100 pages/status, 5,000 distinct orders, 120 seconds for source reads |
| Request | 2 MiB/response and 10 seconds/request |
| Detail | 1–1,000 unique SKUs, 256 characters/SKU, 512 characters/product name |

401/403 clear the current credential, and 429 applies a bounded 1–120 second cooldown to that credential. Late responses cannot clear or throttle a replacement token. Detail 404s retain blocked records. Timeouts, invalid data, redirects, limits, and other failed reads preserve the previous complete snapshot and record the failure separately. Newly observed blockers for known orders can still persist. Retries are manual.

The relevant NexaCart source is under `src/main/java/com/nexacart/`, in `order/controller/AdminOrderController.java`, `order/dto/`, `order/service/OrderStateMachine.java`, and `common/response/PageResponse.java`. [FulfilDesk adapter](../src/FulfilDesk.Web/Integrations/NexaCartClient.cs)

Live check (December 27, 2026): real paginated `CONFIRMED`/`PROCESSING` list envelopes and order details were read with an ADMIN token for four orders created through the public API. Refresh, assignment, picking, packing, restart, rejected-token, and `SHIPPED`/`CANCELLED` handling matched this contract. The captured page and detail responses are fixtures under `tests/FulfilDesk.Tests/Fixtures/`.

## Handoff CSV and print

The CSV contains one row per qualifying packed order for the chosen work date. It uses a UTF-8 BOM, invariant formatting, UTC timestamps, and spreadsheet formula protection for string cells.

```csv
WorkDate,OrderId,EmployeeNumber,EmployeeName,LocalStatus,SourceStatus,SourceCheckedAtUtc,LineCount,UnitCount,PackedAtUtc,ExportedAtUtc
```

Unavailable, conflicting, or ineligible source orders are excluded. The export is a packing snapshot and requires acknowledging staleness. Single-order and shift pick lists include the order reference, recorded owner, date, source-check time, and item quantities. Shift lists cover Assigned and Picking records for the chosen date, optionally limited to one employee. Source and owner blockers appear as explicit holds. Customer contacts, addresses, payments, and credentials stay out of both outputs. [Export service](../src/FulfilDesk.Web/Services/ExportService.cs)

Live check (December 27, 2026): two real downloads from the History page (3 rows before source changes; 2 rows after `SHIPPED`/`CANCELLED`) satisfied this contract, including UTF-8 BOM, CRLF, quoted 11-column headers, exclusion reasons, and UTC timestamps.
