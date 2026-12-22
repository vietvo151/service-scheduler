# Service Scheduler — Design

Status: draft for review · 2026-12-21

A backend that books vehicle service appointments at dealerships. A booking is confirmed only when a qualified technician **and** a suitable service bay are both free for the whole service duration. The appointment then links the customer, vehicle, technician and bay.

## 1. Decisions and assumptions

### Fixed before design (my constraints)

- .NET 10, ASP.NET Core, EF Core, PostgreSQL 17, xUnit with Testcontainers, Docker Compose, GitHub Actions.
- Business rules in their own project; everything else grouped by feature.
- No double-booking, even under concurrent requests, proven by a test. Retries must not create duplicates.
- Built-in JWT authentication with roles. OpenTelemetry logs, metrics and traces. Times stored in UTC.

### Agreed in discussion

| Topic | Decision |
|---|---|
| Organisation | All dealerships belong to **one dealer group**. Customers, vehicles, skills and the service catalogue are shared. |
| Scope now | **Customer and service advisor flows only.** Dealerships, bays, technicians, skills, service types and opening hours come from seed data. |
| Customer | Lists and adds own vehicles, checks availability, books for own vehicles, views and cancels own appointments. |
| Service advisor | Belongs to one dealership. Finds or creates walk-in customers and their vehicles, books at their own dealership (may name a technician), views the dealership's day sheet, cancels. |
| Admin | Can view and cancel any appointment. Management endpoints come later. Technicians have no login. |
| Identity | The API has no login of its own. It only **validates JWT bearer tokens** carrying a `role` (`Customer`, `ServiceAdvisor` or `Admin`) plus a `customer_id` or `dealership_id` claim. In Development, `POST /dev/tokens/{seededUser}` issues such a token for a seeded person, so the demo needs only Docker. This is the only way to get a token for now. An external identity provider issuing the same claims replaces it later. |
| Desired time | The exact requested start is booked, or the API returns 409. A read-only endpoint lists free start times for a dealership, service type and day. |
| Qualification | A service type has a duration, one required skill and one required bay type. Technicians have skills; each bay has one type. One service type per appointment. |
| Working time | Weekly opening hours per dealership in its IANA time zone. A job must fit inside one day's opening window. Technicians work the dealership's hours. |
| Assignment | The system picks the first free qualified technician and suitable bay. An advisor may name a technician instead. |
| Lifecycle | `Confirmed → Cancelled`. Cancelling frees the technician, bay and vehicle. A vehicle cannot have two overlapping appointments. |

### Assumptions (my calls)

- Start times are on a **15-minute grid**. Bookings run from now to **90 days** ahead.
- Time ranges are half-open `[start, end)`, so back-to-back jobs are allowed.
- The service duration is copied into the appointment's `end_utc`, so later catalogue changes never move booked jobs.
- One opening window per weekday. A missing weekday means closed.
- A dealership with no qualified technician or suitable bay at all returns **422** `service_not_offered` (it can never do it). If they exist but are busy, it returns **409** (try another time).
- Dealerships, service types and availability are readable without a token.
- A resource outside the caller's scope returns **404**, so ids don't leak.
- A VIN is globally unique. Adding one that exists returns 409 `vehicle_already_registered`.
- Constraints apply to `status <> 'Cancelled'`, so statuses added later (checked in, in progress) keep blocking without a migration.

### Preventing double-booking

| Option | Verdict |
|---|---|
| **A. PostgreSQL exclusion constraints** | **Chosen.** The database enforces the rule for every code path and every API instance. Only requests for the same resource and time contend. |
| B. Serializable transactions + retry | Correct only if every writer uses it; aborts requests that didn't clash under load; the rule is invisible in the schema. |
| C. Row/advisory locks | The rule lives in code; locking several candidates risks deadlock; a per-dealership lock serialises all bookings there. |
| D. Time-slot rows + unique index | Forces durations onto a grid, multiplies rows, makes cancelling messy. |

There are three partial constraints on `appointments`, written as raw SQL in an EF migration with the `btree_gist` extension:

