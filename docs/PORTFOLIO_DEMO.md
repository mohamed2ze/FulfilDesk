# Standalone portfolio demo

**Status: prepared, not deployed. No public URL has been verified.** See [demo verification](DEMO_VERIFICATION.md) for executed checks and outstanding account/hosting work.

The demo runs the .NET 10 Razor Pages application with anonymous, read-only access to fictional people, orders and history. Neither NexaCart nor Emplyo needs to run.

## Separation from operational mode

| Operational (default) | `PortfolioDemo` |
| --- | --- |
| Trusted workstation, one supervisor, loopback only | Public fictional browsing through Render HTTPS |
| Existing private database; explicit `migrate` | New database in `.portfolio-demo/<random-id>/` on every start |
| Operator-entered token and CSV, local source GETs | No token entry, uploads or source calls; operational configuration rejected |
| Persistent workflow and audited exports | Read-only SQLite connections and EF/service write guards; non-mutating sample CSV |
| Bounded local sessions and antiforgery | No visitor session/cookie allocation; only GET/HEAD accepted |
| UTC-today default work date | Fixed **2026-11-13** sample date, plus previous-day history |

Demo bootstrap exclusively creates a new empty file with `FileMode.CreateNew`, migrates it and authors the fictional snapshot. It never resolves an operational `DataDirectory`. Runtime connections use SQLite `Mode=ReadOnly`; services reject mutations and source reads before acting. No existing database is reset or deleted. Local preview runs leave their isolated sample directories ignored; do not remove operational storage.

The demo image/config explicitly selects demo mode; unknown modes fail startup. Operational mode on Render fails startup. Source/operational data settings in demo mode fail startup rather than silently taking effect. The operational `migrate` command is disabled in demo mode.

### Public ingress

Only demo mode permits the container's `0.0.0.0:PORT` listener. Render terminates HTTPS, redirects HTTP to HTTPS, and forwards privately over HTTP. The application checks the exact `RENDER_EXTERNAL_URL` hostname; wildcard public hosts are not allowed. It does **not** trust `X-Forwarded-Host`/`X-Forwarded-Proto`, change origins based on request headers, or enable blanket forwarded-header trust.

All application links are relative. There are no demo credential cookies or unsafe form submissions needing a reconstructed request scheme. Non-GET/HEAD requests are rejected before routing/form parsing; browsing requests with bodies are rejected too. CSP, no-store, frame denial, nosniff and safe errors remain. Operational Host/scheme/origin/CSRF safeguards remain unchanged. This is not a public operational or multi-user product.

The payload protection provider remains ephemeral in both modes. ASP.NET Core also warms a separate, unused key ring on startup; that repository is explicitly in memory, so it cannot touch the user's default on-disk key directory.

The framework can still log an XML-encryption warning for this unused in-memory ring. No key file is persisted; do not enable disk key storage to silence it.

## Local verification and preview

Do **not** source the operational `.env` for these commands. No database migration command, real export or token is needed.

```bash
dotnet restore FulfilDesk.slnx --locked-mode
dotnet build FulfilDesk.slnx -c Release --no-restore
dotnet test FulfilDesk.slnx -c Release --no-build
dotnet publish src/FulfilDesk.Web/FulfilDesk.Web.csproj -c Release --no-restore -o artifacts/publish-demo /p:UseAppHost=false
```

From a fresh terminal without operational `FulfilDesk__*` settings:

```bash
ASPNETCORE_ENVIRONMENT=Production FulfilDesk__Mode=PortfolioDemo ASPNETCORE_URLS=http://127.0.0.1:5091 dotnet artifacts/publish-demo/FulfilDesk.Web.dll --contentRoot "$PWD/artifacts/publish-demo"
```

Open **http://127.0.0.1:5091**. Stop only this preview with Ctrl+C. Keep the operational listener/storage untouched. Other dates are intentionally empty except for global backlog/history and the two sample dates.

Optional reproducible HTTP smoke check (Python 3 standard library; no packages):

```bash
python3 scripts/verify-demo.py --allow-local http://127.0.0.1:5091
```

### Container preview

`Dockerfile` pins official Microsoft SDK **10.0.404** and ASP.NET runtime **10.0.15**, including registry digests. The container SDK is independent of `global.json`'s installed workstation SDK. No global upgrade is required.

```bash
docker build --pull -t fulfildesk-portfolio-demo:verified .
docker run --rm --name fulfildesk-portfolio-preview -p 127.0.0.1:5092:10000 -e ASPNETCORE_URLS=http://0.0.0.0:10000 -e FulfilDesk__DemoPublicUrl=http://127.0.0.1:5092 fulfildesk-portfolio-demo:verified
```

In a second terminal:

```bash
python3 scripts/verify-demo.py --allow-local http://127.0.0.1:5092
```

No host directory is mounted. The image runs as the unprivileged `app` user. `.dockerignore` allowlists build inputs and excludes runtime databases, exports, secrets and artifacts; project publish exclusions independently exclude private data. Never add operational files, secrets or persistent disks to this deployment.

Verification used this container with `--cpus 0.1 --memory 512m`; it passed all 50 HTTP smoke checks. This is a local resource-limit check, not a Render availability/performance guarantee. Runtime sample directories appear only after startup: never upload a previously run publish folder as a deployment archive.

## Deploy on Render for $0

Render policies below were checked on **2026-11-13**. Recheck before signup or redeployment; provider policies can change.

