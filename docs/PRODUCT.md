# Product specification

Scope and workflow for the local MVP. See [VERIFICATION_RESULTS.md](VERIFICATION_RESULTS.md) for isolated test results and remaining live checks.

`PortfolioDemo` mode provides anonymous, fictional, read-only browsing without either source. Public hosting, generated sample snapshots and ephemeral storage are authorized only for this isolated mode; the operational workflow below is unchanged. See [PORTFOLIO_DEMO.md](PORTFOLIO_DEMO.md).

## Users and purpose

**Primary user:** one trusted operations supervisor on a local workstation, coordinating fulfillment for a small merchant.

**Assumption:** the merchant uses NexaCart for customer orders and Emplyo for staff records. No organization-specific facts beyond that assumption have been supplied.

NexaCart owns commerce rules; Emplyo owns employee administration, attendance and leave. FulfilDesk tracks manual availability, order ownership, picking and local packing for dispatch handoff.

Employee names on assignments do not create employee login accounts. This MVP is not an employee self-service portal and does not inherit Emplyo's authorization policies.

## Five essential features

### 1. Import the staff roster

- Accept the existing full, unfiltered Emplyo employee-directory CSV.
- Show a preview with additions, updates, employees missing from the new snapshot and employees that will become ineligible.
- Commit only after a supervisor confirms the preview and confirms the file is a full, unfiltered directory. The CSV itself cannot prove that it is unfiltered.
- Use the exported employee number as the identity boundary; never infer matches from names or email addresses.
- Only employees present in the current import with `Status=Active` can receive new work. `Pending`, `OnLeave`, `Suspended` and `Terminated` are ineligible.
- Preserve historical assignments when an employee disappears or becomes ineligible. Do not infer that a missing employee was terminated.
- Record import time, not a fabricated source-export time. Display that the roster is a manually imported snapshot.
- Reject invalid, duplicate or header-only files without replacing the existing roster. A genuine empty-roster replacement is outside the initial workflow.

### 2. Read the order backlog

- A connection page accepts a NexaCart admin token locally; no source-system password is collected.
- Fetch all pages of `CONFIRMED` and `PROCESSING` orders and their line-item details within documented safety limits.
- Refresh existing tracked orders as well as newly listed ones, so an order that becomes cancelled/shipped does not linger as eligible work.
- Deduplicate by source order UUID, preserve local assignments/checklists and display the last successful check.
- Show useful empty, disconnected, expired-token, unavailable-source and malformed-response states. Failed requests must not look like an empty successful backlog.

These statuses mean operationally eligible according to this MVP, not independently verified payment. NexaCart permits admins to confirm unpaid orders.

### 3. Plan a daily batch

- Select a work date and create/open that date's batch.
- Availability is false by default and set manually for that date. Imported `Active` status alone is not proof of presence, lack of approved leave or suitability for warehouse work.
- Assign an eligible order to an active, present-in-roster employee explicitly marked available for that date.
- Show each person's assigned order count, unit count and progress. These are workload counts, not productivity scores or staffing forecasts.
- Prevent an order from being allocated twice, including across different dates or browser tabs.
- Allow a supervisor to reassign or move unfinished work with a required reason, preserving checklist progress and recording the previous/new owner and batch. Explain that checked items carry over; do not secretly restart fulfillment.

### 4. Pick and pack

- Provide an order work page with SKU, product name and required quantity per line, plus a check for the whole line's required quantity.
- Provide a readable, printable per-order pick list containing the order reference, work date, employee and source-check timestamp. Include no customer address or payment data.
- Enforce the local workflow and eligibility rules below on the server.
- Allow `Packed` only after every line is checked and a fresh NexaCart detail read still shows an eligible status and unchanged item snapshot.
- Say **"Packed in FulfilDesk; NexaCart unchanged"** at the completion boundary.

### 5. Export dispatch handoff and retain history

