# Operational guide

FulfilDesk is a trusted-workstation tool for one supervisor. It assumes the merchant uses NexaCart for orders and Emplyo for staff records. NexaCart owns payments, stock, and shipping. Emplyo owns staff administration, attendance, and leave.

## Setup

Use the SDK selected by [global.json](../global.json). The application uses SQLite and runs within this checkout. Run the following from the repository root on GNU/Linux.

```bash
dotnet restore FulfilDesk.slnx --locked-mode
cp --update=none .env.example .env
set -a
source ./.env
set +a
dotnet run --project src/FulfilDesk.Web --no-restore --no-launch-profile -- migrate
dotnet run --project src/FulfilDesk.Web --no-restore --no-launch-profile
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
3. **Open a work date.** The board defaults to today in UTC. Create or open its batch and mark staff available for that date. Eligibility requires a current `Active` roster record and explicitly declared availability. The board shows per-person order and unit counts.
4. **Assign, pick, and pack.** An order follows `Unassigned → Assigned → Picking → Packed`. Check each full line quantity before packing. A fresh detail read checks source status and item details before each supported order-work change. If unfinished work moves, choose an eligible destination owner and date and enter a reason. Checked lines carry over. Packed work is final.
5. **Print or hand off.** Print the order's pick list for its items, owner, work date, and last source check. For the selected date, review handoff exclusions and acknowledge the warning about stale or unverified data before downloading the CSV. Only local `Packed` orders with last-known `CONFIRMED` or `PROCESSING` status and no blocker qualify. History keeps a paged timeline and recorded owners across dates. [Output contract](INTEGRATIONS.md#handoff-csv-and-print)

Availability is manual because the directory records employment status. FulfilDesk stores local progress separately from NexaCart status. Even a fresh source read cannot verify shipping authorization or guarantee the order stays eligible after the read.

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
