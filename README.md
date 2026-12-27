# FulfilDesk

FulfilDesk is an operational fulfillment workbench for one warehouse supervisor on a trusted workstation. It turns a NexaCart order backlog and an Emplyo employee directory into dated assignments, pick lists, local packing records, and a dispatch handoff.

- **Plan a shift.** Import and review the full roster, declare availability, and assign eligible orders individually or in batches.
- **Run the floor.** Search by order ID, SKU, or product. Filter by source status, local progress, owner, or blockers. Resolve issues from the board and print pick lists by date or employee.
- **Record the handoff.** Confirm full quantities, complete local packing, and export qualifying orders. Review recorded ownership and past activity in searchable history.

NexaCart remains the system of record for order status, payment, inventory, and shipping. FulfilDesk only reads order data over loopback with a locally entered ADMIN token. Work and history persist in private SQLite. The app runs on .NET 10 Razor Pages, EF Core 10, and plain CSS and JavaScript.

## Portfolio demo

Explore a read-only board, order details, pick lists, and dispatch history with fictional staff and orders. [Open the live demo](https://fulfildesk-demo.vercel.app). [Run the portfolio demo locally](docs/PORTFOLIO_DEMO.md#local-verification-and-preview) · [Verification results](docs/DEMO_VERIFICATION.md)

## Set up the workstation

From the repository root on GNU/Linux, use the SDK pinned in [global.json](global.json):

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

The `check` command prints `FulfilDesk operational check: OK` and lists the bound source, applied migrations, and workspace counts. Open [127.0.0.1:5090](http://127.0.0.1:5090) — the Daily board should load with your roster, availability, and backlog. Full setup, source binding, and recovery detail: [Operational guide](docs/PRODUCT.md#setup).

The template uses NexaCart at `http://127.0.0.1:8080` and private storage in `src/FulfilDesk.Web/App_Data/`. Set the source URL before the first migration. Use the same configuration for upgrades and backups.

1. In Emplyo, export **Reports → Employee directory** with both filters empty. Upload the CSV in **Team roster**, review the changes, and confirm the full directory.
2. Set availability for the work date. On **Connection**, enter the ADMIN token obtained in NexaCart’s supported client. Return to **Daily board** and refresh to load the backlog.
3. Assign orders, confirm full-quantity picking, and complete local packing. Review **Handoff & history** before downloading the work date’s CSV.

Full daily workflow, diagnostics, backup, and troubleshooting: [Operational guide](docs/PRODUCT.md#daily-workflow).

## Operational workspace

The Daily board puts unassigned orders and pick progress beside blocked work and team availability. On smaller screens, use the shortcuts to jump to blocked work or the team.

![Operational daily board with blocked order triage, assignment and work queues, and team availability](docs/images/operational-board.png)

Both screenshots use isolated SQLite, a fictional roster, and a loopback HTTP test fixture. [View an in-progress pick list with quantity confirmation and ownership controls](docs/images/operational-picking.png)

## Engineering and verification

The suite exercises real SQLite, source ownership at migration, transactional workflow, GET-only networking, safe imports and exports, and actual forms with antiforgery. Captured responses from real local NexaCart and Emplyo development instances protect the sibling contracts, and the full three-service workflow has been verified live. See the latest full-suite counts, live evidence, browser and print results, and remaining verification limits. [Verification results](docs/VERIFICATION_RESULTS.md)

- [Product guide](docs/PRODUCT.md) for setup, daily workflow, diagnostics, and backup
- [Contributor guide](CONTRIBUTING.md) for build, test, verify, run, style, and commits
- [Integration guide](docs/INTEGRATION_GUIDE.md) for running the real NexaCart, Emplyo, and FulfilDesk stack locally
- [Integration contracts](docs/INTEGRATIONS.md) for order reads, directory import, print, and CSV handoff
- [Architecture](docs/ARCHITECTURE.md) for persistence, concurrency, and local security
- [Architecture decisions](docs/ARCHITECTURE_DECISIONS.md) for contract fixtures, CI scope, and stack verification choices
- [Testing](docs/TESTING.md) for test layers, contract fixtures, CI, and the read-only stack smoke check
- [Verification commands and acceptance checks](docs/VERIFICATION.md)