- For a selected work date, export locally packed orders whose last known source status remains `CONFIRMED` or `PROCESSING`.
- Exclude known cancelled, shipped, delivered, unavailable or conflicting orders from the dispatch selection; keep them visible in history with the reason.
- Label the export as a snapshot of local packing records, not shipping authorization or a live carrier manifest.
- Include source-check and export timestamps, so offline/history exports do not pretend to be fresh.
- Preserve imports, assignments, reassignment reasons, picking/packing events and relevant source-status changes across restarts.

## State and eligibility

| Local state | Meaning | Allowed forward action |
| --- | --- | --- |
| Unassigned | Imported order without an owner/batch | Assign to an eligible employee and work date |
| Assigned | Owned work, not started | Start picking |
| Picking | Work in progress; line checks may be changed | Pack once all required lines are checked |
| Packed | Local packing complete | No repeat packing, automatic reset or further assignment |

Reassigning/moving `Assigned` or `Picking` work does not change its local state. The new owner must be eligible/available on the destination date; progress and history remain intact. A packed-order reopening workflow is excluded.

Source blocking is separate from this state machine. For example, `Picking` plus source `CANCELLED` remains a historical picking record with a blocking source state; it does not become `Packed` or disappear.

Before assignment, starting, checklist mutations and packing, re-read that order from NexaCart. A failed check must reject forward work; a confirmed terminal/ineligible source state must be saved/displayed without applying the requested local action. Reassignment requires the same source check. No new work advances offline.

If the assigned employee becomes missing, inactive or unavailable, stop forward work until the supervisor restores eligible availability or reassigns unfinished work. Preserve history rather than silently changing ownership.

These checks cannot create an atomic transaction with NexaCart. A source order can change immediately after a GET; disclose this unavoidable read-only integration limitation. The real order lifecycle remains NexaCart's responsibility.

## Minimum usable interface

The exact routes/layout are flexible, but the interface must cover:

| Area | Required outcome |
| --- | --- |
| Connection / setup | Source URL display, local token entry/disconnect, expiry/failure feedback and source-check time |
| Roster | Upload, row-level errors, preview/confirmation, current roster and import time |
| Daily board | Explicit date, availability controls, backlog, assignments and per-person order/unit counts |
| Order work | Source/local status shown separately, items, ownership, line checks, start/pack controls and print view |
| Handoff / history | Date filter, packed-order export, persistent activity and visibly blocked records |

Use labelled inputs, keyboard-accessible controls, clear validation summaries, responsive tables/cards, loading feedback and print CSS. Routine actions should not require hand-editing a database or using an API console.

Default the work-date selector to the current UTC date and label that default. The supervisor can choose another date. Do not assume Emplyo's configured organization time zone is known; it is not in the directory export. Persist work dates as dates and event times in UTC.

## Explicit exclusions

- Editing either source repository or source database.
- Source API writes, order checkout, payment handling, stock adjustment, shipping-status updates, carrier labels or real dispatch integration.
- Automatic availability based on attendance, leave balances or employee status; attendance/leave imports are not in the MVP.
- Employee CRUD, HR lifecycle tasks, payroll, labor-law rules, shifts, optimization or performance ratings.
- SSO, shared accounts with either source, employee login, multi-tenant or public-network **operational** deployment.
- Webhooks, background synchronization, push notifications, external storage, telemetry or paid services. Render Free hosting is permitted only for the fictional portfolio demo.
- Automatic demo data or silently mocked connections in **operational** mode. Fictional fixtures belong in tests; explicit portfolio mode may author only labelled, isolated, read-only sample snapshots.

## Definition of product success

A supervisor can import a genuine supported roster export, enter a locally obtained NexaCart admin token, fetch existing eligible orders, allocate and pack one order with enforced item checks, restart FulfilDesk without losing progress/history, and export a safe, clearly labelled dispatch handoff. All operations leave NexaCart and Emplyo unchanged. Detailed verification requirements live in [VERIFICATION.md](VERIFICATION.md).
