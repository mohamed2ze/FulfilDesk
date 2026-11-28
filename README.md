# FulfilDesk

FulfilDesk is a local fulfillment dashboard for a single supervisor. It brings a NexaCart order backlog and an Emplyo roster export into one place to plan staff availability, assign orders, track picking and packing, and prepare a dispatch handoff.

## Dashboard

The screenshots show the read-only portfolio demo with fictional staff and orders.

![Daily board with order totals, team availability, and individual workloads](docs/images/daily-board.png)

![Assigned work with picking progress, local packing states, and blocked orders](docs/images/assigned-work.png)

## Run the demo

Run the following from the repository root with the pinned [.NET 10 SDK](global.json).

```bash
dotnet restore FulfilDesk.slnx --locked-mode
FulfilDesk__Mode=PortfolioDemo ASPNETCORE_URLS=http://127.0.0.1:5091 \
  dotnet run --project src/FulfilDesk.Web --no-restore --no-launch-profile
```

Open [127.0.0.1:5091](http://127.0.0.1:5091). A fresh demo includes the daily board, printable pick lists, history, and a sample CSV. Use a clean shell without operational settings. [Demo and hosting guide](docs/PORTFOLIO_DEMO.md)

## Operational use

Run FulfilDesk on a trusted workstation. Import the full Emplyo employee directory, declare availability for a work date, and connect to NexaCart through the local token form. NexaCart requests are GET-only. Assignments, packing progress, and history are stored locally in SQLite. The handoff CSV represents a snapshot of local packing records. [Setup and workflow](docs/PRODUCT.md)

## Reference

- [Integration contracts](docs/INTEGRATIONS.md) for roster files, source reads, and handoff exports
- [Architecture](docs/ARCHITECTURE.md) for storage, concurrency, and security
- [Verification](docs/VERIFICATION.md) for test commands and acceptance checks. The [latest results](docs/VERIFICATION_RESULTS.md) cover 154 passing tests using isolated SQLite and fictional source responses. The authenticated workflow with real source data remains unverified.
