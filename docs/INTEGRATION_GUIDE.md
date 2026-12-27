# Integration guide: local NexaCart, Emplyo, and FulfilDesk

This guide reproduces the verified three-service workflow on one Linux workstation using the existing sibling checkouts under the same `Projects` directory:

- **NexaCart** (`3c49a8f`) in its existing Docker Compose development stack: Spring Boot API and PostgreSQL.
- **Emplyo** (`0bcdc32`) built and run from source against an isolated SQL Server 2022 container.
- **FulfilDesk** built and run from source against its own fresh SQLite data directory.

Everything here is loopback-only and uses fictional development seed data plus per-run local credentials kept outside the repositories. No sibling repository is modified. [Observed results](VERIFICATION_RESULTS.md#december-27-2026) · [Contracts](INTEGRATIONS.md) · [Testing layers](TESTING.md)

## Prerequisites

- .NET SDK matching [global.json](../global.json) (10.0.x), Docker Engine/Compose, Python 3 (standard library only), `curl`, `jq`, and a browser.
- The sibling checkouts at `../NexaCart` and `../Emplyo` relative to this repository.
- Loopback ports `8080` (NexaCart), `5432` (NexaCart PostgreSQL), `14330` (SQL Server), `5076` (Emplyo), and `5090` (FulfilDesk) free. Check `docker ps --format '{{.Names}}\t{{.Status}}\t{{.Ports}}'`. In the original run, pre-existing `emplyo-web` and `mssql` containers occupied some of these ports; they were stopped (not removed, and their volumes were left untouched) for the duration of verification. Do not delete or reuse existing project data.

## 1. Generate local-only credentials outside the repositories

Keep the generated values in a private temporary directory. Never commit them, reuse production passwords, or print them into logs.

```bash
umask 077
STACK=/tmp/opencode/fulfildesk-stack
mkdir -p "$STACK"
{
  echo "export STACK=$STACK"
  echo "export MSSQL_SA_PASSWORD='Local-$(openssl rand -hex 12)-Aa1!'"
  echo "export NEXACART_ADMIN_PASSWORD='Local-$(openssl rand -hex 12)-Aa1!'"
  echo "export NEXACART_SEED_CUSTOMER_PASSWORD='Local-$(openssl rand -hex 12)-Aa1!'"
  echo "export NEXACART_JWT_SECRET='$(openssl rand -base64 48 | tr -d '\n')'"
  echo "export EMPLYO_DEV_PASSWORD='Local-$(openssl rand -hex 12)-Aa1!'"
} > "$STACK/env.sh"
chmod 600 "$STACK/env.sh"
source "$STACK/env.sh"
```

## 2. Start NexaCart with its Compose development stack

Write a private Compose environment file with the generated values. `POSTGRES_PASSWORD` is the local Compose development default so the stack matches `NexaCart/.env.example` semantics.

```bash
cat > "$STACK/nexacart.env" <<EOF
POSTGRES_DB=nexacart
POSTGRES_USER=nexacart
POSTGRES_PASSWORD=nexacart_dev_password
DB_PORT=5432
APP_PORT=8080
NEXACART_JWT_SECRET=$NEXACART_JWT_SECRET
NEXACART_ADMIN_EMAIL=admin@nexacart.local
NEXACART_ADMIN_PASSWORD=$NEXACART_ADMIN_PASSWORD
NEXACART_SEED_CUSTOMER_PASSWORD=$NEXACART_SEED_CUSTOMER_PASSWORD
NEXACART_SEED_ENABLED=true
NEXACART_PAYMENT_SIMULATOR_ENABLED=true
NEXACART_RATE_LIMIT_ENABLED=true
EOF
chmod 600 "$STACK/nexacart.env"

cd ../NexaCart
docker compose --env-file "$STACK/nexacart.env" -p fulfildesk-e2e -f compose.yaml build
docker compose --env-file "$STACK/nexacart.env" -p fulfildesk-e2e -f compose.yaml up -d
curl -fsS http://127.0.0.1:8080/actuator/health
```

Expected: `{"groups":["liveness","readiness"],"status":"UP"}`. The `dev` profile seeds `admin@nexacart.local` with `NEXACART_ADMIN_PASSWORD` and `customer1@nexacart.local` with `NEXACART_SEED_CUSTOMER_PASSWORD`.

## 3. Start an isolated SQL Server and Emplyo

Run a dedicated SQL Server container on host port `14330` with its own volume. In this environment the Docker VM had about 3.5 GiB, so the container memory limit was set to 1400 MB.

```bash
docker run -d --name fulfildesk-mssql \
  -e ACCEPT_EULA=Y \
  -e MSSQL_SA_PASSWORD="$MSSQL_SA_PASSWORD" \
  -e MSSQL_MEMORY_LIMIT_MB=1400 \
  -p 127.0.0.1:14330:1433 \
  -v fulfildesk-mssql-data:/var/opt/mssql \
  mcr.microsoft.com/mssql/server:2022-latest

# Wait until the log reports "SQL Server is now ready for client connections." (usually under a minute)
docker logs fulfildesk-mssql 2>&1 | grep -m1 "ready for client connections"
```

Build Emplyo, apply migrations, seed its fictional development data, and start it. `EMPLYO_SKIP_DB_CHECK=1` disables Emplyo's own helper that would otherwise try to start the pre-existing `mssql` container. The seed command requires the `Development` environment and `EMPLYO_DEV_PASSWORD`.

```bash
cd ../Emplyo
dotnet build src/Emplyo.Web/Emplyo.Web.csproj -c Release

export ConnectionStrings__DefaultConnection="Server=localhost,14330;Database=Emplyo;User Id=sa;Password=$MSSQL_SA_PASSWORD;TrustServerCertificate=True;MultipleActiveResultSets=True;Encrypt=True"
export EMPLYO_SKIP_DB_CHECK=1
export ASPNETCORE_ENVIRONMENT=Development

dotnet run --project src/Emplyo.Web -c Release --no-build --no-launch-profile -- migrate
dotnet run --project src/Emplyo.Web -c Release --no-build --no-launch-profile -- seed-dev-data
ASPNETCORE_URLS=http://127.0.0.1:5076 \
  dotnet run --project src/Emplyo.Web -c Release --no-build --no-launch-profile > "$STACK/emplyo.log" 2>&1 &
echo $! > "$STACK/emplyo.pid"

curl -fsS -o /dev/null -w '%{http_code}\n' http://127.0.0.1:5076/health/ready   # 200
```

The seed creates 20 fictional employees (`EMP-0001`..`EMP-0020`): 17 Active, 1 OnLeave, 1 Pending, 1 Terminated. Development accounts include `hr@emplyo.local` and `admin@emplyo.local`, both using `$EMPLYO_DEV_PASSWORD`.

## 4. Start FulfilDesk on a fresh, isolated data directory

Use a new `FulfilDesk__DataDirectory` under the web content root for each fresh run and keep it gitignored. The default `App_Data/fulfildesk.db` and existing project data are never touched.

```bash
cd ../FulfilDesk
dotnet restore FulfilDesk.slnx --locked-mode
dotnet build FulfilDesk.slnx -c Release --no-restore

export FulfilDesk__DataDirectory="App_Data/real-e2e-$(date -u +%Y%m%d)"
export FulfilDesk__NexaCartBaseUrl="http://127.0.0.1:8080"
export ASPNETCORE_URLS="http://127.0.0.1:5090"
export ASPNETCORE_ENVIRONMENT="Production"

dotnet run --project src/FulfilDesk.Web -c Release --no-build --no-launch-profile -- migrate
dotnet run --project src/FulfilDesk.Web -c Release --no-build --no-launch-profile -- check
dotnet run --project src/FulfilDesk.Web -c Release --no-build --no-launch-profile > "$STACK/fulfildesk.log" 2>&1 &
echo $! > "$STACK/fulfildesk.pid"

curl -fsS http://127.0.0.1:5090/healthz   # FulfilDesk operational
```

The explicit `migrate` and `check` commands do not listen on `5090` and do not contact NexaCart. Run them again before starting the final process if you executed any of them first.

## 5. Export the real Emplyo roster

In a browser at `http://127.0.0.1:5076`:

1. Sign in as `hr@emplyo.local` with `$EMPLYO_DEV_PASSWORD` (an HR Manager or Administrator is required).
2. Open **Reports** and choose **Employee directory**.
3. Leave both filters empty and download the CSV.

The original run saved the downloaded file as `employee-directory-20261227-0152.csv`: 2612 bytes, UTF-8 BOM, CRLF, 20 rows, 17 Active, and this exact header:

```csv
EmployeeNumber,Name,WorkEmail,Department,Position,Manager,Type,Status,HireDate,Location
```

## 6. Create real NexaCart orders and obtain an ADMIN token

These steps use the public customer API and the seeded customer. `POST /api/v1/orders` requires `Idempotency-Key`; replaying the same key returns the same order without deducting inventory again. A successful simulated payment moves the order from `PENDING` to `CONFIRMED`.

```bash
NC=http://127.0.0.1:8080
CUSTOMER_TOKEN=$(curl -fsS -X POST "$NC/api/v1/auth/login" -H 'Content-Type: application/json' \
  -d "{\"email\":\"customer1@nexacart.local\",\"password\":\"$NEXACART_SEED_CUSTOMER_PASSWORD\"}" | jq -r .accessToken)

ADDRESS_ID=$(curl -fsS -X POST "$NC/api/v1/addresses" \
  -H "Authorization: Bearer $CUSTOMER_TOKEN" -H 'Content-Type: application/json' \
  -d '{"recipientName":"Maya Hassan","line1":"42 Demo Street","line2":"Apartment 7","city":"Cairo","state":"Cairo","postalCode":"11511","country":"Egypt","phone":"+20 100 000 0000","defaultAddress":true}' | jq -r .id)

product_id() {
  curl -fsS "$NC/api/v1/products?size=100" \
    | jq -r --arg sku "$1" '.content[] | select(.sku == $sku) | .id'
}

# Usage: start_order <idempotency-key> <SKU:quantity> [...]
start_order() {
  local key="$1"; shift
  local pair sku qty product
  for pair in "$@"; do
    sku="${pair%%:*}"; qty="${pair##*:}"
    product=$(product_id "$sku")
    curl -fsS -X POST "$NC/api/v1/cart/items" \
      -H "Authorization: Bearer $CUSTOMER_TOKEN" -H 'Content-Type: application/json' \
      -d "{\"productId\":\"$product\",\"quantity\":$qty}" > /dev/null
  done
  local order order_id payment_id
  order=$(curl -fsS -X POST "$NC/api/v1/orders" \
    -H "Authorization: Bearer $CUSTOMER_TOKEN" -H "Idempotency-Key: $key" \
    -H 'Content-Type: application/json' -d "{\"addressId\":\"$ADDRESS_ID\"}")
  order_id=$(jq -r .id <<<"$order")
  # Replay with the same key must return the same order.
  curl -fsS -X POST "$NC/api/v1/orders" \
    -H "Authorization: Bearer $CUSTOMER_TOKEN" -H "Idempotency-Key: $key" \
    -H 'Content-Type: application/json' -d "{\"addressId\":\"$ADDRESS_ID\"}" \
    | jq -e --arg id "$order_id" '.id == $id' > /dev/null
  payment_id=$(curl -fsS -X POST "$NC/api/v1/orders/$order_id/payments" \
    -H "Authorization: Bearer $CUSTOMER_TOKEN" | jq -r .id)
  curl -fsS -X POST "$NC/api/v1/payments/$payment_id/simulate" \
    -H "Authorization: Bearer $CUSTOMER_TOKEN" -H 'Content-Type: application/json' \
    -d '{"outcome":"SUCCESS"}' | jq -e '.status == "SUCCEEDED"' > /dev/null
  echo "$order_id"
}

RUN=$(date -u +%Y%m%d%H%M%S)
ORDER_A=$(start_order "e2e-$RUN-A" "NX-EL-001:2" "NX-EL-004:3")   # 2 lines, 5 units
ORDER_B=$(start_order "e2e-$RUN-B" "NX-BK-001:1")                # 1 line, 1 unit
ORDER_C=$(start_order "e2e-$RUN-C" "NX-HK-001:1" "NX-FT-001:4")  # 2 lines, 5 units
ORDER_D=$(start_order "e2e-$RUN-D" "NX-HK-002:2")                # 1 line, 2 units

ADMIN_TOKEN=$(curl -fsS -X POST "$NC/api/v1/auth/login" -H 'Content-Type: application/json' \
  -d "{\"email\":\"admin@nexacart.local\",\"password\":\"$NEXACART_ADMIN_PASSWORD\"}" | jq -r .accessToken)
printf '%s' "$ADMIN_TOKEN" > "$STACK/admin.token"
chmod 600 "$STACK/admin.token"

# Move order C to PROCESSING; A, B, and D stay CONFIRMED.
curl -fsS -X PATCH "$NC/api/v1/admin/orders/$ORDER_C/status" \
  -H "Authorization: Bearer $ADMIN_TOKEN" -H 'Content-Type: application/json' \
  -d '{"status":"PROCESSING"}' | jq -e '.status == "PROCESSING"' > /dev/null

printf 'A\t%s\tCONFIRMED\nB\t%s\tCONFIRMED\nC\t%s\tPROCESSING\nD\t%s\tCONFIRMED\n' \
  "$ORDER_A" "$ORDER_B" "$ORDER_C" "$ORDER_D" > "$STACK/orders.tsv"
```

The seeded customer credentials, product catalog, and simulated payment provider exist only in NexaCart's `dev` profile. The admin JWT defaults to a 900-second lifetime (`NEXACART_JWT_TTL_SECONDS`); log in again if it expires.

## 7. Import the roster and run the warehouse workflow in FulfilDesk

Use a browser at `http://127.0.0.1:5090`. The run summaries below are from the verified December 27, 2026 execution.

1. **Team roster** → choose the Emplyo CSV → **Validate & preview**. Expected heading `Preview: 20 employees`, no validation warnings. Check the full-directory acknowledgement and **Confirm roster replacement**. Saved roster shows `20 current · 17 active`.
2. **Connection** → paste the ADMIN token into **Access token** → **Hold token locally**. The page shows `Token held locally`. The token is kept only in server memory for at most 30 minutes or the token's expiry hint.
3. **Daily board** → **Refresh NexaCart**. Four orders appear: A, B, and D `CONFIRMED`; C `PROCESSING`.
4. On the board for the work date (UTC today by default; the observed run used `2026-12-27`), **Create daily batch** if no batch is open. Mark **Aisha Bello (EMP-0013)** and **Amina Yusuf (EMP-0001)** available.
5. **Assign**: A, B, and D to Aisha Bello; C to Amina Yusuf. Each assignment rechecks the order detail before committing. Expected stats: `Unassigned orders 0`, `Assigned for date 4`, `13 units`, `Packed locally 0`, `Available team 2`.
6. **Pick and pack**:
   - A: **Start picking** → check full quantity for `NX-EL-001` (2) and `NX-EL-004` (3) → **Complete local packing**.
   - B: **Start picking** → **Check all remaining lines** → confirm → **Complete local packing**.
   - C: **Start picking** → check full quantity for `NX-HK-001` (1) and `NX-FT-001` (4) → **Complete local packing**.
   - Leave D assigned and unpacked on purpose so the export has an exclusion candidate.
7. **Refresh NexaCart** again. Assignments, picking, packing, and availability are preserved: `Unassigned orders 0`, `Assigned for date 4`, `13 units`, `Packed locally 3`, `Available team 2`.
8. **Handoff & history** (`/History`). Expected `3 qualifying packed orders`; D is listed as `Packing incomplete or source ineligible`. Check the staleness acknowledgement and **Download handoff CSV**.

The downloaded file in the verified run was `fulfildesk-handoff-20261227-20261227015928.csv` (864 bytes). Save or copy the downloaded CSV to `$STACK/fulfildesk-handoff.csv`, then validate its structure and content independently:

```bash
python3 - "$STACK/fulfildesk-handoff.csv" "$STACK/orders.tsv" <<'PY'
import csv, io, sys
raw = open(sys.argv[1], "rb").read()
assert raw.startswith(b"\xef\xbb\xbf") and b"\r\n" in raw, "expected UTF-8 BOM and CRLF"
rows = list(csv.reader(io.StringIO(raw.decode("utf-8-sig"), newline="")))
assert rows[0] == ["WorkDate", "OrderId", "EmployeeNumber", "EmployeeName", "LocalStatus",
                   "SourceStatus", "SourceCheckedAtUtc", "LineCount", "UnitCount",
                   "PackedAtUtc", "ExportedAtUtc"], rows[0]
orders = {line.split("\t")[0]: line.split("\t")[1] for line in open(sys.argv[2]).read().splitlines()}
assert {row[1] for row in rows[1:]} == {orders["A"], orders["B"], orders["C"]}, "D must be excluded"
assert all(row[4] == "Packed in FulfilDesk; NexaCart unchanged" for row in rows[1:])
assert all(row[6].endswith("Z") and row[9].endswith("Z") and row[10].endswith("Z") for row in rows[1:])
print("handoff CSV: PASS,", len(rows) - 1, "qualifying rows")
PY
```

Expected: three rows for A (EMP-0013 Aisha Bello, 2 lines / 5 units, `CONFIRMED`), B (EMP-0013, 1 line / 1 unit, `CONFIRMED`), and C (EMP-0001 Amina Yusuf, 2 lines / 5 units, `PROCESSING`); D is absent.

## 8. Verify persistence, failure handling, and source changes

### Persistence and restart

```bash
# With the app stopped (see Cleanup for safe process stopping):
dotnet run --project src/FulfilDesk.Web -c Release --no-build --no-launch-profile -- check
```

The verified run reported `FulfilDesk operational check: OK`: 4 tracked orders, 0 unassigned, 0 blocked, 20 current employees (17 Active), 1 work-date batch, 30 activity events, last complete refresh `2026-12-27 01:59:27Z`, and 4 orders checked in 219 ms.

After restarting FulfilDesk and opening a fresh browser session, the Connection page showed `Disconnected` with persisted diagnostics (`4 tracked · 0 unassigned · 0 source blocked`, `17 Active of 20 current · 1 work dates`), the board still showed `Unassigned 0`, `Assigned 4`, `Packed 3`, `Available 2`, and the page offered **Connect** instead of **Refresh** because the token is intentionally not persisted.

### Rejected token

Enter an invalid token on **Connection**, hold it locally, then press **Refresh NexaCart** on the board. Expected warning:

```text
Last refresh failed at <UTC time>. NexaCart rejected the token used for this request.
Reconnect locally. Previous data retained. The last complete snapshot is retained.
```

The session clears the rejected token, offers **Connect**, and retains all four tracked rows and local progress.

### Source changes after local packing

Using the NexaCart admin token, change two orders after the handoff and refresh FulfilDesk:

```bash
curl -fsS -X PATCH "$NC/api/v1/admin/orders/$ORDER_C/status" \
  -H "Authorization: Bearer $ADMIN_TOKEN" -H 'Content-Type: application/json' \
  -d '{"status":"SHIPPED"}' | jq -e '.status == "SHIPPED"' > /dev/null
curl -fsS -X PATCH "$NC/api/v1/admin/orders/$ORDER_D/status" \
  -H "Authorization: Bearer $ADMIN_TOKEN" -H 'Content-Type: application/json' \
  -d '{"status":"CANCELLED"}' | jq -e '.status == "CANCELLED"' > /dev/null
# Refresh NexaCart in the FulfilDesk browser session, then open Daily board and Handoff & history.
```

Expected: refresh succeeds, `Blocked work` shows 2 entries with `Source SHIPPED blocks forward work and dispatch export.` (C, still locally `Packed`) and `Source CANCELLED blocks forward work and dispatch export.` (D, locally `Assigned`). History drops to `2 qualifying packed orders`, marks C and D as excluded with those reasons, and a new download contains only A and B (observed: 629 bytes).

## 9. Read-only stack smoke check

With all three services running:

```bash
cd ../FulfilDesk
python3 scripts/verify-stack.py
```

This dependency-free check contacts only `http://127.0.0.1:5090`, `:8080`, and `:5076`. It verifies FulfilDesk health/board/connection pages plus its Host and same-origin POST rejection, NexaCart actuator health, and Emplyo liveness, readiness, and login form. It does not log in, import a roster, refresh orders, or export anything. The verified run returned `"result": "PASS"` with 9 checks.

## 10. Cleanup

Stop the host processes and containers when finished. Keep volumes unless disposal is explicitly intended and confirmed.

```bash
kill "$(cat "$STACK/fulfildesk.pid")" "$(cat "$STACK/emplyo.pid")" 2>/dev/null || true
# Confirm the listeners are gone; stop any remaining app child process by its exact PID if needed:
ss -ltnp | grep -E ':(5090|5076)\b' || true

docker compose --env-file "$STACK/nexacart.env" -p fulfildesk-e2e \
  -f ../NexaCart/compose.yaml down            # add -v only to delete the disposable PostgreSQL volume
docker rm -f fulfildesk-mssql                 # add -v only to delete the disposable SQL Server volume
```

FulfilDesk data for this run stays under the gitignored `src/FulfilDesk.Web/App_Data/real-e2e-*` directory; remove it only with owner approval. Per-run credentials live only in `$STACK`.

## Observed run summary (December 27, 2026)

| Stage | Result |
| --- | --- |
| Local stack | NexaCart `3c49a8f` Compose (`nexacart-app`, `nexacart-postgres`) healthy; Emplyo `0bcdc32` on SQL Server 2022 (`14330`) ready; FulfilDesk `aabd39e` in Production on `5090` with isolated data directory |
| Emplyo export | 20 rows, 17 Active, 10 exact headers, UTF-8 BOM + CRLF, 2612 bytes |
| Roster import | Preview 20 employees → confirmed full directory → `20 current · 17 active` |
| NexaCart refresh | 4 real orders loaded (3 `CONFIRMED`, 1 `PROCESSING`), 4 checked in 219 ms |
| Assignment and picking | A, B, D → EMP-0013; C → EMP-0001; 3 packed (A, B, C), D left `Assigned`; 13 units across 4 orders |
| Handoff CSV | 3 qualifying rows (A, B, C), 864 bytes; D excluded; verified BOM, CRLF, headers, ownership, counts, UTC timestamps |
| Persistence after restart | `check` OK; board counts and roster retained; token cleared to `Disconnected` |
| Source changes | C `SHIPPED`, D `CANCELLED`; 2 blocked; re-export 2 rows (A, B), 629 bytes |
| Rejected token | Warning shown, rejected token cleared, previous snapshot and 4 rows retained |
| Stack smoke | `scripts/verify-stack.py`: PASS (9 checks) |
| Automated suite | 169 tests passed, 0 failed, 0 skipped; Release build 0 warnings/errors; no vulnerable packages; demo smoke 54 checks |
