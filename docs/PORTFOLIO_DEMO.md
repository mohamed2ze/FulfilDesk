# Portfolio demo

The same Razor Pages application opens with fictional staff, orders, and history for November 13, 2026 and the previous day. Each start creates a new SQLite snapshot in `.portfolio-demo/` for local previews or in a private temporary directory on Vercel. The running app uses read-only SQLite connections and permits bodyless GET and HEAD requests. Source calls, operational settings, tokens, uploads, visitor sessions, and mutations are disabled. Public hosting is reserved for this mode.

## Local verification and preview

To run or verify the optional preview, publish it from a shell without operational settings. The primary [workstation setup](../README.md#set-up-the-workstation) uses operational mode.

```bash
dotnet restore FulfilDesk.slnx --locked-mode
dotnet publish src/FulfilDesk.Web/FulfilDesk.Web.csproj -c Release --no-restore \
  -o artifacts/publish-demo /p:UseAppHost=false
ASPNETCORE_ENVIRONMENT=Production FulfilDesk__Mode=PortfolioDemo ASPNETCORE_URLS=http://127.0.0.1:5091 \
  dotnet artifacts/publish-demo/FulfilDesk.Web.dll --contentRoot "$PWD/artifacts/publish-demo"
```

In a second terminal, run `python3 scripts/verify-demo.py --allow-local http://127.0.0.1:5091`. Browse the board, order details, print views, handoff CSV, and history. Use Ctrl+C to stop the preview.

### Container preview

```bash
docker build --pull -t fulfildesk-portfolio-demo:verified .
docker run --rm --name fulfildesk-portfolio-preview -p 127.0.0.1:5092:10000 \
  -e ASPNETCORE_URLS=http://0.0.0.0:10000 \
  -e FulfilDesk__DemoPublicUrl=http://127.0.0.1:5092 fulfildesk-portfolio-demo:verified
```

In a second terminal, run `python3 scripts/verify-demo.py --allow-local http://127.0.0.1:5092`. The [Dockerfile](../Dockerfile) pins the SDK and runtime by digest and runs as the unprivileged `app` user. The [build context allowlist](../.dockerignore) excludes local runtime data, exports, secrets, and artifacts.

## Vercel hosting

The fictional, read-only demo runs in the `fulfildesk-demo` project on Vercel Hobby. [Open the live demo](https://fulfildesk-demo.vercel.app) · [Deployment evidence](DEMO_VERIFICATION.md#hosted-verification)

To recreate the deployment, use a personal Vercel Hobby workspace and one project connected to the existing repository. Vercel builds the root Dockerfile and runs it as a container Function. [Vercel Container Runtime](https://vercel.com/docs/functions/runtimes/container) · [Hobby plan](https://vercel.com/docs/plans/hobby)

| Setting | Value |
| --- | --- |
| Source | `mohamed2ze/FulfilDesk`, branch `main` |
| Project | `fulfildesk-demo`, Hobby, Container preset |
| Build | Repository root as Docker context, `./Dockerfile`, Dockerfile entry point |
| Automatic Git deploys | Disabled by `git.deploymentEnabled` in [vercel.json](../vercel.json) |
| ASP.NET Core environment | `ASPNETCORE_ENVIRONMENT=Production` |
| Application mode | `FulfilDesk__Mode=PortfolioDemo` |
| HTTP port | `PORT=10000` in the Production project environment |
| System environment variables | Automatically exposed. The container uses `VERCEL`, `VERCEL_ENV`, `VERCEL_URL`, and `VERCEL_PROJECT_PRODUCTION_URL`. |
| Deployment protection | Standard Protection keeps the assigned production domain available to anonymous visitors |
| HTTP readiness check | `/healthz` |
| Storage | Private temporary SQLite created from the fictional seed on startup |

1. Run the [Release checks](VERIFICATION.md) and local preview. Confirm that `origin/main` points to the reviewed application commit and that the [Docker context allowlist](../.dockerignore) includes only the build inputs.
2. In the owner's Hobby workspace, import the FulfilDesk repository and apply the settings above. Scope any GitHub connection to FulfilDesk. Keep operational data, credentials, integration settings, preview services, persistent storage, and custom domains out of the project. Stop if setup requires payment, a paid plan, or a repository visibility change. [Vercel Git deployments](https://vercel.com/docs/git)
3. Vercel terminates TLS and forwards requests to Kestrel on `0.0.0.0:10000`. FulfilDesk serves the demo on the hostname reported by `VERCEL_PROJECT_PRODUCTION_URL`. Bodyless GET and HEAD requests to the generated production deployment hostname redirect to the public board. Other hostnames are rejected. Keep Standard Protection for generated deployment and preview URLs. [Vercel system variables](https://vercel.com/docs/environment-variables/system-environment-variables) · [Deployment Protection](https://vercel.com/docs/deployment-protection#standard-protection)

### Redeploy and roll back

In the project's **Deployments** page, open **Deployments actions → Create Deployment** and enter the full SHA of the locally verified `main` commit. Confirm that Vercel resolves the SHA to `main`, select **Deploy to Production**, and wait for **Ready**. Verify the SHA, deployment ID, and assigned public domain. Then run anonymous verification. [Manual Git deployments](https://vercel.com/docs/git#creating-a-deployment-from-a-git-reference) · [Promoting a deployment](https://vercel.com/docs/deployments/promoting-a-deployment)

To restore the previous verified production deployment, choose **Instant Rollback** on the project overview and confirm the production domain and target deployment. Hobby can roll back to the immediately previous production deployment. For older versions, manually deploy the verified SHA. Run the anonymous checks again after recovery. [Vercel Instant Rollback](https://vercel.com/docs/instant-rollback)

### Verify the public demo

Open the assigned production HTTPS origin in a fresh browser session. Confirm that `/healthz` returns `FulfilDesk fictional read-only demo`. Run the smoke script from the reviewed checkout, using the project's verified public domain.

```bash
python3 scripts/verify-demo.py 'https://fulfildesk-demo.vercel.app'
```

Browse the Daily board, an order's read-only details, and Handoff & history. Download the labelled fictional CSV and check its two qualifying rows. Inspect the order and shift pick lists in browser print preview and check the browser console for errors. Track print preview and physical print separately.

To measure a cold start, leave the production domain idle for more than five minutes and time the first anonymous request that returns the expected application response. Follow immediately with a warm request and record both timings, the idle interval, and any intermediary response. Record the URL, deployment ID, application SHA, smoke count, and browser results in [Demo verification](DEMO_VERIFICATION.md). A documentation-only commit can follow the deployed SHA. [Vercel scale-in behavior](https://vercel.com/docs/functions/runtimes/container#scale-in-behavior)
