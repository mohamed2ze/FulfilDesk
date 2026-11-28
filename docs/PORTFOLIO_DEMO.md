# Portfolio demo

The same Razor Pages application opens with fictional staff, orders, and history for November 13, 2026 and the previous day. Each start creates a new SQLite snapshot in `.portfolio-demo/`. The running app uses read-only SQLite connections and permits bodyless GET and HEAD requests. Source calls, operational settings, tokens, uploads, visitor sessions, and mutations are disabled. Public hosting is reserved for this mode.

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

Run the smoke script against port 5092. The [Dockerfile](../Dockerfile) pins the SDK and runtime by digest and runs as the unprivileged `app` user. The [build context allowlist](../.dockerignore) excludes local runtime data, exports, secrets, and artifacts.

## Render hosting

The [Render Blueprint](../render.yaml) prepares one Free Docker web service with automatic deployment disabled. Local checks passed and a public deployment remains unverified. [Demo verification](DEMO_VERIFICATION.md)

1. In your own Render Hobby workspace, connect the reviewed FulfilDesk repository and import the Blueprint. For manual setup, select Docker, Free compute, root build context, `./Dockerfile`, and `/healthz` for the health check. Leave automatic deploys off. Stop if a paid plan or payment method is required.
2. Set `ASPNETCORE_ENVIRONMENT=Production` and `FulfilDesk__Mode=PortfolioDemo`. Render supplies `RENDER`, `PORT`, and `RENDER_EXTERNAL_URL`. Use the repository build inputs. Keep operational files, credentials, additional services, and persistent disks out of the deploy.
3. After a manual deploy, open the assigned HTTPS URL anonymously and run `python3 scripts/verify-demo.py https://YOUR-ACTUAL-SERVICE.onrender.com` with the assigned hostname. Check the browser console and inspect print preview. Record the verified URL, deploy ID, commit, and cold start in the demo results.

Render terminates HTTPS. FulfilDesk checks the configured public hostname and ignores forwarded-host and forwarded-scheme headers. Deployment, restart, and container replacement regenerate the sample database. Roll back using a previously verified demo deployment or known-good demo commit. Recheck free-tier quotas, sleep, and billing terms before account setup or redeployment. [Render Free services](https://render.com/docs/free) · [Render billing FAQ](https://render.com/docs/faq#all-of-my-services-run-on-free-instances-can-i-still-be-billed)
