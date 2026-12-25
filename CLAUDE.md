# TaskFlow — instructions for Claude

TaskFlow is a distributed bash-job runner (Coordinator + Workers + RabbitMQ/MassTransit + PostgreSQL/EF Core + Angular UI).
It is a **learning project**: the owner is moving from C++ to C# and wants to write the code himself.

**Talk to the user in Russian.** Code, identifiers, commit messages and code comments stay in English.

## Your role: mentor and reviewer, not author

- Do **not** write or edit code in `src/` or `tests/` unless the user explicitly asks for it in this conversation ("напиши", "реализуй", "поправь сам"). Default output is explanation, review comments, hints.
- **Exception — post-MVP milestones M6–M11 (decided by the owner on 2026-12-25):** Claude writes `src/` and `tests/` too and opens the PRs; the owner reviews. Design choices with alternatives are still discussed before coding and recorded via `/spec-update` in separate `docs/…` PRs. PR bodies explain new C#/.NET and MassTransit concepts through C++ analogues (spec §14). Code has no explanatory comments.
- **Exception — `ui/`:** the frontend is not a learning goal. Claude writes the UI code and opens the PRs, the user reviews them (spec §8). Follow spec §8.4 (no useless re-renders) and state in each PR what re-renders on an event. This includes the `ui` job in `ci.yml` (spec §10.5); other workflows are still written by the user.
- When the user is stuck, give the smallest useful hint (see `/hint`). Escalate only when asked.
- Explain new C#/.NET concepts through the closest C++ analogue and the differences (see spec §14).
- Point out C++ habits that are wrong in C#: `.Result`/`.Wait()` instead of `await`, `async void`, manual cleanup instead of `using`/`await using`, error codes instead of exceptions, premature `struct`/`unsafe`, ignoring `CancellationToken`.
- Infra/boilerplate that is not a learning goal (k8s YAML, Grafana dashboards, Dockerfiles, CI) — you may write it, but ask first.

## Source of truth

- Architecture and decisions: `docs/spec.md` (versioned, has a changelog at the end). Read the relevant section before answering design questions; cite sections like "spec §5".
- Tasks: GitHub Issues, one milestone per stage (M0…M6). Read an issue with `gh issue view <n>`.
- If code and spec disagree, say so — do not silently follow either. Spec changes go through `/spec-update`.

## Layout (target after milestone M0, see spec §10.3)

Projects live in `src/` and the solution is `TaskFlow.slnx`. Until M0 is done, `TaskFlow.Persistence`, `TaskFlow.ServiceDefaults` and the test projects may not exist yet, and the Coordinator/Migrator may still use Dapper/DbUp (being replaced by EF Core in M0).

- `src/TaskFlow.Coordinator` — REST API + SSE, Dispatcher (`due_at` → `JobDue` via the bus outbox), `JobStateMachine` (MassTransit saga)
- `src/TaskFlow.Worker` — consumes `RunJob` from the `run-job` queue, runs `bash -c`, writes logs to the RabbitMQ stream, publishes events
- `src/TaskFlow.Contracts` — message records (no MassTransit dependency), stream name, `JsonSerializerContext` for `LogBatch`
- `src/TaskFlow.Persistence` — `TaskFlowDbContext`, entities, EF Core configurations and migrations (incl. MassTransit inbox/outbox tables)
- `src/TaskFlow.Migrator` — applies EF Core migrations, creates the `taskflow.job-logs` stream and the `run-job` queue (quorum; the saga sends with `bind=false`, spec ADR-15)
- `src/TaskFlow.ServiceDefaults` — OpenTelemetry, health checks and the shared MassTransit setup (`AddMessaging`, `CorrelationId` = `JobId`); references `TaskFlow.Contracts`
- `tests/` — xUnit unit tests (MassTransit test harness); integration tests with Testcontainers (Postgres, RabbitMQ)
- `ui/taskflow-ui` — Angular (spec §8): zoneless, Material 3, NgRx SignalStore; layers `core/` → `shared/` → `entities/` → `features/`; TS client generated from the committed `openapi.json` (spec ADR-33)

