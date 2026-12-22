# Service Scheduler

A backend that books vehicle service appointments at dealerships. The design is in [docs/DESIGN.md](docs/DESIGN.md).

## Run the demo

Needs only Docker.

```bash
docker compose up --build
```

| What | Where |
|---|---|
| API reference (Scalar, Development only) | http://localhost:8080/scalar |
| OpenAPI document | http://localhost:8080/openapi/v1.json |
| Liveness / readiness | http://localhost:8080/health/live, http://localhost:8080/health/ready |
| Logs, traces and metrics (Aspire dashboard) | http://localhost:18888 |

Compose migrates the database and seeds the demo data (the Northside Motors and Rhein Autohaus dealerships, their technicians, bays and service types, customers Alice and Bob, and one booked EV check) on startup.

Endpoints so far: `GET /dealerships`, `GET /dealerships/{id}` and `GET /service-types` (anonymous catalog), `GET /dealerships/{id}/availability?serviceTypeId=&date=YYYY-MM-DD` (anonymous; free start times for one local day, 422 `service_not_offered` when the dealership has no qualified technician or suitable bay, empty `slots` outside the bookable range), `POST /dev/tokens/{seededUser}` (Development only; `alice`, `bob`, `advisor-northside`, `advisor-rhein` or `admin`), `GET /customers/me` (bearer token of a customer), `GET /customers?email=` and `POST /customers` (bearer token of a service advisor), `GET /customers/{id}/vehicles` and `POST /customers/{id}/vehicles` (that customer, or a service advisor; a VIN that is already registered returns 409 `vehicle_already_registered`), `POST /appointments` (bearer token of a customer for their own vehicle, or of a service advisor for their own dealership, who may also name a `technicianId`; requires an `Idempotency-Key` header of at most 255 printable ASCII characters, scoped to the caller; the technician and bay are assigned automatically; a retry with the same key and body returns the same `201` with `Idempotent-Replayed: true`), `GET /appointments/{id}` and `POST /appointments/{id}/cancel` (no body; the customer who owns it, a service advisor of its dealership, or an admin; anyone else gets 404; cancelling is allowed before the start time, otherwise 422 `appointment_already_started`, and repeating it returns 200 with no change), `GET /appointments?dealershipId=&from=&to=&status=` (`from` and `to` are required instants with an offset, at most 31 days apart, listing appointments that start from `from` up to but not including `to`; in a URL write `+` as `%2B` or use `Z`; a customer sees their own, a service advisor their dealership's, an admin any; `status` is `Confirmed` or `Cancelled`), plus the health checks.

| Booking result | Codes |
|---|---|
| 400 | `validation_failed`, `idempotency_key_missing` |
| 409 | `slot_unavailable`, `technician_busy`, `vehicle_busy` |
| 422 | `outside_opening_hours`, `not_on_grid`, `in_the_past`, `beyond_horizon`, `service_not_offered`, `technician_not_qualified`, `idempotency_key_reused` |

The meaning of each code is in [docs/DESIGN.md section 6](docs/DESIGN.md#6-api).

Configuration: in Development, `DevTokens:SigningKey` (at least 32 bytes) signs and validates the dev tokens. Outside Development, `Authentication:Authority` is required (startup fails without it) and `Authentication:Audience` defaults to `service-scheduler`.

Every port is published on `127.0.0.1` only. Example requests are in [requests/ServiceScheduler.http](requests/ServiceScheduler.http).

## Develop

Needs the .NET 10 SDK (pinned in `global.json`) and Docker for the integration tests.

| Task | Command |
|---|---|
| Build | `dotnet build -warnaserror` |
| Format check | `dotnet format --verify-no-changes` |
| Test | `dotnet test` |
| Run the API locally (with `docker compose up db`) | `dotnet run --project src/ServiceScheduler.Api` |
