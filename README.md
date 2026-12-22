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

## Requirements and the tests that prove them

Domain unit tests are in `tests/ServiceScheduler.Domain.Tests`. API integration tests, which run against real PostgreSQL 17 through Testcontainers, are in `tests/ServiceScheduler.Api.Tests`.

| Requirement | Tests |
|---|---|
| No double-booking under concurrent requests | `BookingConcurrencyTests.Twenty_parallel_bookings_for_one_slot_give_exactly_one_201` |
| The database enforces it (exclusion constraints on technician, bay and vehicle) | `AppointmentConstraintTests.Overlapping_insert_for_same_technician_fails_with_23P01`<br>`AppointmentConstraintTests.Overlapping_insert_for_same_bay_fails_with_23P01`<br>`AppointmentConstraintTests.Overlapping_insert_for_same_vehicle_fails_with_23P01` |
| Automatic assignment of a free qualified technician and a suitable bay | `BookingConcurrencyTests.Six_parallel_requests_with_two_technicians_and_two_bays_book_exactly_two`<br>`BookAppointmentTests.Auto_assignment_picks_technicians_and_bays_in_name_order` |
| A service advisor may name a technician | `BookAppointmentTests.Advisor_books_with_named_technician`<br>`BookAppointmentTests.Named_unqualified_technician_returns_422_technician_not_qualified`<br>`BookAppointmentTests.Named_busy_technician_returns_409_technician_busy` |
| The exact start is booked or the API returns 409 | `BookAppointmentTests.Booking_taken_slot_returns_409_slot_unavailable` |
| A vehicle never has two overlapping appointments | `BookAppointmentTests.Overlapping_booking_for_same_vehicle_returns_409_vehicle_busy`<br>`BookAppointmentTests.Vehicle_busy_at_another_dealership_returns_409_vehicle_busy` |
| Back-to-back jobs are allowed (`[start, end)`) | `BookAppointmentTests.Back_to_back_bookings_on_one_technician_succeed`<br>`TimeRangeTests.Adjacent_ranges_do_not_overlap` |
| Retries never create duplicates | `BookingConcurrencyTests.Ten_parallel_requests_with_same_key_create_one_appointment`<br>`IdempotencyTests.Replay_with_same_key_and_body_returns_201_with_same_id_and_replayed_header`<br>`IdempotencyTests.Same_key_with_different_body_returns_422_idempotency_key_reused`<br>`IdempotencyTests.Key_is_not_consumed_by_a_409` |
| `Idempotency-Key` is required | `BookAppointmentTests.Missing_idempotency_key_returns_400_idempotency_key_missing` |
| 15-minute grid, no past starts, 90-day horizon, inside opening hours | `BookingRulesTests.Off_grid_start_is_not_on_grid`<br>`BookingRulesTests.Start_before_now_is_in_the_past`<br>`BookingRulesTests.Start_exactly_90_days_ahead_is_valid_and_one_slot_later_is_beyond_horizon`<br>`BookingRulesTests.Job_crossing_closing_is_outside_opening_hours`<br>`BookAppointmentTests.Rule_violations_return_422_with_code` |
| Local times follow the dealership's IANA zone, including DST change days | `BookingRulesTests.Opening_window_follows_DST_in_both_demo_zones`<br>`ZonedTimeTests.Local_time_in_spring_gap_moves_forward_by_the_gap`<br>`AvailabilityCalculatorTests.Calculator_follows_DST_on_the_monday_after_the_change` |
| Request times must carry an offset | `BookAppointmentTests.Start_time_without_offset_returns_400_validation_failed`<br>`OffsetRequiredDateTimeOffsetConverterTests.Rejects_times_without_offset` |
| A dealership that can never do the service returns 422 | `BookAppointmentTests.Dealership_without_qualified_technician_returns_422_service_not_offered`<br>`BookAppointmentTests.Dealership_without_suitable_bay_returns_422_service_not_offered` |
| Availability lists free start times | `AvailabilityEndpointTests.Availability_lists_free_starts_for_a_day`<br>`AvailabilityEndpointTests.Booked_slot_is_missing_and_back_to_back_start_is_listed`<br>`AvailabilityCalculatorTests.Start_is_free_when_any_technician_and_any_bay_are_free` |
| Cancelling frees the slot | `CancelAppointmentTests.Cancelled_slot_can_be_booked_again`<br>`AppointmentConstraintTests.Overlap_with_cancelled_appointment_is_allowed` |
| Cancel only before the start; repeating it changes nothing | `CancelAppointmentTests.Cancel_at_start_returns_422_appointment_already_started`<br>`CancelAppointmentTests.Repeated_cancel_returns_200_and_changes_nothing`<br>`CancelAppointmentTests.Ten_parallel_cancels_cancel_once`<br>`AppointmentCancelTests.Cancel_at_start_is_too_late` |
| Customers list and add their own vehicles | `VehicleEndpointTests.Customer_lists_own_vehicles`<br>`VehicleEndpointTests.Customer_adds_own_vehicle_with_uppercased_vin` |
| Service advisors find or create walk-in customers and their vehicles | `CustomerSearchTests.Advisor_creates_walk_in_customer`<br>`CustomerSearchTests.Search_by_email_ignores_case_and_whitespace`<br>`VehicleEndpointTests.Advisor_adds_vehicle_for_any_customer` |
| A VIN is unique | `VehicleEndpointTests.Registered_vin_returns_409_vehicle_already_registered`<br>`VehicleEndpointTests.Parallel_registrations_of_one_vin_give_one_201` |
| Day sheet and appointment lists by role | `ListAppointmentsTests.Advisor_day_sheet_lists_own_dealership_in_start_order`<br>`ListAppointmentsTests.Customer_lists_only_own_appointments`<br>`ListAppointmentsTests.Admin_lists_any_dealership` |
| A resource outside the caller's scope returns 404 | `BookAppointmentTests.Customer_booking_another_customers_vehicle_returns_404`<br>`BookAppointmentTests.Advisor_booking_at_other_dealership_returns_404`<br>`GetAppointmentTests.Other_customer_gets_404`<br>`CancelAppointmentTests.Advisor_of_other_dealership_cancel_returns_404` |
| JWT bearer authentication with roles | `AuthenticationTests.Missing_token_returns_401`<br>`AuthenticationTests.Token_signed_with_another_key_returns_401`<br>`AuthenticationTests.Advisor_token_on_customer_route_returns_403`<br>`ProductionAuthenticationTests.Production_rejects_dev_token` |
| `/dev/tokens` exists only in Development | `DevTokenEndpointTests.Dev_token_for_alice_works_on_customers_me`<br>`DevTokenEndpointTests.Unknown_seeded_user_returns_404`<br>`ProductionAuthenticationTests.Dev_tokens_route_is_absent_outside_development` |
| Traces and metrics carry ids only | `BookingTelemetryTests.Successful_booking_emits_span_with_ids_and_outcome`<br>`BookingTelemetryTests.Booking_metrics_count_bookings_attempts_and_conflicts`<br>`CustomerSearchTests.Customer_search_span_does_not_contain_email` |
| Errors are ProblemDetails without exception details | `UnhandledExceptionTests.Unhandled_exception_returns_500_problem_details_with_trace_id_and_no_exception_details` |
| Readiness reflects the database | `HealthEndpointTests.Ready_returns_503_and_live_stays_200_when_database_is_unreachable` |
| Demo data is seeded once | `DemoSeedTests.Seed_creates_the_demo_dealerships`<br>`DemoSeedTests.Seed_is_skipped_when_database_is_not_empty` |

