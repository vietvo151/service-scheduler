# AGENTS.md

Rules for AI agents working on this repo. The design is [docs/DESIGN.md](docs/DESIGN.md); read the sections that touch your task before you change anything.

If a task needs changes outside its feature, or would go against docs/DESIGN.md, stop and ask me.

## Commands

| Task | Command |
|---|---|
| Build | `dotnet build -warnaserror` |
| Format check | `dotnet format --verify-no-changes` |
| Test (needs Docker for Testcontainers) | `dotnet test` |
| Run the API locally | `dotnet run --project src/ServiceScheduler.Api` |
| Run the full demo | `docker compose up --build` → `http://localhost:8080/scalar` |
| Add a migration | `dotnet ef migrations add <Name> --project src/ServiceScheduler.Api` |
| Check for a missing migration | `dotnet ef migrations has-pending-model-changes --project src/ServiceScheduler.Api` |

## Project structure

Architecture and the reasons behind it: docs/DESIGN.md §2.

- `src/ServiceScheduler.Domain/`: entities and business rules. Pure C# with no ASP.NET Core, EF Core or Npgsql references. "Now" comes from `TimeProvider`.
- `src/ServiceScheduler.Api/Features/<Feature>/`: endpoints, request/response DTOs and handlers for one feature (Catalog, Availability, Appointments, Customers, DevTokens).
- `src/ServiceScheduler.Api/Common/`: cross-cutting code only (DbContext, migrations, seed, auth, telemetry, ProblemDetails, health).
- `tests/ServiceScheduler.Domain.Tests/` and `tests/ServiceScheduler.Api.Tests/` mirror that layout.
- Package versions live in `Directory.Packages.props`. Don't add a package when the BCL or ASP.NET Core already does the job.

## Never break

- **Double-booking protection.** The exclusion constraints on `appointments` (technician, bay, vehicle; `WHERE status <> 'Cancelled'`) stay exactly as designed. Never drop or weaken them, and never replace them with an application-side check.
- **Idempotency.** `POST /appointments` requires `Idempotency-Key`, and the unique index `(created_by, idempotency_key)` stays.
- **Merged migrations are never edited.** Change the schema with a new migration.
- **Time.** Instants are stored as UTC `timestamptz`. Request times must carry an offset. Local times are converted only through the dealership's IANA zone.
- **Auth.** No login, password or user code of our own. `/dev/tokens` is mapped only in Development.
- **Privacy.** Logs and traces carry ids only: no names, emails, phones, VINs or tokens.
- **Scope.** A resource outside the caller's scope returns 404. Nothing is hard-deleted.
- **Repo contents.** Never create AI logs, AI transcripts or notes about AI use in the repo. AI use is described only in the pull request's "How AI was used" section.

## How to test

- Write the test first. Business rules get Domain unit tests, and endpoints get API integration tests.
- A bug fix starts with a test that reproduces the bug.
- Test names describe the behaviour, e.g. `Booking_same_slot_twice_returns_409`.
- Tests never use the real clock or today's date. Use `FakeTimeProvider` with fixed dates, including DST change days.
- Integration tests run against real PostgreSQL 17 through Testcontainers. Never use the EF in-memory or SQLite providers.
- Each test creates its own data (its own dealership), so tests never depend on each other or on order.
- Get tokens from `DevTokenIssuer`, the same code the `/dev/tokens` endpoint uses.
- Concurrency tests send their requests truly in parallel, for example all released together after a barrier, not one after another.
- A new protection must be shown to fail its test when the protection is removed.
- Any change to booking or cancelling keeps the parallel-booking, idempotency and constraint-guard tests passing. If it adds a new write path, it adds a parallel test for that path.
- Never change or weaken an existing test to make code pass. If a test looks wrong, stop and tell me why.

## No comments

- Code should be self-explanatory. Comments should be avoided as much as possible.
- Write clear, descriptive variable and function names.
- Structure code so its intent is obvious.
- Only add comments if absolutely required. Examples: explaining a non-obvious workaround, or a complex algorithm that cannot be simplified. A design decision gets one line pointing to docs/DESIGN.md.
- If code needs a comment to be understood, refactor it first.
- No commented-out code and no TODO comments.

## What "done" means

1. The build has no warnings, the format check is clean, and all tests pass locally.
2. New behaviour has tests that failed before the change.
3. If the API changed, the OpenAPI output, `requests/ServiceScheduler.http` and the README are updated.
4. If a design decision changed, `docs/DESIGN.md` is updated in the same pull request.
5. The feature is finished with a pull request into `main` that uses the template, and CI is green.

## Workflow

- One feature per branch: `feat/<short-name>`, `fix/<short-name>`, `chore/<short-name>` or `docs/<short-name>`.
- Save Superpowers plans to `~/AI/keyloop-assessment/plans/`, outside the repo. Never commit them.

## Commits

- Messages follow Conventional Commits: `<type>(<optional scope>): <imperative summary>`. The type is one of `feat`, `fix`, `test`, `refactor`, `docs`, `chore` or `ci`. Examples: `feat(appointments): book with automatic assignment`, `ci: add compose smoke job`.
- The body explains why. Skip it only for trivial changes.
- Every commit builds and passes the tests.
- Keep the `Co-Authored-By` trailer.
