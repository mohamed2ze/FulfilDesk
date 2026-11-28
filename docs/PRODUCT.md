# Operational guide

FulfilDesk is a trusted-workstation tool for one supervisor. It assumes the merchant uses NexaCart for orders and Emplyo for staff records. NexaCart owns payments, stock, and shipping. Emplyo owns staff administration, attendance, and leave.

## Setup

Use the SDK selected by [global.json](../global.json). The application uses SQLite and runs within this checkout. Run the following from the repository root on GNU/Linux.

```bash
dotnet restore FulfilDesk.slnx --locked-mode
dotnet build FulfilDesk.slnx -c Release --no-restore
cp --update=none .env.example .env
set -a
source ./.env
set +a
dotnet run --project src/FulfilDesk.Web -c Release --no-build --no-launch-profile -- migrate
dotnet run --project src/FulfilDesk.Web -c Release --no-build --no-launch-profile -- check
dotnet run --project src/FulfilDesk.Web -c Release --no-build --no-launch-profile
```

Open [127.0.0.1:5090](http://127.0.0.1:5090), or the exact URL you configured. ASP.NET Core requires the explicit shell-loading step for `.env`. Source only your trusted, credential-free local file.

| Setting | Default |
| --- | --- |
| `ASPNETCORE_ENVIRONMENT` | `Production` in the template |
| `ASPNETCORE_URLS` | `http://127.0.0.1:5090` |
| `FulfilDesk__NexaCartBaseUrl` | `http://127.0.0.1:8080` |
| `FulfilDesk__DataDirectory` | `App_Data` under `src/FulfilDesk.Web` |
| `FulfilDesk__Mode` | `Operational` when absent |

The explicit `migrate` command applies FulfilDesk migrations to its own database. Normal startup requires an up-to-date schema. Each database is tied to a canonical source URL. Use separately approved storage to switch source instances. The application cannot reliably detect a replaced source database behind the same URL. [Storage rules](ARCHITECTURE.md#storage-and-time)

## Daily workflow

1. **Import the roster.** As an Emplyo HR Manager or Administrator, open Reports → Employee directory and export the full directory without filters. Upload it in FulfilDesk, review missing and newly ineligible staff first, and page through the other changes. Confirm the preview and acknowledge that the export is unfiltered. Missing employees keep their history. [CSV contract](INTEGRATIONS.md#emplyo-directory)
2. **Connect and refresh.** Obtain an ADMIN access token through NexaCart's supported client. Enter it in FulfilDesk's local Connection form. A successful refresh confirms connectivity. Refreshes read eligible orders and recheck tracked orders while preserving existing assignments and line checks.
3. **Open a work date.** The board defaults to UTC today. Mark staff available for the date. An eligible owner must be current in the roster, Active, and explicitly available. The workload totals cover the whole work date even when order lists are filtered.
4. **Triage and assign.** Search by order UUID, SKU, or product name. Filter by source status, local progress, owner, or blockers. The triage summary surfaces source issues across dates and unavailable owners for the selected date. Open the affected order to recheck it and move unfinished work, or restore availability on the board. For batch assignment, select up to 50 eligible orders on one backlog page and choose an available owner. Every selected order is rechecked. Assignment is all-or-nothing.
5. **Pick and pack.** Work progresses from `Unassigned` to `Assigned`, `Picking`, and `Packed`. Confirm the full quantity per line. If every remaining quantity is already picked, acknowledge it and confirm all remaining lines together. A fresh detail GET validates each work change. Moving unfinished work requires a reason and preserves checks. Local packing is final.
6. **Print or hand off.** Print from an individual order or use **Shift pick lists** for assigned and picking orders on the selected date, with an optional employee filter. Resolve anything marked **HOLD** before picking. For dispatch, acknowledge the last-known snapshot warning before downloading the qualifying CSV. Search work records and browse the activity timeline by order, action, or UTC date range. CSV qualification covers the entire work date. [Output contract](INTEGRATIONS.md#handoff-csv-and-print)

NexaCart owns source order status and dispatch decisions. A local `Packed` record leaves payment, inventory, and shipping unchanged. Emplyo supplies employment status. The supervisor records fulfillment availability for each work date.

## Diagnose the workspace

The `check` command verifies the configured source binding and migration state, then reports aggregate workspace counts and the last complete refresh. It does not listen on the web port or contact NexaCart. Use **Connection** for browser-session token expiry, any cooldown, and recent refresh attempts. Historical attempts written before refresh metrics were introduced show blank metrics. A complete refresh is the evidence of source access.

The loopback `GET /healthz` endpoint checks that the running workspace responds. Startup requires current schema and matching source ownership. The endpoint exposes only the application status and requires no session.

## Backup and troubleshooting

Stop FulfilDesk and copy the private data directory, including any SQLite sidecars, to an approved secure location. The default database is `src/FulfilDesk.Web/App_Data/fulfildesk.db`. Backups contain employee names and work history. Preserve existing storage when diagnosing an issue.

| Symptom | Action |
| --- | --- |
| Missing or outdated schema | Stop FulfilDesk, load the same configuration, run `migrate`, and restart. |
| Port in use or rejected origin | Use an unused loopback port and open the exact configured scheme, host, and port. |
| Rejected CSV | Check that it is a full UTF-8 directory export with the documented headers. Read the row or schema errors in the preview. |
| Expired or stale preview | Upload again to preview against the current roster. |
| Expired token or 401/403 | Enter a valid ADMIN token locally and refresh. |
| Refused connection, timeout, or source error | Check the existing NexaCart instance and retry manually. |
| Blocked work | Inspect the source status, item conflict, and owner eligibility. Refresh or reassign eligible unfinished work as appropriate. |
| Stale or rejected form after a restart | Reload the page before trying again. |