1. Use the reviewed FulfilDesk GitHub repository, which includes the source, tests, lock files, `Dockerfile`, `.dockerignore` and `render.yaml`. Keep `.env`, databases and sidecars, `App_Data`, `.portfolio-demo`, CSV exports, logs, `bin`, `obj` and `artifacts` out of the deployment.
2. Sign up/sign in to Render yourself. Select the **Hobby ($0/month) workspace** and **do not add a payment method**. If card verification or a paid plan is required, stop: it is outside this zero-budget deployment.
3. Choose **New → Web Service** and connect only the FulfilDesk repository (a public repository URL also works). Select the intended branch.
4. Choose **Docker**, Dockerfile `./Dockerfile`, context `.`, and **Free** compute—not a paid instance. Leave the Docker command unset. Configure `/healthz` as the HTTP health-check path and disable automatic deploys. Alternatively import `render.yaml` as a Blueprint, reviewing that its only resource is one `plan: free` web service.
5. Set only `ASPNETCORE_ENVIRONMENT=Production` and `FulfilDesk__Mode=PortfolioDemo`. Render supplies `RENDER=true`, `PORT` (normally 10000) and `RENDER_EXTERNAL_URL`. Do not set operational source/storage settings, credentials, Kestrel overrides, `ASPNETCORE_HTTP_PORTS` or automatic forwarded-header trust. No external database, disk, integration secret, custom domain or other service is required.
6. Deploy the reviewed commit. Confirm the Render deploy is **Live** and `/healthz` succeeds. Open the actual assigned HTTPS `onrender.com` URL without a signed-in session.
7. Run the following against that **actual** URL, then manually browse the board, roster, orders, history, previous sample date, sample CSV and print view:

   ```bash
   python3 scripts/verify-demo.py https://YOUR-ACTUAL-SERVICE.onrender.com
   ```

   The placeholder is **not a live URL**. Do not enter source credentials or upload real information. Check browser console/network errors and print preview; keep the fictional notice visible in print.
8. Only after external verification, record the real URL, commit, deploy identifier/date, smoke results and observed cold-start behavior in `docs/DEMO_VERIFICATION.md`, this status and README. Then place the verified link on GitHub/CV.

Account sign-in/authorization is performed locally by the owner; never paste credentials, API tokens or payment information into chat.

## Free-tier limits and billing risks

| Item | Current policy |
| --- | --- |
| Workspace + service | Hobby $0/month + Free web compute $0; recurring free allocation, not a trial |
| Compute | 0.1 CPU / 512 MB RAM, one service instance; not production hosting |
| Instance hours | 750 per workspace/calendar month; exhaustion suspends free web services until next month |
| Bandwidth | Hobby includes 5 GB/month shared across workspace services |
| Builds | Hobby includes 500 standard pipeline minutes/month; automatic deploys are off in the supplied Blueprint |
| Idle/cold start | Sleeps after 15 minutes without inbound traffic; first visitor may wait about one minute |
| Storage | Ephemeral; changes lost on restart, redeploy **and sleep**; free services cannot attach persistent disks |
| Payment method | Without one, bandwidth exhaustion suspends services and pipeline exhaustion stops builds. **With one, overages can be billed automatically**, even for free instances. Pipeline spend limits are not a universal billing cap. |
| Availability | Provider may restart/suspend free services; no production SLA. Do not use keep-alive traffic to evade sleep. |

Source references: [free services](https://render.com/docs/free), [pricing](https://render.com/pricing), [compute specs](https://render.com/docs/compute-plans#web-service-plans), [pipeline limits](https://render.com/docs/build-pipeline), [billing FAQ](https://render.com/docs/faq#all-of-my-services-run-on-free-instances-can-i-still-be-billed), [account/deploy steps](https://render.com/docs/your-first-deploy), [Docker](https://render.com/docs/docker), [HTTPS/proxy/ports](https://render.com/docs/web-services), [environment variables](https://render.com/docs/environment-variables), [health checks](https://render.com/docs/health-checks), [Blueprint fields](https://render.com/docs/blueprint-spec), [Microsoft container support](https://learn.microsoft.com/en-us/aspnet/core/host-and-deploy/docker/building-net-docker-images?view=aspnetcore-10.0), [.NET support policy](https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core).

## Redeployment, reset and rollback

- **Redeploy:** run tests/audit locally, review deployment contents, push a reviewed commit, then use Render **Manual Deploy → Deploy latest commit**. Auto-deploys are deliberately disabled to conserve build minutes. Re-run external smoke/browser checks. Record the deployed commit and observed URL.
- **Reset:** every application start creates the same fictional snapshot in a new database. No reset endpoint exists. A restart/redeploy/sleep loses local state; there is no persistence promise or operational backup requirement for this demo.
- **Rollback:** Render's Free plan supports rollback to the two most recent previous deploys. Select a previously verified **demo-mode** deploy and use **Rollback**. Samples regenerate. If unavailable, deploy a known-good Git commit through **Deploy a specific commit**. Do not roll back to the pre-demo operational application or change the mode to Operational.
- **Emergency exposure:** suspend **only this demo service** in Render. Do not change original services, upload operational data or weaken mode/Host checks to fix a deployment.
- **Maintenance:** recheck free-tier terms and workspace usage; keep payment methods absent. Review .NET security patches monthly, update image versions **and digests** from Microsoft's registry, rebuild and retest. Digest pinning does not automatically receive security patches.
- **Removal:** suspend the demo or remove it through your own Render dashboard after confirming the target. Deleting cloud resources/repositories is not part of the implementation.
