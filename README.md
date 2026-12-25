# Shop Ledger API · دفتر المحل

Accounts, stock, invoices and payments for a small shop, as a REST API. Arabic-first data, English API surface, built for the kind of shop that keeps its books in a notebook today.

A shop that keeps its books in a notebook loses money in three places: stock that is not what the notebook says, invoices whose totals do not add up, and no record of who changed what. This service is the backend for that shop: products and stock, customers, invoices, payments, and a stock ledger that only moves when an invoice or an adjustment moves it.

**Live demo:** <https://shop-ledger-api-production.up.railway.app/swagger>
**Health:** <https://shop-ledger-api-production.up.railway.app/health>
**Sign in:** `demo@shopledger.dev` / `Demo@12345` (the seeded shop is «بقالة النور - سموحة», 24 products). It is on a free host; measured after ten minutes of quiet, the next request still answered in 0.31s.

[![ci](https://github.com/AhmedHamdyAhmed258356/shop-ledger-api/actions/workflows/ci.yml/badge.svg)](https://github.com/AhmedHamdyAhmed258356/shop-ledger-api/actions/workflows/ci.yml) [![integration](https://github.com/AhmedHamdyAhmed258356/shop-ledger-api/actions/workflows/integration.yml/badge.svg)](https://github.com/AhmedHamdyAhmed258356/shop-ledger-api/actions/workflows/integration.yml)

ASP.NET Core 10 (LTS) · EF Core 10 · PostgreSQL · JWT with rotating refresh tokens · xUnit + Testcontainers · Docker · GitHub Actions.

## What it does

- Products with stock, cost and sale price, per-shop SKUs, soft delete, low-stock filter.
- Customers with phone numbers.
- Invoices with lines, a server-computed total and a discount; issuing moves stock; voiding puts it back.
- Payments that move an invoice to `PartiallyPaid` and then `Paid`, with overpayment refused.
- Per-shop invoice numbering, idempotent creation, and a state machine that refuses impossible transitions.

## Run it

```bash
docker compose up --build
```

The API waits for PostgreSQL, applies migrations, seeds one demo shop, and listens on `http://localhost:8080`. Swagger is at `/swagger`, the health probe at `/health`.

**Demo accounts** (seeded):

| Role | Email | Password |
| --- | --- | --- |
| Owner | `demo@shopledger.dev` | `Demo@12345` |
| Staff (cashier) | `cashier@shopledger.dev` | `Cashier@12345` |

The seeded shop is «بقالة النور - سموحة», a mini-market in Alexandria: 24 products with real Egyptian brands, units and shelf prices, and six customers.

### One invoice, one payment, one void — without guessing anything

```bash
TOKEN=$(curl -s -X POST http://localhost:8080/api/auth/login \
  -H 'Content-Type: application/json' \
  -d '{"email":"demo@shopledger.dev","password":"Demo@12345"}' | jq -r .accessToken)

PRODUCT=$(curl -s "http://localhost:8080/api/products?pageSize=1" -H "Authorization: Bearer $TOKEN" | jq -r '.items[0].id')

INVOICE=$(curl -s -X POST http://localhost:8080/api/invoices \
  -H "Authorization: Bearer $TOKEN" -H 'Content-Type: application/json' \
  -H "Idempotency-Key: demo-$(date +%s)" \
  -d "{\"lines\":[{\"productId\":\"$PRODUCT\",\"quantity\":2}]}")
echo "$INVOICE" | jq '{number, status, total}'

ID=$(echo "$INVOICE" | jq -r .id)

curl -s -X POST "http://localhost:8080/api/invoices/$ID/payments" \
  -H "Authorization: Bearer $TOKEN" -H 'Content-Type: application/json' \
  -d '{"amount":10,"method":"Cash"}' | jq '{status, paidAmount}'

curl -s -X POST "http://localhost:8080/api/invoices/$ID/void" -H "Authorization: Bearer $TOKEN" | jq .
```

## The worker, the queue, and one trace across two processes

Some work does not belong inside a request. The daily digest — what is at or below its reorder level, and what has been unpaid for more than a week — is built by a separate worker process, and the request that asks for it returns `202 Accepted` at once.

- `POST /api/digests/run` pushes a job onto a Redis list. The worker moves it to a `processing` list while it works and removes it only after the write commits, so a worker that dies mid-job leaves the message where the next start will find it and put it back. Two lists and a move, not a broker.
- The job is idempotent through the unique index on `(ShopId, Date)`: asking twice for the same day writes nothing the second time.
- `GET /ready` reports the database and the queue, so a host can tell a live instance from a ready one.

The trace is the part worth looking at. There is no HTTP hop between the API and the worker, so the trace context travels inside the message: the API writes `Activity.Current.Id` into the job, and the worker starts its `digest.run` span with that as the parent. Both hosts export OTLP to the same collector, which is what makes one request and the job it caused show up as a single trace across two processes.

```bash
docker compose up -d db redis jaeger api worker
# then open http://localhost:16686, pick shop-ledger-api, and find the trace with two services
```

The integration workflow does not take that on trust. On every push it brings the whole stack up, asks for a digest through the API, then queries Jaeger until it finds a trace containing both `shop-ledger-api` and `shop-ledger-worker`; the run fails if none appears. One from [run 51784478799](https://github.com/AhmedHamdyAhmed258356/shop-ledger-api/actions/runs/51784478799):

```
POST /api/digests/run -> 202
trace 76c6b03282cb923d74ec48c9930aad73 contains both shop-ledger-api and shop-ledger-worker
services in this trace: shop-ledger-api, shop-ledger-worker
spans:
  digest.run  [shop-ledger-worker]
  POST /api/digests/run  [shop-ledger-api]
```

**What this does not claim:** the trace proves the parent/child link and the two span names. There are no metrics or log correlation here, and no sampling or retention policy is configured — it is tracing you can look at, not an observability platform.

## The decisions worth asking about

**Tenancy comes from the token, and is re-checked against the membership row.** The shop id is a signed claim, but every request loads the caller's `ShopMembers` row and compares the role, so a token issued before a role change stops working. An EF Core global query filter is the second layer, not the defence. A test proves a second shop gets 404 — not 403 — for another shop's invoice id.

**Invoice numbers are allocated inside the invoice transaction.** One counter row per shop, locked with `UPDATE … RETURNING`, so the number is never handed out before the commit that uses it. Gaps are allowed and mean a failed attempt, never a deleted invoice; numbers are never reused.

**The invoice is a state machine, not a status string.** `Draft → Issued → PartiallyPaid → Paid`, with `Voided` reachable from `Draft`, `Issued` and `PartiallyPaid` only while nothing has been paid. `Paid` is terminal: correcting a paid invoice needs a credit note, which this version does not have. Reversing stock twice is blocked by a unique index on `(ReferenceType, ReferenceId, ProductId, Reason)`, not by a check in code.

**Stock concurrency uses PostgreSQL `xmin`.** `Product.Version` is a `uint` mapped as a row version, so two invoices racing for the last unit cannot both succeed: one gets 201, the other 409. The invoice transaction runs through EF's execution strategy, which retries deadlocks and serialization failures; a genuine version mismatch is never retried, it becomes a 409.

**Money is `decimal(18,2)` and is computed on the server.** Line total = `round(quantity × unit price, 2, away from zero)`; the subtotal is the sum of the rounded line totals; the discount is rounded once and capped at the subtotal. Prices are VAT-inclusive, which is how Egyptian retail prices are quoted, so there is no tax line in this version.

**Refresh tokens rotate, and a replayed one kills the family.** An access token lives 15 minutes, so the refresh token is the real credential and it lives 7 days. Rotation makes each refresh token single-use: refreshing returns a new pair and marks the old one spent. If a spent token is presented again, the whole family is revoked, because the only two explanations are a stolen token or a client that lost one, and neither should keep working. The cost is that a client which crashes between receiving and storing the new token has to log in again. Tested: replaying a spent token returns 401 and the chain is dead.

**Voiding an invoice puts the stock back, and cannot put it back twice.** The stock ledger is the source of truth for what is on the shelf, so a sale that is voided must reverse its own movement; otherwise the shop's counts drift down every time someone corrects a mistake. The reversal is a stock movement row, not a decrement, and a unique index on `(ReferenceType, ReferenceId, ProductId, Reason)` means the second attempt is refused by the database rather than by a check that a race could slip past.

**Idempotency.** `POST /api/invoices` accepts an `Idempotency-Key` header; the same key returns the same invoice and moves stock once.

## Verified against the live deployment

These are requests to the running instance, not to a local build:

| Check | Result |
| --- | --- |
| `GET /health` | 200 `{"status":"ok"}` |
| register a new account and shop | 201 |
| log in | 200, access + refresh token |
| refresh | 200, new pair |
| replay the spent refresh token | 401 |
| create a product, stock 40 | 201 |
| search the catalogue for its SKU | the product comes back |
| create an invoice, 3 units | #1, total 75.00, `Issued` |
| pay it in full | `Paid` |
| create a second invoice, then void it | `Voided` |
| read the product back | stock **37** — 40 minus the 3 sold, with the voided invoice's unit returned |
| `GET /api/products` with no token | 401 |

That last stock number is the one to check first if you are reviewing this: it is 40 - 3, and the voided invoice put its unit back. Two writes moved it, and the read is a separate request to a service backed by PostgreSQL.

## API

| Method | Route | Notes |
| --- | --- | --- |
| POST | `/api/auth/register` | Creates the user and their shop |
| POST | `/api/auth/login` | Access token (15 min) + refresh token (7 days) |
| POST | `/api/auth/refresh` | Rotates; replaying a spent token revokes the family |
| POST | `/api/auth/logout` | Revokes a refresh token |
| GET | `/api/auth/me` | The signed-in user and their shop |
| GET | `/api/products` | `search`, `sort=name\|price\|stock\|newest`, `lowStockOnly`, `page`, `pageSize` (max 100) |
| GET/POST/PUT/DELETE | `/api/products/{id}` | Writes are owner-only; delete is soft and refused while stock remains |
| POST | `/api/products/{id}/stock` | Adjustment with a reason; refused below zero |
| GET/POST/PUT/DELETE | `/api/customers` | Delete is owner-only and refused when invoices exist |
| POST | `/api/invoices` | `Idempotency-Key` supported |
| GET | `/api/invoices` | `from`, `to`, `status`, `customerId`, paged |
| GET | `/api/invoices/{id}` | |
| POST | `/api/invoices/{id}/payments` | Partial or full; overpayment refused |
| POST | `/api/invoices/{id}/void` | Returns stock; refused once anything is paid |
| GET | `/health` | Database probe |

Every list is paged and capped at 100. Errors are RFC 7807 ProblemDetails with a `traceId`.

## Tests

19 tests, xUnit, against **real PostgreSQL** — SQLite and the in-memory provider cannot test `xmin`, transactions or unique indexes, so they are not used anywhere.

```bash
TEST_POSTGRES="Host=localhost;Port=5432;Database=shopledger_tests;Username=postgres;Password=postgres" \
  dotnet test tests/ShopLedger.Tests
```

With no `TEST_POSTGRES`, the fixture starts PostgreSQL through Testcontainers instead.

Covered: login and refresh rotation with reuse detection, validation errors, duplicate email, role enforcement (staff cannot create products), tenant isolation, paging caps, delete-with-stock refusal, invoice totals and stock movement, overselling, idempotent retries, void and double-void, the payment state machine, and a race test where two invoices compete for the last unit and exactly one wins.

**Not covered:** no payment gateway to test; no load or performance tests; no browser tests. CI builds the Docker image but does not deploy it.

## Deploying

It runs on Railway: a Docker build of this repository plus a managed PostgreSQL, no card on the free plan. `render.yaml` is kept as a second, equivalent definition for Render's free tier.

The web service may sleep after a long idle period. Measured: ten minutes of quiet, then the next request answered in 0.31s, so a visitor is not currently waiting on a cold start. The database does not sleep. The database connection string is supplied as `ConnectionStrings__Default`, and the app accepts either a normal Npgsql connection string or a `postgres://` URL, which is what most hosts hand out. The JWT key must be at least 32 characters or the app refuses to start.

## Layout

```
src/ShopLedger.Domain          entities, the invoice state machine, the money rules
src/ShopLedger.Infrastructure  EF Core, security, services, seeder, migrations
src/ShopLedger.Api             minimal API endpoints, auth wiring, error mapping
src/ShopLedger.Worker          the digest queue consumer
tests/ShopLedger.Tests         xUnit against real PostgreSQL
```
