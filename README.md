# Service Scheduler

A backend that books vehicle service appointments at dealerships. The design is in [docs/DESIGN.md](docs/DESIGN.md).

## Quick start

Needs Docker and curl, plus bash for the walkthrough script (Git Bash or WSL on Windows). No `.env`, no SDK.

```bash
docker compose up --build
```

Compose migrates the database and seeds the demo data (the Northside Motors and Rhein Autohaus dealerships, their technicians, bays and service types, customers Alice and Bob, and one booked EV check) on startup.

| What | Where |
|---|---|
| API reference (Scalar, Development only) | http://localhost:8080/scalar |
| OpenAPI document | http://localhost:8080/openapi/v1.json |
| Liveness / readiness | http://localhost:8080/health/live, http://localhost:8080/health/ready |
| Logs, traces and metrics (Aspire dashboard) | http://localhost:18888 |

1. Open http://localhost:8080/scalar.
2. In a second terminal, once the API is healthy, get a token: `curl -X POST http://localhost:8080/dev/tokens/alice`. Paste the `accessToken` into Scalar's Bearer box.
3. Or skip the UI and run the whole walkthrough in that second terminal: `./scripts/walkthrough.sh`.

## Walkthrough

The same five steps exist as a runnable script, [scripts/walkthrough.sh](scripts/walkthrough.sh) (bash and curl, asserts every status code, `BASE_URL` defaults to `http://localhost:8080`), and as named requests in [requests/ServiceScheduler.http](requests/ServiceScheduler.http). CI runs the script on every pull request.

0. Get tokens for `alice`, `bob` and `advisor-northside`.
1. Alice books the first free EV battery check at Northside, then repeats the request with the same key and gets the same appointment back (`Idempotent-Replayed: true`).
2. Bob books the same slot and gets 409 `slot_unavailable`.
3. The Northside advisor lists the day and cancels Alice's booking.
4. Bob books the freed slot and gets 201.

The script picks next Tuesday and a fresh idempotency key each run, so you can run it again on the same database. In the `.http` file (VS Code REST Client or Visual Studio), set `@date` to a weekday within the next 90 days, and change `@aliceKey`, `@bobKey` and `@bobKeyAgain` to rerun on the same database. Resetting with `docker compose down -v` works too.

## Seeded users

`POST /dev/tokens/{seededUser}` returns a token for one of these people. Tokens last 8 hours. The route exists only in Development, which is how compose runs; any other environment returns 404.

| User | Role |
|---|---|
| `alice`, `bob` | Customer |
| `advisor-northside`, `advisor-rhein` | ServiceAdvisor, scoped to that dealership |
| `admin` | Admin |

## Endpoints

| Method and path | Who |
|---|---|
| `GET /dealerships`, `GET /dealerships/{id}`, `GET /service-types` | anyone |
| `GET /dealerships/{id}/availability?serviceTypeId=&date=YYYY-MM-DD` | anyone |
| `GET /customers/me` | Customer |
| `GET /customers?email=`, `POST /customers` | Service advisor |
| `GET /customers/{id}/vehicles`, `POST /customers/{id}/vehicles` | that Customer, service advisor |
| `POST /appointments` | Customer (own vehicle), service advisor (own dealership; may set `technicianId`) |
| `GET /appointments/{id}`, `POST /appointments/{id}/cancel` | the owner, a service advisor of that dealership, Admin |
| `GET /appointments?dealershipId=&from=&to=&status=` | Customer (own), service advisor (own dealership), Admin |
| `GET /health/live`, `GET /health/ready` | anyone |
| `POST /dev/tokens/{seededUser}` | anyone, Development only |

- `POST /appointments` requires an `Idempotency-Key` header of at most 255 printable ASCII characters, scoped to the caller. A retry with the same key and body returns the same `201` with `Idempotent-Replayed: true`. The same key with a different body returns 422 `idempotency_key_reused`.
- Times in requests must carry an offset (`2027-01-12T09:00:00+01:00` or `Z`). In a URL write `+` as `%2B`.
- The list needs `from` and `to`, at most 31 days apart, and returns appointments starting from `from` up to but not including `to`. `status` is `Confirmed` or `Cancelled`.
- Cancelling takes no body, is allowed before the start time, and repeating it returns 200 with no change.
- Availability returns 200 with empty `slots` for a closed day or a date outside the bookable range (past, or more than 90 days ahead).
- A resource outside the caller's scope returns 404.

## Errors

Errors are RFC 9457 ProblemDetails with a `code` extension. The meaning of each code is in [docs/DESIGN.md section 6](docs/DESIGN.md#6-api).

| Status | Codes |
|---|---|
| 400 | `validation_failed`, `idempotency_key_missing` |
| 401 / 404 | no or invalid token / not found or out of scope |
| 403 | valid token, role not allowed on this route |
| 409 | `slot_unavailable`, `technician_busy`, `vehicle_busy`, `vehicle_already_registered` |
| 422 | `outside_opening_hours`, `not_on_grid`, `in_the_past`, `beyond_horizon`, `service_not_offered`, `technician_not_qualified`, `idempotency_key_reused`, `appointment_already_started` |
| 500 | unexpected error: ProblemDetails with `traceId`, no exception details |

## Configuration

Compose works without a `.env`: every demo value is a default inside `docker-compose.yml`. Copy `.env.example` to `.env` only to override the database password (`POSTGRES_PASSWORD`) or the dev token signing key (`DEV_TOKENS_SIGNING_KEY`).

Outside Development, `Authentication:Authority` is required (startup fails without it) and `Authentication:Audience` defaults to `service-scheduler`.

Every port is published on `127.0.0.1` only: 8080 (API), 5432 (PostgreSQL) and 18888 (dashboard).

If `docker compose up` reports a port already in use, stop whatever holds 8080, 5432 or 18888 (for example another PostgreSQL), then start again.

## Local development

Needs the .NET 10 SDK (pinned in `global.json`) and Docker for the integration tests.

Run the API on http://localhost:5114 against the compose database:

```bash
docker compose up -d db
dotnet run --project src/ServiceScheduler.Api
```

The demo signing key is in `appsettings.Development.json`, and `launchSettings.json` turns on migrating and seeding. To point the walkthrough at it: `BASE_URL=http://localhost:5114 ./scripts/walkthrough.sh`.

| Task | Command |
|---|---|
| Build | `dotnet build -warnaserror` |
| Format check | `dotnet format --verify-no-changes` |
| Test (needs Docker for Testcontainers) | `dotnet test` |
| Run the API locally | `dotnet run --project src/ServiceScheduler.Api` |
| Run the full demo | `docker compose up --build` |
| Add a migration | `dotnet ef migrations add <Name> --project src/ServiceScheduler.Api` |
| Check for a missing migration | `dotnet ef migrations has-pending-model-changes --project src/ServiceScheduler.Api` |