```sql
EXCLUDE USING gist (technician_id WITH =, tstzrange(start_utc, end_utc, '[)') WITH &&)
  WHERE (status <> 'Cancelled')   -- likewise on bay_id and vehicle_id
```

A plain INSERT that clashes raises SQLSTATE `23P01`. The booking INSERT is instead `INSERT … ON CONFLICT DO NOTHING` (no conflict target, so every unique index and exclusion constraint is an arbiter; foreign-key and check violations still raise): concurrent plain INSERTs into the same slot deadlock in the exclusion checks (`40P01`), and the retried losers livelock. Speculative insertion checks before inserting, so it doesn't deadlock. The constraints are still the guarantee; a clash just inserts no row. The precise 409 code then comes from re-querying free resources.

**Idempotency.** `POST /appointments` requires an `Idempotency-Key` header. The appointment stores `created_by` (the token's `sub`), `idempotency_key` and `request_hash` (SHA-256 of the normalised request), with a unique index on `(created_by, idempotency_key)`.

- The key is required: missing, empty or whitespace gives 400 `idempotency_key_missing`; longer than 255 characters or outside printable ASCII (`0x21–0x7E`) gives 400 `validation_failed`. Keys are scoped per token `sub`.
- Same key and same hash return the original appointment: `201` with the same body, plus the header `Idempotent-Replayed: true`.
- Same key with a different hash returns 422 `idempotency_key_reused`.
- Only successful bookings consume a key, so a retry after a 409 tries again.
- Before any 409, and whenever the INSERT inserts no row, the handler first checks whether a row with this key now exists and replays it if so. A parallel request with the same key may have just won.

## 2. Architecture

```mermaid
flowchart LR
    IDP["external IdP (later)"]:::ext
    CL["Clients<br/>.http examples · Scalar UI"]:::ext
    subgraph API["ServiceScheduler.Api — ASP.NET Core minimal APIs"]
        JWT[JwtBearer validation<br/>role + scope claims]
        DT[DevTokens<br/>Development only]
        CA[Catalog]
        AV[Availability]
        AP[Appointments]
        CU[Customers & vehicles]
        PE[Persistence<br/>EF Core + migrations + seed]
    end
    DOM[ServiceScheduler.Domain<br/>business rules, no framework deps]
    PG[(PostgreSQL 17)]
    OT[OTLP endpoint<br/>Aspire dashboard locally,<br/>hosted service in production]
    IDP -. token .-> CL
    CL -. "POST /dev/tokens/{user}" .-> DT
    CL -->|HTTPS + Bearer| JWT --> CA & AV & AP & CU
    AV & AP --> DOM
    CA & AV & AP & CU --> PE --> PG
    API -->|logs · metrics · traces| OT
    classDef ext fill:#eee,stroke:#999
```

```
ServiceScheduler.slnx · Directory.Packages.props
src/ServiceScheduler.Domain/          entities + rules, pure C#
src/ServiceScheduler.Api/Features/    Catalog/ Availability/ Appointments/ Customers/ DevTokens/
src/ServiceScheduler.Api/Common/      persistence, auth, telemetry, problem details, seed
tests/ServiceScheduler.Domain.Tests/  unit tests
tests/ServiceScheduler.Api.Tests/     integration tests (WebApplicationFactory + Testcontainers)
requests/ServiceScheduler.http · scripts/walkthrough.sh · README.md
docker-compose.yml (demo defaults inline) · Dockerfile · .env.example (optional overrides) · .github/workflows/ci.yml
```

## 3. Components

| Component | Responsibility |
|---|---|
| **Domain** | Entities and rules. `BookingRules` checks the grid, the horizon, and fit inside the local opening window, converting through `TimeZoneInfo` with DST handled. `AvailabilityCalculator` is a pure function from window, resources and bookings to free starts. `Appointment.Cancel(cancelledBy, now)` holds the state rules. Depends only on the BCL; takes `TimeProvider`. |
| **Catalog** | Anonymous reads of dealerships (time zone, opening hours) and service types. |
| **Availability** | Loads one day's window, qualified technicians, suitable bays and their bookings, then calls `AvailabilityCalculator`. The result is advisory. |
| **Appointments** | Book (§4), get, list by date range, cancel. |
| **Customers** | The customer's own profile and vehicles; for advisors, search and create walk-in customers and add their vehicles. |
| **DevTokens** | `POST /dev/tokens/{seededUser}` for `alice`, `bob`, `advisor-northside`, `advisor-rhein` and `admin`. It returns `{ accessToken, expiresAtUtc }` with the same claims a real token would carry, signed by a small `DevTokenIssuer` class with `DevTokens:SigningKey` and one fixed issuer (`service-scheduler-dev`). It is mapped only when the environment is Development (`if (app.Environment.IsDevelopment())`); otherwise the route does not exist. |
| **Common** | DbContext, configurations, migrations, demo seed, JwtBearer setup and policies, OpenTelemetry, ProblemDetails mapping, health checks. |

## 4. Data flow: booking

```mermaid
sequenceDiagram
    participant Cl as Client
    participant Ap as Appointments
    participant Do as Domain
    participant Db as PostgreSQL
    Cl->>Ap: POST /appointments (Bearer, Idempotency-Key)
    Ap->>Ap: token valid? shape valid (400)?
    Ap->>Db: load vehicle · in scope? (else 404)
    Ap->>Db: appointment for (sub, key)? → replay 201 or 422
    Ap->>Db: load dealership + hours, service type (else 404)
    Ap->>Do: BookingRules.Validate → 422? · end = start + duration
    Ap->>Db: any qualified tech + suitable bay at all? (else 422)
    loop until no free pair (at most one INSERT per candidate technician and bay)
        Ap->>Db: free qualified techs + free suitable bays, ordered
        Ap->>Db: INSERT … ON CONFLICT DO NOTHING (first tech, first bay)
        Note over Ap,Db: no row → key exists now? replay.<br/>Else next attempt re-queries: vehicle busy → 409 vehicle_busy,<br/>named tech busy → 409 technician_busy.
    end
    Ap-->>Cl: 201 + Location, or 409 slot_unavailable
```

- The INSERT is one autocommit `INSERT … ON CONFLICT DO NOTHING`; no transaction is held open. A plain INSERT would deadlock under contention (§1).
- A technician named by an advisor gets no fallback: if busy, 409 `technician_busy`.
- Candidates are ordered by name, then id, so assignment is deterministic and testable.
- A lost INSERT returns only after the winning booking commits, so the re-query sees it and takes the next free pair. Each loss means a committed booking now holds a candidate technician, a candidate bay or the vehicle, so the loop runs at most once per candidate technician and bay, and a burst fills every free pair.
- **Cancel** (`POST /appointments/{id}/cancel`) is allowed before the start time. It sets `Cancelled`, `cancelled_at_utc` and `cancelled_by`; repeating it returns 200 with no change, keeping the first cancel's time and actor; at or after the start it returns 422 `appointment_already_started`. The `xmin` concurrency token guards against racing updates: a cancel that loses the race reloads once, sees the appointment already cancelled and returns 200, so `scheduler.appointments.cancelled` counts only saved cancels.

## 5. Data model

```mermaid
erDiagram
    DEALERSHIP ||--o{ OPENING_HOURS : has
    DEALERSHIP ||--o{ BAY : has
    DEALERSHIP ||--o{ TECHNICIAN : employs
    TECHNICIAN }o--o{ SKILL : has
    SERVICE_TYPE }o--|| SKILL : requires
    CUSTOMER ||--o{ VEHICLE : owns
    APPOINTMENT }o--|| CUSTOMER : for
    APPOINTMENT }o--|| VEHICLE : services
    APPOINTMENT }o--|| DEALERSHIP : at
    APPOINTMENT }o--|| SERVICE_TYPE : of
    APPOINTMENT }o--|| TECHNICIAN : assigned
    APPOINTMENT }o--|| BAY : in
```

| Table | Columns (ids are UUID v7, instants are `timestamptz` UTC) |
|---|---|
| `dealerships` | id, name, time_zone (IANA) |
| `opening_hours` | dealership_id, day_of_week, opens_at, closes_at (local `time`) · PK (dealership_id, day_of_week) |
| `bays` | id, dealership_id, name, bay_type (`General`/`Alignment`/`EV`), is_active |
| `skills` · `technicians` · `technician_skills` | id, name · id, dealership_id, name, is_active · technician_id, skill_id |
| `service_types` | id, name, duration_minutes (multiple of 15), required_skill_id, required_bay_type, is_active |
| `customers` · `vehicles` | id, name, email, phone · id, customer_id, vin (unique), make, model, year |
| `appointments` | id, customer_id, vehicle_id, dealership_id, service_type_id, technician_id, bay_id, start_utc, end_utc, status, created_by, idempotency_key, request_hash, created_at_utc, cancelled_at_utc?, cancelled_by?, xmin |

`appointments` also has the three exclusion constraints, a unique `(created_by, idempotency_key)`, an index on `(dealership_id, start_utc)`, and a check `end_utc > start_utc`. `customer_id` is a snapshot of the vehicle's owner at booking time. Names are snake_case; enums are stored as text.

## 6. API

JSON. Errors are RFC 9457 ProblemDetails with a `code` extension. Request instants must carry an offset (`2027-01-12T09:00:00+01:00` or `…Z`). Responses return `startUtc`/`endUtc` plus `startLocal` in the dealership's zone.

| Method & path | Who |
|---|---|
| `GET /dealerships`, `GET /dealerships/{id}`, `GET /service-types` | anyone |
| `GET /dealerships/{id}/availability?serviceTypeId=&date=YYYY-MM-DD` | anyone |
| `GET /customers/me` | Customer |
| `GET /customers?email=`, `POST /customers` | Advisor |
| `GET /customers/{id}/vehicles`, `POST /customers/{id}/vehicles` | that Customer, Advisor |
| `POST /appointments` (header `Idempotency-Key`; body `vehicleId, dealershipId, serviceTypeId, startTime, technicianId?`) | Customer (own vehicle), Advisor (own dealership; may set `technicianId`) |
| `GET /appointments/{id}`, `POST /appointments/{id}/cancel` | owner, Advisor of that dealership, Admin |
| `GET /appointments?dealershipId=&from=&to=&status=` (range required, ≤ 31 days) | Customer (own), Advisor (own dealership), Admin |
| `GET /health/live`, `GET /health/ready` | anyone |
| `POST /dev/tokens/{seededUser}` | anyone, **Development only**; returns 404 in any other environment |

The list takes `from` and `to` as required instants with an offset (`from < to`, at most 31 days, `from ≤ startUtc < to`), orders by `startUtc` then `id`, has no paging; an advisor asking for another dealership gets 404.

Availability answers 422 `service_not_offered` like booking does, and returns 200 with empty `slots` for a closed day or a date outside the bookable range (past, or more than 90 days ahead).

| Status | Codes |
|---|---|
| 201 | created or replayed |
| 400 | `validation_failed`, `idempotency_key_missing` |
| 401 / 404 | no or invalid token / not found or out of scope |
| 403 | valid token, role not allowed on this route |
| 409 | `slot_unavailable`, `technician_busy`, `vehicle_busy`, `vehicle_already_registered` |
| 422 | `outside_opening_hours`, `not_on_grid`, `in_the_past`, `beyond_horizon`, `service_not_offered`, `technician_not_qualified`, `idempotency_key_reused`, `appointment_already_started` |
| 500 | unexpected error: ProblemDetails with `traceId`, no exception details |

**Client side.** The built-in OpenAPI document is served at `/openapi/v1.json`, with a Scalar UI at `/scalar` (Development and compose), including the bearer scheme. `requests/ServiceScheduler.http` walks through:

0. Get tokens with `POST /dev/tokens/alice`, `/bob` and `/advisor-northside`. Named requests feed later ones (`{{alice.response.body.$.accessToken}}`), so nothing is copied by hand.
1. As customer Alice: check availability, book, then replay with the same key (same id).
2. As customer Bob: book the same slot (409).
3. As the Northside advisor: view the day sheet, cancel Alice's booking.
4. As Bob: book again (201).

**README plan.** Prerequisites are Docker and curl only.

1. `docker compose up --build`.
2. Open `http://localhost:8080/scalar`.
3. `curl -X POST http://localhost:8080/dev/tokens/alice` and paste the token into Scalar, or run `./scripts/walkthrough.sh`, the same walkthrough as a bash and curl script that asserts every status code.

No `.env` is needed. A "Local development" section covers `dotnet run` (the same demo key is in `appsettings.Development.json`; migrating and seeding come from `launchSettings.json`) and running the tests.

## 7. Seed data and development tokens

Seed is applied at startup when `Seed__Demo=true` (set in compose), only into an empty database. Migrations run at startup only when `Database__MigrateOnStartup=true` (also set in compose; production migrates as a deploy step). It uses **fixed ids**, so tokens can reference them.

| Data | Contents |
|---|---|
| Dealerships | **Northside Motors** (`America/Chicago`) and **Rhein Autohaus** (`Europe/Berlin`), so time zones and different DST dates show up. Mon–Fri 08:00–18:00, Sat 09:00–13:00, Sun closed. |
| Bays | Northside: 3 General, 1 Alignment, 1 EV. Rhein: 2 General, 1 Alignment, **no EV**, so an EV booking there returns 422. |
| Skills | General maintenance, Brakes, Alignment, EV high voltage, Diagnostics |
| Technicians | Northside: 4, exactly one EV-certified. Rhein: 3. |
| Service types | Oil & filter 45 min · Brake pads 90 · Wheel alignment 60 (Alignment bay) · EV battery check 120 (EV bay) · Diagnostics 60 |
| Customers | Alice and Bob, each with 1–2 vehicles with valid VINs |
| Appointments | One EV check at Northside on the next business day at 09:00 local, which occupies the only EV technician |

**Tokens.** The seeded people are `alice` and `bob` (`Customer`, `customer_id`), `advisor-northside` and `advisor-rhein` (`ServiceAdvisor`, `dealership_id`), and `admin` (`Admin`). `POST /dev/tokens/{seededUser}` signs their tokens with one key and one issuer. In Development, JwtBearer validates exactly that key and issuer.

**Configuration without `.env`.** Docker Compose reads only `.env`, which isn't committed. So `docker-compose.yml` carries every demo value inline as a default, for example `DevTokens__SigningKey: ${DEV_TOKENS_SIGNING_KEY:-<demo key>}`, along with the environment (`Development`), the connection string, `Database__MigrateOnStartup=true`, `Seed__Demo=true` and the OTLP endpoint. A fresh clone works with plain `docker compose up --build`. `.env.example` only documents the optional overrides. The demo key is not a secret: it is accepted only in Development.

## 8. Technology choices

| Choice | Why |
|---|---|
| Minimal APIs, one endpoint group per feature | Fits "grouped by feature" with little ceremony; first-class OpenAPI and validation in .NET 10 |
| Built-in validation (`AddValidation`) | Request-shape checks need no extra library; business rules stay in Domain |
| JwtBearer + a Development-only token endpoint (`JsonWebTokenHandler`) | Ships with ASP.NET Core; the demo needs only Docker; one way to get tokens; no login code of our own; moving to a real identity provider is a configuration change |
| EF Core + Npgsql, `EFCore.NamingConventions` | Fixed stack; exact SQLSTATE and constraint names; snake_case keeps raw SQL readable |
| Exclusion constraints + `btree_gist` | The guarantee lives in the data |
| UUID v7 | Time-ordered, index-friendly, safe to expose |
| `Microsoft.AspNetCore.OpenApi` + Scalar | Built-in document; one-package interactive UI |
| OpenTelemetry SDK, OTLP exporter, `Npgsql.OpenTelemetry` | Vendor-neutral; Npgsql's instrumentation is stable, unlike EF Core's |
| .NET Aspire dashboard (compose) | One container shows logs, traces and metrics locally |
| xUnit v3 + Testcontainers.PostgreSql | Fixed; real PostgreSQL 17 is the only way to prove the constraints |

## 9. Observability

**Signals**

- **Traces:** ASP.NET Core, HttpClient and Npgsql instrumentation. An `appointments.book` span (source `ServiceScheduler`) carries the tags `dealership.id`, `service_type.id`, `booking.attempts` (INSERTs tried) and `booking.outcome` (`created`, `replayed`, `not_found`, `error` for an unexpected failure (the span status is also set to Error), or the problem code).
- **Metrics:** built-in ASP.NET Core and runtime metrics (including `http.server.request.duration` per route), plus a `ServiceScheduler` meter:
  - `scheduler.appointments.booked`
  - `scheduler.appointments.conflicts` (tag: reason)
  - `scheduler.appointments.cancelled`
  - `scheduler.booking.attempts` (counter: +1 per booking INSERT tried)
- **Logs:** `ILogger` through the OpenTelemetry provider, correlated with trace ids. Logs contain ids only: no names, emails, phones, VINs or tokens.
- **Health:** `/health/live` (process) and `/health/ready` (database reachable).

**Getting data to a hosted service.** The app uses the standard OTLP exporter, configured only through environment variables:

- `OTEL_EXPORTER_OTLP_ENDPOINT` and `OTEL_EXPORTER_OTLP_HEADERS` (the vendor's API key, read from a secret)
- `OTEL_SERVICE_NAME`
- `OTEL_RESOURCE_ATTRIBUTES=deployment.environment=prod`

Any OTLP-native backend (Grafana Cloud, Honeycomb, Datadog, Azure Monitor and others) works without code changes. Once there are several services, an OpenTelemetry Collector in between adds batching, retries and sampling. Locally, compose points the same variables at the Aspire dashboard.

**Production alerts**

| Alert | Condition (starting thresholds) |
|---|---|
| Error rate | 5xx responses > 1% of requests for 5 min |
| Slow bookings | p95 of `POST /appointments` > 500 ms for 10 min |
| Conflict spike | `conflicts` / `POST /appointments` request count (`http.server.request.duration` count for that route) > 30% for 15 min, or 3× the same hour last week. This signals a bad seed or config change, or a client retry storm |
| Database down | `/health/ready` failing, or Npgsql connection errors, for 2 min (page on-call) |

## 10. Testing

**Domain unit tests** (no I/O):

- the grid, the horizon, and bookings in the past
- the opening window, including DST change days in both demo zones and jobs that would cross closing time
- cancel rules
- `AvailabilityCalculator` with back-to-back edges
- request-hash stability

**API integration tests** use one PostgreSQL 17 container per run. Each test creates its own dealership, so no reset is needed. Tests get tokens from the same `DevTokenIssuer` the endpoint uses, so the claims can't drift.

- **Concurrency proof:** 20 parallel bookings for one slot, with one qualified technician → exactly one 201, nineteen 409s, one row.
- **Auto-assignment under contention:** 2 technicians, 2 bays, 6 parallel requests → exactly 2 bookings, on distinct technicians and distinct bays.
- **Idempotency:** 10 parallel requests with the same key → one row, and every response carries the same id. Same key with a different body → 422.
- **Constraint guard:** a raw overlapping INSERT fails with `23P01`. This proves the migration created the constraint.
- **Dev tokens:** in Development, `POST /dev/tokens/alice` returns a token that works on `GET /customers/me`, and an unknown user returns 404. With the environment set to Production (and an identity provider authority configured so startup succeeds), the route returns 404 and is absent from `/openapi/v1.json`.
- **Rules and scope:** cancel frees the slot; back-to-back bookings succeed; vehicle overlap → 409; each 422 code; missing token → 401; another customer's vehicle or another dealership → 404.

**CI (GitHub Actions)**

1. **build-test:** `dotnet format --verify-no-changes` → build (warnings as errors) → `dotnet ef migrations has-pending-model-changes` → tests (the runner has Docker for Testcontainers).
2. **compose-smoke:** `docker compose up --build --wait` → `curl -f http://localhost:8080/health/ready` → get a token from `/dev/tokens/alice` and call `GET /customers/me` → run `scripts/walkthrough.sh` twice (the second run proves reruns on a used database) → `docker compose down`. This proves the Docker-only demo works.

## 11. What could go wrong

| Risk | Mitigation |
|---|---|
| A later migration drops or changes an exclusion constraint | The constraint-guard test fails |
| The dev token endpoint or dev keys reach production | The route is mapped only in Development, and a test proves it is absent otherwise. The demo key appears only in `appsettings.Development.json` and the compose defaults. Outside Development, startup fails unless an identity provider authority is configured |
| Anyone on the network mints an admin token from the compose demo | Compose publishes the port on `127.0.0.1` only; the demo is not a deployment |
| A new status that should free capacity (e.g. no-show) | The constraint filter must change with it; a comment in the migration says so |
| DST gaps and overlaps | Requests carry offsets; windows are converted per date; a local time in a spring gap moves forward by the gap and a repeated autumn hour takes its first occurrence (`ZonedTime`); DST tests |
| The image lacks tzdata, so IANA zones don't resolve | Non-chiseled `aspnet:10.0` image; readiness resolves every dealership zone |
| Availability shows a slot that then returns 409 | Expected; the client refreshes availability |
| A burst for one slot | Each lost INSERT re-queries and takes the next free pair by name then id, so the burst fills every free pair; the rest get 409 `slot_unavailable` |
| Personal data in logs or traces | Ids only; no request-body logging |
| Concurrent migrations from several instances | EF Core's migration lock; in production, migrations run as a deploy step |

## 12. Scalability

The API is stateless and scales horizontally. PostgreSQL coordinates, by design. Constraint checks are GiST index probes per technician, bay or vehicle, so only requests for the same resource and time contend. A busy dealership books a few hundred jobs a day, so one primary serves thousands of dealerships. Next levers, in order:

- read replicas for availability
- caching the catalogue
- partitioning `appointments` by month
- sharding by dealership, since every constraint is local to one

## 13. Performance

- A booking costs about 9–10 indexed round trips (vehicle, idempotency key, dealership, service type, qualified-technician and suitable-bay counts, vehicle-busy, free technician, free bay) and one `INSERT … ON CONFLICT DO NOTHING`, plus a key re-check before any 409, with no long transaction.
- The constraint GiST indexes also serve the "is it free" queries.
- Availability is one query per resource set plus in-memory work over a few dozen resources and about 40 slots.
- Target: p95 under 100 ms on compose hardware, measured by the booking span.

## 14. Reliability

- The invariant lives in the database.
- Idempotency keys make client retries safe.
- Readiness gates traffic.
- Graceful shutdown drains requests.
- Compose healthchecks order startup.
- Backups belong to the hosting PostgreSQL service.

## 15. Maintainability

- Domain rules are framework-free and unit-tested.
- A feature change usually touches one folder.
- Migrations are in the repo.
- OpenAPI is generated from code, so it can't drift.
- Central package versions; warnings as errors; the formatter is enforced in CI.
- ProblemDetails codes are the stable contract for clients.

## 16. Next steps

1. **Identity:** an external identity provider (e.g. Entra ID, Auth0 or Keycloak) issuing the same role and scope claims, plus customer self-registration and login.
2. **Admin endpoints** for dealerships, hours, bays, technicians, skills and service types. A change that would invalidate future confirmed appointments is rejected until those appointments are handled.
3. Vehicle transfer between customers (`PATCH /vehicles/{id}`).
4. Check-in, complete and no-show; rescheduling; reassigning a technician's jobs.
5. Technician shifts, time off, and dealership holidays.
6. Several services in one appointment; least-loaded technician assignment.
7. Notifications through an outbox; an audit log; GDPR erasure and anonymisation.
8. Deployment target (container platform, managed PostgreSQL) and dashboards.
9. **Transient faults:** Npgsql's retrying execution strategy (`EnableRetryOnFailure`) for dropped connections and failovers; constraint violations stay non-transient, and the idempotency key keeps a retried booking single.

## 17. How AI was used in the design