## Project layout

```text
src/ServiceScheduler.Domain/           business rules; no ASP.NET Core, EF Core or Npgsql
  Scheduling/                          booking rules, availability, time zones
  Appointments/ Catalog/ Customers/    entities
src/ServiceScheduler.Api/
  Features/<Feature>/                  endpoints, contracts and handlers, one folder per feature
  Common/                              DbContext, migrations, seed, auth, telemetry, ProblemDetails, health
tests/ServiceScheduler.Domain.Tests/   unit tests, mirrors the Domain project
tests/ServiceScheduler.Api.Tests/      integration tests on PostgreSQL 17 (Testcontainers), mirrors the Api project
docs/DESIGN.md                         the design and the reasons behind it
requests/ scripts/                     .http requests and the walkthrough script
```

Where to start reading:

1. [docs/DESIGN.md](docs/DESIGN.md) sections 1 and 4: the decisions, and how a booking flows.
2. [BookingRules.cs](src/ServiceScheduler.Domain/Scheduling/BookingRules.cs): the grid, horizon and opening-hours rules.
3. [BookAppointment.cs](src/ServiceScheduler.Api/Features/Appointments/BookAppointment.cs): the booking handler, assignment and idempotency.
4. [AppointmentConstraints.cs](src/ServiceScheduler.Api/Common/Persistence/AppointmentConstraints.cs): the exclusion constraints that stop double-booking.
5. [BookingConcurrencyTests.cs](tests/ServiceScheduler.Api.Tests/Features/Appointments/BookingConcurrencyTests.cs): the parallel tests that prove it.

## Known limitations and next steps

- Tokens come only from `/dev/tokens`; there is no external identity provider yet.
- Dealerships, opening hours, bays, technicians and service types come only from seed data.
- One service per appointment, and assignment takes the first free technician and bay.
- Technicians work the dealership's hours; there are no shifts, time off or holidays.
- There is no rescheduling: cancel and book again.

The planned order of work is in [docs/DESIGN.md section 16](docs/DESIGN.md#16-next-steps), and the risks in [section 11](docs/DESIGN.md#11-what-could-go-wrong).

## AI Collaboration Narrative
