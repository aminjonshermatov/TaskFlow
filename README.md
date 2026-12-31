# TaskFlow

[![CI](https://github.com/aminjonshermatov/TaskFlow/actions/workflows/ci.yml/badge.svg?branch=master)](https://github.com/aminjonshermatov/TaskFlow/actions/workflows/ci.yml)

Распределённый исполнитель bash-задач: web-UI → Coordinator → RabbitMQ (MassTransit) → Worker-ы, состояние в PostgreSQL (EF Core, saga MassTransit), наблюдаемость через OpenTelemetry → Grafana.

Учебный проект: изучение C#/.NET после C++ на системе, устроенной «почти как в проде» — несколько координаторов и воркеров, saga, outbox/inbox, at-most-once/at-least-once, ретраи, отмена, live-логи, k8s.

## Документация

- **[Спецификация](docs/spec.md)** — архитектура, решения (ADR), схема БД, протокол, план работ. Источник истины.
- **Задачи** — [GitHub Issues](../../issues), по milestone на этап (M0 … M6, см. spec §12).
- **[Git workflow](docs/git-workflow.md)** — trunk-based: ветки, PR, squash merge, теги и контуры dev/prod.

## Стек

.NET 10 · ASP.NET Core (Minimal API, SSE) · EF Core + PostgreSQL · RabbitMQ 4 (quorum-очереди, Streams) · MassTransit 8 · OpenTelemetry → Grafana LGTM · Angular · Docker Compose · k3d (Kubernetes) · xUnit + Testcontainers

## Быстрый старт

Нужно: .NET SDK 10, Docker.

```bash
cp .env.example .env                                   # задать POSTGRES_PASSWORD
docker compose up postgres rabbitmq lgtm otel-collector migrator      # инфраструктура; сервисы — из IDE
docker compose --profile full up --scale worker=3      # всё в контейнерах
```

| Что | Где |
|---|---|
| API | http://localhost:8080 — шлюз (Caddy) перед всеми репликами координатора, адрес не меняется при рестартах; порт — `TASKFLOW_API_PORT` в `.env` (OpenAPI: `/openapi/v1.json`). Доступен только с этой машины (loopback) |
| Терминал попытки | кнопка «Терминал» в карточке запущенного job-а (спека §19); выключается настройкой `Terminal:Enabled=false` у координатора и воркера |
| API одной реплики | http://localhost:8081–8085: порт выбирается из диапазона при каждом старте, текущий — `docker compose port coordinator 8080`; для отладки и e2e-скриптов |
| Grafana | http://localhost:3000 |
| RabbitMQ management | http://localhost:15672 |

> Compose-файл приводится к этому виду в рамках этапа M0.

## Приёмка M1

Сценарий [`tests/e2e/m1_acceptance.py`](tests/e2e/m1_acceptance.py) проверяет критерии готовности M1 (spec §12) на системе, поднятой в compose.

Нужно: Linux с cgroup v2 и Docker с опцией `writable-cgroups` (проверено на 29.8; иначе воркер падает на старте, spec §6.3), Python 3.12+ (только стандартная библиотека).

```bash
docker compose --profile full down -v                        # чистое состояние
docker compose --profile full up -d --build --scale worker=3
tests/e2e/m1_acceptance.py
```

| # | Проверка |
|---|---|
| 1 | `echo hi` → `succeeded`; у попытки `exitCode = 0`, заполнены `workerId` и `finishedAt` |
| 2 | `startAt = now + 10 s` → `startedAt` попытки в пределах ±1 с от `startAt` |
| 3 | 10 параллельных `POST` с одним `Idempotency-Key` → один `201`, девять `200` с `Idempotent-Replayed: true`, один `id`, одна строка в `jobs` |
| 4 | `sleep 60` с `timeoutSeconds = 5` → `timed_out` не позже 16 с после создания |
| 5 | После `sleep 999 & echo started` и job-а из п. 4 в контейнере воркера нет процессов попытки (по `TASKFLOW_JOB_ID`) и удалена её cgroup |

Скрипт находит координатор сам (`docker compose port coordinator 8080`) и ждёт `/healthz/ready`, поэтому его можно запускать сразу после `up -d`. Код выхода `0` — все проверки прошли, `1` — хотя бы одна упала (причина — в выводе под строкой `FAIL`). Прогон занимает ~20 с.

| Параметр | По умолчанию | |
|---|---|---|
| `--base-url` | порт из `docker compose port` | URL координатора; проверки 3 и 5 всё равно смотрят в compose этого репозитория |
| `--ready-timeout` | 120 | секунд на публикацию порта и `/healthz/ready` |
| `--job-timeout` | 60 | секунд на завершение job-а |
| `--request-timeout` | 5 | секунд на HTTP-запрос |

Если job застрял: очередь `run-job` и её consumer-ы в RabbitMQ management, таблицы `jobs` / `job_attempts` / `outbox_message` в Postgres, логи сервисов в Grafana (Loki).

## Приёмка M2

Сценарий [`tests/e2e/m2_acceptance.py`](tests/e2e/m2_acceptance.py) проверяет критерии готовности M2 (spec §12): ретраи, хаос с воркерами и песочницу. Нужно то же, что для M1; общий код сценариев — в [`tests/e2e/acceptance.py`](tests/e2e/acceptance.py).

```bash
docker compose --profile full down -v
docker compose --profile full up -d --build --scale worker=3
tests/e2e/m2_acceptance.py
```

| # | Проверка |
|---|---|
| 1 | `exit 1`, `maxAttempts 3`, `retryOn [failed]`, `backoffSeconds 2` → три попытки `failed`, между `finishedAt` и следующим `startedAt` ≥ 2 с |
| 2 | `docker kill` воркера посреди `sleep 30`, `maxAttempts 2`, `retryOn [lost]` → попытка 1 `lost`, попытка 2 `succeeded` |
| 3 | то же с `maxAttempts 1` → `lost`; по логам воркеров команда стартовала ровно один раз |
| 4 | `docker network disconnect` воркера посреди `sleep 300` → процессы и cgroup попытки исчезают (self-fencing), job → `lost` |
| 5a | `docker stop` воркера посреди `sleep 5` → `succeeded`, код выхода контейнера 0 |
| 5b | `docker stop` воркера посреди `sleep 300` → `failed`, `error = worker_shutdown` не позже 40 с, код выхода 0 (не 137) |
| 6 | песочница (по коду выхода job-а): видны только процессы job-а, запись вне workdir и `/tmp` запрещена, `curl` до координатора работает |

Хаос-проверки идут по одной: каждая ждёт финала своего job-а и возвращает воркеры (сеть, `up -d --scale worker=3`, три consumer-а у `run-job`) в `finally`, поэтому упавшая проверка не ломает следующие. Прогон занимает ~2 мин: дольше всего проверка 4 — тихий обрыв обе стороны замечают за ~3 интервала heartbeat (spec §13). Параметры — те же, что у M1.

## Приёмка M3

Сценарий [`tests/e2e/m3_acceptance.py`](tests/e2e/m3_acceptance.py) проверяет критерии готовности M3 (spec §12): отмену, логи (live, история, архив), поток событий и список воркеров. Нужно то же, что для M1.

```bash
docker compose --profile full down -v
docker compose --profile full up -d --build --scale worker=3
tests/e2e/m3_acceptance.py
```

| # | Проверка |
|---|---|
| 1 | cancel запущенного `sleep 60` → cgroup попытки пуста и статус `canceled` не позже 2 с после ответа `202`; у попытки `result = canceled` |
| 2 | cancel `scheduled` job-а (`startAt` через 60 с) → `canceled`, `attempts: []`; повторный cancel → `409` |
| 3 | `sleep 5; exit 1`, `maxAttempts 3`, `retryOn [failed]`, cancel посреди первой попытки → `canceled`, второй попытки нет |
| 4 | cancel `trap '' TERM; sleep 60` → `canceled` через kill grace (10 с) + `cgroup.kill` (окно 9–16 с: быстрее — значит, SIGTERM не игнорировался), cgroup пуста |
| 5 | SSE логов, подключение до старта `echo a; sleep 2; echo b`: `a` < 1 с после `startedAt`, `b` позже `a` на ~2 с, затем `end` (`succeeded`, `completed`) и поток закрывается сам |
| 6 | завершённый job: история — все строки (stdout и stderr), SSE → сразу только `end`; job с ретраем — строки обеих попыток |
| 7 | `/api/events/stream`, открытый до `POST`: `job-updated` со всеми статусами job-а (`scheduled`, `queued`, `running`, `succeeded`; порядок не проверяется — spec §3.2) |
| 8 | 500 строк, история страницами по 50 → 10 страниц, `seq` 0..499 по одному разу, от старых к новым |
| 9 | подключение посреди «болтливого» job-а: история + SSE покрывают все `seq` без дыр на стыке |
| 10 | `docker compose restart coordinator` посреди вывода → job `succeeded`, в архиве каждая строка ровно один раз |
| 11 | `/api/workers` показывает 3 воркера; `docker kill` одного → он пропадает за ≤ 20 с; затем воркеры возвращаются (`--scale worker=3`) |

Проверки 10 и 11 меняют стек (рестарт координатора — порт реплики в диапазоне 8081–8085 может смениться, сценарий находит его заново; убитый воркер поднимается обратно), поэтому они последние. Прогон занимает ~65 с, из них ~10 с — проверка 4 (kill grace) и ~15 с — проверка 11 (heartbeat 5 с + окно «живой» 15 с). Параметры — те же, что у M1. В CI сценарий идёт в джобе `e2e` после M1 и M2, на том же стеке.

## Приёмка M4 (UI)

Сценарий Playwright в [`ui/taskflow-ui/e2e/`](ui/taskflow-ui/e2e/) проходит M1–M3 мышкой через UI (spec §12). Только локально: в CI не запускается (spec §10.4).

```bash
docker compose --profile full up -d --build --scale worker=3
cd ui/taskflow-ui
npx playwright install chromium   # один раз
npm run e2e
```

`npm run e2e` сам поднимает `ng serve` (или берёт уже запущенный на `:4200`) и проверяет перед стартом, что API на `http://localhost:8080` отвечает и живых воркеров ровно 3. Против UI из шлюза compose (после `up --build`): `E2E_BASE_URL=http://localhost:8080/ru npm run e2e`. При падении в `test-results/` остаются скриншот и трейс (`npx playwright show-trace …/trace.zip`), отчёт — `playwright-report/`.

| # | Сценарий |
|---|---|
| 1 | New job `echo hi` → карточка `succeeded`, строка `hi` в терминале; в открытом в другой вкладке списке job появляется без перезагрузки |
| 2 | `startAt` через 10 с → `scheduled`, `running`, `succeeded` на той же странице, без перезагрузки |
| 3 | at-least-once, `exit 1`, 2 попытки, `retryOn failed` → `failed`, две попытки в таблице и две вкладки логов |
| 4 | `sleep 60` → «Отменить» → `canceled` за ≤ 2 с, кнопка пропала |
| 5 | отложенный на 60 с → «Отменить» → `canceled`, попыток нет |
| 6 | фильтр списка по статусу меняет адрес (`?status=failed`), ссылка с фильтром открывается с ним |
| 7 | 600 строк вывода, перезагрузка карточки завершённого job-а, прокрутка вверх до истории и вниз до конца → каждая строка ровно один раз |
| 8 | карточка перезагружена посреди вывода (400 строк): история и live сходятся на стыке — каждая строка ровно один раз |
| 9 | Workers: 3 воркера; `docker pause` одного → 2 за ≤ 20 с; `docker unpause` → снова 3 |

Сценарии идут по порядку, по одному. Девятый меняет состав воркеров, поэтому он последний; воркер снимается с паузы в `afterEach` (и при таймауте), а global setup перед прогоном снимает паузу, оставшуюся от оборванного прогона, и ждёт 3 воркера до 30 с. Воркер ставится на паузу, а не убивается: у него `restart: unless-stopped`, и после `docker kill` Docker сразу поднимает контейнер с тем же именем — список не успевает уменьшиться. Пауза — тот же «воркер перестал слать heartbeat», без перезапуска. Прогон занимает ~1 мин плюс первый старт `ng serve`.

## Песочница bwrap (M2)

Команды job-ов запускаются в `bwrap` (spec §6.3): нужны непривилегированные user namespaces и немаскированный `/proc`.

**В compose** всё уже настроено в `compose.yaml` у сервиса `worker` (свой seccomp-профиль [`deploy/compose/seccomp/worker-bwrap.json`](deploy/compose/seccomp/README.md), `apparmor=unconfined`, `systempaths=unconfined`; зачем каждый — в комментариях). Проверка:

```bash
docker compose exec -T worker bash -s < tests/e2e/sandbox_smoke.sh
docker compose exec -T worker bash -s < tests/e2e/job_tools_smoke.sh
```

**Воркер на хосте** (из IDE или терминала): установить `bubblewrap` и разрешить ему user namespaces.

- Ubuntu 23.10+ ограничивает user namespaces (`sysctl kernel.apparmor_restrict_unprivileged_userns` = `1`). Если в `/etc/apparmor.d/` есть профиль `bwrap-userns-restrict` (пакет `apparmor`), `bwrap` работает без настройки. Если нет — `sudo sysctl -w kernel.apparmor_restrict_unprivileged_userns=0` (снимает ограничение для всей машины; постоянно — файлом в `/etc/sysctl.d/`).
- Проверка (каталог не под `/tmp`: песочница монтирует свой `/tmp`):

```bash
SANDBOX_ROOT=$(mktemp -d -p "$HOME") tests/e2e/sandbox_smoke.sh
```

## Структура (после M0)

```
src/
  TaskFlow.Coordinator/     REST API, Dispatcher, saga JobStateMachine
  TaskFlow.Worker/          выполнение job-ов
  TaskFlow.Contracts/       сообщения, имя stream-а логов
  TaskFlow.Persistence/     EF Core: DbContext, сущности, миграции
  TaskFlow.Migrator/        миграции БД + создание stream-а логов
  TaskFlow.ServiceDefaults/ OpenTelemetry, health checks
tests/
ui/taskflow-ui/
deploy/
docs/
```

## Работа с Claude

В репозитории лежит конфигурация для Claude Code (в т.ч. плагина для JetBrains Rider):

- [`CLAUDE.md`](CLAUDE.md) — контекст проекта и правила: Claude по умолчанию ментор и ревьюер, код пишет автор.
- `.claude/skills/` — команды:
  - `/brief <issue>` — разбор задачи: план, что изучить, подводные камни, как проверить
  - `/hint <1|2|3> <вопрос>` — подсказка нужного уровня, без готового решения
  - `/mentor-review [путь|ветка]` — ревью кода (C#-идиомы, привычки из C++, соответствие спеке)
  - `/explain-cs <понятие>` — объяснение концепции C# через C++
  - `/spec-update <изменение>` — согласованная правка спеки с версией и changelog
- `.claude/settings.json` — разрешения и hooks:
  - запрет правки уже закоммиченных миграций EF Core (они append-only);
  - форматирование `.cs`-файлов после правок Claude (`dotnet format whitespace`).

Hooks используют `jq`; без него они просто ничего не делают.

Личные настройки — в `.claude/settings.local.json` и `CLAUDE.local.md` (в `.gitignore`).