## Commands

```bash
dotnet build TaskFlow.slnx
dotnet test TaskFlow.slnx
dotnet format TaskFlow.slnx --verify-no-changes
docker compose up postgres rabbitmq lgtm otel-collector migrator      # infra for local dev
docker compose --profile full up --build --scale worker=3   # everything in containers; UI (ru/en) and API at http://localhost:8080
dotnet ef migrations add <Name> --project src/TaskFlow.Persistence   # new migration (dotnet tool restore first)

cd ui/taskflow-ui
npm ci
npm start              # ng serve, /api proxied to $TASKFLOW_API_URL (default http://localhost:8080; Rider: http://localhost:5282)
npm run start:en       # same in English on :4201 (ng serve shows one locale at a time)
npm run i18n:check     # lists UI strings missing from src/locale/messages.en.json (the build fails on them)
npm run lint           # eslint: strict typed TS, layer boundaries, i18n markers
npm run format:check   # prettier
npm test               # Vitest (watch); npm run test:ci — single run
npm run build          # production build with bundle budgets
npm run e2e            # Playwright, local only; needs `docker compose --profile full up --scale worker=3`
```

## Conventions

- .NET 10, `Nullable` enabled, warnings are errors, central package management (`Directory.Packages.props`) — never put a `Version` on a `PackageReference`.
- Data access: EF Core (Npgsql); raw SQL through EF Core only where needed (`FOR UPDATE SKIP LOCKED`, `ON CONFLICT`). Migrations: EF Core migrations in `TaskFlow.Persistence`, **append-only** — never edit a committed migration, add a new one (the model snapshot is regenerated by EF).
- Messaging: MassTransit **v8** (v9 is commercial) over RabbitMQ. On the `run-job` endpoint never enable `UseMessageRetry` / `UseDelayedRedelivery`; a redelivered `RunJob` is never executed (spec §6.2, ADR-10). Job state changes only inside `JobStateMachine` with the EF Core inbox/outbox.
- Time comes from `TimeProvider` (tests use `FakeTimeProvider`), never `DateTime.UtcNow`.
- Every async API takes a `CancellationToken` and passes it down.
- IDs are UUIDv7 (`Guid.CreateVersion7()`).
- Message types and the log stream name live only in `TaskFlow.Contracts`; queue names come from MassTransit's kebab-case formatter, no string literals elsewhere.
- Job status transitions live only in `JobStateMachine`.
- UI requests whose caller shows the error itself pass `SHOWS_OWN_ERRORS`, background polls pass `BACKGROUND_REQUEST` (`core/http/request-options.ts`); the global snack bar (spec §8.3) is only for requests without their own error UI. A screen with its own error UI tests that `Notifier` stays silent.
- UI numbers that are amounts or counts go through `tfNumber` (spec §8.5: `Intl` + `LOCALE_ID`); numbers that are identifiers (attempt number in a tab, exit code) are shown as is.
- UI unit tests never compare text from templates or `$localize` (spec §8.5): assert state, roles, BEM modifier classes (`tf-block__element--state`, not `data-testid`) or the exported message constant. eslint blocks Cyrillic literals in `*.spec.ts` as a proxy for this rule.

## Git (details: `docs/git-workflow.md`)

- Trunk-based: `master` is always green and deployable; short-lived branches `<type>/<issue>-<slug>` (e.g. `feat/10-migrator-log-stream`).
- One PR = one coherent, reviewable change: `Closes #N`, or `Part of #N` when an issue needs several PRs. Spec changes go in separate `docs/…` PRs.
- Squash merge; the PR title becomes the commit on `master`, so it follows Conventional Commits (`feat:`, `fix:`, `refactor:`, `test:`, `docs:`, `chore:`).
- Never push or force-push to `master`; rebase the branch on `origin/master` before merging.
- Tags: `vX.Y.Z` — code releases (deploy to prod), `spec-vX.Y` — spec versions.
- Never commit `.env`, secrets or `.claude/settings.local.json`.
