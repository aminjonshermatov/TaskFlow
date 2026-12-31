# TaskFlow — спецификация (v1.60)

> **Статус: утверждена, 2026-11-19** (v1.2 — брокер RabbitMQ + MassTransit, хранение на EF Core; v1.3 — флаги `RetryOn`; v1.4 — события попытки не по порядку; v1.5 — процесс job-а в cgroup v2, песочница bwrap; v1.6 — очередь `run-job` объявляет Migrator, права воркера в compose; v1.7 — `startAt` в прошлом приводится к времени создания, уточнения `POST /api/jobs`; v1.7.1 — `GET /api/jobs`: курсор и ответ, ошибки, строгие числа в JSON; v1.8 — данные попытки только в `job_attempts`, с M1; v1.9 — опоздавшие события попытки, self-fencing, границы полей `POST /api/jobs`, graceful shutdown в DoD M2; v1.10 — дедлайн shutdown-а, права и флаги песочницы bwrap, сигнал и время self-fencing по итогам M2; v1.11 — решения M3: cancel отменяет ретрай, `canceled` в правилах опоздавших событий, конец потока логов (`LogBatch.IsLast`), логи job-ов — best-effort, серверная фильтрация stream-а по `JobId`, heartbeat-ы воркеров по часам координатора и с TTL, keep-alive и медленные подписчики SSE, `JobStatusChanged(scheduled)` от API, уточнённый DoD M3, подключение клиента stream в контейнерах и тестах; v1.12 — отмена на воркере: запомненные отмены с TTL, приоритет причин остановки попытки, `worker-control-*` — exclusive-очередь; v1.13 — путь логов воркера по итогам замеров: буфер под одной блокировкой, несколько пачек в полёте, `LogLine` — struct, лимит сообщения stream-а; v1.14 — архив логов job-ов в Postgres (7 дней), история страницами, SSE логов — только хвост и live; v1.15 — итоги M3 по SSE логов и архиву: keep-alive событием `ping`, заголовки отправляются сразу, «хвост» архива по индексу, недоступный stream не закрывает поток, отвергнутые Postgres пачки пропускаются; v1.16 — один поток событий на все job-ы (ADR-31), после разрыва с брокером SSE-подключения закрываются; v1.17 — heartbeat-ы воркеров: запись «последний побеждает», настройки, порядок списка; v1.18 — self-fencing: опрос состояния канала и соединения в дополнение к событию; v1.19 — решения M4 по UI: стек и слои, общий кеш job-ов на NgRx SignalStore, правила производительности, `openapi.json` в репозитории, i18n на `@angular/localize`, подготовка к DAG; v1.19.1 — адрес dev-прокси UI задаётся переменной `TASKFLOW_API_URL`; v1.19.2 — где лежит `openapi.json`, как он генерируется при сборке, что в нём описано; v1.19.3 — имена SSE-событий в OpenAPI (`x-sse-events`), `provideHttpClient` без `withFetch`; v1.19.4 — стабильный адрес API в compose через шлюз; v1.20 — итоги M4 по UI: строки вне фильтра и плашки списка, вкладки попыток в логах, настройки редактора, тема между вкладками, тесты без переводимого текста; v1.21 — английская версия UI, переключатель языка, обе локали в compose раздаёт шлюз; v1.22 — трейсы через Dispatcher: контекст `POST` хранится в `jobs.trace_parent`, у каждой попытки свой трейс с link на него; единый OTel Collector — единственная точка входа телеметрии; v1.23 — heartbeat-ы воркеров не трейсятся (sampler корня); v1.23.1 — уточнения по итогам #161: фильтр Npgsql, где стоит `taskflow.job.id`, `OTEL_TRACES_SAMPLER`, без телеметрии MassTransit; v1.24 — семантика метрик job-ов, метрики saga до `COMMIT` (ADR-37); v1.25 — метрики из Postgres для алертов; v1.26 — алерты как правила Prometheus с тестами `promtool` (ADR-38); v1.27 — итоги M5: saga обрабатывает сообщения одного job-а по очереди (ADR-39), источники и дашборд дежурного, тексты ошибок API на английском; v1.28 — трейсы из браузера: OTel Web SDK, спан в interceptor-е (ADR-40); v1.29 — итоги приёмки M5: Jaeger не берём, повтор `40001` между координаторами на живом стенде, пустой блок Tempo ломает поиск; v1.30 — имя, описание и теги job-а, поиск и фильтры списка (ADR-41), шаблон команды, вид терминала, копирование и скачивание логов, часовой пояс в подсказках; v1.30.1 — описание и попытки job-а держит карточка, а не общий кеш; v1.30.2 — форма начинается с имени, описания и тегов, команда в карточке прокручивается; v1.31 — план после MVP: вехи M6–M11 до кластера, k3d — M12; v1.32 — MassTransit остаётся на v8 (ADR-42); v1.33 — сторож просроченных попыток (ADR-43); v1.34 — проверка у saga перед стартом попытки, запомненные отмены на воркере убраны (ADR-44); v1.35 — как повторяются `40001` между координаторами; v1.36 — итоги приёмки M6, `JobsStuckRunning` с `for: 2m`, сервер не повторяет `POST /api/jobs`; v1.37 — DAG (M7): run-ы, разблокировка детей командами (ADR-45), граф в UI (ADR-46); v1.38 — правила запуска `any_success` и `any_done`; v1.38.1 — воркер раскладки графа — готовый файл elkjs, условие запуска и зависимости задачи в панели run-а, пример run-а с таймаутами; v1.39 — ручной повтор job-а и задачи run-а (ADR-47); v1.39.1 — повторный запрос ручного повтора: `409` или игнор в saga; v1.40 — транзакции saga на `ReadCommitted`, связанные строки — отдельными запросами после блокировки (ADR-48); v1.40.1 — масштаб графа run-а, развёрнутый режим, короткие названия правил запуска; v1.41 — M8: ресурсы (MinIO, входы и выходы job-а, передача вывода в run-е, ADR-49) и cron-триггеры (ADR-50), шаблоны — M9, вехи дальше сдвинуты; v1.41.1 — S3-хранилище — SeaweedFS вместо MinIO (образы MinIO больше не публикуются); v1.41.2 — ключи SeaweedFS из переменных окружения, UI хранилища только на loopback, клиент S3 в `TaskFlow.Persistence/Storage`, метрики и алерты хранилища; v1.42 — байты клиентов идут в хранилище напрямую по presigned URL, `sha256` проверяет хранилище; v1.42.1 — уточнения по входам и выходам job-а; v1.42.2 — воркер и ресурсы: флаг `RunJob.UsesResources`, параллельные передачи; v1.42.3 — передача вывода в run-е: хранение правила и выходов, отсутствующий выход в `$TASKFLOW_INPUTS`, незавершённые родители; v1.42.4 — UI ресурсов: поиск по имени, SHA-256 и tar каталога в Web Worker, `withXhr()`; v1.43 — ресурс всегда `tar` со списком файлов, без `kind`; вход распаковывается в каталог (по умолчанию `inputs/`), конфликты файлов — при создании; v1.43.1 — уточнения по cron-триггерам: время догоняющего срабатывания, `startAt`, неудачные срабатывания, `PUT`/`resume`, удаление, лимит; v1.43.2 — предпросмотр расписания (`POST /api/triggers/preview`) и страница «Расписания»; v1.44 — M9: шаблоны run-ов с неизменяемыми версиями, параметры — переменными окружения, редактор графа на своём SVG, триггер шаблона (§18, ADR-51); v1.44.1 — `PATCH` шаблона: пустое описание очищает его; лимиты шаблонов и триггеров — мягкие; v1.44.2 — UI шаблонов: фильтр `GET /api/runs?templateId=`, ошибки сервера в редакторе — у узла и в панели задачи; v1.44.3 — редактор: несколько выбранных задач, копия шаблона, рёбра кривыми; в форме расписания новый триггер вида run (JSON) не создаётся; v1.45 — параметры job-а и задачи (`params` в `POST /api/jobs` и в задачах run-а и шаблона), значение задачи главнее одноимённого параметра шаблона; v1.46 — шаблон не удаляется, а уходит в архив: страница и версии доступны, запуск, правка и расписания — нет, имя освобождается; лимитов числа шаблонов и версий нет; v1.47 — терминал попытки: bash в песочнице запущенного job-а, в M10 (§19, ADR-52); v1.48 — слоты воркера: до 4 попыток одновременно (ADR-53); v1.49 — лимиты памяти и CPU попытки, результат `out_of_memory` (ADR-54); v1.50 — лимиты воркеров и попытки видны в UI (ADR-54), копирование задач в редакторе шаблона; v1.51 — кеш ресурсов на воркере (§17.2, ADR-55); v1.52 — инструменты разработчика и данных в образе воркера (ADR-56); v1.53 — логи старше 7 дней в S3-хранилище (ADR-57); v1.54 — вход терминала в песочницу проверен в контейнере: `setns` в профиле seccomp, два шага `nsenter` (§19.2); v1.57 — песочница упавшей попытки хранится для отладки (§19.6, ADR-58); v1.58 — пауза запущенной попытки (§19.7, ADR-59); v1.59 — приоритет job-а и run-а (§4.1, §5.4, §7, ADR-60); см. «История изменений»). Базовая версия для реализации MVP. Новые фичи и изменения — следующими версиями.
> Цель проекта — изучить C#/.NET (переход с C++) на реалистичной распределённой системе, местами «как в проде». С v1.2 стек брокера и доступа к данным совпадает с рабочим: RabbitMQ + MassTransit + EF Core.

---

## 1. Что строим

TaskFlow — распределённый планировщик shell-задач. Пользователь в web-UI создаёт **job**: bash-команду, время старта (`start_at`), таймаут и политику ретраев. Система в нужный момент отдаёт job одному из воркеров. Воркер выполняет команду в изолированном процессе, стримит логи и сообщает результат. Координаторов и воркеров может быть сколько угодно, и любой из них может упасть в любой момент.

### 1.1. Входит в MVP

| # | Возможность |
|---|---|
| F1 | Создать job: `command`, `start_at` (по умолчанию «сейчас»), `timeout`, `retry` |
| F2 | Отложенный запуск по `start_at` (точность ≈ 1 с) |
| F3 | Выполнение `bash -c` в отдельном процессе внутри пода воркера, с таймаутом; все процессы попытки — в своей cgroup v2 и гарантированно убиваются; с M2 — в песочнице bwrap (§6.3) |
| F4 | Политика ретраев **на уровне job** (`max_attempts`, `retry_on` — любой набор из `lost`, `failed`, `timed_out`, `backoff`) |
| F5 | Если воркер умер посреди job-а, это обнаруживается автоматически, и job ретраится или помечается `lost` |
| F6 | Отмена job-а (cancel), и ожидающего, и уже запущенного |
| F7 | Live-tail stdout/stderr в UI (SSE); логи живут в RabbitMQ Stream 24 ч |
| F8 | Список job-ов, карточка job-а с историей попыток, список живых воркеров |
| F9 | N координаторов + M воркеров одновременно, без единой точки отказа в коде |
| F10 | Метрики, трейсы и логи сервисов через OpenTelemetry → Grafana LGTM |
| F11 | Идемпотентное создание: повторный `POST` с тем же `Idempotency-Key` не создаёт второй job |
| F12 | Имя, описание и теги job-а (до 7); поиск и фильтры списка: текст в имени и команде, статусы, теги, время создания (с v1.30, ADR-41) |

### 1.2. Не входит в MVP (backlog)

**DAG задач — главное направление после MVP (§15)** · скачивание ресурсов перед стартом · лимиты CPU/памяти (cgroup попытки уже есть с v1.5, останется выставить `memory.max`/`cpu.max`) · несколько job-ов одновременно на воркере · cron/повторяющиеся job-ы · приоритеты · аутентификация (Keycloak/OIDC) · архив логов дольше 7 дней или в объектном хранилище (MinIO/S3; в Postgres архив есть с v1.14, ADR-30) · автоскейлинг воркеров (KEDA) · lease попытки в saga (обнаружение «зависшего» воркера при живом соединении).

### 1.3. Нефункциональные требования

- **Семантика:**
  - *создание job-а* — **exactly-once**: повтор `POST` с тем же `Idempotency-Key` возвращает уже созданный job (§5, §7);
  - *состояние job-а* — **effectively-once**: saga MassTransit с inbox/outbox (§5) + номер попытки как fencing-токен;
  - *выполнение команды* — **at-most-once по умолчанию** (`max_attempts = 1`): повторно доставленная попытка никогда не запускается (§6.2), job помечается `lost`;
  - *логи job-ов* — **best-effort**: недоступный stream или переполненный буфер теряют строки (с маркером `[dropped N lines]`), но не влияют на выполнение и результат job-а (§6.1, ADR-11);
  - **at-least-once — по желанию** для конкретного job-а (`max_attempts > 1`, `retry_on: lost`): при сетевом разделении команда может выполниться дважды (§6.4).

  Вместе это значит: при настройках по умолчанию одно нажатие «Создать» (с любым числом сетевых повторов) приводит максимум к одному запуску команды.
- Ни один компонент не хранит состояние, которое нельзя потерять: координаторы stateless (состояние — в Postgres), воркеры держат только свои текущие попытки.
- Любой процесс можно убить `kill -9` в любой момент, и система сойдётся к корректному состоянию.
- ⚠️ **Безопасность.** TaskFlow — по сути «RCE как сервис». Пока нет auth, его **нельзя** выставлять наружу: только localhost или k3d.

---

## 2. Архитектура

### 2.1. Компоненты

```mermaid
flowchart LR
    UI["Angular UI"] -- "REST + SSE + WebSocket (терминал, M10)" --> ING["Ingress / reverse proxy"]
    ING --> C1["Coordinator #1"]
    ING --> C2["Coordinator #N"]

    subgraph Coordinator["Coordinator (stateless, N реплик)"]
        API["REST API + SSE"]
        DISP["Dispatcher<br/>(due_at → JobDue)"]
        SAGA["JobStateMachine<br/>(saga MassTransit)"]
    end

    C1 & C2 --- PG[("PostgreSQL<br/>состояние job-ов,<br/>outbox / inbox")]
    C1 & C2 <--> RMQ{{"RabbitMQ<br/>очереди + stream логов"}}
    W1["Worker #1"] <--> RMQ
    W2["Worker #M"] <--> RMQ

    C1 & C2 & W1 & W2 -. "OTLP" .-> OTEL["OTel Collector<br/>(единая точка входа)"]
    UI -. "OTLP/HTTP (/otlp)" .-> ING
    ING -.-> OTEL
    OTEL -. "scrape :15692" .-> RMQ
    OTEL -. "OTLP" .-> LGTM["otel-lgtm:<br/>Prometheus / Loki / Tempo / Grafana"]
```

| Компонент | Ответственность | Масштабирование |
|---|---|---|
| **Coordinator** | REST API и SSE; **Dispatcher** будит job-ы, у которых наступил `due_at` (старт и backoff ретраев); **JobStateMachine** — saga MassTransit, единственный владелец состояния job-а; **архиватор логов** — переносит пачки из stream-а в Postgres (single active consumer, ADR-30) | N реплик; Dispatcher безопасен благодаря `SKIP LOCKED`, saga — общая очередь `job-state` + пессимистичная блокировка строки |
| **Worker** | Получает `RunJob` из очереди, выполняет процесс, пишет логи в RabbitMQ Stream, публикует события, шлёт heartbeat | M реплик; не знает о координаторах и не ходит в БД |
| **Migrator** | EF Core-миграции, RabbitMQ Stream для логов и очередь `run-job` (§4.1) | Одноразовый Job перед деплоем |
| **PostgreSQL** | Источник истины: строки saga (= job-ы), попытки, воркеры, таблицы outbox/inbox MassTransit | 1 инстанс (в k8s — CloudNativePG, post-MVP) |
| **RabbitMQ** | Очереди команд и событий (через MassTransit), stream логов job-ов (напрямую) | 1 узел в dev, кластер из 3 в k3d |
| **OTel Collector** | Единственный адрес телеметрии для сервисов и UI: принимает OTLP, скрейпит метрики RabbitMQ, отправляет всё в бэкенд (§9, ADR-36). Сервисы о бэкенде не знают | 1 реплика (stateless) |
| **Angular UI** | Формы, списки, live-логи; с DAG — граф и редактор run-а (§15.7) | Статика; способ раздачи в проде не выбран (§8.7) |

### 2.2. Ключевые решения (кратко; подробно в §11 ADR)

1. **Брокер — RabbitMQ, работа с ним — через MassTransit v8** (open source). Очереди — quorum. Исключение — логи job-ов: RabbitMQ Stream через `RabbitMQ.Stream.Client`, потому что MassTransit streams не поддерживает.
2. **Состояние job-а — saga state machine MassTransit**, хранится в Postgres через EF Core. Строка saga и есть job. Обновление состояния и отправка сообщений — в одной транзакции (transactional outbox), повторно доставленные события отсекает inbox.
3. **Каждая попытка — отдельное сообщение `RunJob(attempt = n)`.** Повторно доставленную попытку (`Redelivered = true`) воркер не выполняет, а сообщает `AttemptLost(n)`; новую попытку выдаёт только saga. Отсюда at-most-once по умолчанию и fencing по номеру попытки.
4. **Отложенный старт и backoff — колонка `due_at` + Dispatcher** (поллинг Postgres + `SKIP LOCKED` + NOTIFY), без планировщика MassTransit.
5. **Доступ к данным — EF Core** (+ сырой SQL там, где нужен `SKIP LOCKED` или `ON CONFLICT`), миграции — EF Core migrations.
6. **Воркер общается только с RabbitMQ.** gRPC удалён, координаторы stateless.
7. **Процессы попытки — в своей cgroup v2**: остановка — SIGTERM всем → grace → `cgroup.kill` (self-fencing — сразу `cgroup.kill`), конец — когда cgroup опустела; сирот не остаётся. С M2 команда идёт в песочнице **bwrap** (файлы, процессы; сеть общая с подом).

---

## 3. Жизненный цикл job-а

### 3.1. Машина состояний

```mermaid
stateDiagram-v2
    [*] --> scheduled: POST /api/jobs (due_at = start_at)
    scheduled --> queued: JobDue → Send RunJob(attempt 1)
    scheduled --> canceled: CancelJobRequested
    queued --> running: JobStarted(n)
    queued --> retrying: AttemptLost(n), ретрай разрешён
    queued --> lost: AttemptLost(n), ретраев нет
    queued --> succeeded: JobFinished(succeeded) раньше JobStarted
    queued --> retrying: JobFinished(failed / timed_out) раньше JobStarted, ретрай разрешён
    queued --> failed: JobFinished(failed) раньше JobStarted, ретраев нет
    queued --> timed_out: JobFinished(timed_out) раньше JobStarted, ретраев нет
    queued --> canceled: JobFinished(canceled)
    queued --> canceled: JobFinished(failed / timed_out) или AttemptLost(n) после отмены
    running --> succeeded: JobFinished(succeeded)
    running --> retrying: JobFinished(failed / timed_out) или AttemptLost, ретрай разрешён
    running --> failed: JobFinished(failed), ретраев нет
    running --> timed_out: JobFinished(timed_out), ретраев нет
    running --> out_of_memory: JobFinished(out_of_memory), v1.49; так же из queued
    running --> lost: AttemptLost(n), ретраев нет
    running --> canceled: JobFinished(canceled)
    running --> canceled: JobFinished(failed / timed_out) или AttemptLost(n) после отмены
    retrying --> queued: JobDue (после backoff) → Send RunJob(attempt n+1)
    retrying --> canceled: CancelJobRequested
    failed --> retrying: RetryJob(n) — ручной повтор (v1.39)
    timed_out --> retrying: RetryJob(n) — ручной повтор (v1.39)
    lost --> retrying: RetryJob(n) — ручной повтор (v1.39)
    out_of_memory --> retrying: RetryJob(n) — ручной повтор (v1.49)
    succeeded --> [*]
    failed --> [*]
    timed_out --> [*]
    canceled --> [*]
    lost --> [*]
    out_of_memory --> [*]
```

«Ретрай разрешён» = в `retry_on` есть флаг причины (`AttemptLost` → `lost`, `JobFinished(failed)` → `failed`, `JobFinished(timed_out)` → `timed_out`), `attempt < attempt_limit` (§5.2; без ручного повтора `attempt_limit = max_attempts`) **и** отмена не запрошена (`CancelRequestedAt = null`). Подписи «ретраев нет» в диаграмме — ретрай не разрешён **и** отмена не запрошена; при запрошенной отмене те же события ведут в `canceled` (ниже). Причины независимы: например, `retry_on: [lost]` ретраит потерю воркера, но не ненулевой exit-код.

**`out_of_memory` (v1.49, ADR-54).** Попытка превысила лимит памяти, и ядро убило её. Автоматически не ретраится никогда, при любом `retry_on`: повтор с тем же лимитом упал бы снова. Остальное — как у `failed`: после запроса отмены job → `canceled`, у попытки остаётся `out_of_memory`; ручной повтор разрешён; в DAG-е это неуспех родителя.

**Cancel и ретрай (ADR-23).** После запроса отмены (`CancelRequestedAt != null`, §5.5) новая попытка не выдаётся: `JobFinished(failed | timed_out)` и `AttemptLost(n)` вместо `retrying` или своего терминального статуса переводят job в `canceled`. Попытка при этом сохраняет **настоящий** результат (`failed`, `timed_out`, `lost`): статус job-а — что решил пользователь, результат попытки — что случилось с процессом. `JobFinished(succeeded)` после запроса отмены → `succeeded`: команда действительно отработала, отменять нечего. `JobFinished(canceled)` → `canceled`, как и без запроса.

Терминальные статусы: `succeeded`, `failed`, `timed_out`, `out_of_memory` (v1.49), `canceled`, `lost` — для всех, включая `canceled`, действуют одни правила опоздавших событий (ниже, ADR-18). Переходы описаны в одном месте — `JobStateMachine` (MassTransit `MassTransitStateMachine<JobState>`). Событие с `attempt` не равным текущей попытке игнорируется (fencing). Терминальные строки **не удаляются**: `SetCompletedWhenFinalized` не используем, история job-ов нужна.

**События попытки могут прийти не по порядку (ADR-13).** Воркер публикует `JobStarted(n)` и `JobFinished(n)` подряд, но saga может обработать их в обратном порядке: очередь `job-state` читают все координаторы, блокировка строки (§3.3) упорядочивает обработку, но не по времени публикации, а ретрай на конфликт БД (§4.1) откладывает одно событие, пока проходит другое. Поэтому:
- `JobFinished(n)` применяется одинаково в `queued` и `running` — те же ветки и тот же общий финальный блок (§15.9). Статус `running` в истории job-а в этом случае пропускается; `worker_id` попытки берётся из `JobFinished`;
- `JobStarted(n)` **меняет статус только в `queued`** (→ `running`). В остальных состояниях статус не меняется. Fencing по `attempt` здесь недостаточен: в `retrying` `CurrentAttempt` всё ещё равен `n`, и опоздавший `JobStarted(n)` иначе вернул бы job в `running`. В любом состоянии, кроме `queued`, `JobStarted(n)` при `n == CurrentAttempt` только дописывает `started_at`, `worker_id` и лимиты (v1.50), если они пусты, в строку попытки `n` — одинаково в `running` (дубль), `retrying` и терминальных статусах (§5.2, ADR-17, ADR-18).
- **Результат попытки не переписывается.** `JobFinished(n)` и `AttemptLost(n)` меняют job только в `queued` и `running`; в `retrying` и терминальных статусах (в том числе `canceled`) они игнорируются, даже при `n == CurrentAttempt`. Так бывает, когда воркер упал между публикацией `JobFinished(n)` и ack: следующий воркер присылает `AttemptLost(n)`, и saga может обработать его раньше `JobFinished(n)` — тогда попытка остаётся `lost`, а поздний `JobFinished(n)` отбрасывается (ADR-18).
- **`canceled` — такой же терминальный статус.** Job, отменённый из `scheduled`/`retrying`, может получить опоздавшие события: `JobFinished(n)`/`AttemptLost(n)` попытки, закрытой до отмены, — игнорируются; `JobDue`, поднятый Dispatcher-ом до `DueAt = null`, — игнорируется (`JobDue` действует только в `scheduled`/`retrying`, §5.2); `JobStarted(n)` только дописывает `started_at`/`worker_id`; повторный `CancelJobRequested` — игнорируется.

**Ручной повтор (v1.39, ADR-47).** Терминальный статус окончательный для событий попытки, но не для пользователя: `POST /api/jobs/{id}/retry` (§7) возвращает `failed`, `timed_out`, `out_of_memory` (v1.49) или `lost` job в `retrying` — та же попытка `n` закрыта, `JobDue` выдаёт `n+1` обычным путём (§5.2). Повтор даёт **ровно одну** попытку: `attempt_limit = n + 1`, автоматических ретраев после неё нет, даже если `retry_on` их разрешает. `succeeded`, `canceled` и `upstream_failed` не повторяются: у `upstream_failed` повторяют родителя (§15.6). Опоздавшие события закрытой попытки `n` не мешают: в `retrying` `JobFinished(n)`/`AttemptLost(n)` игнорируются, `AttemptStarting(n)` получает `Stale` — те же правила, что у автоматического ретрая. Каждый выход из терминального статуса увеличивает `jobs.reopens`: так UI отличает новый круг от опоздавшего события (§8.4). Задачи run-а сбрасывает ещё и `ResetJob` (§15.6): любой терминальный → `blocked` или сразу `scheduled`.

**Задачи run-а (M7, §15.4).** У задачи DAG-а, кроме переходов выше, есть `blocked` (ждёт родителей) и терминальный `upstream_failed` (правило запуска не выполнено): `blocked → scheduled` по `UnblockJob`, `blocked → upstream_failed` по `SkipJob`, `blocked → canceled` по `CancelJobRequested`. Вход задачи в любой терминальный статус публикует `JobCompleted` для saga run-а.

### 3.2. Счастливый путь

```mermaid
sequenceDiagram
    autonumber
    participant UI as Angular UI
    participant API as Coordinator API
    participant PG as PostgreSQL
    participant D as Dispatcher (любой координатор)
    participant MQ as RabbitMQ
    participant S as JobStateMachine (любой координатор)
    participant W as Worker

    UI->>API: POST /api/jobs (Idempotency-Key)
    API->>PG: BEGIN; INSERT jobs (state=scheduled, due_at=start_at) ON CONFLICT DO NOTHING
    API->>PG: только если вставлено: outbox: JobStatusChanged(scheduled); COMMIT
    API-->>UI: 201 Created (повтор того же запроса → 200)
    loop каждую ~1 с (+ LISTEN/NOTIFY)
        D->>PG: BEGIN; SELECT … due_at ≤ now() FOR UPDATE SKIP LOCKED
        D->>PG: outbox: JobDue(jobId); UPDATE due_at = null; COMMIT
    end
    PG-->>MQ: доставка outbox → JobDue
    MQ->>S: JobDue
    S->>PG: state=queued, attempt=1, INSERT job_attempts(1), outbox: RunJob(1); COMMIT
    PG-->>MQ: доставка outbox → очередь run-job
    MQ->>W: RunJob(1), Redelivered = false
    W->>MQ: Request AttemptStarting(1, workerId)
    MQ->>S: AttemptStarting
    S->>PG: attempt[1].worker_id = workerId, outbox: ответ Start; COMMIT
    PG-->>W: AttemptStartDecision(Start) (через RabbitMQ, на адрес ответа воркера)
    W->>MQ: Publish JobStarted(1)
    W->>W: bash -c command (таймаут, логи → stream taskflow.job-logs)
    W->>MQ: сброс логов + LogBatch(IsLast = true) в stream
    W->>MQ: Publish JobFinished(1, succeeded)
    W->>MQ: ack RunJob (после подтверждения публикации)
    MQ->>S: JobStarted, JobFinished
    S->>PG: running → succeeded, UPDATE job_attempts(1), outbox: JobStatusChanged; COMMIT
    PG-->>MQ: JobStatusChanged (fanout на все координаторы)
    MQ-->>API: JobStatusChanged
    API-->>UI: SSE: job updated → UI перезапрашивает job
```

### 3.3. Сбои

| Сценарий | Что происходит |
|---|---|
| Клиент не дождался ответа на `POST` и повторил его | Тот же `Idempotency-Key` → `ON CONFLICT` → возвращается существующий job (`200`), второй не создаётся |
| Соединение с Postgres оборвалось после COMMIT вставки, клиент получил `503` | Job уже создан. Сервер запрос не повторяет (стратегия выполнения Npgsql по умолчанию — без ретраев, §5.3), повторяет клиент. Повтор с тем же ключом → `200` с этим job-ом; без ключа повтор создаст второй job — ради этого ключ и нужен (§1.3, §5.3) |
| Координатор упал во время транзакции Dispatcher-а или saga | Транзакция откатилась: ни состояние, ни сообщения из outbox не записаны. Событие не ack-нуто → повторная доставка, другой координатор обработает |
| Координатор упал после COMMIT, но до доставки outbox | Сообщения лежат в outbox-таблице, их доставит outbox-сервис любого координатора |
| Событие доставлено повторно | Inbox MassTransit отсекает по `MessageId`; плюс saga игнорирует события с устаревшим `attempt` |
| `JobFinished(n)` обработан раньше `JobStarted(n)` (разные координаторы, ретрай на конфликт БД) | Saga применяет `JobFinished` прямо из `queued` (терминальный статус или `retrying`); опоздавший `JobStarted(n)` статус не меняет (статус он меняет только в `queued`), а только дописывает `started_at` попытки (§3.1, ADR-13, ADR-17, ADR-18) |
| `AttemptLost(n)` обработан раньше `JobFinished(n)` (воркер упал после публикации `JobFinished`, но до ack) | Saga применяет `AttemptLost`: `retrying` или `lost`. Поздний `JobFinished(n)` игнорируется — результат попытки не переписывается (§3.1, ADR-18). Команда при этом выполнилась; при ретрае по `lost` она выполнится ещё раз (at-least-once, §6.4) |
| Под воркера убит (`kill -9`, OOM) | ОС закрывает TCP → RabbitMQ сразу возвращает `RunJob(n)` в очередь → другой воркер получает его с `Redelivered = true`, **не запускает**, публикует `AttemptLost(n)` → saga: ретрай (`retrying`, `due_at = now + backoff`) или `lost` |
| Сеть до воркера пропала, процесс жив | RabbitMQ замечает по heartbeat (около трёх интервалов: ~29 с при heartbeat 10 с, §13) и возвращает `RunJob` в очередь — дальше как выше. Воркер, потеряв соединение, сам сразу убивает процесс (self-fencing: `cgroup.kill` без grace) и `JobFinished` не публикует: ack по старому каналу уже невозможен, попытку закроет `AttemptLost(n)` от повторной доставки (§6.2, ADR-19) |
| Воркер заморожен целиком (`SIGSTOP`, `docker pause`, долгая пауза ОС) | Клиент RabbitMQ тоже не отвечает на heartbeat, поэтому дальше — как при пропавшей сети: брокер закрывает соединение и возвращает `RunJob` в очередь, другой воркер публикует `AttemptLost`. Замер на приёмке M6: попытка `lost` через 28 с после `docker pause`, ретрай — на другом воркере. После разморозки старый воркер видит закрытое соединение и сразу убивает процесс попытки (self-fencing, ADR-19) |
| Соединение живо, но код попытки на воркере завис (дедлок, ошибка в коде) или `JobFinished` не дошёл | С v1.33 — сторож просроченных попыток в координаторе (§5.6, ADR-43): попытка, у которой нет результата через `timeout + grace` после `started_at`, становится `lost` (ретрай по `RetryOn.Lost`), а воркеры получают `StopAttempt` и убивают её cgroup. Последняя страховка — по-прежнему `consumer_timeout` очереди `run-job` |
| Cancel запущенного job-а, но попытка закончилась не отменой: команда сама упала или вышла по таймауту, воркер пропал (`AttemptLost`) | Ретрая нет: job → `canceled`, у попытки — её настоящий результат (`failed` / `timed_out` / `out_of_memory` / `lost`). Команда успела успешно завершиться → `succeeded` (§3.1, §5.5, ADR-23) |
| Cancel `queued` job-а, пока живых воркеров нет, или `RunJob` долго пролежал в очереди после отмены | С v1.34 — воркер перед стартом спрашивает saga (`AttemptStarting`, §6.2, ADR-44); saga отвечает `Canceled`, воркер публикует `JobFinished(canceled, "Canceled before start.")` и команду не запускает. Работает при любом возрасте `RunJob` и независимо от того, был ли воркер жив в момент отмены |
| `RunJob(n)` доставлен дважды (outbox доставляет at-least-once) и попал к двум воркерам | Saga разрешает старт попытки одному воркеру: первый запрос записывает `worker_id` попытки, второй воркер получает `Stale`, команду не запускает и ничего не публикует (§5.2, ADR-44). Оба сообщения у одного воркера (возможно со слотами, M10): второе отсекает реестр попыток воркера — ack без публикаций (§6.2, ADR-53) |
| Координаторы не ответили на `AttemptStarting` за `JobCancellation:StartCheckTimeout` (лежат, перегружены) | Воркер запускает команду без ответа (fail-open): предупреждение в лог, метрика `taskflow.worker.start_checks{verdict="timeout"}`. Если job за это время отменили, его остановит повторный `CancelJob` на `JobStarted` (§5.5) — как до v1.34 |
| `JobFinished(failed)` обработан раньше `CancelJobRequested`, ретрай разрешён | Job уже в `retrying` → cancel переводит его в `canceled` сразу (§5.5); итог тот же |
| `JobFinished(failed)` обработан раньше `CancelJobRequested`, ретраев нет | Job уже терминальный `failed` → `CancelJobRequested` игнорируется, итог — `failed`. API ответил `202` раньше: это «запрос принят», а не «отменено» (§5.5) |
| Команда завершилась с exit ≠ 0 | `JobFinished(failed)`; saga: если `retry_on` содержит `failed` и попытки остались → `retrying` с backoff, иначе `failed` |
| Попытка превысила лимит памяти (v1.49) | Ядро убивает все процессы её cgroup (`memory.oom.group`), соседние попытки не задеты; `JobFinished(out_of_memory)`, ретрая нет (§6.3, ADR-54) |
| Job просит памяти или CPU больше потолка воркера (v1.49) | Команда не запускается: `JobFinished(failed)` с текстом, чего и сколько просили и какой потолок. Ретрай — по `RetryOn.Failed` |
| Таймаут | SIGTERM всем процессам cgroup попытки → 10 с grace → `cgroup.kill` → ждём, пока cgroup опустеет (§6.3); `JobFinished(timed_out)`; saga: если `retry_on` содержит `timed_out` и попытки остались → `retrying` с backoff, иначе `timed_out`. Процесс убит до публикации события, поэтому новая попытка не пересекается со старой |
| Два координатора одновременно обрабатывают события одного job-а | Пессимистичная блокировка строки saga (`SELECT … FOR UPDATE`) — второй ждёт и читает свежую строку (`ReadCommitted`, ADR-48); Dispatcher такие строки пропускает (`SKIP LOCKED`). Внутри одного координатора события одного job-а обрабатываются по очереди (§5.1, ADR-39) |
| Воркер получает SIGTERM (rolling update) | Перестаёт брать новые сообщения; ждёт текущие попытки до `ShutdownJobWait` (25 с, один дедлайн на все), затем останавливает оставшиеся параллельно (SIGTERM → grace → `cgroup.kill`) и для каждой публикует `JobFinished(failed, error = worker_shutdown)`. Вся остановка укладывается в `terminationGracePeriodSeconds` / `stop_grace_period` (§13) |
| RabbitMQ Stream недоступен или медленный (AMQP-соединение живо) | Job выполняется как обычно, результат не меняется. Строки сверх буфера LogPump отбрасываются, в поток идёт `[dropped N lines]`; сброс логов перед `JobFinished` ограничен по времени, маркер `IsLast` может не дойти — SSE закроется по таймауту (§6.1, §7, §13). Обрыв stream-соединения — не self-fencing (ADR-19 про AMQP-канал `RunJob`) |
| Координатор, воркер или браузер пропал при открытом терминале (M10) | Сеанс закрывается: по закрытию WebSocket или по тишине keep-alive (§13). На попытку это не влияет; переподключения к сеансу нет, терминал открывают заново (§19.3) |
| Все воркеры мертвы | `RunJob` копится в очереди, job-ы в `queued`. Система восстанавливается сама, когда поднимается воркер; ловится алертом (§9) |

---

## 4. RabbitMQ-топология и сообщения

### 4.1. Очереди и exchange-и

Exchange-и и очереди MassTransit создаёт сам при старте сервисов (имена — kebab-case через `KebabCaseEndpointNameFormatter`). Отдельно (Migrator) создаются stream логов и очередь `run-job`: exchange `run-job` (fanout) → quorum-очередь `run-job` с теми же аргументами, что объявляет endpoint воркера. Saga шлёт `RunJob` на `queue:run-job?bind=false` — объявляет только exchange (ADR-15). Аргументы очереди (`x-consumer-timeout`) — в `TaskFlow.Contracts`, одни для Migrator и воркера: при расхождении брокер отвечает `PRECONDITION_FAILED`.

| Очередь / stream | Тип | Кто слушает | Что приходит | Настройки |
|---|---|---|---|---|
| `run-job` | quorum | воркеры (competing consumers) | `RunJob` | `PrefetchCount` = `ConcurrentMessageLimit` = число слотов воркера (`Worker:Slots`, M10, ADR-53; до M10 — 1); `x-consumer-timeout` выше максимального таймаута job-а (§13); **без** retry/redelivery MassTransit (§6.2); объявляет Migrator, saga шлёт с `bind=false` (ADR-15); сообщение несёт приоритет job-а — ждущие попытки брокер отдаёт строго по нему (v1.59, ADR-60) |
| `job-state` | quorum | saga во всех координаторах | `JobDue`, `JobStarted`, `JobFinished`, `AttemptLost`, `AttemptOverdue`, `CancelJobRequested`, `UnblockJob`, `SkipJob` (M7), запрос `AttemptStarting` (ответ уходит на адрес ответа воркера — временную очередь его шины) | retry только на конфликт блокировки/БД; inbox + outbox на EF Core; сообщения одного job-а — по очереди (разбивка по `CorrelationId`, §5.1) |
| `run-state` | quorum | saga run-ов во всех координаторах (M7) | `JobCompleted`, `CancelRunRequested` | как `job-state`: та же политика повторов, inbox + outbox, разбивка по `CorrelationId` = `RunId` (§15.4) |
| `worker-heartbeat` | quorum | координаторы (competing) | `WorkerHeartbeat` | пишет в таблицу `workers` (§5.1); сообщение публикуется с TTL (§13) — просроченный heartbeat брокер выбрасывает |
| `worker-control-{workerId}` | временная: non-durable, auto-delete, **exclusive** | конкретный воркер | `CancelJob` (fanout всем воркерам) | создаётся на каждый экземпляр воркера (endpoint MassTransit с `Temporary = true`); exclusive — принадлежит соединению воркера, с другого соединения её не объявить даже пассивно (`405 RESOURCE_LOCKED`); тип classic — quorum-очередь не бывает временной (ADR-15) |
| `coordinator-ui-{instanceId}` | временная: non-durable, auto-delete, exclusive | конкретный координатор | `JobStatusChanged` (fanout) | пересылка своим SSE-клиентам; `instanceId` = имя машины + случайный суффикс на процесс: очередь exclusive, два процесса координатора на одной машине (и тестовые хосты) иначе конфликтуют. Разрыв соединения с брокером удаляет очередь (auto-delete), события до её пересоздания теряются — поэтому при повторной готовности endpoint-а координатор закрывает свои SSE-подключения (§7) |
| `taskflow.job-logs` | **stream** | архиватор логов (один активный на все координаторы) и SSE-подключения координаторов | пачки строк логов | `x-max-age` 24 ч, `x-max-length-bytes` 1 GiB; протокол stream (порт 5552); адрес подключения — ADR-22; серверный фильтр по `JobId` (RabbitMQ ≥ 3.13, §7) |
| очереди сеанса терминала (M10) | временные: non-durable, auto-delete, exclusive | координатор с WebSocket-ом — вывод; воркер с попыткой — ввод | `TerminalReady`, `TerminalOutput`, `TerminalClosed` / `TerminalInput`, `TerminalResize`, `TerminalAck`; `TerminalKeepAlive` и `TerminalClosed` — в обе стороны | пара на сеанс, живёт до его конца; `ConcurrentMessageLimit = 1` — порядок байтов; `OpenTerminal` идёт fanout-ом в `worker-control-{workerId}` (§19.3, ADR-52) |

### 4.2. Сообщения

Все контракты — `record`-ы в `TaskFlow.Contracts`. Сериализация — System.Text.Json (по умолчанию в MassTransit). Имена типов и namespace — часть контракта: MassTransit строит из них имена exchange-ей, поэтому переименование ломает маршрутизацию (при необходимости — `[EntityName]` / `[MessageUrn]`). Трейс-контекст MassTransit передаёт в заголовках сам.

```csharp
// команда, очередь run-job; отправляет только saga
public sealed record RunJob(
    Guid JobId, int Attempt, string Command, int TimeoutSeconds);

// события в job-state
public sealed record JobDue(Guid JobId);                                   // Dispatcher
public sealed record JobStarted(Guid JobId, int Attempt, string WorkerId, DateTimeOffset StartedAt,
                                int? MemoryMiB = null, int? CpuMillis = null);   // v1.50, ADR-54: лимиты, с которыми попытка запущена
public sealed record JobFinished(Guid JobId, int Attempt, string WorkerId,
                                 JobResult Result, int? ExitCode, string? Error,
                                 DateTimeOffset FinishedAt);               // Succeeded | Failed | TimedOut | Canceled | OutOfMemory (v1.49)
public sealed record AttemptLost(Guid JobId, int Attempt, string ReportedBy);
public sealed record AttemptOverdue(Guid JobId, int Attempt);              // сторож координатора (§5.6), с v1.33
public sealed record CancelJobRequested(Guid JobId);                       // API, RunStateMachine (отмена run-а)
public sealed record RetryJob(Guid JobId, int Attempt);                    // API (job без run-а), RunStateMachine (задача): failed / timed_out / lost → retrying, с v1.39

// DAG (§15), с v1.37
public sealed record UnblockJob(Guid JobId);                               // RunStateMachine → JobStateMachine: blocked → scheduled
public sealed record SkipJob(Guid JobId);                                  // RunStateMachine → JobStateMachine: blocked → upstream_failed
public sealed record JobCompleted(Guid RunId, Guid JobId, string Status);  // JobStateMachine → RunStateMachine: терминальный статус задачи; CorrelationId = RunId
public sealed record CancelRunRequested(Guid RunId);                       // API → RunStateMachine
public sealed record RetryRunTask(Guid RunId, Guid JobId, int Attempt, RetryDownstream Downstream);  // API → RunStateMachine: ручной повтор задачи (§15.6), с v1.39
public sealed record ResetJob(Guid JobId, bool Start);                     // RunStateMachine → JobStateMachine: терминальный → blocked (Start = false) или scheduled (Start = true), с v1.39
public enum RetryDownstream { Skipped = 1, All = 2 }                       // какие завершённые потомки сбрасывать: только upstream_failed или все
public sealed record RunStatusChanged(Guid RunId, string Status);          // → все координаторы: SSE run-updated

// лимиты (ADR-54), с v1.49: RunJob(..., int? MemoryMiB = null, int? CpuMillis = null) — null: умолчание воркера
// песочница упавшей попытки (§19.6, ADR-58), с v1.57
//   RunJob(..., SandboxHold? Hold = null)
//   JobFinished(..., DateTimeOffset? SandboxHeldUntil = null, bool SandboxHoldRefused = false)
public sealed record SandboxHold(int Minutes, IReadOnlyList<JobResult> Results);  // Results — при каких результатах хранить: только те, после которых ретрая не будет
public sealed record AttemptSandboxReleased(Guid JobId, int Attempt, DateTimeOffset ReleasedAt);  // воркер → saga: песочница удалена; статус не меняется

// ресурсы (§17), с v1.41: новые поля — в конце, с умолчаниями (старые читатели их пропускают)
//   JobCompleted(..., IReadOnlyList<TaskOutput>? Outputs = null)           — ready-выходы последней попытки
//   UnblockJob(JobId, IReadOnlyList<TaskInput>? Inputs = null)             — входы от родителей по parentOutputs
//   ResetJob(JobId, Start, IReadOnlyList<TaskInput>? Inputs = null)        — то же при Start = true
//   AttemptStartDecision(..., IReadOnlyList<InputDownload>? Inputs = null, IReadOnlyList<OutputUpload>? Outputs = null)
//   JobFinished(..., IReadOnlyList<UploadedOutput>? Outputs = null)
public sealed record TaskOutput(string Name, Guid ResourceId);
public sealed record TaskInput(Guid ResourceId, string Path, string ParentKey, string Output);
public sealed record InputDownload(Guid ResourceId, string Path, ResourceKind Kind, string Sha256, Uri Url);
public sealed record OutputUpload(string Name, string Path, Guid ResourceId, Uri Url);
public sealed record UploadedOutput(string Name, Guid ResourceId, ResourceKind Kind, long Size, string Sha256, string? Error);  // Kind — с v1.42.1: файл или каталог, это знает только воркер
// пауза попытки (§19.7, ADR-59), с v1.58: воркер → saga; Revision растёт с каждым изменением
public sealed record AttemptPauseChanged(Guid JobId, int Attempt, int Revision, DateTimeOffset? PausedAt, DateTimeOffset? PausedUntil, int PausedSeconds);
public enum ResourceKind { File = 1, Directory = 2 }

// request/response: воркер → saga перед стартом попытки (§6.2, ADR-44), с v1.34
public sealed record AttemptStarting(Guid JobId, int Attempt, string WorkerId);
public sealed record AttemptStartDecision(Guid JobId, int Attempt, AttemptStartVerdict Verdict);
public enum AttemptStartVerdict { Start = 1, Canceled = 2, Stale = 3 }

// fanout
public sealed record CancelJob(Guid JobId);                                // saga → все воркеры
public sealed record StopAttempt(Guid JobId, int Attempt);                 // saga → все воркеры: убить попытку сразу, без JobFinished (§5.6)
public sealed record ReleaseSandbox(Guid JobId, int Attempt);              // API и saga → все воркеры: удалить сохранённую песочницу (§19.6), с v1.57
public sealed record PauseAttempt(Guid JobId, int Attempt);                // API → все воркеры: заморозить команду (§19.7), с v1.58
public sealed record ResumeAttempt(Guid JobId, int Attempt);               // API → все воркеры: продолжить
public sealed record JobStatusChanged(Guid JobId, string Status, int Attempt, Guid? RunId = null, int Reopens = 0);  // → все координаторы: saga — на каждую смену статуса, API — scheduled при создании (§5.3); Attempt = CurrentAttempt (0 — попыток нет); RunId — у задачи run-а (v1.37); Reopens — сколько раз job выходил из терминального статуса (v1.39, §3.1)
public sealed record WorkerHeartbeat(string WorkerId, string Host,
                                     DateTimeOffset At,                        // часы воркера, только для диагностики (§5.1)
                                     int Slots = 1,                            // M10, ADR-53: вместо Guid? RunningJobId
                                     IReadOnlyList<Guid>? RunningJobIds = null,
                                     WorkerLimits? Limits = null);             // v1.50, ADR-54; null — воркер старой версии
public sealed record WorkerLimits(int DefaultMemoryMiB, int MaxMemoryMiB, int DefaultCpuMillis, int MaxCpuMillis);

// терминал попытки (§19, ADR-52), M10
public sealed record OpenTerminal(Guid SessionId, Guid JobId, int Attempt, int Columns, int Rows, Uri Output);  // координатор → все воркеры; отвечает тот, у кого попытка
public sealed record AttemptTerminalOpened(Guid JobId, int Attempt, DateTimeOffset OpenedAt);                   // воркер → saga: отметка попытки, статус не меняется
public sealed record TerminalReady(Guid SessionId, Uri Input);                                                  // воркер → координатор: shell запущен
public sealed record TerminalInput(Guid SessionId, long Offset, byte[] Data);                                   // Offset — v1.55
public sealed record TerminalResize(Guid SessionId, int Columns, int Rows);
public sealed record TerminalOutput(Guid SessionId, long Offset, byte[] Data);
public sealed record TerminalAck(Guid SessionId, long Offset);                                                  // байты до Offset показаны в браузере: окно вывода (v1.56)
public sealed record TerminalKeepAlive(Guid SessionId);                                                         // в обе стороны
public sealed record TerminalClosed(Guid SessionId, TerminalCloseReason Reason);                                // в обе стороны; координатор шлёт ClientClosed
public enum TerminalCloseReason { ShellExited = 1, AttemptFinished = 2, LimitReached = 3, Failed = 4, ClientClosed = 5 }

// stream taskflow.job-logs (не MassTransit; JSON через STJ source generation)
public sealed record LogBatch(Guid JobId, int Attempt, long FirstSeq, IReadOnlyList<LogLine> Lines,
                              bool IsLast = false);   // последняя пачка попытки; Lines может быть пустым
public readonly record struct LogLine(LogStream Stream, DateTimeOffset Ts, string Text);   // Text ≤ 8 KiB; маркеры [truncated], [dropped N lines] — тоже строки (§6.1); struct — ADR-29
```

`attempt` выдаёт saga (§5.2). Это **fencing token**: saga применяет только события текущей попытки.

**`CorrelationId` = `JobId`.** У каждого сообщения со свойством `Guid JobId` MassTransit ставит заголовок `CorrelationId` из `JobId`: `JobCorrelation` в `AddMessaging` (`ServiceDefaults`), `SendTopology.UseCorrelationId<T>`. По нему endpoint saga раскладывает сообщения по разделам (§5.1). Список типов ведётся в коде, поэтому новый тип сообщения job-а надо добавить в него. Unit-тест находит такие типы в `TaskFlow.Contracts` рефлексией (кроме `LogBatch`, он идёт мимо MassTransit) и падает на забытом. Интеграционный тест проверяет путь через bus outbox (`JobDue`, `CancelJobRequested`).

`FirstSeq` — номер первой строки пачки в попытке, с 0; у следующей пачки — `FirstSeq` предыдущей + число её строк, у пачки-маркера — число всех строк попытки. Сообщение stream-а — не больше 512 KiB JSON (ниже фрейма 1 MiB): пачку, которая не помещается (длинные строки, экранирование кириллицы и управляющих символов в JSON), воркер делит на части с непрерывными `FirstSeq`, `IsLast` — только у последней (ADR-29).

Каждое сообщение stream-а несёт `JobId` ещё и в application property `job-id` (имя — константа в `TaskFlow.Contracts`, рядом с именем stream-а): из него producer берёт значение фильтра, а consumer проверяет сообщение, не разбирая JSON (§7).

`LogBatch.IsLast` — маркер конца логов попытки (§6.2, §7, ADR-24). Поле добавлено в конец record-а с умолчанием `false`: JSON без него (старый воркер) читается как `false`, а старый читатель лишнее поле пропускает (STJ по умолчанию игнорирует неизвестные свойства). Новый координатор со старым воркером закрывает SSE по страховочному таймауту. `JobStatusChanged.Attempt` нужен SSE логов, чтобы сравнить терминальный статус с маркером нужной попытки; контракт до M3 не публиковался, поэтому меняется без совместимости.

---

## 5. Данные (PostgreSQL, EF Core)

### 5.1. Модель

Один `TaskFlowDbContext` в проекте `TaskFlow.Persistence` (его используют Coordinator и Migrator). Схема создаётся EF Core-миграциями. Старые DbUp-скрипты `001`–`003` удаляются: данных нет.

```csharp
public sealed class JobState : SagaStateMachineInstance      // таблица jobs
{
    public Guid CorrelationId { get; set; }                  // = JobId, PK (UUIDv7)
    public string CurrentState { get; set; } = null!;        // scheduled / queued / running / …

    public string Command { get; set; } = null!;
    public string? Name { get; set; }                        // с v1.30 (ADR-41): 1–100 символов, необязательно
    public string? Description { get; set; }                 // с v1.30: до 2 000 символов, необязательно
    public string[] Tags { get; set; } = [];                 // с v1.30: text[], до 7 тегов
    public DateTimeOffset StartAt { get; set; }
    public int TimeoutSeconds { get; set; }
    public int? MemoryMiB { get; set; }                      // с v1.49 (ADR-54): null — умолчание воркера
    public int? CpuMillis { get; set; }                      // с v1.49: тысячные доли ядра
    public int? HoldMinutes { get; set; }                    // с v1.57 (ADR-58): сколько хранить песочницу упавшей попытки, null — не хранить
    public JobPriority Priority { get; set; } = JobPriority.Normal; // с v1.59 (ADR-60): Low = 1, Normal = 4, High = 7
    public int MaxAttempts { get; set; } = 1;
    public RetryOn RetryOn { get; set; } = RetryOn.Lost;     // [Flags], см. ниже
    public int BackoffSeconds { get; set; }

    public int CurrentAttempt { get; set; }
    public int AttemptLimit { get; set; }                    // с v1.39: последняя попытка, после которой ретраев нет; при создании = MaxAttempts (§5.2, ADR-47)
    public int Reopens { get; set; }                         // с v1.39: сколько раз job выходил из терминального статуса (RetryJob, ResetJob)
    public DateTimeOffset? DueAt { get; set; }               // когда Dispatcher должен разбудить
    public DateTimeOffset? CancelRequestedAt { get; set; }

    public string? IdempotencyKey { get; set; }
    public byte[]? RequestHash { get; set; }
    public string? TraceParent { get; set; }                 // W3C traceparent запроса POST, с v1.22 (ADR-35)

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }          // переход в терминальный статус, часы saga
    public DateTimeOffset UpdatedAt { get; set; }

    public List<JobAttempt> Attempts { get; set; } = [];     // saga загружает через Include (ниже)
}

public sealed class JobAttempt                               // таблица job_attempts, с M1 (ADR-17)
{
    public Guid JobId { get; set; }                          // PK (JobId, Attempt), FK → jobs
    public int Attempt { get; set; }
    public string? WorkerId { get; set; }                    // null, пока воркер не отозвался
    public int? MemoryMiB { get; set; }                      // v1.50: лимиты, с которыми попытка запущена (JobStarted)
    public int? CpuMillis { get; set; }
    public JobResult? Result { get; set; }
    public int? ExitCode { get; set; }
    public string? Error { get; set; }
    public DateTimeOffset? StartedAt { get; set; }           // часы воркера (JobStarted)
    public DateTimeOffset? FinishedAt { get; set; }          // часы воркера (JobFinished)
    public DateTimeOffset? TerminalOpenedAt { get; set; }    // M10: первый сеанс терминала, часы воркера (AttemptTerminalOpened, §19.4)
    public DateTimeOffset? SandboxHeldUntil { get; set; }    // v1.57: до какого времени воркер хранит песочницу (JobFinished, §19.6)
    public DateTimeOffset? SandboxReleasedAt { get; set; }   // v1.57: когда удалил на самом деле (AttemptSandboxReleased)
    public bool SandboxHoldRefused { get; set; }             // v1.57: просили сохранить, но воркер не смог
    public DateTimeOffset? PausedAt { get; set; }            // v1.58: с какого времени команда на паузе, null — идёт (§19.7)
    public DateTimeOffset? PausedUntil { get; set; }         // v1.58: когда воркер продолжит её сам
    public int PausedSeconds { get; set; }                   // v1.58: сколько уже длились законченные паузы
    public int PauseRevision { get; set; }                   // v1.58: номер последнего учтённого AttemptPauseChanged, 0 — пауз не было
}
```

Всё, что относится к попытке (воркер, время старта и конца по часам воркера, результат, код выхода, ошибка), хранится **только** в `job_attempts`. В `jobs` — состояние job-а целиком. `jobs.finished_at` и `job_attempts.finished_at` — разные моменты: первое — когда saga перевела job в терминальный статус (по её `TimeProvider`), второе — когда процесс закончился на воркере. Терминальный job может не иметь завершённой попытки (cancel из `scheduled` в M3, `lost` в M2).

`RetryOn` живёт в `TaskFlow.Contracts.Jobs` (ADR-12):

```csharp
[Flags]
public enum RetryOn
{
    None     = 0,        // не ретраить ни по какой причине
    Lost     = 1 << 0,   // AttemptLost: воркер пропал / RunJob доставлен повторно
    Failed   = 1 << 1,   // JobFinished(failed): exit ≠ 0, ошибка запуска, worker_shutdown
    TimedOut = 1 << 2,   // JobFinished(timed_out)
}
```

В БД — целое (битовая маска), в API — массив строк `"lost"`, `"failed"`, `"timed_out"` (§7). Значения флагов — часть контракта: не переставлять и не переиспользовать.

| Таблица | Что | Ключи и индексы |
|---|---|---|
| `jobs` | строка saga = job | PK `correlation_id`; частичный индекс `due_at where due_at is not null`; уникальный частичный `idempotency_key where idempotency_key is not null`; `(current_state, correlation_id desc)` для списков; CHECK `ck_jobs_start_at_not_before_created_at`: `start_at >= created_at` (§5.3, ADR-16); `trace_parent` — контекст трейса создания (§9, ADR-35), пишет только API; с v1.30 (ADR-41): `name`, `description`, `tags text[] not null default '{}'` (пишет только API, saga их не трогает), GIN-индекс по `tags`, GIN-индексы `gin_trgm_ops` по `name` и по `command` (расширение `pg_trgm`) для поиска по подстроке |
| `job_attempts` | попытки (с M1, ADR-17): `job_id`, `attempt`, `worker_id`, `started_at`, `finished_at`, `result`, `exit_code`, `error`, `memory_mib` и `cpu_millis` (v1.50), `sandbox_held_until`, `sandbox_released_at`, `sandbox_hold_refused` (v1.57), `paused_at`, `paused_until`, `paused_seconds`, `pause_revision` (v1.58); строка создаётся на `JobDue` (§5.2), поэтому всё, кроме ключа, nullable | PK `(job_id, attempt)`; FK `job_id` → `jobs` (cascade) |
| `workers` | heartbeat-ы: `id`, `host`, `slots`, `running_job_ids` (`uuid[]`, M10; до него — `running_job_id`), `last_seen_at`; с v1.50 — `default_memory_mib`, `max_memory_mib`, `default_cpu_millis`, `max_cpu_millis` (`null` — воркер старой версии) | PK `id`; «живой» = `last_seen_at > now() - 15 s` (ниже) |
| `job_log_batches` | архив логов job-ов (с v1.14, ADR-30): одна строка — одна пачка `LogBatch`: `job_id`, `attempt`, `first_seq`, `line_count`, `is_last`, `lines` (`jsonb` со сжатием `lz4`, массив `{stream, ts, text}`), `stream_offset` (offset сообщения в stream-е), `archived_at` | PK `(job_id, attempt, first_seq)`; индекс `archived_at` для уборки; **без** FK на `jobs` (ниже) |
| `inbox_state`, `outbox_message`, `outbox_state` | таблицы MassTransit (`AddInboxStateEntity`, `AddOutboxMessageEntity`, `AddOutboxStateEntity`) | создаются той же миграцией |

**Heartbeat-ы воркеров (ADR-25).**
- `last_seen_at` — время **обработки** `WorkerHeartbeat` по `TimeProvider` координатора, а не `At` воркера: часы воркера могут расходиться, и «живой» тогда считался бы неверно. «Живой» сравнивается с теми же часами координатора, `At` в таблицу не пишется.
- Запись — upsert (`INSERT … ON CONFLICT (id) DO UPDATE`, raw SQL через EF Core). Heartbeat-ы одного воркера обрабатывают разные координаторы, порядок не гарантирован: `running_job_ids` может на один интервал отставать — для списка воркеров это приемлемо, решений по нему никто не принимает. Строку перезаписывает тот heartbeat, который обработан **последним**, без условия на время: сравнивать `last_seen_at` двух записей значит сравнивать часы двух координаторов — при расхождении на S секунд строка обновлялась бы только с «спешащего» координатора и `running_job_ids` отставал бы на S, а не на интервал; сравнивать `At` — часы одного воркера, но шаг его часов назад (NTP) заморозил бы строку и воркер выглядел бы мёртвым. Перестановка двух heartbeat-ов, отправленных с разницей в интервал, на практике не встречается. Heartbeat, который не удалось записать (Postgres недоступен дольше короткого повтора), выбрасывается, а не уходит в `_error`-очередь: через интервал придёт следующий.
- `WorkerHeartbeat` публикуется с TTL, равным **интервалу** heartbeat-а (§13): heartbeat, пролежавший в очереди дольше (координаторы стояли), брокер выбрасывает — его всё равно заменит следующий. `last_seen_at` ставится при обработке, поэтому залежавшийся heartbeat продлевает «жизнь» на возраст сообщения; с TTL = интервалу убитый воркер пропадает не позже чем через интервал + окно «живой» = 20 с (DoD M3). С TTL = окну (15 с) было бы до 30 с. Per-message TTL на quorum-очередях — RabbitMQ ≥ 3.10.
- Heartbeat-ы трейсов не дают: корень отправки отбрасывает sampler, и вместе с ним пропадает обработка на координаторе (§9, ADR-35). Состояние воркеров видно по `/api/workers` и алерту «живых воркеров нет» (§9).
- Строки с `last_seen_at` старше срока хранения (§13) удаляет фоновая уборка координатора: после rolling update в k8s у подов новые имена, а старые строки иначе копились бы. `DELETE … WHERE last_seen_at < now − срок` идемпотентен, поэтому её выполняют все координаторы без координации.

**Архив логов (ADR-30).**
- Пишет только архиватор координатора (§7), воркер в БД по-прежнему не ходит. Вставка идемпотентна: `INSERT … ON CONFLICT (job_id, attempt, first_seq) DO NOTHING` (raw SQL через EF Core) — после сбоя архиватора пачки приходят повторно.
- Строка на пачку, а не на строку вывода: миллион строк — ~15 тыс. строк таблицы. Пачка-маркер `IsLast` тоже хранится (`line_count = 0`, `is_last = true`): по ней SSE знает, что попытка уже закончила вывод.
- FK на `jobs` нет: архиватор не должен останавливаться на пачке, для которой строки job-а нет (чужое окружение на том же брокере, ручная очистка `jobs`). Срок жизни задаёт уборка, а не каскад (строки, не попавшие в хранилище за общий срок, тоже удаляются).
- Уборка (§13): `DELETE … WHERE archived_at < now − 7 дней` порциями, чтобы не держать долгих блокировок; идемпотентна, её выполняют все координаторы, как уборку `workers`. С v1.53 через 7 дней строки не удаляются, а переезжают в хранилище (ниже); `DELETE` остался для строк старше общего срока.

**Логи старше 7 дней (v1.53, ADR-57)** — в S3-хранилище (§17.3), объект на попытку: `logs/<job_id>/<attempt>/<first_seq>-<end_seq>.jsonl.gz`.
- **Формат:** строка JSON на строку лога — `{seq, stream, ts, text}`; каждые 1 000 строк или 256 KiB — отдельный gzip-блок. Объект целиком читает обычный `zcat`, один блок — запрос с `Range`.
- **Таблица `job_log_segments`:** PK `(job_id, attempt, first_seq)`, `end_seq`, `is_last`, `stream_offset`, `archived_at` (самой новой пачки), `size`, `blocks` (`jsonb`: `firstSeq`, `lineCount`, `offset`, `length` каждого блока). Попытка без вывода — строка с `size = 0`, объекта нет. FK на `jobs` нет, как у `job_log_batches`.
- **Перенос** — та же почасовая уборка. Берутся попытки, у которых все пачки старше 7 дней. На попытку — одна транзакция: `pg_try_advisory_xact_lock` (попытку переносит один координатор, остальные её пропускают) → запись объекта → строка в `job_log_segments` и `DELETE` пачек → COMMIT.
- **Сбой посреди переноса:** транзакция откатывается, пачки остаются в Postgres; следующий проход пишет тот же объект под тем же ключом.
- **Хранилище недоступно:** проход прекращается, логи остаются в Postgres до следующего часа.
- **Пачки, пришедшие после переноса** (повтор из stream-а при малом `Retention`): уже перенесённые удаляются, новые становятся ещё одним сегментом. Из истории перенесённые пачки исключены, поэтому строки не повторяются.
- **Срок** — 30 дней от записи лога, а не от переноса (`LogArchive:TotalRetention`, §13). Сначала удаляется объект, потом строка: сбой между ними не оставляет объектов без строк.

Saga-репозиторий MassTransit: EF Core, **пессимистичная** конкурентность (`ConcurrencyMode.Pessimistic`) и Postgres-блокировки (`UsePostgres()`): по умолчанию MassTransit генерирует блокировки в стиле SQL Server. Попытки загружаются вместе со строкой saga (`CustomizeQuery(q => q.Include(j => j.Attempts).AsSplitQuery())`, отдельным запросом после блокировки — с v1.40, ADR-48): без этого saga не видит уже записанную попытку и вставляет её второй раз (нарушение PK). Попыток не больше `MaxAttempts` (≤ 10, §7), поэтому грузятся все. Блокировку берёт строка `jobs`, попытки меняются только под ней.

**Транзакция saga и уровень изоляции (ADR-39, ADR-48).** Saga работает в транзакции outbox-а endpoint-а (`UseEntityFrameworkOutbox`, `ExistingDbContext`). С v1.40 она открывается на `ReadCommitted` (`AddEntityFrameworkOutbox(o => o.IsolationLevel = ReadCommitted)`; в MassTransit 8.5 это одна настройка на `DbContext`, по умолчанию `RepeatableRead`). Если `SELECT … FOR UPDATE` ждёт строку, которую держит другая транзакция, то после её коммита ожидающий получает новую версию строки и продолжает — без `40001`. Связанные строки (попытки job-а; задачи и рёбра run-а) грузятся **отдельными запросами** (`AsSplitQuery`): они выполняются уже после блокировки и видят всё, что закоммитил предыдущий владелец строки. Одним `SELECT … JOIN` так нельзя: Postgres перечитал бы после ожидания только заблокированную строку, а присоединённые — взял бы из снимка начала запроса (старый список попыток → дубль попытки, §5.1). Меняют связанные строки только под блокировкой своей строки saga, поэтому отдельные запросы видят согласованное состояние.

Внутри координатора сообщения одного job-а (или run-а) по-прежнему идут по очереди: `UsePartitioner(32, ctx => ctx.CorrelationId)` на endpoint-е saga, до outbox-а, ключ — `JobId` (§4.2) или `RunId` (§15.4). Без разбивки одновременные сообщения одного job-а занимали бы слоты обработки и соединения Postgres, ожидая блокировку друг друга. Между координаторами второй просто ждёт блокировку.

**Повторы `40001` между координаторами (v1.35, #207; до v1.40).** На `RepeatableRead` столкновения между координаторами давали `40001`, и их повторял `UseMessageRetry`. С v1.40 (ADR-48) загрузка saga `40001` не даёт; `SagaRetryPolicy` остаётся для `40P01`, транзиентных ошибок соединения и гонки вставки в inbox. Как это работало:
- **Кто бросает обёртку.** Saga грузит строку через EF Core, а запросы EF идут через execution strategy провайдера. У Npgsql стратегия по умолчанию — `NpgsqlExecutionStrategy`, она ничего не повторяет. Транзиентное исключение она оборачивает в `InvalidOperationException` «An exception has been raised that is likely due to a transient failure» (efcore.pg, `Storage/Internal/NpgsqlExecutionStrategy.cs`). Внутри лежит `PostgresException 40001`, а `PostgresException.IsTransient` для `40001` и `40P01` — `true` (npgsql, `PostgresException.cs`). Outbox MassTransit тут ни при чём: исключение летит из `DbContextSagaRepositoryContext.Load`, из `SELECT … FOR UPDATE` строки `jobs`.
- **Почему фильтр его ловит.** `r.Handle<T>(filter)` в MassTransit проверяет не только само исключение, но и самое внутреннее — `GetBaseException()`, а у `AggregateException` — базовые исключения каждого вложенного (`ExceptionSpecification.Match<T>`, MassTransit.Abstractions 8.5.13). Базовое исключение обёртки — `PostgresException 40001`. Это `NpgsqlException` с `IsTransient`, и `Handle<NpgsqlException>(e => e.IsTransient)` совпадает. Так задумано в MassTransit, а не совпало случайно. Промежуточные уровни цепочки (между внешним и самым внутренним) фильтр не смотрит.
- **Почему тест не видел повторов.** Тест их не считал. Он считал логи с `40001` (уровня `Warning` и выше) и fault-ы через `IConsumeObserver`. Пока повторы не исчерпаны, MassTransit придерживает уведомление о fault-е: `RetryConsumeContext` копит их и отдаёт только в финальном `RetryFaulted` (`NotifyPendingFaults`). Повтор, который в итоге удался, fault-а не даёт. Разбор логов одного прогона: 245 записей с `40001` — 153 ошибки запроса EF (`Microsoft.EntityFrameworkCore.Query`, по одной на каждую неудачную загрузку) и 92 `R-RETRY` от MassTransit (по одной на сообщение, при первом повторе, `ConsumeContextRetryPolicyContext.CanRetry`). 92 сообщения ушли на повтор, всего было 153 неудачные загрузки, в итоге все 200 обработаны, fault-ов 0. Сотни `40001` в логах — это и были повторы.
- **Почему до разбивки по job-у были fault-ы.** 30 сообщений одного job-а внутри одного координатора сталкивались все со всеми: 4 повтора с интервалами 0,1–2 с не хватало, и сообщения уходили в `job-state_error`. Между двумя координаторами каждое сообщение спорит максимум с одним другим, и повторов хватало — для job-а. Для run-а это неверно: строка run-а горячая, `JobCompleted` большого run-а приходят десятками в секунду, и на приёмке M7 одно сообщение проиграло все 5 попыток подряд (ADR-48).

Политика повторов вынесена в `SagaRetryPolicy`, unit-тест закрепляет, что она повторяет (обёртку Npgsql с `40001`/`40P01`, `DbUpdateException` с транзиентной причиной, гонку вставки в inbox) и чего не повторяет (другие нарушения ограничений, `InvalidOperationException` без транзиентной причины). Тесты на два координатора (job и run) с v1.40 требуют, чтобы не было ни `40001`, ни fault-ов, а итоговое состояние было верным.

### 5.2. Как saga выдаёт попытки

```
событие JobStarted(n):                             (attempt[n] — строка job_attempts попытки n)
  n != CurrentAttempt                              → игнорировать (устаревшее)
  state = queued                                   → attempt[n]: worker_id, started_at; state = running
  любое другое состояние                           → attempt[n]: started_at ??= …, worker_id ??= …; статус не меняется
    (running — дубль; retrying и терминальные — опоздал после JobFinished(n) / AttemptLost(n))

событие JobFinished(n, succeeded | canceled):      (в queued и running одинаково, §3.1)
  n != CurrentAttempt                              → игнорировать
  иначе                                            → attempt[n]: worker_id, result, exit_code, error, finished_at;
                                                     FinishedAt = now; succeeded / canceled (CancelRequestedAt не важен)

событие AttemptLost(n) или JobFinished(n, failed/timed_out):   (в queued и running)
  n != CurrentAttempt                              → игнорировать (устаревшее/дубль)
  attempt[n]: result (+ для JobFinished: worker_id, exit_code, error, finished_at)   — настоящий результат всегда
  CancelRequestedAt != null                        → FinishedAt = now; canceled                  (ADR-23)
  RetryOn.HasFlag(причина) и n < AttemptLimit       → state = retrying, DueAt = now + backoff
  иначе                                            → FinishedAt = now; терминальный статус (lost / failed / timed_out)

  причина: AttemptLost → Lost; JobFinished(failed) → Failed; JobFinished(timed_out) → TimedOut

запрос AttemptStarting(n, worker):                 (воркер перед стартом, §6.2; ответ — через тот же outbox, ADR-44)
  state = queued, n == CurrentAttempt:
    CancelRequestedAt != null                      → ответ Canceled          (отмена опередила старт)
    attempt[n].worker_id ∈ {null, worker}          → attempt[n].worker_id = worker; ответ Start
    иначе                                          → ответ Stale             (дубль RunJob(n) у другого воркера)
  иначе (другая попытка, другое состояние)         → ответ Stale
  job-а нет                                        → ответ Stale
  статус не меняется, JobStatusChanged не публикуется

событие JobDue:
  state = scheduled → CurrentAttempt = 1;   INSERT attempt[1];   state = queued; Send RunJob(attempt 1)
  state = retrying  → CurrentAttempt += 1;  INSERT attempt[n+1]; state = queued; Send RunJob(attempt n+1)
  иначе             → игнорировать (job отменён или уже идёт)
  RunJob уходит с приоритетом job-а (Priority), в том числе у повторов   (v1.59, ADR-60)

событие CancelJobRequested:                        (§5.5)
  state = scheduled / retrying → DueAt = null; FinishedAt = now; canceled
  state = queued / running     → CancelRequestedAt ??= now; Publish CancelJob    (повтор — ещё один CancelJob)
  терминальные                 → игнорировать

JobFinished и AttemptLost в retrying и терминальных статусах (включая canceled) → игнорировать,
  даже при n == CurrentAttempt: результат попытки уже записан и не переписывается (§3.1, ADR-18)

событие AttemptTerminalOpened(n):                  (M10, §19.4)
  строка attempt[n] есть       → attempt[n].terminal_opened_at ??= …; в любом статусе, статус не меняется
  иначе                        → игнорировать

событие AttemptSandboxReleased(n):                 (v1.57, §19.6)
  строка attempt[n] есть       → attempt[n].sandbox_released_at ??= …; в любом статусе, статус не меняется;
                                 Publish JobStatusChanged с тем же статусом: открытые карточки перечитывают job
  иначе                        → ничего не дописывать

событие AttemptPauseChanged(n):                    (v1.58, §19.7)
  revision > attempt[n].pause_revision → записать revision и paused_seconds; paused_at и paused_until — если результата ещё нет;
                                         статус не меняется, Publish JobStatusChanged с тем же статусом
  иначе                                → обогнанное сообщение, поля не менять
результат попытки (JobFinished, AttemptLost, AttemptOverdue) → paused_at = paused_until = null

событие JobFinished(n, out_of_memory):             (v1.49; в queued и running)
  как JobFinished(n, failed), но без ретрая: CancelRequestedAt != null → canceled, иначе → out_of_memory

команда RetryJob(n):                               (с v1.39, ADR-47; API — job без run-а, RunStateMachine — задача run-а)
  state ∈ {failed, timed_out, out_of_memory, lost}, n == CurrentAttempt
                               → AttemptLimit = n + 1; Reopens += 1; FinishedAt = null; DueAt = now; state = retrying
  иначе                        → игнорировать (повтор уже принят или job не в том статусе)

команда ResetJob(start):                           (с v1.39, только RunStateMachine, §15.6)
  терминальные                 → AttemptLimit = CurrentAttempt + MaxAttempts; Reopens += 1; FinishedAt = null;
                                 CancelRequestedAt = null;
                                 start → DueAt = max(StartAt, now); state = scheduled
                                 иначе → DueAt = null; state = blocked
  иначе                        → игнорировать

RetryJob и ResetJob, если песочница последней попытки ещё хранится → Publish ReleaseSandbox   (v1.57, §19.6)
```

Строка попытки создаётся, когда saga **выдаёт** попытку (`JobDue`): строка есть = попытка выдана. `worker_id` и `started_at` появляются позже, а при `AttemptLost` могут не появиться вовсе. Если строки текущей попытки нет (job перешёл в `queued` до миграции v1.8), saga создаёт её при первом событии попытки.

Всё это — одна транзакция: строка saga + строки `job_attempts` + запись в `outbox_message` (+ `inbox_state` для входящего события). Каждая смена статуса публикует в том же outbox `JobStatusChanged(jobId, status, CurrentAttempt)` (§7); событие без смены статуса (дописали `started_at`, повторный `CancelJob`) — не публикует. После COMMIT outbox-сервис отправляет `RunJob` в RabbitMQ. Отправить сообщение, «забыв» сохранить состояние, или наоборот — невозможно.

### 5.3. Создание с Idempotency-Key

Ключ генерирует клиент (UI — `crypto.randomUUID()` один раз на отправку формы; `curl`/скрипты — свой UUID). Генерировать его на прокси бессмысленно: повтор — это новый HTTP-запрос. Ключ необязателен.

API вставляет строку saga напрямую (`state = scheduled`, `DueAt = StartAt`): для создания job-а событие saga не нужно, его разбудит Dispatcher. Поэтому и `JobStatusChanged(scheduled)` публикует API, а не saga (ниже, ADR-27). `StartAt = max(startAt ?? now, now)`: не переданный или прошедший `startAt` означает «сейчас» (ADR-16). Два шага — обычный путь (новый ключ) — один запрос, повтор — два:

```sql
-- шаг 1 (EF Core: Database.SqlQuery<Guid>($"…"))
insert into jobs (correlation_id, current_state, idempotency_key, request_hash, command, start_at, due_at, trace_parent, …)
values (@Id, 'scheduled', @Key, @Hash, @Command, @StartAt, @StartAt, @TraceParent, …)
on conflict do nothing                    -- без target-а: PK (повтор лямбды) и idempotency_key
returning correlation_id as "Value";

-- шаг 2, только если шаг 1 вернул 0 строк (EF Core: LINQ, AsNoTracking)
select * from jobs where correlation_id = @Id;          -- наша вставка из прошлой итерации стратегии → 201
select * from jobs where idempotency_key = @Key;        -- иначе — повтор запроса клиентом → 200 / 422
```

Шаг 2 читает строку целиком: ответ `200` отдаёт **текущее** состояние job-а (§7), а не только `correlation_id`. Шаг 1 нельзя композировать (`First`/`Single` оборачивают SQL в подзапрос, а `INSERT` в подзапросе Postgres не допускает) — результат материализуется как есть (`ToListAsync`).

Почему не в один запрос:
- `RETURNING` при `ON CONFLICT DO NOTHING` возвращает **0 строк**, а не существующую запись.
- Трюк `ON CONFLICT DO UPDATE … RETURNING` каждый повтор физически перезаписывает строку и берёт её блокировку.
- CTE «вставь или прочитай» в одном операторе ловит гонку: в `READ COMMITTED` снимок берётся на весь оператор, и строку, закоммиченную конкурентом, `select` в том же операторе не увидит.

Альтернатива на чистом EF Core — `SaveChangesAsync` и перехват `DbUpdateException` с `PostgresException.SqlState == "23505"`; подходит, но проще ошибиться в обработке.

**Событие создания (ADR-27).** Статус `scheduled` появляется без saga, поэтому `JobStatusChanged(id, "scheduled", 0)` для SSE событий (§7) публикует API — через bus outbox, в **той же транзакции**, что и вставка:
- явная транзакция внутри `Database.CreateExecutionStrategy().ExecuteAsync(…)` (стратегия с ретраями не допускает транзакцию, открытую вне неё) → шаг 1 → если вставлена строка: `IPublishEndpoint.Publish` + `SaveChangesAsync` (строка в `outbox_message` через **тот же** scoped `DbContext`) → `COMMIT`. Без явной транзакции шаг 1 коммитится сам (autocommit), и событие оказалось бы в отдельной транзакции: падение между ними — job есть, события нет;
- только на `201`. Ветка «повтор» (шаг 2, `200`/`422`) ничего не публикует: job уже был создан, его событие уже ушло;
- **ретраев на сервере нет** (с v1.36 спека совпадает с кодом). `EnableRetryOnFailure` не включён, поэтому `CreateExecutionStrategy()` возвращает `NpgsqlExecutionStrategy` по умолчанию: лямбда выполняется один раз, транзиентная ошибка оборачивается в `InvalidOperationException` и уходит клиенту как `503` + `Retry-After: 1` (§7). Повторяет клиент — с тем же `Idempotency-Key` это безопасно (UI так и делает, §8.3). Код ниже рассчитан и на стратегию с ретраями, если её включат; пока эта ветка не исполняется.
- **если стратегия будет повторять лямбду** — целиком, в том числе после транзиентного обрыва, когда COMMIT на самом деле прошёл. Поэтому `correlation_id`, время и отпечаток вычисляются **до** `ExecuteAsync` и в повторе те же, а шаг 1 — `ON CONFLICT DO NOTHING` **без** target-а (ловит и PK, и уникальный ключ). Шаг 1 вернул 0 строк → сначала ищем строку с **нашим** `correlation_id`: нашлась — это наша же вставка из прошлой итерации, ответ `201` без повторной публикации (событие закоммичено вместе с ней). Не нашлась → шаг 2 по ключу, как раньше. Не нашлась, а ключа нет → сработал **другой** уникальный индекс `jobs`: это баг, ответ `500` (DO NOTHING без target-а глотает конфликт по любому уникальному индексу, поэтому новый уникальный индекс в `jobs` — повод пересмотреть эту схему, например при `(owner_id, idempotency_key)`). Так повтор лямбды не даёт ни `500` на PK, ни второго job-а без ключа ([EF Core: transaction commit failure](https://learn.microsoft.com/ef/core/miscellaneous/connection-resiliency#transaction-commit-failure-and-the-idempotency-issue));
- откат вставки откатывает и событие; после COMMIT событие доставит outbox-сервис любого координатора.

**Отпечаток запроса (`request_hash`).** SHA-256 от канонической формы **разобранного** запроса (DTO → JSON через source-gen контекст → `SHA256.HashData`). ⚠ Хэшируем запрос **как пришёл, до подстановки значений по умолчанию и до приведения `startAt` к `now`**: если `startAt` не передан, хэшируется `null`, а не `now()`. Каноническая форма:
- `startAt` — в UTC: один момент в `Z` и в `+03:00` даёт один отпечаток;
- `retryOn` — отсортирован (ординально): порядок флагов не важен;
- `command` — как есть, без trim;
- `retry: null` ≠ `retry: {}` ≠ явные умолчания; `retryOn: null` ≠ `retryOn: []`;
- `name`, `description` — как есть; `tags` — отсортированы (ординально): порядок тегов не важен; `tags: null` ≠ `tags: []`;
- поля v1.30 (`name`, `description`, `tags`) в каноническую форму попадают, только если пришли (не `null`), и тогда версия — `2`. Запрос без них даёт байт в байт тот же JSON, что до v1.30, с `version: 1`: повторы старых запросов совпадают с сохранёнными отпечатками;
- `memoryMiB` и `cpuMillis` (v1.49) — тоже только если пришли; тогда версия — `5`;
- `priority` (v1.59) — так же: только если пришёл, у job-а это версия `7`. Явный `"normal"` и отсутствие поля — разные запросы, хотя job получается одинаковый;
- первым полем — версия формата (`version: 1`, `2`, …). Отпечатки хранятся бессрочно, поэтому формат **не меняется**: изменение — только новой версией, иначе повторы старых запросов получат `422`. Unit-тест фиксирует отпечаток эталонного запроса.

Считается всегда, даже без ключа. Сравнение — по содержимому байтов (`CryptographicOperations.FixedTimeEquals`).

**Время.** `created_at`, `updated_at` и `start_at` усекаются до микросекунд **до** вставки (точность `timestamptz`): тело `201` совпадает с тем, что потом отдают `GET` и повтор `200`. В `timestamptz` пишется только UTC (Npgsql не принимает `DateTimeOffset` с ненулевым смещением).

**Трейс-контекст (ADR-35).** `trace_parent` — W3C `traceparent` (`00-<trace-id>-<span-id>-<flags>`) текущего `Activity` запроса, собранный из `TraceId`/`SpanId`/`ActivityTraceFlags`; нет `Activity` (трейсинг выключен) → `null`. Колонка пишется только при вставке и больше не меняется: на неё ссылаются трейсы всех попыток. В отпечаток запроса не входит.

**Конкурентные повторы.** Второй запрос с тем же ключом ждёт на уникальном индексе, затем идёт по ветке «повтор» → `200`. `409 Conflict` не нужен.

**Хранение ключей.** В MVP — вместе с job-ом, бессрочно. С появлением auth индекс станет `(owner_id, idempotency_key)`.

### 5.4. Dispatcher

Будит job-ы, у которых наступил `due_at`: и первый старт по `start_at`, и следующую попытку после backoff. Транзакция короткая: публикация идёт **в outbox-таблицу той же транзакции**, а не по сети.

```
BEGIN
  SELECT correlation_id FROM jobs
   WHERE due_at <= now()
   ORDER BY priority DESC, due_at
   FOR UPDATE SKIP LOCKED
   LIMIT 50;                                   ← строки, которые держит saga, пропускаются
  для каждой: Publish JobDue(jobId)            ← bus outbox: INSERT в outbox_message
  UPDATE jobs SET due_at = null WHERE correlation_id = ANY(@ids)
COMMIT                                         ← после COMMIT outbox-сервис отправит JobDue
```

В EF Core: `BeginTransactionAsync` → `FromSql` (с `FOR UPDATE SKIP LOCKED`) → `IPublishEndpoint.Publish` (bus outbox пишет в тот же `DbContext`) → `ExecuteUpdateAsync` → `SaveChangesAsync` → `CommitAsync`.

- **`LIMIT 50` + `SKIP LOCKED`** делит работу между координаторами: никто никого не ждёт, ни одна строка не достаётся двоим.
- **Порядок** (v1.59, ADR-60): если пора запускать больше одной пачки, сначала идут job-ы с более высоким приоритетом, внутри уровня — с более ранним `due_at`.
- **Процесс упал до COMMIT** → откат, `due_at` остался, следующий тик обработает снова.
- **`JobDue` пришёл дважды** (Dispatcher снова поднял строку, пока saga ещё не обработала первый) — saga игнорирует `JobDue` вне состояний `scheduled`/`retrying`.
- Чтобы задержка была меньше секунды, триггер на изменение `due_at` делает `pg_notify('jobs_due', '')`; Dispatcher слушает канал через `NpgsqlConnection.WaitAsync`. Поллинг раз в секунду остаётся страховкой.
- Страховка от зависшей сессии: `idle_in_transaction_session_timeout = 30 s` для соединений Dispatcher-а.

**Трейсы (ADR-35).** Строка в БД — граница без заголовков: у тика Dispatcher-а нет родительского `Activity`, поэтому контекст запроса `POST` берётся из `jobs.trace_parent` (`SELECT` возвращает её вместе с `correlation_id`).
- **Пустой тик трейсов не даёт.** Команды Npgsql без родительского `Activity` не трейсятся, так что `SELECT` тика не пишется. Это же правило убирает фоновые запросы без родителя: уборки (§5.1), `ObservableGauge` метрик (§9). Настройка одна на все соединения сервиса (`NpgsqlTracing` в `TaskFlow.Persistence`, `ConfigureTracing` у data source):
  - фильтр и команд, и **батчей** (`ConfigureCommandFilter`, `ConfigureBatchFilter`): `SaveChanges` в EF Core идёт через `NpgsqlBatch`, и без второго фильтра запись в outbox давала бы корни;
  - открытие физического соединения не трейсится (`EnablePhysicalOpenTracing(false)`): Npgsql 10 пишет его спаном `CONNECT <db>` мимо фильтра команд, а пул открывает соединения в фоне, вне какого-либо запроса;
  - `JobsDueListener` открывает своё соединение через data source с той же настройкой (без пула: `LISTEN` живёт на соединении и не должен возвращаться в пул), иначе `LISTEN` давал бы корень;
  - настройка подключается в runtime (`AddPostgres`), а не в design-time фабрике контекста: та строит data source без строки подключения, и `dotnet ef` бы падал.
- **Тик с job-ами** — спан `dispatch due jobs` (`ActivitySource("TaskFlow")`, атрибут `taskflow.dispatch.batch_size`), открывается после `SELECT`; в нём `UPDATE` и `COMMIT`. Корень `dispatch job` создаётся внутри отдельного async-метода, где `Activity.Current` обнуляется: изменение `AsyncLocal` внутри async-метода не видно вызывающему, поэтому после публикации текущим снова становится тик. Это держит тест: `UPDATE … due_at` — ребёнок тика.
- **Каждый job пачки** — спан `dispatch job`, **корень нового трейса** (не дочерний к тику: у спана один родитель, а job-ов в пачке до 50), с links на контекст из `trace_parent` и на спан тика, атрибут `taskflow.job.id`. `Publish(JobDue)` вызывается внутри этого спана, поэтому outbox сохраняет его контекст, и дальше MassTransit сам тянет трейс: saga → `RunJob` → worker → saga.
- `trace_parent` = `null` или не разбирается (`ActivityContext.TryParse` → `false`) → спан без link-а; тик из-за этого не падает.
- Ретрай — новый `JobDue` от Dispatcher-а, то есть новый трейс с link-ом на тот же `POST`: связи «звездой», а не цепочкой, saga для этого ничего не хранит.

### 5.5. Cancel

API публикует `CancelJobRequested(jobId)` (через bus outbox) и отвечает `202`, для терминального job-а — `409`. Дальше решает saga:
- `scheduled` / `retrying` → `canceled`, `DueAt = null`, `FinishedAt = now`; новых попыток нет, у уже закрытых попыток результат не меняется;
- `queued` / `running` → `CancelRequestedAt = now` (повторный запрос время не перезаписывает, но `CancelJob` публикуется ещё раз), Publish `CancelJob(jobId)` всем воркерам. Job закрывает событие текущей попытки:
  - `JobFinished(canceled)` → `canceled` (обычный путь: воркер остановил процесс);
  - `JobFinished(failed | timed_out)` или `AttemptLost(n)` → `canceled` без ретрая, у попытки — её настоящий результат (§3.1, ADR-23);
  - `JobFinished(succeeded)` → `succeeded`: команда успела отработать;
- терминальный job (успел завершиться, пока запрос шёл через outbox) → `CancelJobRequested` игнорируется. API уже ответил `202`: это «запрос принят», а не «job отменён»; итог клиент видит по статусу;
- если после отмены приходит `JobStarted` — saga ещё раз публикует `CancelJob`. С v1.34 это страховка для одного случая: воркер не дождался ответа на `AttemptStarting` и запустил команду без проверки (fail-open, ADR-44).

**Отмена до старта (с v1.34, ADR-44).** Воркер перед запуском команды спрашивает saga (`AttemptStarting`, §5.2). Если запрос отмены уже записан (`queued` + `CancelRequestedAt`), saga отвечает `Canceled`, и воркер публикует `JobFinished(canceled, "Canceled before start.")` без `JobStarted` и без процесса — дальше обычный путь `JobFinished(canceled)` → `canceled`. Так отмена не зависит от того, были ли живые воркеры, когда пришёл `CancelJob`, и сколько `RunJob` пролежал в очереди. `CancelJob`, пришедший, пока воркер ждёт ответа, тоже не даёт запустить команду: попытка зарегистрирована в реестре воркера до запроса (§6.2).

Сколько занимает отмена запущенного job-а: доставка `CancelJobRequested` → saga → `CancelJob` → воркер шлёт SIGTERM всем процессам cgroup попытки. Команда, которая SIGTERM не перехватывает, завершается сразу (DoD M3: ≤ 2 с); перехватившая (`trap '' TERM`) — через kill grace `cgroup.kill`-ом (§13). Затем сброс логов (≤ `LogFlushTimeout`) и `JobFinished(canceled)`: при доступном stream сброс занимает миллисекунды, при недоступном статус `canceled` придёт позже смерти процесса на `LogFlushTimeout` — поэтому DoD M3 меряет их отдельно.

### 5.6. Сторож просроченных попыток (с v1.33, ADR-43)

Воркер, замороженный целиком, обнаруживает брокер (§3.3). Сторож нужен для другого случая: соединение живо, а код, который ведёт попытку, завис. Таймаут тогда не срабатывает, `JobFinished` не приходит, и job висит в `running` до `consumer_timeout` (25 ч). В DAG-е вместе с ним висит весь run.

- **Кто ищет.** Каждый координатор раз в `AttemptWatchdog:Interval` (§13) выбирает job-ы в `running`, у текущей попытки которых нет результата и `started_at + timeout_seconds + grace < now`. `grace` — та же настройка `StateGauges:StuckRunningGrace`, что у метрики `taskflow.jobs.stuck_running` (§9). Запрос идёт без родительского `Activity` (§5.4), не больше 100 строк за проход.
- **Пауза (v1.58, §19.7).** Если попытку хоть раз ставили на паузу (`pause_revision > 0`), к сроку добавляются 30 мин — весь лимит паузы, а не её точная длина: так сторож не зависит от потерянного или опоздавшего сообщения о паузе. То же условие — у `taskflow.jobs.stuck_running`. Цена: зависание такой попытки заметят на полчаса позже.
- **Что публикует.** `AttemptOverdue(jobId, attempt)` на каждую найденную попытку, без outbox: сторож ничего не меняет в БД, и потерянное сообщение найдётся на следующем проходе. Сторожей несколько, поэтому дубли нормальны — их отсекает saga.
- **Что решает saga.** Решение принимает она, сторож только напоминает. В `running` saga сверяется со своими часами: попытка текущая, результата нет, срок действительно истёк. Тогда:
  - попытка получает результат `lost` с ошибкой `attempt overdue`;
  - в outbox уходит fanout `StopAttempt(jobId, attempt)`;
  - дальше — та же развилка, что для `AttemptLost`: ретрай по `RetryOn.Lost` или `lost`; при запрошенной отмене — `canceled`.
  - Устаревшая попытка, другое состояние или срок, который по часам saga ещё не истёк, — событие игнорируется.
- **Что делает воркер на `StopAttempt`.** Это отдельный consumer в той же exclusive-очереди `worker-control-{id}`, что и `CancelJob`, — не код попытки, который мог зависнуть.
  - Если попытка `(jobId, attempt)` есть на воркере, consumer помечает её остановленной: зависший код, если очнётся, не опубликует `JobFinished`, как при self-fencing (ADR-19).
  - Затем пишет в `cgroup.kill` её cgroup напрямую.
  - Чужие и уже закончившиеся попытки он пропускает. `StopAttempt` адресован попытке, а не job-у: ретрай `n + 1` на другом воркере он не трогает.
- **Чего сторож не ловит.**
  - Зависание до `JobStarted`: `started_at` ещё нет, а `RunJob` в очереди может законно ждать воркера сколько угодно.
  - Сам зависший код: если он не вернётся, `RunJob` остаётся unacked, и слот воркера занят до `consumer_timeout`. В k8s такой под перезапустит liveness-проба (M13).
- **Метрика** `taskflow.job.attempts_overdue` — saga, при переходе (§9).

---

## 6. Worker

### 6.1. Внутреннее устройство

```
Worker (generic host + MassTransit)
 ├─ RunJobConsumer       очередь run-job: Redelivered? → проверка у saga (AttemptStarting) → JobStarted → выполнение → JobFinished
 ├─ CancelJobConsumer    временная очередь worker-control-{id}: отмена попытки этого job-а, если она на этом воркере; иначе ничего
 ├─ OpenTerminalConsumer M10: та же временная очередь; попытка на этом воркере → сеанс терминала (§19), иначе ничего
 ├─ HeartbeatService     Publish WorkerHeartbeat каждые 5 с, TimeToLive = интервал heartbeat-а (§13)
 ├─ ConnectionWatcher    fence на доставку RunJob: её канал или соединение закрыты не приложением (событие или опрос раз в 1 с) → сразу убить job (self-fencing, §6.2)
 └─ JobExecution
     ├─ ProcessRunner    /bin/bash -c, свой workdir, своя cgroup; с M2 — внутри bwrap
     ├─ LogPump          stdout/stderr → буфер строк → батчи → RabbitMQ Stream (RabbitMQ.Stream.Client); последняя пачка — IsLast; FilterValue = JobId
     ├─ JobCgroup        cgroup v2 попытки: создать, поместить процесс, перечислить, cgroup.kill, ждать populated 0, удалить
     └─ Signals          P/Invoke kill(pid, SIGTERM) всем процессам cgroup → grace → cgroup.kill
```

`WorkerId` = имя пода (`Environment.MachineName`), а не константа из env.

**Слоты (M10, ADR-53).** Воркер выполняет до `Worker:Slots` попыток одновременно (по умолчанию 4, §13). У каждой своя cgroup, рабочий каталог, песочница, LogPump, fence и источник отмены; общие у них — соединения с RabbitMQ, stream-producer и дедлайн shutdown-а. Попытки одного воркера друг о друге не знают: отмена, таймаут и `StopAttempt` трогают только свою.

**Логи — best-effort (ADR-11).** Выполнение job-а от RabbitMQ Stream не зависит:
- чтение stdout/stderr **никогда не ждёт** stream: читатели pipe-ов добавляют строку в ограниченный буфер (ёмкость — §13) под короткой блокировкой и не ждут места. Если читатель ждал бы место в буфере, pipe переполнился бы и команда встала бы на `write`. Отправитель забирает весь накопленный буфер одним захватом блокировки (два списка меняются местами, ADR-29);
- буфер полон → строка отбрасывается, счётчик отброшенных растёт. Когда место появляется, в буфер первой идёт строка `[dropped N lines]` (в тот поток — stdout/stderr, — из которого строки потеряны), счётчик обнуляется;
- лимит логов на попытку исчерпан (§13) → одна строка `[truncated]`, дальше вывод **читается и отбрасывается** до конца процесса — по той же причине: pipe нельзя перестать читать. `[truncated]` — лимит попытки, `[dropped N lines]` — временная перегрузка; это разные причины;
- недоступный stream, ошибка отправки или неподтверждённая пачка не делают job `failed` и не меняют результат; пачки, которые не удалось отправить, теряются (предупреждение в лог сервиса, метрика — §9);
- stream-соединение воркера и его обрыв не связаны с self-fencing (ADR-19 — про AMQP-канал `RunJob`) и с health check-ами воркера;
- сброс логов перед `JobFinished` (последние пачки + маркер `IsLast`, §6.2) ограничен по времени (§13); не успели — остаток теряется, `JobFinished` публикуется всё равно;
- любая ошибка в отправке логов, включая непредвиденную, остаётся внутри LogPump: предупреждение в лог, `JobFinished` публикуется с настоящим результатом попытки;
- пачки отправляются, не дожидаясь подтверждения предыдущих: в полёте до `MaxBatchesInFlight` неподтверждённых (§13), подтверждения собираются при сбросе. Порядок пачек в stream-е сохраняется — отправка последовательная, параллельно только ожидание подтверждений (ADR-29);
- `Ts` строки — настенное время воркера на старте попытки плюс монотонное время от старта (`TimeProvider.GetTimestamp`): часы на каждую строку не читаются, порядок `Ts` внутри попытки не нарушается при коррекции часов.

### 6.2. Обработка `RunJob`

```
Consume(RunJob job):
  if context.ReceiveContext.Redelivered     → Publish AttemptLost(job.JobId, job.Attempt); return   // ack, НЕ запускать
  зарегистрировать попытку (jobId, attempt) в реестре                       // CancelJob с этого момента её остановит
  она там уже есть                          → return                         // дубль RunJob, пока первый ещё идёт: ничего не публиковать
  verdict = Request AttemptStarting(job.JobId, job.Attempt, workerId)       // ≤ StartCheckTimeout (§13)
  Canceled или CancelJob пришёл во время ожидания → LogBatch(IsLast, Lines = []); Publish JobFinished(canceled); return
  Stale                                     → return                         // попытка не наша: ничего не публиковать
  дедлайн shutdown-а во время ожидания      → LogBatch(IsLast); Publish JobFinished(failed, worker_shutdown); return
  Start или таймаут (fail-open)
  Publish JobStarted(job.Attempt)
  result = RunProcess(job, timeout, cancelToken)       // LogPump параллельно
  flush logs; последняя пачка с IsLast = true          // до JobFinished, ≤ LogFlushTimeout (§13); не успели — дальше без них
  Publish JobFinished(job.Attempt, result)
  return                                               // MassTransit делает ack после выхода из Consume
```

- **Маркер конца логов.** Пачку с `IsLast = true` пишет тот, кто публикует `JobFinished`, — после сброса логов и до `JobFinished`, при любом результате (`succeeded`, `failed`, `timed_out`, `canceled`, `worker_shutdown`). Без маркера заканчиваются попытка с `AttemptLost` (её `RunJob` получил другой воркер) и self-fencing (`JobFinished` не публикуется); их SSE закрывает страховочный таймаут (§7).
- **Входы и выходы (с v1.41, §17.2–§17.3).** Между `Start` и `JobStarted` воркер скачивает входы по URL из `AttemptStartDecision`; не вышло — `AttemptLost`. После команды и сброса логов, до `JobFinished`, загружает выходы. У job-а с входами или выходами таймаут ответа saga — тоже `AttemptLost`, без fail-open.
- `Redelivered` выставляет **RabbitMQ**, если сообщение уже кому-то доставлялось и вернулось в очередь без ack. Флаг консервативен: попытка засчитывается потерянной, даже если прежний воркер умер до старта процесса.
- ⚠ На endpoint `run-job` **нельзя** включать `UseMessageRetry` (повтор в памяти = незаметный повторный запуск команды) и `UseDelayedRedelivery` (отправляет новую копию с `Redelivered = false`, защита ломается). Исключение из `Consume` → сообщение уходит в `run-job_error`, saga узнаёт о проблеме по `AttemptLost`/`lost` от следующей доставки или по алерту.
- Публикации ждут подтверждения брокера (publisher confirms включены в MassTransit по умолчанию), поэтому ack `RunJob` происходит только после того, как `JobFinished` принят RabbitMQ.
- Если воркер упал после публикации `JobFinished`, но до ack, `RunJob` вернётся в очередь, следующий воркер пришлёт `AttemptLost(n)`, а saga его проигнорирует: попытка `n` уже завершена. Если saga обработает `AttemptLost(n)` раньше `JobFinished(n)`, попытка останется `lost`, а `JobFinished(n)` будет отброшен (§3.1, ADR-18).
- **Self-fencing (ADR-19).** Потеря соединения с RabbitMQ во время попытки (со слотами — всех попыток воркера: канал у них общий) → воркер **сразу** убивает её процессы (`cgroup.kill`, без SIGTERM и grace) и **не** публикует `JobFinished`; `Consume` завершается без ack (канал уже закрыт). Попытку закрывает `AttemptLost(n)`: брокер вернёт `RunJob(n)` в очередь, и его получит другой воркер (или этот же после переподключения) с `Redelivered = true`. Так у потерянной попытки один сигнал и одна причина для `RetryOn` — `lost`.
  - Сигнал потери — закрытие **канала, по которому пришёл этот `RunJob`**, не по инициативе приложения (`ChannelShutdown`, `Initiator != Application`; решение принимается по `channel.CloseReason`, который выставлен до вызова обработчиков). Это не глобальный наблюдатель соединения, а fence на конкретную доставку: при штатной остановке канал закрывается приложением и только после выхода `Consume`, поэтому с shutdown-ом не путается. Observer-ы MassTransit (`IReceiveEndpointObserver`) и health check шины для этого не годятся: срабатывают только после выхода consumer-а.
  - **Подстраховка опросом (v1.18).** Событие `ChannelShutdown` до fence иногда не доходит: в M3 воспроизведено после перезапуска воркера (1 обрыв из 6) — соединение признано мёртвым (heartbeat), MassTransit переподключается, а fence молчит, и попытка живёт до конца команды. Поэтому fence, пока идёт попытка, раз в 1 с (§13) проверяет и `CloseReason` канала доставки, и `CloseReason` **соединения**, по которому он открыт; закрыто не приложением → то же самое, что событие. Срабатывает первый из сигналов, задержка в худшем случае +1 с к обнаружению обрыва. Проверка соединения ловит и случай, когда канал закрыт «приложением», но из-за потери соединения. В строке лога о self-fencing — каким сигналом замечено (событие / опрос / уже закрыто при старте) и причина закрытия: так видно, как часто событие теряется (корень в клиенте RabbitMQ не найден).
  - MassTransit при обрыве сам отменяет `ConsumeContext.CancellationToken`; этот токен вместе с fence — «убить сразу» для процесса попытки, а не вежливая остановка. Выход из `Consume` — `return`, без исключения: ack на мёртвом канале падает в лог, копии в `run-job_error` нет.
- **Graceful shutdown (ADR-20).** SIGTERM → endpoint `run-job` перестаёт получать сообщения → текущие попытки получают до `ShutdownJobWait` на завершение (дедлайн общий, поэтому время остановки от числа слотов не зависит) → затем останавливаются (SIGTERM → grace → `cgroup.kill`) → `JobFinished(failed, error = worker_shutdown)` → ack. Дедлайн `ShutdownJobWait` — **свой токен воркера**: его запускает `ApplicationStopping`, а `ConsumeContext.CancellationToken` при этом не отменяется. `ConsumerStopTimeout` MassTransit не используется: после отмены токена consumer-а MassTransit не делает ack, даже если `Consume` завершился нормально, и `RunJob` вернулся бы в очередь (→ `AttemptLost` вместо `worker_shutdown`). `worker_shutdown` ставится только по этому дедлайну, а не по «какой-то токен отменился» (self-fencing и cancel — другие причины; если job ещё и отменён — `canceled`, ADR-28). Таймауты хоста (`HostOptions.ShutdownTimeout`) и MassTransit (`StopTimeout`) выводятся из опций воркера и покрывают всю цепочку, `terminationGracePeriodSeconds` / `stop_grace_period` больше неё (§13); несогласованные значения → воркер не стартует. Shutdown тратит попытку (§16 вопрос 1).
- **Проверка перед стартом (с v1.34, ADR-44).** До `JobStarted` воркер отправляет saga запрос `AttemptStarting(jobId, attempt, workerId)` (request client MassTransit) и ждёт ответ не дольше `JobCancellation:StartCheckTimeout` (§13). Ответы:
  - `Start` — запускать;
  - `Canceled` — запрос отмены опередил старт: `JobFinished(canceled, exitCode = null, error = "Canceled before start.")` без `JobStarted` и без процесса, перед ним — пачка-маркер `IsLast` без строк; у попытки остаётся пустой `started_at` (saga это допускает, §5.2);
  - `Stale` — попытка уже не текущая или разрешена другому воркеру (дубль `RunJob`): ack и **ничего не публиковать** — событие о чужой попытке saga приняла бы за свою;
  - нет ответа за таймаут — запускать (fail-open): предупреждение в лог и метрика (§9). Отмену в этом случае ловит повторный `CancelJob` на `JobStarted` (§5.5);
  - дедлайн shutdown-а пришёл во время ожидания — команда не запускается, `JobFinished(failed, worker_shutdown)`, как у попытки, остановленной shutdown-ом (ADR-20).
- **Cancel (ADR-28, ADR-44).** `CancelJobConsumer` и `RunJobConsumer` делят реестр попыток воркера (singleton): `(jobId, attempt)` → её источник отмены. `CancelJob` останавливает все попытки job-а на этом воркере, `StopAttempt` — одну. Попытка регистрируется **до** запроса `AttemptStarting`, поэтому `CancelJob`, пришедший во время ожидания ответа, тоже не даёт запустить команду. `CancelJob` другого job-а воркер пропускает: до v1.34 его id запоминался с TTL на случай, если `RunJob` придёт позже, — теперь это решает ответ saga.
  - Отмена источника — вне блокировки реестра (callback-и связанных токенов не выполняются под ней).
  - `CancelJob` для текущего job-а — **вежливая** остановка: токен отмены объединён с дедлайном shutdown-а (SIGTERM → grace → `cgroup.kill`), а не с fencing-токеном.
  - **Приоритет причин остановки** (результат попытки; статус job-а всё равно решает saga, ADR-23): (1) потеря соединения → `JobFinished` нет (ADR-19); (2) процесс завершился сам → его настоящий результат (`succeeded` / `failed`); (3) таймаут → `timed_out` (`ProcessRunner` выбирает его, если таймаут уже сработал к моменту остановки); (4) cancel → `canceled`, в том числе поверх shutdown-а; (5) shutdown без cancel → `failed`, `worker_shutdown`.

### 6.3. Изоляция процесса (MVP)

- Отдельный workdir `/var/lib/taskflow/jobs/<jobId>/<attempt>` (emptyDir в k8s), удаляется после завершения.
- Чистое окружение: только `PATH`, `HOME=workdir`, `TASKFLOW_JOB_ID`, `TASKFLOW_ATTEMPT` (с v1.41 — ещё `TASKFLOW_INPUTS`, §17.2). Пара `(TASKFLOW_JOB_ID, TASKFLOW_ATTEMPT)` — idempotency/fencing-ключ для внешних систем (§6.4).
- Контейнер воркера: сам воркер — non-root, rootfs read-only, кроме workdir-ов, кеша ресурсов и `/tmp` (в compose — `read_only: true`, `tmpfs: /tmp`, анонимные тома для `/var/lib/taskflow/jobs` и `/var/lib/taskflow/cache` у каждой реплики). Права, которые нужны для cgroup и bwrap, — ниже, в «Требованиях к окружению».

**cgroup v2 на попытку (M1)** — сдерживание, без лимитов (ADR-14):
- Воркер работает в делегированном поддереве cgroup v2. Сам воркер — в листе `<поддерево>/worker`, попытки — в `<поддерево>/jobs/<jobId>-<attempt>` (правило «no internal processes»: когда позже включатся контроллеры, в родительской cgroup не должно быть процессов).
- Процесс попадает в cgroup **до** того, как начнёт что-либо порождать: воркер запускает маленькую обёртку (`sh`), она пишет свой PID в `cgroup.procs` cgroup попытки и делает `exec` в команду (`/bin/bash -c`; с M2 — `bwrap … /bin/bash -c`). Запись PID «снаружи» после `Process.Start` — гонка: bash успевает породить детей в старой cgroup.
- Остановка (таймаут, cancel, shutdown): SIGTERM каждому процессу из `cgroup.procs` → grace (§13) → запись `1` в `cgroup.kill`. Процессы, появившиеся между перечислением и `cgroup.kill`, убивает `cgroup.kill`. С M10 перед SIGTERM воркер закрывает сеансы терминала: интерактивный bash игнорирует SIGTERM и иначе занял бы весь grace (§19.2). Self-fencing — сразу `cgroup.kill`, без SIGTERM и grace: каждая секунда grace — это секунда, когда попытки `n` и `n+1` могут идти одновременно (§6.4, ADR-19).
- Попытка закончена, когда `cgroup.events` показывает `populated 0`: живых процессов нет, поэтому pipe-ы stdout/stderr закрыты и чтение логов получает EOF. Сироты вида `bash -c "sleep 999 &"` (переподвешены к init, `Process.Kill(entireProcessTree)` их не находит) тоже остаются в cgroup и тоже убиваются.
- После завершения cgroup попытки удаляется (`rmdir`). При старте воркер убивает и удаляет оставшиеся cgroup-ы попыток от предыдущего запуска.
- Нет делегированной cgroup v2 (не Linux, cgroup v1, read-only cgroupfs, нет прав) → воркер **падает на старте** с понятной ошибкой и не берёт job-ы. Fallback-а на process group или `entireProcessTree` нет: гарантия «сирот не остаётся» действует всегда.

**Песочница bwrap (M2):**
- Команда запускается как `bwrap … /bin/bash -c <command>` внутри cgroup попытки: обёртка `sh` пишет PID в `cgroup.procs` и делает `exec "$@"`; все аргументы — отдельными элементами `argv`, без склейки строк.
- Файлы: корень — read-only (`--ro-bind / /`, рекурсивно — включая `/sys/fs/cgroup`, поэтому job не может перенести себя в другую cgroup); свой `/tmp` (`--tmpfs`), свои `/dev` и `/proc`. Весь `WorkRoot` накрыт пустым `--tmpfs` и смонтирован read-only (`--remount-ro`), поверх — свой workdir на запись (`--bind`, `--chdir`): чужие workdir-ы не видны вовсе, а не только закрыты на запись. Пути из списка скрытых (по умолчанию `/var/run/secrets` — токен service account) накрываются `--tmpfs`, только если существуют. Каталог кеша ресурсов воркер добавляет в этот список всегда (v1.51): job не видит кеш и не может его изменить.
- Процессы: `--unshare-pid` — job не видит процессы воркера. Окружение воркера (`/proc/<pid>/environ`) закрыто ещё и user namespace-ом: процесс из дочернего user ns не проходит проверку доступа ptrace к процессам родительского, даже при том же uid. `--die-with-parent` **не используется** (ADR-14): `PR_SET_PDEATHSIG` срабатывает при смерти **потока**, сделавшего `fork`, а .NET запускает процесс из потока пула — bwrap мог бы умереть посреди job-а, оставив команду жить; уборку и так гарантирует `cgroup.kill`.
- Сеть: **общая с подом** (`--unshare-net` не используется): job-ам нужны `curl`, `git clone`, внешние API. Ограничивать сеть — NetworkPolicy в k8s (post-MVP).
- Проверка на старте: воркер один раз запускает bwrap с теми же флагами; не работает (нет пакета, нет прав) → воркер **падает на старте** с текстом ошибки bwrap, как без cgroup. Иначе ошибка самого bwrap выглядела бы как `failed` с кодом 1 у каждого job-а.
- Код выхода — код команды (bwrap его пробрасывает); команда, убитая сигналом, — `128 + n`, как в M1.
- В образе воркера — `bubblewrap`, `procps` (`ps`), `curl`, `ca-certificates`, а с v1.52 и инструменты для job-ов (ADR-56): git и архиваторы, обработка текста и JSON, сеть и отладка, Python 3.12 с библиотеками для данных и скрейпинга, `uv`, клиенты БД, DuckDB, `rclone`, GCC, Clang, CMake, GDB. Полный список — `src/TaskFlow.Worker/Dockerfile` и `job-tools/requirements.in`.
- `apt install` из команды не работает: корень read-only, root нет. Чего нет в образе, job кладёт в свой рабочий каталог: `uv venv` + `uv pip install`, статический бинарник через `curl` или входной ресурс (§17).

**Требования к окружению воркера** (compose, k8s, CI, локальный запуск):
- Linux, cgroup v2, ядро ≥ 5.14 (`cgroup.kill`); делегированное поддерево cgroup, доступное воркеру на запись.
- С M2 — user namespaces для bwrap (их по умолчанию блокируют seccomp в Docker/k8s и AppArmor в Ubuntu 23.10+) и `/proc` без маскировки (`--proc` внутри контейнера иначе не монтируется).
- Локально (из Rider или терминала): запуск через `systemd-run --user --scope -p Delegate=yes …`; для bwrap — пакет `bubblewrap` и непривилегированные user namespaces. На Ubuntu с `kernel.apparmor_restrict_unprivileged_userns=1` достаточно профиля `bwrap-userns-restrict` из пакета `apparmor` (есть в 24.04 и новее); без него — `sysctl kernel.apparmor_restrict_unprivileged_userns=0`.
- **Compose (M1, проверено на Docker 29.8):** `cgroup: private` + `security_opt: [writable-cgroups=true]`. Docker монтирует cgroupfs на запись и отдаёт корень cgroup namespace пользователю контейнера, поэтому воркер работает non-root (`USER $APP_UID`), без `privileged`, без дополнительных capabilities, с seccomp/AppArmor по умолчанию, без entrypoint-а от root. `cgroup: private` указывается явно: с namespace хоста `writable-cgroups` открыл бы дерево cgroup хоста. По умолчанию cgroupfs в контейнере read-only, а `SYS_ADMIN` для remount не хватает без `apparmor=unconfined` — такой вариант для cgroupfs отвергнут (с M2 AppArmor всё же снят — ради bwrap, см. ниже и ADR-21).
- **Compose, bwrap (M2, ADR-21, проверено на Docker 29.8 и 29.4):** дополнительно к правам для cgroup — `seccomp=deploy/compose/seccomp/worker-bwrap.json`, `apparmor=unconfined`, `systempaths=unconfined`; по-прежнему без `privileged` и capabilities. Каждое снимает ровно одну ошибку:
  - seccomp Docker по умолчанию разрешает `clone`/`unshare` с флагами namespace, `mount`, `umount2`, `pivot_root` только при `CAP_SYS_ADMIN` → свой профиль: профиль Docker плюс эти пять вызовов без условия (каждый нужен: без любого bwrap падает на своём шаге). С v1.54 к ним добавлен `setns` — для входа терминала в песочницу (§19.2);
  - AppArmor `docker-default` запрещает любой `mount` → `unconfined`. На хостах с ограничением user namespaces (Ubuntu 23.10+) bwrap в контейнере работает благодаря профилю хоста `bwrap-userns-restrict`, который привязан к пути `/usr/bin/bwrap`;
  - маскированный `/proc` не даёт смонтировать свежий procfs → `systempaths=unconfined`. Цена: воркеру и job-ам становятся доступны на чтение `/proc/interrupts`, `/proc/latency_stats`, `/proc/keys` (только свои ключи), `/sys/firmware` (таблицы ACPI/DMI/EFI хоста); `/proc/kcore` и `/proc/timer_list` по-прежнему только для root, `/proc/sys` для non-root воркера — только на чтение.
- **CI (GitHub Actions, `ubuntu-latest` = Ubuntu 24.04, проверено в M2):** unit-тесты процессов идут на хосте раннера в cgroup, созданной через `sudo` (`/sys/fs/cgroup/taskflow-ci`, владелец — пользователь раннера), с установленным `bubblewrap`; на раннере `apparmor_restrict_unprivileged_userns=1`, но профиль `bwrap-userns-restrict` есть, поэтому sysctl не нужен. e2e — в compose с правами выше; smoke песочницы (`tests/e2e/sandbox_smoke.sh`) — и на хосте раннера, и в контейнере воркера.
- Настройки k8s (securityContext, seccomp-профиль, cgroupns, `procMount`, `hostUsers: false`) — открытый вопрос §16, проверяются экспериментом в M13. Цель — минимальные права; `privileged` — только как временная мера.

**Дерево cgroup попытки (v1.58, §19.7):**
- Внутри cgroup попытки — два листа: `command` (песочница с командой) и `terminal` (shell-ы терминала). Пауза замораживает только `command`, поэтому терминал продолжает работать.
- Лимиты, `memory.events` и `cgroup.kill` — на cgroup попытки, то есть общие для команды и терминала. `memory.oom.group` по-прежнему убивает попытку целиком.
- `/proc/self/cgroup` команды теперь заканчивается на `/command`, а `cpu.stat` и `memory.max` лежат уровнем выше.

**Лимиты памяти и CPU (M10, v1.49, ADR-54):**
- Лимиты попытки — `memoryMiB` и `cpuMillis` из `RunJob`, а если их нет — умолчание воркера (`Limits:DefaultMemoryMiB`, `Limits:DefaultCpuMillis`, §13). Больше потолка воркера (`Limits:MaxMemoryMiB`, `Limits:MaxCpuMillis`) — команда не запускается, `JobFinished(failed)` с понятной ошибкой. Проверка — после ответа saga `Start` и до скачивания входов.
- До старта процесса воркер пишет в cgroup попытки `memory.max`, `memory.swap.max = 0` (иначе job уходил бы в swap и тормозил всю машину), `memory.oom.group = 1` и `cpu.max` (период 100 мс).
- **Превышение памяти.** `memory.oom.group` убивает попытку целиком: полуживой job с одним убитым процессом мог бы закончиться `succeeded`. Результат — `out_of_memory`, если процесс завершился не по нашей остановке (таймаут, cancel, shutdown) и `oom_kill` в `memory.events` больше нуля. Код выхода 137 сам по себе ни о чём не говорит: его даёт и `kill -9` внутри job-а.
- **Файлы в `/tmp` песочницы — это память** (tmpfs) и считаются в лимит. Большие файлы — в рабочий каталог. У job-а с `holdMinutes` `/tmp` — каталог на диске воркера, а не tmpfs (v1.57, §19.6): в лимит памяти его файлы не входят.
- **Превышение CPU** не убивает, а замедляет.
- **Контроллеры.** Воркер включает `memory` и `cpu` в `cgroup.subtree_control` своего корня и `jobs/`. Для этого в корне не должно быть процессов, поэтому на старте он переносит в лист `worker` не только себя, но и всех, кто там есть (при `dotnet run` в той же scope живёт родительский `dotnet`). Не вышло → воркер падает на старте, как без cgroup.
- Проверено 2026-12-30: в контейнере воркера хватает прав, которые уже есть (`cgroup: private` + `writable-cgroups=true`), новых не нужно; в `systemd-run --user --scope -p Delegate=yes` — тоже.

Терминал в песочнице запущенной попытки (M10, §19). С v1.41 (M8, §17.2): входы скачиваются в рабочий каталог с проверкой `sha256` и монтируются только на чтение, выходы загружаются после команды.

### 6.4. At-most-once и at-least-once: когда возможен двойной запуск

**At-most-once (по умолчанию, `max_attempts = 1`).** Повторно доставленный `RunJob` никогда не запускается (§6.2), а новую попытку saga не выдаёт. Двойного выполнения нет; цена — job может закончиться `lost`, даже если «зависший» воркер на самом деле доработал до конца (его поздний `JobFinished` отбрасывается: результат попытки уже записан, ADR-18).

**At-least-once (`max_attempts > 1`, `retry_on` содержит `lost`).** Если воркер жив, но RabbitMQ счёл соединение мёртвым (сеть, долгая пауза GC), saga выдаст попытку `n+1` другому воркеру, пока первый ещё выполняет команду. Защита:
- self-fencing: потеряв соединение, воркер сразу (без grace) убивает свой процесс — ack по старому каналу всё равно невозможен (ADR-19). Окно, когда обе попытки идут одновременно, остаётся: брокер и клиент замечают обрыв по heartbeat независимо (каждый — примерно через три интервала: при heartbeat 3 с — ~11 с, при 10 с — ~29 с; громкий обрыв с TCP RST — сразу), и брокер может вернуть `RunJob` в очередь раньше, чем воркер заметит обрыв;
- fencing по `attempt`: saga применяет только события текущей попытки;
- в этом режиме **команды должны быть идемпотентными** (ключ для внешних систем — `TASKFLOW_JOB_ID`).

Cancel в обоих режимах останавливает ретраи: после запроса отмены saga не выдаёт новых попыток ни по какой причине (§3.1, ADR-23). Повторный запуск из-за `lost` после cancel невозможен; процесс fenced-воркера, который брокер уже счёл потерянным, cancel не достаёт — его убивает self-fencing (ADR-19).

`Idempotency-Key` (§5.3) защищает от дублей на входе, а правило `Redelivered` — от дублей при выполнении.

---

## 7. Coordinator API

| Метод | Путь | Описание |
|---|---|---|
| POST | `/api/jobs` | Создать job (заголовок `Idempotency-Key` — необязательный) → см. таблицу ответов ниже |
| GET | `/api/jobs?q=&status=&tag=&createdFrom=&createdTo=&limit=50&after=<id>` | Список с фильтрами, keyset-пагинация по UUIDv7 → `{ items, nextAfter }`, см. ниже |
| GET | `/api/jobs/tags?q=&limit=20` | Подсказки тегов для формы и фильтра → `[{ tag, count }]`, см. ниже |
| GET | `/api/jobs/{id}` | Job + попытки (`attempts`); `404`, если нет |
| POST | `/api/jobs/{id}/cancel` | `202 Accepted` (решение принимает saga); `409`, если job уже терминальный |
| POST | `/api/jobs/{id}/retry` | Ручной повтор (v1.39, ADR-47): тело `{ attempt, downstream }` → `202`; `409`, если повторять нельзя (ниже) |
| GET | `/api/jobs/{id}/logs` | История логов из архива (7 дней — Postgres, дальше до 30 — хранилище, v1.53) страницами, от новых к старым (ниже); `404`, если job-а нет; `503` — старая часть истории нужна, а хранилище недоступно |
| GET | `/api/jobs/{id}/logs/stream` | SSE: хвост логов, ещё не попавший в архив, и live — все попытки; закрывается сам после конца job-а (ниже) |
| GET | `/api/events/stream` | SSE: `job-updated {jobId, status, attempt, runId, reopens}` (`reopens` — v1.39) и `run-updated {runId, status}` (v1.37, §15.7); медленный подписчик отключается (ниже) |
| GET | `/api/jobs/{id}/terminal` | WebSocket: терминал текущей попытки (M10, §19.4); `404` — job-а нет или терминал выключен, `403` — `Origin` не из списка, `400` — не WebSocket или неверный размер, `409` — job не `running` и его песочница не хранится |
| POST | `/api/jobs/{id}/release-sandbox` | Удалить сохранённую песочницу (v1.57, §19.6): `202`; `404` — job-а нет; `409` — песочница не хранится или уже удалена |
| POST | `/api/jobs/{id}/pause`, `/api/jobs/{id}/resume` | Пауза и продолжение текущей попытки (v1.58, §19.7): `202`, повтор — тоже `202` и ничего не меняет; `404` — job-а нет; `409` — job не `running`, а для `pause` — и если 30 мин паузы израсходованы |
| POST, GET | `/api/runs`, `/api/runs/{id}`, `/api/runs/{id}/cancel` | Run-ы DAG-а (M7) — §15.2, §15.7 |
| GET | `/api/workers` | Живые воркеры (`last_seen_at > now − 15 s` по часам координатора, §5.1) → `[{ id, host, slots, runningJobIds, limits, lastSeenAt }]` (`slots` и `runningJobIds` — M10; `runningJobIds` — в порядке старта, пустой у свободного), по `id` побайтово (`COLLATE "C"`: порядок не зависит от локали базы). `limits` (v1.50) — `{ defaultMemoryMiB, maxMemoryMiB, defaultCpuMillis, maxCpuMillis }` или `null`, если воркер их не прислал. `id` — имя машины воркера (в compose — id контейнера, в k8s — имя пода); `host` — настройка `Heartbeat:Host` (в k8s — имя узла через downward API), по умолчанию тоже имя машины |
| GET | `/healthz/live`, `/healthz/ready` | k8s-пробы (ready = есть Postgres и RabbitMQ; MassTransit регистрирует свои health checks) |
| GET | `/openapi/v1.json` | OpenAPI (встроенный `Microsoft.AspNetCore.OpenApi`) — во всех окружениях; Scalar UI (`/scalar`) — только в Development |

Пример запроса:

```json
POST /api/jobs
Idempotency-Key: 6f1c2a1e-8a52-4d3b-9a0e-2b7f0c9d4e11

{
  "command": "echo hello && sleep 5",
  "name": "Nightly backup",
  "description": "Copies /data to the backup bucket.",
  "tags": ["backup", "nightly"],
  "startAt": "2026-11-17T12:00:00Z",
  "timeoutSeconds": 60,
  "retry": { "maxAttempts": 3, "retryOn": ["lost", "failed"], "backoffSeconds": 10 }
}
```

`retryOn` — массив без повторов из `"lost"`, `"failed"`, `"timed_out"` (флаги `RetryOn`, §5.1); `[]` = `None`. Если `retry` не указан — `maxAttempts = 1`, `retryOn = ["lost"]` (at-most-once, §1.3). Неизвестное значение → `400` ValidationProblem. В ответах `POST` и `GET` поле `retry` отдаётся в том же виде, с подставленными умолчаниями; `retryOn` — в порядке флагов (`lost`, `failed`, `timed_out`).

Границы полей (вне диапазона → `400` ValidationProblem с ключом поля, значение не обрезается молча):

| Поле | Диапазон | Почему |
|---|---|---|
| `timeoutSeconds` | 1–86 400 (24 ч) | `x-consumer-timeout` очереди `run-job` — 25 ч (§13): более длинный job брокер счёл бы зависшим, вернул бы `RunJob` в очередь, и попытка закончилась бы `lost` |
| `memoryMiB` (v1.49) | 16–1 048 576 или нет поля | Самой песочнице с `bash` нужно около 4 MiB (замер 2026-12-30), 16 — с запасом. Верхняя граница — защита от опечатки; настоящий потолок знает воркер (ADR-54) |
| `cpuMillis` (v1.49) | 100–256 000 или нет поля | Тысячные доли ядра: 1 500 = 1,5 ядра. Целое, а не дробь: без ошибок округления в отпечатке |
| `holdMinutes` (v1.57) | 1–60 или нет поля | Сколько минут хранить песочницу упавшей попытки (§19.6). Хранит воркер на своём диске и в памяти, поэтому не дольше часа |
| `priority` (v1.59) | `low`, `normal`, `high` или нет поля | Нет поля — `normal`. Задаётся только при создании; в ответе есть всегда (ADR-60) |
| `retry.maxAttempts` | 1–10 | Saga загружает все попытки вместе со строкой job-а (§5.1) |
| `name` | 1–100 символов, без управляющих (в том числе перевода строки); только пробелы → `400` | Заголовок в списке и карточке; длинное имя ломало бы строку списка |
| `description` | 1–2 000 символов, переводы строк можно; только пробелы → `400` | Saga загружает строку `jobs` целиком на каждое событие (§5.1): описание не должно её раздувать |
| `tags` | до 7 тегов, каждый `^[a-z0-9][a-z0-9._-]{0,31}$`, без повторов | Фильтр выбирает несколько тегов, их число в UI ограничено; один регистр — `Backup` и `backup` не становятся разными тегами |
| `retry.backoffSeconds` | 0–3 600 (1 ч) | Постоянная пауза перед каждой следующей попыткой (`due_at = now + backoff`); экспоненциальный backoff — post-MVP |

`startAt` необязателен: не передан или в прошлом — job стартует сразу, в ответе `startAt = createdAt` (ADR-16).

`name`, `description`, `tags` (с v1.30, ADR-41) необязательны и после создания не меняются (редактирование — post-MVP). Сервер их не нормализует: не обрезает пробелы и не меняет регистр тегов, неподходящее значение — `400`. UI обрезает пробелы и переводит теги в нижний регистр сам, до отправки. Пустую строку в `name`/`description` не присылают: поле опускают.

Ответы `POST /api/jobs`:

| Ситуация | Ответ |
|---|---|
| Новый ключ (или ключа нет) | `201 Created` + `Location` на `/api/jobs/{id}` (абсолютный URL — так формирует `CreatedAtRoute`), в теле — job. В той же транзакции — `JobStatusChanged(scheduled)` в SSE событий (§5.3) |
| Тот же ключ, тот же отпечаток | `200 OK` + `Idempotent-Replayed: true`, в теле — **текущее** состояние job-а; событие не публикуется. Клиент обрабатывает `200` и `201` одинаково |
| Тот же ключ, другой отпечаток | `422` ProblemDetails: «ключ уже использован для другого запроса» |
| Ключ некорректен: пустой, > 128 символов, не видимый ASCII (`0x21–0x7E`: без пробелов, управляющих и не-ASCII символов), заголовок передан больше одного раза | `400` ValidationProblem, ошибка под ключом `Idempotency-Key` |
| Тело невалидно (в том числе битый JSON) | `400` ValidationProblem / ProblemDetails; в БД ничего не попало — можно исправить тело и повторить с тем же ключом |
| Postgres недоступен | `503` ProblemDetails + `Retry-After: 1`. Повтор с тем же ключом безопасен: если вставка всё-таки закоммитилась до обрыва, повтор получит `200` (§3.3) |

Порядок проверок: формат ключа → валидация тела → `INSERT` → при конфликте сравнение отпечатков.

**Ручной повтор** (`POST /api/jobs/{id}/retry`, v1.39). Тело: `attempt` — номер попытки, которую видел пользователь (`currentAttempt`), обязателен; `downstream` — `skipped` (по умолчанию) или `all`, учитывается только у задачи run-а (§15.6). Ответы: `202` — команда принята (job без run-а — `RetryJob` в `JobStateMachine`, задача run-а — `RetryRunTask` в `RunStateMachine`, через bus outbox); `404` — job-а нет; `409` — статус не `failed` / `timed_out` / `out_of_memory` / `lost`, `attempt` не равен `currentAttempt` (повтор уже принят или job изменился) или run задачи отменён; `400` — `attempt` < 1 или неизвестный `downstream`. Повтор всегда один, даже если запрос пришёл дважды: второй запрос получает `409`, если saga уже перевела job в `retrying` (обычный двойной клик), а если пришёл раньше — тоже `202`, и saga его игнорирует (`RetryJob(n)` действует только в `failed` / `timed_out` / `out_of_memory` / `lost` при `n == CurrentAttempt`; `RetryRunTask` — только пока задача в `run_tasks` с таким статусом, §15.6). API статус не меняет и `409` гарантировать не может: переходы — только в saga (§3.1). UI выключает кнопку сразу после клика (§8.6).

**Job в ответах** (`POST`, `GET /api/jobs/{id}`, элементы списка): `id`, `command`, `name`, `description`, `tags`, `timeoutSeconds`, `memoryMiB` и `cpuMillis` (v1.49; `null` — умолчание воркера), `retry`, `currentAttempt`, `attemptLimit` и `reopens` (v1.39, §5.1), `status`, `createdAt`, `startAt`, `dueAt`, `finishedAt`. `startAt` есть всегда (ADR-16); `name` — `null`, если не задано; `tags` есть всегда (без тегов — `[]`), в том порядке, в каком пришли в `POST`; `description` — только в `GET /api/jobs/{id}`, и то если задано: в элементах списка и в ответе `POST` поля нет, как и `attempts` (ниже). Описание до 2 000 символов на строку списка дало бы до 400 КБ на страницу в 200 job-ов и столько же в общем кеше UI (§8.2), а список его не показывает; проекция списка колонку даже не читает. Отсутствие поля в элементе списка не значит «описания нет»: его знает только карточка; `dueAt`, `finishedAt` — `null`, пока не заполнены; `finishedAt` — момент перехода в терминальный статус (§5.1). `status` — одно из `scheduled`, `queued`, `running`, `succeeded`, `failed`, `timed_out`, `out_of_memory` (v1.49), `lost`, `retrying`, `canceled` (§3.1).

**Попытки** — только в `GET /api/jobs/{id}`: `attempts: [{ attempt, workerId, result, exitCode, error, startedAt, finishedAt, memoryMiB, cpuMillis }]` (последние два — v1.50, лимиты, с которыми попытка запущена), по возрастанию `attempt`; всё, кроме `attempt`, может быть `null` (попытка выдана, воркер ещё не отозвался; опоздавший `JobStarted`, §3.1). `result` — `succeeded`, `failed`, `timed_out`, `canceled`, `lost` (как статусы). Результат последней попытки может не совпадать со статусом job-а: у отменённого job-а попытка бывает `failed`/`timed_out`/`lost` (cancel пришёл, когда процесс уже заканчивался сам, ADR-23). `startedAt`/`finishedAt` — по часам воркера. В элементах списка и в ответе `POST` поля `attempts` **нет** (не `null`, а отсутствует): список остаётся одним запросом к `jobs` по индексу, без join-а, а детали попыток UI берёт из карточки job-а. Понадобится в списке, например, `workerId` текущей попытки — его добавят отдельным полем через подзапрос в проекции.

**Список `GET /api/jobs`** — keyset-пагинация по `id` (UUIDv7), новые сверху, без `OFFSET`:

| Параметр | Значение |
|---|---|
| `status` | Необязателен, можно повторять (`?status=queued&status=running`): job в любом из статусов; нет параметра = все статусы. Неизвестный → `400` ValidationProblem (ключ `status`) |
| `q` | Необязателен: подстрока в `name` или в `command` без учёта регистра (`ILIKE '%q%'`, `%`, `_` и `\` в `q` экранируются). Регистр не-латинских букв (кириллица) сворачивает `LC_CTYPE` базы: в compose — `en_US.utf8`; с `C` `ILIKE` различал бы «Б» и «б», поэтому база в k8s должна создаваться с UTF-8-локалью. 1–200 символов; пустой = без поиска |
| `tag` | Необязателен, можно повторять, до 7: у job-а есть **все** перечисленные теги (`tags @> array[…]`). Без учёта регистра: сервер переводит значение в нижний регистр (теги хранятся только в нижнем, §7 `POST`), затем проверяет формат как у `tags` в `POST`; иначе `400` (ключ `tag`) |
| `createdFrom`, `createdTo` | Необязательны: `createdFrom <= createdAt < createdTo`, ISO 8601 со смещением. `createdFrom >= createdTo` → `400`. Сервер добавляет к условию границы `id` (UUIDv7 несёт миллисекунды `created_at`, ADR-41): старый диапазон читается по PK с нужного места, а не от новых job-ов |
| `limit` | 1–200, по умолчанию 50. Вне диапазона → `400` ValidationProblem (ключ `limit`), не обрезается молча |
| `after` | Курсор: `nextAfter` из предыдущей страницы; на странице только job-ы с `id < after`. Строка с таким `id` может не существовать. Не UUID → `400` ProblemDetails |

Ответ: `{ "items": [...], "nextAfter": "<id>" | null }`. `nextAfter` — `id` последнего элемента страницы; `null` — страниц больше нет (сервер читает `limit + 1` строку, поэтому при числе job-ов, кратном `limit`, лишнего запроса за пустой страницей нет). Вставки между запросами не дают дублей и пропусков. Внутри одной миллисекунды порядок UUIDv7 случаен (`Guid.CreateVersion7`), поэтому порядок списка — по `id`, а не строго по времени вставки. Запросы идут по PK (`Index Scan Backward`) или по индексу `(current_state, correlation_id desc)` (§5.1) без сортировки. С `q` или `tag` планировщик может выбрать GIN-индекс (§5.1) с сортировкой найденного: это дешевле, когда совпадений мало. Фильтры объединяются через «и»; курсор `after` работает с любыми фильтрами — они входят в URL следующей страницы.

**Подсказки тегов `GET /api/jobs/tags`.** Теги из последних 5 000 job-ов (§13): `[{ "tag": "backup", "count": 12 }]`. `q` (необязателен) — кусок тега, который помнит пользователь: подходят теги, где он встречается **в любом месте**, без учёта регистра (сервер переводит `q` в нижний регистр; символы — как в теге, до 32, иначе `400`). Порядок: сначала теги, которые начинаются с `q`, затем остальные; внутри — по убыванию частоты, при равенстве — по алфавиту. `limit` — 1–100, по умолчанию 20. Окно последних job-ов, а не вся таблица: запрос читает PK с конца и не растёт вместе с историей, а давно не используемые теги из подсказок уходят сами. Фильтр по такому тегу при этом работает по всем job-ам.

**JSON.** Числа принимаются только числами (`JsonNumberHandling.Strict`): `"timeoutSeconds": "10"` → `400`. В OpenAPI целые поля — `integer`, строковые коды — перечисления значений: `status` (поле, параметр и событие `job-updated`), `result` попытки (плюс `null`), `stream` строки лога, `status` и `reason` события `end`, `retryOn`; из этого документа генерируется TS-клиент (§8). Обязательность полей в документе совпадает с JSON на проводе: `attempts` в `JobHttpResponse` необязателен (его нет в списке и в ответе `POST`), в `POST /api/jobs` обязательны только `command` и `timeoutSeconds`. Ошибки описаны как ProblemDetails, в том числе `404` у `GET /api/jobs/{id}` и `422` у `POST /api/jobs`. В документе нет `servers`, пути начинаются с `/api/...`, поэтому корень клиента — origin координатора (§8.2). Документ создаётся при сборке координатора и лежит в репозитории; CI проверяет, что он не устарел (ADR-33). У каждой операции стабильный `operationId` — из него получаются имена функций клиента. `503` объявлен для всей группы `/api/jobs`.

**Ошибки — ProblemDetails** (`AddProblemDetails` + `IExceptionHandler`). «Postgres недоступен» = транзиентный `NpgsqlException` (`IsTransient`), в том числе обёрнутый стратегией выполнения EF Core в `InvalidOperationException`; это `503` для любого endpoint-а. Остальные ошибки БД (например, нарушение CHECK) — `500`: это баг, а не недоступность. `BadHttpRequestException` (битый JSON) отдаёт свой код (`400`) и в Development. **Тексты ошибок API — всегда на английском** (`title`, `detail`, сообщения ValidationProblem): они для разработчика и логов, не переводятся. Пользователю их показывает UI своими словами (§8.5). Для SSE — встроенный `TypedResults.ServerSentEvents` из ASP.NET Core 10 + `IAsyncEnumerable`.

**История логов (ADR-30).** `GET /api/jobs/{id}/logs?beforeAttempt=&beforeSeq=&limit=` читает архив (`job_log_batches`):
- ключ строки — `(attempt, seq)`, где `seq = FirstSeq + индекс строки в пачке` (§4.2); пара однозначна в пределах job-а и задаёт порядок вывода;
- без курсора — последние `limit` строк архива; с курсором — `limit` строк строго перед `(beforeAttempt, beforeSeq)`. Страница — keyset по `(attempt, first_seq)` в обратном порядке, сервер режет пачки до точной строки;
- ответ: `{ "lines": [{ attempt, seq, stream, ts, text }], "nextBefore": { attempt, seq } | null }`. Строки внутри страницы — по возрастанию `(attempt, seq)` (их дорисовывают сверху), `nextBefore` — курсор следующей, более старой страницы; `null` — архив job-а закончился;
- `limit` — 1–1000, по умолчанию 200 (§13); вне диапазона → `400` ValidationProblem. Нет job-а → `404`; job есть, логов в архиве нет → `200` с пустым `lines`;
- **два источника (v1.53, ADR-57):** страница сводит `job_log_batches` и `job_log_segments` по `(attempt, seq)`, из хранилища читаются только нужные блоки. После чтения список сегментов проверяется ещё раз: изменился (попытку перенесли во время чтения) — страница читается заново, поэтому на стыке нет пропусков. Хранилище недоступно: отдаются уже прочитанные свежие строки с `nextBefore`, а запрос, которому нужны только старые, получает `503`. Объекта нет, хотя строка сегмента есть, — его строк в истории не будет, в логе координатора ошибка.

**Live-логи.** Одно SSE-подключение — все попытки job-а по порядку (ADR-24), но **без** уже заархивированной истории: её клиент берёт страницами (выше, ADR-30):
- **Открытие.** Подключение сначала подписывается на `JobStatusChanged` своего job-а (fanout координатора), **потом** читает job из Postgres (`status`, `currentAttempt`, `startAt`; нет job-а → `404`). В обратном порядке терминальный статус, пришедший между чтением и подпиской, был бы потерян. Затем читает «хвост» архива job-а двумя запросами по PK с `LIMIT 1`: `stream_offset` самой новой пачки (наибольший `(attempt, first_seq)`) и `is_last` у самой новой пачки текущей попытки — маркер всегда последняя пачка попытки. Если job терминальный и маркер его текущей попытки уже в архиве (или `Attempt = 0`) — сразу событие `end`, consumer stream-а не открывается. Иначе открывается consumer RabbitMQ Stream (`RabbitMQ.Stream.Client`):
  - в архиве есть пачки job-а → offset `stream_offset самой новой пачки + 1`. Архиватор идёт по stream-у по порядку, поэтому все пачки job-а с меньшим offset уже в архиве, а всё, что дальше, придёт по SSE: на стыке нет дыры. Пачки job-а пишутся по порядку попыток и строк, поэтому offset самой новой пачки — наибольший; исключение — запоздалая пачка прошлой попытки (воркер ещё дописывал её, когда началась следующая): тогда SSE повторит уже заархивированное, а клиент отбросит повтор по `(attempt, seq)` — пропуска нет;
  - в архиве пачек job-а нет → offset по времени `start_at − запас` (§13): раньше `start_at` попыток не бывает, запас покрывает расхождение часов координатора и брокера; лишнее отсеет фильтр по `JobId`. Если `start_at` ещё впереди (job ждёт старта), offset оказывается дальше хвоста stream-а: брокер подключает consumer к хвосту (проверено в M3), отдельная ветка с `next` не нужна.

  Consumer закрывается вместе с подключением. Stream недоступен или чтение упало посреди подключения — подключение остаётся открытым без событий `log` и закрывается по статусу job-а (без маркера — по страховочному таймауту, `end` с `reason: timeout`); ошибка пишется в лог сервиса.
- **Стык истории и live.** Пока клиент читает страницы, архиватор продолжает работу, поэтому строка может прийти и по SSE, и в странице истории. Клиент отбрасывает повтор по ключу `(attempt, seq)`. Пропусков нет: всё, чего не было в архиве на момент открытия SSE, придёт по SSE.
- **Фильтр по `JobId`** — в два слоя. Сервер: producer воркера задаёт `FilterValue` = `JobId` (из property `job-id`), consumer подписывается с фильтром на свой `JobId` и `MatchUnfiltered = false` — брокер отдаёт только чанки, где этот `JobId` может быть (stream filtering, RabbitMQ ≥ 3.13; у нас 4.x). Клиент: фильтр сервера — Bloom-фильтр на чанк, поэтому в чанке бывают пачки чужих job-ов (ложные срабатывания, и в одном чанке пачки разных job-ов вперемешку). Каждое сообщение **обязательно** проверяется на клиенте: `PostFilter` по property `job-id`, после разбора — `LogBatch.JobId`; чужие отбрасываются молча. Без серверного фильтра каждое подключение читало бы весь трафик логов за время с `start_at`.
- **События.** Одна пачка → одно SSE-событие `log`: `{ attempt, firstSeq, lines: [{ stream, ts, text }] }`. Пустая пачка-маркер клиенту не отдаётся.
- **Закрытие.** Подключение помнит, для каких попыток пришёл маркер `IsLast` (из архива при открытии или из stream-а), и последний статус с номером попытки (из чтения job-а или `JobStatusChanged`). Маркер и терминальный статус приходят в любом порядке (воркер пишет маркер до `JobFinished`); маркер попытки `n` при `retrying` поток не закрывает. Поток закрывается, когда:
  - job терминальный **и** получен маркер попытки `Attempt` из терминального статуса;
  - job терминальный с `Attempt = 0` (cancel из `scheduled`, попыток нет) — сразу;
  - job терминальный, а маркера нет дольше страховочного таймаута (§13) от момента, когда подключение узнало о терминальном статусе (попытка `lost`, self-fencing, старый воркер). Таймаут — по `TimeProvider`.
- Перед закрытием сервер отправляет событие `end` (`{ status, reason: "completed" | "timeout" }`). Без него `EventSource` переподключился бы после закрытия и получил бы историю заново — по кругу. Клиент на `end` вызывает `close()`; `curl -N` просто завершается.

**SSE: общие правила (ADR-26).**
- **Keep-alive** раз в 15 с (§13) на обоих SSE-endpoint-ах, если за это время ничего не отправлено: событие `ping` с пустым объектом в данных. Строку-комментарий `: keep-alive` `TypedResults.ServerSentEvents` писать не умеет (`SseItem` — только данные, тип, id, retry; проверено в M3); `EventSource` события без подписчика пропускает, так что `ping` клиенту не мешает. Зачем: прокси и Ingress закрывают «молчащие» соединения (nginx — `proxy_read_timeout` 60 с), а сервер узнаёт об ушедшем клиенте только при неудачной записи — и только тогда освобождает подписку и consumer stream-а.
- **`/api/events/stream`.** Consumer `JobStatusChanged` (временная очередь `coordinator-ui-{instanceId}`, §4.1) раздаёт событие подключениям этого координатора через ограниченный `Channel` на каждое подключение (ёмкость — §13), `TryWrite`, **никогда не ждёт** клиента. Буфер подключения полон → это подключение закрывается; остальные не замечают. `EventSource` переподключается сам, UI на каждом `open` (первом и повторном) перезапрашивает список `GET /api/jobs` — так пропущенные события восполняются. `Last-Event-ID` в MVP не поддерживается: после переподключения источник правды — список, а не поток. Буфер может переполниться и до первого события (всплеск сразу после подключения) — клиент получает пустой поток и так же переподключается. Почему поток один на все job-ы, а не на job, — ADR-31.
- **Разрыв с брокером.** Очередь `coordinator-ui-{instanceId}` временная: при потере соединения брокер её удаляет, MassTransit после восстановления создаёт её заново, а `JobStatusChanged` между этими моментами теряются. Открытые SSE-подключения при этом живы и получают `ping` — клиент молча остался бы с устаревшим списком. Поэтому, когда endpoint очереди снова готов (`IReceiveEndpointObserver.Ready`, кроме первого раза при старте), координатор закрывает **все** свои SSE-подключения — и `/api/events/stream`, и `/api/jobs/{id}/logs/stream` (подписке логов тоже нужны статусы, чтобы закрыться по правилу выше), без события `end`. Клиенты переподключаются: список перезапрашивается, поток логов открывается заново со стыка архива (повтор уже показанных строк клиент отбрасывает по `(attempt, seq)`). Закрытие — после пересоздания очереди, а не при разрыве: иначе клиенты перезапросили бы список, пока очередь ещё не существует, и снова пропустили бы события. При первом старте подключений до готовности очереди не бывает: readiness-проба (§9) пускает трафик только после неё.
- **Заголовки — сразу.** `TypedResults.ServerSentEvents` отправляет заголовки ответа только вместе с первым событием, и до первой строки или `ping` (до 15 с) подключение для `curl -N` и `EventSource` выглядит зависшим (`open` не наступает). Поэтому генератор событий первым делом делает `Response.StartAsync()` и `Body.FlushAsync()` — `StartAsync` сам заголовки в сеть не отправляет (проверено на Kestrel в M3).
- **Формат событий в OpenAPI:** ответ `200 text/event-stream` описан как `oneOf` схем данных событий (для логов — `log`, `end`, `ping`; для `/api/events/stream` — `job-updated`, `ping`; схема `ping` — общая `SsePingHttpResponse`), с описанием, какое событие что несёт: TS-клиент (§8) получает типы, а не `SseItem<object>`. Имена событий — машиночитаемая часть контракта: расширение `x-sse-events` у `text/event-stream` перечисляет «имя события → схема данных» (например, `{"job-updated": "JobUpdatedHttpResponse", "ping": "SsePingHttpResponse"}`) и строится из тех же констант, что и код endpoint-а. Unit-тест UI сверяет с ним события, которые слушает клиент, поэтому переименование события на сервере ломает CI UI, а не тихо обрывает поток.
- **HTTP/1.1 и 6 подключений.** Браузер держит не больше 6 HTTP/1.1-подключений на origin; окно событий и несколько вкладок с логами упираются в это. Раздача UI и API в проде (Ingress или gateway, §8.7) должна идти по HTTP/2 (сотни потоков на одно соединение), смена протокола (SignalR и т. п.) не нужна.
- **`/api/jobs/{id}/logs/stream`.** У каждого подключения свой consumer stream-а; медленный клиент тормозит только его (stream отдаёт данные по кредитам), остальных это не касается.

**Архиватор логов (ADR-30).** Фоновый сервис координатора, consumer stream-а `taskflow.job-logs` в режиме **single active consumer** с общим именем `taskflow-log-archiver`: активен один на все координаторы, при его падении брокер передаёт подписку следующему.
- Пачки копятся и вставляются в `job_log_batches` одним многострочным `INSERT … ON CONFLICT DO NOTHING` (до 256 пачек или раз в 500 мс, §13) — у каждой её `stream_offset` из контекста сообщения.
- После COMMIT архиватор сохраняет на брокере offset последней вставленной пачки (`StoreOffset`). После перезапуска или смены активного consumer-а чтение продолжается с сохранённого offset + 1; при первом запуске — с начала stream-а. Сбой между COMMIT и `StoreOffset` даёт повторную вставку, её поглощает `ON CONFLICT`.
- Сообщение, которое не разбирается как `LogBatch` (или в нём нет `lines`), пропускается с предупреждением: архив не должен вставать на одной плохой пачке.
- Пачку, которую отвергает Postgres как данные (`SQLSTATE` класса `22`, например `22P05` — `\u0000` в `jsonb`, если команда вывела байт NUL), архиватор не повторяет: группа вставляется по одной пачке, отвергнутая пропускается с предупреждением. Строки с NUL при этом не архивируются; замена NUL на `\uFFFD` — возможное улучшение, оно меняет содержимое лога.
- Непредвиденная ошибка архиватора не останавливает координатор: архиватор перезапускается через 5 с, API и saga продолжают работать.
- Недоступный Postgres — повтор вставки с backoff, offset не сохраняется; stream хранит данные 24 ч, поэтому простой архиватора меньше суток ничего не теряет.


---

## 8. Angular UI

UI не учебная цель: его код пишет Claude, автор проекта ревьюит (CLAUDE.md). Сразу после MVP идёт DAG с графом и редактором run-а в UI (§15.7), поэтому UI с самого начала строится под него: общий кеш job-ов, переиспользуемые компоненты, обновления без лишних перерисовок.

### 8.1. Стек

- Angular последней стабильной версии, Angular CLI, один проект `ui/taskflow-ui`: standalone-компоненты, **zoneless**, signals, strict TS и strict templates.
- **Angular Material 3.** Три режима темы: системный (по умолчанию, `prefers-color-scheme`), светлый и тёмный. Реализация: `color-scheme` на `<html>` и `light-dark()`. Выбор хранится в `localStorage` и применяется inline-скриптом в `index.html` до загрузки бандла, поэтому светлая тема не мелькает. Смена системной темы подхватывается на лету, выбор в одной вкладке — в остальных (событие `storage`). Все цвета — только переменные темы: статусы job-а, stdout/stderr, редактор команды, граф DAG-а.
- **Стейт — NgRx SignalStore** (`@ngrx/signals`, ADR-32).
- **TS-клиент** генерирует `ng-openapi-gen` из `openapi.json` в репозитории (§7, ADR-33), DTO руками не пишем. Сгенерированный код не коммитится: он создаётся перед `start`/`build`/`test`/`lint`. Клиент — функции на операцию, возвращающие Observable (без сервисов-фасадов). SSE — своя обёртка над `EventSource`: типы данных событий — из сгенерированных моделей, имена — сверяются с `x-sse-events` (§7). Бэкенд `HttpClient` — XHR, включён явно: `provideHttpClient(withXhr(), …)`. С Angular 22 по умолчанию fetch, а он не сообщает прогресс отправки (загрузка ресурсов, v1.42.4).
- **Редактор команды — CodeMirror 6:** подсветка, отступы и автодополнение bash, загружается лениво. Настройки — размер таба, табы или пробелы, раскладка (обычная, Vim, Emacs), автодополнение — в панели у правого края редактора; хранятся в `localStorage` и подхватываются другими вкладками. Раскладки Vim и Emacs — отдельные ленивые чанки.
- **Терминал попытки — xterm.js** (M10, §19.5), отдельный ленивый чанк.
- **i18n — `@angular/localize`** (§8.5, ADR-34).
- **Трейсы — OpenTelemetry Web SDK** (`@opentelemetry/sdk-trace-web`, экспорт OTLP/HTTP на `/otlp/v1/traces`), отдельный ленивый чанк, загружается после старта приложения; спаны создаёт свой interceptor (§8.3, ADR-40). Версии — линия 2.x (`sdk-trace-web` 2.12, `api` 1.9): в 3.x пока вышли только `core` и `resources`, а `sdk-trace-web` 2.12 требует `api` < 1.10.
- **Тесты:** Vitest — unit, Playwright — E2E, локально (§10.4).

### 8.2. Слои и состояние

- **Слои.** `core/` — HTTP, SSE, runtime-конфиг, обработка ошибок. `shared/` — UI-компоненты без доменной логики, в том числе редактор кода. `entities/` — доменные модели, общие store-ы и компоненты: `job`, с DAG — `run`. `features/` — страницы. Импорт только «вниз»: фича не импортирует другую фичу, `shared` не знает о доменах, `entities` — о фичах. Границы проверяет eslint.
- **Загрузка фич.** Фичи — ленивые маршруты (`loadChildren`). Своя стратегия preload: фича подгружается при наведении на пункт меню или когда браузер простаивает.
- **Переходы между страницами** — View Transitions (`withViewTransitions`). На время перехода (≈ 200 мс) страница показывается снимками, и клик по снимку выделял бы его целиком: двойной клик сразу после перехода красил экран цветом выделения. Поэтому `::view-transition` не принимает указатель (`pointer-events: none`), и клики во время перехода получает уже новая страница (v1.30). Навигация, где меняются только query-параметры или fragment (выбор задачи в run-е `?task=`, фильтры Jobs), переходом не анимируется: страница та же, а снимок на время перехода показал бы оболочку поверх развёрнутого графа (`onViewTransitionCreated` → `skipTransition()`, v1.40.1).
- **Общий кеш job-ов** (`JobsStore`, `providedIn: 'root'`, `withEntities`) нормализован по `id` и остаётся единственным местом данных job-а.
  - Его обновляют ответы API и **одно** на приложение подключение к `/api/events/stream` (ADR-31). Подключение открыто, пока у него есть подписчики.
  - События не откатывают статус назад: прогресс job-а сравнивается по `(reopens, attempt, статус)` — событие с меньшим `reopens`, с меньшей попыткой или нетерминальный статус после терминального той же попытки и того же `reopens` не применяются (ADR-13, ADR-47). Больший `reopens` применяется и после терминального статуса: это ручной повтор или сброс задачи run-а (§3.1). То же правило действует для ответа API, пришедшего позже события.
  - Job-ы, на которые никто не смотрит, из кеша вычищаются.
  - `attempts` и `description` в общем кеше не хранятся: они приходят только из `GET /api/jobs/{id}`, и их держит store карточки (v1.30, §7). Кеш остаётся лёгким, а ответ списка не может затереть то, чего в нём нет. Клон job-а поэтому берёт job из `GET /api/jobs/{id}`, а не из кеша (§8.6).
- **Store-ы страниц.** Store страницы или компонента (в `providers` маршрута или компонента) хранит только своё представление: `id`, курсоры, фильтры.
- **Переиспользуемые компоненты.** Карточка job-а, терминал логов и форма спецификации задачи — компоненты с `input()`, не привязанные к маршруту. Страница run-а откроет их из узла графа, а форма станет панелью свойств узла в редакторе DAG-а.
- **Runtime-конфиг.** `config.json` (`apiBaseUrl`, интервалы, трейсинг) загружается в `provideAppInitializer`, поэтому один и тот же билд работает за любым gateway. `apiBaseUrl` — origin координатора, к которому клиент прибавляет пути из OpenAPI (`/api/...`): пусто — тот же origin (dev-прокси, gateway на том же домене), иначе http(s) URL без завершающего `/`. `tracesEndpoint` — куда отправлять спаны (по умолчанию `/otlp/v1/traces`; пусто — трейсинг выключен, SDK не загружается), `traceSampleRatio` — доля сэмплируемых корней, от 0 до 1 (по умолчанию 1).

### 8.3. HTTP

- `provideHttpClient(withInterceptors(…))` — в Angular 22 fetch-бэкенд используется по умолчанию, `withFetch()` не нужен (и помечен устаревшим). Функциональные interceptors, все ошибки HTTP вызывающий получает как `ApiError`:
  - **ретрай:** сетевые ошибки и `502`/`503`/`504`, backoff с джиттером или `Retry-After` (§13). Повторяются `GET`, `POST /api/jobs` с `Idempotency-Key` (§5.3) и `POST …/cancel` (повтор даёт `202` или `409`). Остальные запросы не повторяются никогда;
  - **ошибки:** ответ превращается в типизированную ошибку (ProblemDetails, ValidationProblem с ошибками по полям, сетевая ошибка). По умолчанию она показывается в snackbar, кроме `400`-валидации — её показывает форма;
  - **индикатор загрузки:** счётчик активных запросов;
  - **трейсинг** (самый внешний, ADR-40): запрос к API, который запустил пользователь, получает спан браузера (`kind: client`) и заголовок `traceparent` (W3C). Спан один на весь запрос вместе с ретраями: повторы уходят с тем же `traceparent`, и их серверные спаны — соседи под одним спаном браузера. Имя — `{метод} {шаблон пути из OpenAPI}` (`POST /api/jobs/{jobId}/cancel`), атрибуты — `http.request.method`, `url.full`, `url.template`, `http.response.status_code`, `error.type` по semconv HTTP-клиента; отменённый запрос (отписка) — событие `canceled`, а не ошибка. `traceparent` ставится только на запросы к своему API (`apiBaseUrl` или тот же origin), к чужим origin-ам — никогда. Фоновые запросы (`BACKGROUND_REQUEST`: опрос `/api/workers`, опрос карточки job-а) не трейсятся. Пока SDK не загружен или выключен конфигом, interceptor пропускает запрос без изменений. Сигналы и состояние компонентов interceptor не трогает, поэтому из-за трейсинга ничего не перерисовывается (§8.4). `EventSource` заголовки не передаёт, и SSE-подключения в трейсы не попадают.
- Ретрай стоит внутри обработки ошибок, поэтому пользователь видит одну ошибку после всех попыток.
- Поведение отдельного запроса меняется через `HttpContextToken`: без ретрая, без индикатора (фоновый опрос), без общего обработчика ошибок.

### 8.4. Производительность

Событие одного job-а перерисовывает одну строку таблицы (один узел графа), а не страницу. Правила для всего UI:
- все компоненты `OnPush` (проверяет lint), zoneless;
- состояние хранится в signals; производные значения — через `computed`/`linkedSignal`, а не `effect` + `set`; `effect` — только для побочных эффектов наружу (DOM-API, `localStorage`);
- в шаблонах только чтение signals и чистые pipe, без вызова методов, которые что-то вычисляют;
- `@for` всегда с `track` по стабильному ключу (`id`, `(attempt, seq)`);
- обновления неизменяемые и сохраняют ссылки на неизменённые объекты; `computed` с `equal` там, где результат — новый массив с тем же содержимым;
- события SSE применяются пачками раз в кадр (`requestAnimationFrame`); относительное время и длительности считаются от одного общего таймера, который стоит, пока вкладка скрыта;
- тяжёлое загружается лениво: `@defer` (терминал логов, редактор), отдельные чанки фич, бюджеты бандла в `angular.json`;
- в DoD каждой фичи записано, что перерисовывается на событие; проверка — профайлер Angular DevTools.

### 8.5. i18n

Языки — русский (по умолчанию) и английский. Подход — `@angular/localize` (ADR-34): строки помечаются `i18n`/`$localize`, перевод подставляется при сборке, на каждый язык своя сборка. С M4:
- строки интерфейса помечены и не склеиваются в коде;
- даты, числа и относительное время форматируются через `Intl` и `LOCALE_ID`;
- время показывается в часовом поясе браузера; у каждого показанного времени (абсолютного и относительного) подсказка с полной датой, секундами, миллисекундами и поясом: смещение и имя IANA, например «25 декабря 2026 г., 10:26:46,123 GMT+03:00 (Europe/Moscow)» (v1.30);
- множественное число — через ICU (`{n, plural, …}`);
- **сборки:** `npm run build` даёт обе локали, у каждой свой путь (`/ru/`, `/en/`), `<base href>` и `<html lang>`. Перевод — `src/locale/messages.en.json`. Строка без перевода ломает сборку (`i18nMissingTranslation: error`), поэтому новая строка не уходит без перевода; `npm run i18n:check` показывает недостающие и лишние ключи и несовпавшие плейсхолдеры;
- **id сообщений уникальны:** один id у разных строк в исходной локали незаметен, а в переводе склеивает их в одну;
- **переключатель языка** — ссылка в шапке рядом с кнопкой темы: та же страница с теми же параметрами в другой локали (`/ru/jobs?status=failed` ↔ `/en/jobs?status=failed`), язык меняется загрузкой другой сборки. Выбор хранится в cookie `tf-locale`, а не в `localStorage`: её читает раздача, когда адрес пришёл без префикса локали (§8.7). Если приложение отдано не из `/<локаль>/` (`ng serve`), переключатель скрыт — вести некуда;
- **ошибки сервера** UI показывает своими словами на языке интерфейса, если знает ситуацию: по статусу и ключу поля (`400` по `timeoutSeconds` → границы из тех же констант, что проверяет форма). Английский текст API (§7) — только как подробность под основным сообщением. Своего текста нет — показывается общее сообщение по статусу с текстом API как подробностью. Машиночитаемые коды ошибок в ответах API — когда ошибок станет больше (например, в DAG-е);
- unit-тесты не сравнивают текст из шаблонов и `$localize`: проверяют состояние, роли, BEM-модификаторы (`tf-block__element--state`) и экспортированные константы сообщений, поэтому перевод их не ломает. Кириллицу в `*.spec.ts` запрещает eslint — как приближение этого правила.

### 8.6. Страницы

1. **Jobs** — таблица: статус, `id` (первые 8 символов, полностью — в tooltip, кнопка «копировать»), job (имя и под ним теги; без имени — только теги; приоритет, если он не обычный, — v1.60), команда (одна строка, полностью — в tooltip), попытка (`currentAttempt / maxAttempts`), создан, `startAt`, завершён.
   - **Фильтры (v1.30, §7):** поиск по имени и команде (запрос через 300 мс после последнего ввода), статусы (несколько чипов, «Все» снимает выбор), теги (поле с подсказками: на каждый ввод, через 150 мс, — `GET /api/jobs/tags?q=<введённое>`, кандидаты по подстроке, при пустом поле — самые частые; стрелки и Enter выбирают; до 7; клик по тегу в строке или в карточке добавляет его в фильтр; регистр не важен), время создания «с / по» (локальное время). «Сбросить» снимает все фильтры. Фильтры объединяются через «и».
   - **Пагинатор:** размер страницы 25/50/100/200, диапазон («51–100»), «В начало», «Назад», «Вперёд». Номеров страниц и общего числа нет: список листается по keyset (§7), `COUNT(*)` не делаем. Фильтры, курсор и размер страницы хранятся в URL (`?q=&status=&tag=&createdFrom=&createdTo=&after=&limit=`, повторяемые параметры — повтором), «Назад» использует запомненные курсоры; смена фильтра возвращает на первую страницу.
   - **Live** — через `/api/events/stream`. На первой странице новый job, подходящий под фильтр, появляется сверху. На остальных страницах новые job-ы строки не сдвигают: появляется плашка «N новых на первой странице».
   - **Подходит ли job под фильтр,** UI решает сам, теми же правилами, что сервер (§7): статус из набора, все теги, подстрока `q` в имени или команде без учёта регистра, время создания в диапазоне. Меняется у job-а только статус, поэтому из-за событий строка перестаёт подходить только по статусу.
   - **Строка, переставшая подходить под фильтр,** не удаляется, а приглушается. Если её job завершился, текущая страница (любая, не только первая) перезапрашивается сама (заодно обновляется «Завершён»), и строка уходит — строки ниже неё сдвигаются вверх. Иначе (например, `running` → `retrying` с долгой паузой) появляется плашка «N больше не подходят под фильтр · Обновить»: перезапрос той же страницы по клику.
   - **Плашки — внизу экрана** (прилипают к нижнему краю), а не над таблицей: их появление не сдвигает строки.
   - **Перезапрос текущей страницы:** на каждом `open` `EventSource`, в том числе после переподключения (§7). Первая страница — ещё и при возврате на вкладку, скрытую дольше порога (§13): короткое отсутствие ничего не пропускает, поток событий не рвётся.
2. **New job** — две колонки, если форме хватает ширины, иначе одна. Ширина берётся у формы, а не у окна (container query): та же форма станет панелью узла в редакторе DAG-а. Слева сверху имя, описание и теги (поле с подсказками, до 7, ввод сразу в нижнем регистре; v1.30), под ними редактор команды (CodeMirror 6, bash, Ctrl+Enter — отправить; v1.30.2). Справа «Запуск» (сразу или в заданное время — локальное время, уходит в UTC; таймаут) и «Надёжность»: переключатель «at-most-once / at-least-once» управляет `maxAttempts`/`retryOn`, число попыток (2–10), причины ретрая, пауза. Под ними сводка словами и «Создать». Границы полей — §7.
   - `Idempotency-Key` создаётся при первой отправке. Он переиспользуется при ретраях `HttpClient` и при повторной отправке, пока ждём ответа или после сетевой ошибки. Сбрасывается после успеха и при изменении формы после неудачи: иначе повтор с изменённым телом дал бы `422` (§7).
   - Ошибки `400` показываются на полях.
   - **Редактор** растёт вместе с командой от 12 строк до 60 % высоты окна, дальше прокручивается внутри себя (номера строк остаются на месте). Страница при этом не вытягивается на высоту всей команды, и «Создать» остаётся рядом.
   - **Шаблон новой команды** (v1.30): новый job открывается с текстом шаблона, курсор — в конце. По умолчанию шаблон — `set -euo pipefail` и `export PATH="$HOME/.local/bin:$PATH"`; меняется в настройках редактора (хранится в `localStorage`, пустой — без шаблона). Клон job-а берёт его команду как есть, шаблон не добавляется. Воркер команду не меняет: всё, что выполнится, видно в форме и в карточке.
   - Если выбран запуск «в заданное время», а время не задано или не разбирается, сводка пишет «время запуска не задано», а не «запустится сразу»; отправка заблокирована ошибкой поля.
   - **Лимиты** (v1.49) — память (MiB) и CPU (ядра) в блоке «Запуск», необязательные; пустое поле — умолчание воркера. С v1.50 форма берёт числа из `/api/workers` (один запрос при открытии формы):
     - в пустом поле видно умолчание, под полем — максимум; если воркеры настроены по-разному — диапазон;
     - значение больше максимума — предупреждение (отдельно «у всех воркеров» и «у части»), но отправка не блокируется: к моменту запуска воркеры могут быть другими;
     - живых воркеров нет или запрос не удался с самого начала — «по умолчанию», без подсказок.
   - **Приоритет** (v1.60, ADR-60) — список «низкий / обычный / высокий» в блоке «Запуск», по умолчанию обычный. Клон job-а берёт его приоритет.
   - **«Сохранить песочницу при ошибке»** (v1.57, §19.6) — флажок в блоке «Надёжность», по умолчанию выключен; включён — поле с минутами, 15 по умолчанию.
3. **Job details** — имя (заголовок страницы; без имени — «Job»), теги (клик — список с фильтром по тегу), описание (переводы строк сохраняются), поля (команда — не выше 40 % окна, дальше прокрутка внутри блока: под ней попытки и логи; v1.30.2), память и CPU (если у job-а их нет — лимиты последней запущенной попытки с пометкой «по умолчанию», v1.50), приоритет (v1.60), попытки (результат попытки может не совпадать со статусом job-а, ADR-23), кнопка Cancel, у `running` — «Пауза» и «Продолжить» (v1.58, §19.7), кнопка «Повторить» у `failed` / `timed_out` / `out_of_memory` / `lost` (v1.39, ADR-47; у задачи run-а — с выбором «перезапустить и завершённые задачи ниже», §15.6) и терминал логов, который загружается лениво (`@defer`). Заголовок вкладки браузера — имя, без имени — начало команды. Терминал логов:
   - история — страницами из `GET /api/jobs/{id}/logs` при прокрутке вверх (ленивая подгрузка), хвост и live — через `EventSource`;
   - строки сводятся по ключу `(attempt, seq)`, повторы отбрасываются;
   - у каждой попытки своя вкладка («Попытка 1», «Попытка 2», …), показываются логи только выбранной. Выбрана последняя попытка, пока пользователь не выбрал другую сам;
   - виртуальный список (в DOM только видимые строки); в памяти не больше 10 000 строк (§13): окно выбранной попытки и буфер свежих строк остальных, каждая строка хранится один раз. Вытесненные строки подгружаются снова при прокрутке, а экран при вытеснении не прыгает: позиция держится по строке `(attempt, seq)`;
   - режим слежения, как `less +F`: у нижнего края экран следует за новыми строками, прокрутка вверх выключает слежение, кнопка «Следить · N новых» включает его снова;
   - stdout и stderr разными цветами; на событии `end` — `close()` (§7);
   - **вид терминала** (v1.30): тёмный фон в обеих темах, моноширинный шрифт JetBrains Mono (свой файл шрифта, загружается, только когда нужен), цвета ANSI (SGR: 16 и 256 цветов, truecolor, жирный, тусклый, курсив, подчёркивание); прочие escape-последовательности (курсор, очистка экрана) вырезаются. В файлы и буфер обмена текст уходит как есть, с escape-последовательностями;
   - **копировать и скачать** (v1.30): «Копировать» — все строки выбранной попытки в буфер обмена; «Скачать» — `.log` выбранной попытки или архив всех попыток (`.zip` или `.tar.gz`, файл на попытку: `attempt-1.log`, …). Строки берутся целиком из архива (`GET /api/jobs/{id}/logs` страницами по 1 000) и дополняются ещё не попавшими в архив строками из терминала, по ключу `(attempt, seq)`, — а не только видимым окном. Архив собирается в браузере без библиотек: `CompressionStream` (`deflate-raw` для zip, `gzip` для tar) и свой CRC-32. Отметки времени попадают в файл, если включён переключатель «Время». У незавершённого job-а файл — то, что есть к моменту нажатия.
   - **терминал попытки** (M10) — кнопка «Терминал» у `running` job-а и у job-а с сохранённой песочницей (§19.6), §19.5; это отдельная панель, а не терминал логов.
4. **Runs** и **Run** (M7) — список run-ов и страница run-а с графом и панелью узла, §15.7.
5. **Workers** — список живых воркеров (`/api/workers`). Колонка «Выполняет» — «занято / слотов» и ссылки на все запущенные job-ы (M10). Колонка «Лимиты» — умолчание и максимум памяти и CPU (v1.50). Опрос раз в 5 с (§13), пока вкладка видна. Колонка «Узел» показывается, только если `host` ≠ `id` хотя бы у одного воркера (в compose они совпадают, §7).

### 8.7. Dev и prod

- Dev: `ng serve` с `proxy.conf.mjs`: `/api` и `/otlp` → `$TASKFLOW_API_URL`, по умолчанию `http://localhost:8080` (шлюз перед координаторами в compose, адрес не меняется при рестартах, §10.1). Координатор, запущенный из Rider, слушает `http://localhost:5282`: `TASKFLOW_API_URL=http://localhost:5282 npm start`. Конфиг прокси — JS, а не JSON, чтобы адрес задавался переменной окружения без правки файла; пустая переменная означает адрес по умолчанию. `/otlp` есть только у шлюза: если прокси смотрит прямо на координатор, отправка спанов получает `404`, и спаны теряются (на работу UI это не влияет). `npm run start:en` — английская версия на `:4201`: `ng serve` показывает одну локаль за раз.
- Compose: обе локали раздаёт шлюз `gateway` вместе с API, один origin `http://localhost:8080` (§10.1). Его правила раздачи — образец для прода.
- Prod: способ раздачи статики и маршрутизации (`/api` → coordinator, `/` → ui) не выбран (gateway или Ingress, не раньше M13, §16). Требования к нему:
  - HTTP/2 — из-за лимита 6 подключений (§7);
  - SSE без буферизации и таймаут чтения больше keep-alive (§13);
  - локали по путям `/ru/` и `/en/` (ADR-34): `index.html` своей локали — только для путей-маршрутов, отсутствующий файл — `404` (иначе открытая вкладка после выкладки получит HTML вместо пропавшего чанка); вход без префикса — редирект в локаль из cookie `tf-locale`, иначе по `Accept-Language`, иначе `ru`, с `Vary: Cookie, Accept-Language`;
  - хешированные `js`/`css` — кеш на год (`immutable`), `index.html` и `config.json` — `no-cache`.

---

## 9. Observability

Все сервисы подключают общий проект `TaskFlow.ServiceDefaults` (OTel + health checks, по образцу Aspire).

**Трейсы:** ASP.NET Core, HttpClient, Npgsql / EF Core и **MassTransit** (`AddSource("MassTransit")`). MassTransit сам передаёт трейс-контекст в заголовках сообщений, но между `POST` и Dispatcher-ом лежит строка `jobs`, а у неё заголовков нет (§5.4). Поэтому трейсов у job-а несколько (ADR-35):

| Трейс | Корень | Что в нём |
|---|---|---|
| создание | спан браузера `POST /api/jobs` (из UI, ADR-40); без UI — серверный `POST /api/jobs` | серверный `POST /api/jobs`, вставка в `jobs` (с `trace_parent`), outbox `JobStatusChanged(scheduled)` → SSE |
| попытка N (на каждый `JobDue`) | `dispatch job` в Dispatcher-е, link → трейс создания | saga (`JobDue`) → `RunJob` → worker → `JobStarted`/`JobFinished` → saga → `JobStatusChanged` → SSE |
| cancel | спан браузера `POST /api/jobs/{jobId}/cancel`; без UI — серверный | `CancelJobRequested` → saga → `CancelJob` → воркеры |

Атрибут `taskflow.job.id` (строка, как `id` в API) стоит на спане в каждом звене job-а: HTTP-спаны `POST /api/jobs` (и `201`, и повтор `200`) и `POST …/cancel`, корень попытки `dispatch job` и спаны `receive` всех consumer-ов сообщений, у которых есть свойство `JobId` (saga, воркер, SSE); у сообщений со свойством `Attempt` ещё `taskflow.job.attempt`. Теги на `receive` ставит общий consume-фильтр в `ServiceDefaults`: он выполняется до consumer-а, поэтому видит спан `receive`, а не `process`. Дочерние спаны (`postgresql`, `outbox …`, `… send`) тега не несут: TraceQL `{ span.taskflow.job.id = "<id>" }` находит трейсы job-а целиком, и тег на каждом спане не нужен. Трейс попытки ограничен её временем (timeout + grace), а не временем жизни job-а: `startAt` через сутки и backoff до часа не растягивают трейс, и tail sampling в коллекторе остаётся возможным.

**Что не трейсится.** Фоновая работа, которая повторяется по таймеру и не относится к job-у, засоряла бы Tempo сотнями трейсов в минуту:
- запросы Postgres без родительского `Activity` (тики Dispatcher-а, опрос outbox MassTransit, уборки, архиватор, метрики) и открытие соединений пула — настройка Npgsql (§5.4);
- фоновые опросы UI (`BACKGROUND_REQUEST`, §8.3) — спан в браузере не создаётся, и запрос приходит без `traceparent`. Серверный спан у такого запроса остаётся корнем: опрос `/api/workers` по-прежнему даёт трейс на запрос, как любой клиент без UI;
- heartbeat-ы воркеров — **sampler корня** в `ServiceDefaults`: `ParentBasedSampler` с собственным sampler-ом для корневых спанов, который отбрасывает спан отправки `WorkerHeartbeat`. Отброшенный корень в .NET всё равно создаёт `Activity` без записи, MassTransit передаёт его контекст с флагом «не сэмплирован», и `ParentBased` на координаторе отбрасывает consume, а с ним и upsert в `workers`. Пропадает весь трейс, без сирот. Тип сообщения sampler берёт из `TaskFlow.Contracts`, а не строковым литералом: сервис регистрирует его сам (`AddUntracedPublish<WorkerHeartbeat>()` у воркера), а sampler сравнивает имя спана с суффиксом `<namespace>:<тип> send` (префикс зависит от транспорта). Остальные корни решает sampler из стандартных переменных OTel: `OTEL_TRACES_SAMPLER` = `always_on` (по умолчанию), `always_off` или `traceidratio` с долей в `OTEL_TRACES_SAMPLER_ARG`; варианты `parentbased_*` означают то же самое, потому что родитель учитывается всегда. Неизвестное значение роняет старт сервиса, а не игнорируется молча. Явный sampler в коде иначе отключил бы эти переменные.
- сообщения сеанса терминала, кроме `OpenTerminal` и `AttemptTerminalOpened` (M10, §19.3): по сообщению на нажатие клавиши и на порцию вывода; механизм тот же — sampler корня, по префиксу очереди `terminal-`. Временный endpoint подключается без текущего `Activity`: иначе он наследует span открытия, и каждое сообщение пишется в его трассу (v1.55);

**MassTransit не отправляет телеметрию использования** (`DisableUsageTelemetry()` в `AddMessaging` и в тестовых шинах). По умолчанию 8.5 при старте каждой шины отправляет POST на `usage-tracking.masstransit.io`. Сервисам незачем ходить наружу, и этот запрос появлялся в Tempo корневым спаном.

Логи job-ов идут мимо MassTransit: в `LogBatch` трейс-контекст не нужен.

**Ресурс.** `service.instance.id` — имя хоста (`Environment.MachineName`): в compose — id контейнера, тот же, что `id` воркера в `/api/workers`; в k8s — имя пода. С GUID на каждый запуск в легендах и таблицах были нечитаемые id, и экземпляр нельзя было сопоставить с контейнером. Рестарт процесса виден по сбросу его счётчиков (`resets()`), а не по новому экземпляру.

**Метрики** (`Meter("TaskFlow")` + встроенный `Meter("MassTransit")`):

| Метрика | Тип | Где |
|---|---|---|
| `taskflow.jobs.submitted` | counter | API: только `201`; повтор ключа сюда не входит |
| `taskflow.jobs.idempotent_replays{result=replayed\|mismatch}` | counter | API: `200` / `422` |
| `taskflow.jobs.dispatched` | counter | Dispatcher: `JobDue` после `COMMIT` — первый старт и каждый ретрай |
| `taskflow.jobs.finished{result}` | counter | saga: вход в терминальное состояние (`WhenEnter`, одно место на все), `result` — статус job-а (ADR-37). С v1.39 job, который повторили вручную, считается при каждом входе |
| `taskflow.jobs.manual_retries{status}` | counter | saga: принятый `RetryJob` (v1.39, ADR-47), `status` — из какого статуса повторили (`failed`, `timed_out`, `out_of_memory`, `lost`) |
| `taskflow.job.schedule_lag` (`jobs.start_at` → `job_attempts.started_at` первой попытки) | histogram, s | saga: пишется, когда `started_at` первой попытки заполняется впервые, поэтому опоздавший `JobStarted` (ADR-18) даёт одно значение. `start_at` — часы координатора, `started_at` — часы воркера; отрицательное значение (расхождение часов) пишется как 0 (ADR-37). Включает ожидание в очереди `run-job`: когда воркеры заняты, растёт он, а не время работы job-а (на приёмке M5: 3 воркера, 6 симулированных пользователей — p95 28 с при 43 сообщениях в `run-job`) |
| `taskflow.job.duration{result}` | histogram, s | Worker: время работы процесса попытки по `TimeProvider`; только попытки, результат которых воркер сообщает (без отброшенных fencing-ом и отменённых до старта). Время на паузе (§19.7) входит |
| `taskflow.job.attempts_overdue` | counter | saga: попытка признана просроченной сторожем (§5.6), с v1.33 |
| `taskflow.job.attempts_lost` | counter | Worker (`Redelivered` → `AttemptLost`) |
| `taskflow.worker.start_checks{verdict}` | counter | Worker: ответы на проверку перед стартом (§6.2, ADR-44): `start`, `canceled`, `stale`, `timeout`; рост `timeout` — координаторы не отвечают, и воркеры запускают команды без проверки. С v1.34 |
| `taskflow.runs.submitted` | counter | API: `POST /api/runs`, только `201` (M7) |
| `taskflow.runs.finished{status}` | counter | saga run-а: вход в терминальное состояние, до `COMMIT` (ADR-37, M7) |
| `taskflow.run.duration{status}` | histogram, s | saga run-а: `created_at` → `finished_at` (M7) |
| `taskflow.worker.busy` | up-down counter | Worker: +1 на время выполнения попытки, −1 гарантирован (`using`); redelivered и отменённые до старта попытки его не трогают |
| `taskflow.worker.terminals` | up-down counter | Worker: открытые сеансы терминала (§19), M10 |
| `taskflow.worker.held_sandboxes` | up-down counter | Worker: песочницы упавших попыток, которые сейчас хранятся (§19.6), v1.57 |
| `taskflow.job.log_lines_dropped{reason=buffer\|send\|flush}` | counter | Worker (best-effort логи, §6.1), в строках: `buffer` — строка не влезла в буфер; `send` — строки пачек, которые stream не подтвердил; `flush` — строки, принятые в буфер, но не переданные издателю к таймауту flush. Ряд появляется после первой потери: в дашборде и алертах `or vector(0)` |
| `taskflow.logs.archived_batches` / `taskflow.logs.archive_lag` | counter / gauge (с) | API, архиватор (ADR-30): вставленные пачки; отставание — 0, если архиватор догнал (во внутреннем буфере ничего не ждёт), иначе сейчас минус время записи в stream самой старой ещё не вставленной пачки. Не растёт в тишине и не «замерзает» после всплеска |
| `taskflow.logs.moved_attempts` | counter, `outcome` = `ok` / `failed` | API: попытки, чей лог перенесён в хранилище или не перенёсся (v1.53, ADR-57) |
| `taskflow.sse.slow_disconnects` | counter | API (`/api/events/stream`, переполнен буфер подключения, §7) |

**Exemplars:** `SetExemplarFilter(TraceBased)` в `ServiceDefaults`. Измерение внутри сэмплированного спана несёт ссылку на трейс, и точка на графике гистограммы в Grafana ведёт в Tempo.

**Первые приращения счётчиков.** Первая точка новой серии OTLP-счётчика в Prometheus — уже накопленное значение. Без нуля в момент `start_time` `rate()` и `increase()` теряют первые приращения каждой новой серии (новый экземпляр, новое значение метки `result`). Поэтому Prometheus в `otel-lgtm` запущен с `--enable-feature=created-timestamp-zero-ingestion` (`PROMETHEUS_EXTRA_ARGS` в compose). Счётчики RabbitMQ и Postgres коллектор снимает со сторонних серверов, и они идут с запуска сервера, а не с начала сбора. У них стартовое время обнуляется (`transform/no-start-time`), иначе рестарт коллектора выглядел бы на графике как вся история сервера за один интервал.

Границы бакетов гистограмм задаются в коде (`InstrumentAdvice`): умолчания OTel рассчитаны на миллисекунды. `schedule_lag` — от 50 мс до 1 ч, `duration` — от 10 мс до 24 ч. Метки с высокой кардинальностью (`job_id`, `worker_id`) в метрики не ставятся: им место в трейсах и логах.

Плюс метрики MassTransit (время обработки, ошибки по consumer-ам), .NET runtime и Kestrel. RabbitMQ: встроенный Prometheus-плагин `rabbitmq_prometheus` (длины очередей, unacked, consumers). Хранилище (с v1.41.2, §17): метрики SeaweedFS на `-metricsPort=9324`, коллектор снимает их, как RabbitMQ (job `storage`): диск под данными — `SeaweedFS_volumeServer_resource{type=all|used|free|avail}`, ошибки диска — `SeaweedFS_volumeServer_disk_error_status` и счётчики сбоев чтения и записи, загрузки в процессе — `SeaweedFS_s3_in_flight_upload_*`. На дашборде — ряд «Storage (SeaweedFS)».

**Алерты** (вместо watchdog в коде, §16):

| Метрика | Алерт, когда… | Что ловит |
|---|---|---|
| Возраст самого старого `queued` job-а (`taskflow.jobs.oldest_queued_age`) | > 2 мин, без `for` (ряд и так растёт монотонно) | Воркеров нет или они не успевают |
| Число `running` job-ов, где `now > started_at + timeout + grace` (`started_at` текущей попытки, join с `job_attempts`; `taskflow.jobs.stuck_running`) | > 0, `for: 2m` (с v1.36) | Застрявшие job-ы, которые не убрал сторож (§5.6): он не работает или saga не обрабатывает `AttemptOverdue`. Сторож срабатывает на той же границе, поэтому в норме ряд возвращается к 0 за один-два его прохода. Но ряд экспортируется раз в 60 с, и значение `1`, снятое за секунды до сторожа, держится в Prometheus до следующего экспорта. На приёмке M6 алерт ровно 60 с был в `pending` и гас, поэтому при `for: 1m` опоздавший экспорт давал бы ложный critical. `for: 2m` оставляет запас на одну устаревшую выгрузку (тест `promtool`) |
| Число живых воркеров (таблица `workers`; `taskflow.workers.alive`) | = 0 при непустой `run-job`, `for: 1m` | Все воркеры мертвы |
| Сообщения в `*_error` очередях | > 0, `for: 1m` | Исключения в consumer-ах |
| Ряд `taskflow.workers.alive` пропал (`absent_over_time(…[2m])`, `for: 1m`) | ≈ 3 мин; простой `absent` видит пропажу только после 5 мин lookback | Метрики из Postgres не считаются: Postgres недоступен или ни один координатор не работает. Устаревший снимок не отдаётся, поэтому пропажа ряда — сигнал, а не тишина |
| Свободно на диске хранилища (`avail / all` из `SeaweedFS_volumeServer_resource`) | < 20 % — warning, `for: 10m`; ≤ 10 % (занято ≥ 90 %) — critical, `for: 5m` (v1.41.2) | Хранилище заполняется: загрузки и выходы job-ов скоро начнут падать |
| Ряд `SeaweedFS_volumeServer_resource` пропал (`absent_over_time(…[2m])`, `for: 1m`) / `SeaweedFS_volumeServer_disk_error_status > 0`, `for: 1m` | critical (v1.41.2) | Хранилище не работает или не может писать на диск |
| Самый старый просроченный ресурс ждёт уборки (`taskflow.resources.cleanup_lag`) | > 1 ч, `for: 10m` — warning (v1.42) | Уборка ресурсов падает или не успевает, просроченные занимают место |

**Где живут алерты (ADR-38):**
- **Правила — код в репозитории:** правила алертов Prometheus (`expr` на PromQL, `for`, `labels.severity`, `annotations`) в `deploy/prometheus/rules/taskflow.rules.yaml`. Пороги и `for` задаются там, а не в UI.
- **Тесты — `promtool test rules`** (`deploy/prometheus/rules/taskflow.rules.test.yaml`): для каждого правила заданы временные ряды и проверено, что алерт срабатывает после `for` и не срабатывает раньше и при нормальных значениях. Тесты запускаются в CI (§10.5).
- **Вычисляет их Prometheus из `otel-lgtm`.** Своего конфига правил у образа нет, поэтому в compose поверх файла образа монтируется наш `deploy/compose/lgtm/prometheus.yaml`: копия конфига образа плюс `rule_files`. При обновлении версии образа копию надо сверить с оригиналом.
- **Alertmanager-а в MVP нет**, уведомлений тоже. Сработавшие алерты видны на странице `/alerts` Prometheus, в ряде `ALERTS` и в списке алертов Grafana (правила data source, только чтение). Уведомления (Alertmanager, маршруты) — M13.
- Метрики из Postgres в выражениях берутся через `max()` по координаторам (ниже).

**Метрики из Postgres** (gauge, координатор):

| Метрика | Что считает |
|---|---|
| `taskflow.jobs.oldest_queued_age` (с) | `now − min(updated_at)` по job-ам в `queued`; 0, если их нет. В `queued` `updated_at` меняют только вход в состояние и первый запрос отмены, поэтому отмена сбрасывает возраст job-а, который и так уходит в `canceled` |
| `taskflow.jobs.stuck_running` | `running` job-ы, у которых `started_at` текущей попытки + `timeout_seconds` + `StateGauges:StuckRunningGrace` < `now` |
| `taskflow.workers.alive` | `last_seen_at > now − Workers:AliveWindow`: то же окно и те же часы координатора, что у `/api/workers` (ADR-25) |

- **Считаются в фоне, а не в callback-е.** `StateGaugesRefresher` раз в `StateGauges:RefreshInterval` читает все три значения одним запросом и кладёт неизменяемый снимок; callback `ObservableGauge` только читает его. Callback синхронный и вызывается на потоке экспорта: запрос к БД в нём был бы sync-over-async.
- **Устаревший снимок не отдаётся.** Если снимку больше трёх интервалов (Postgres недоступен), ряд пропадает, а не застывает на последнем значении. Застывший «0 застрявших» скрыл бы проблему, а на пропажу ряда можно повесить отдельный алерт (`absent`).
- **N координаторов** отдают одно и то же число: в Grafana и алертах берём `max()`, а не `sum()`.
- **Задержка в Prometheus** — до окна значения (для воркеров 15 с + heartbeat 5 с) + интервал обновления (15 с) + интервал экспорта OTLP (60 с). Вживую `workers.alive` после остановки воркера изменился за 40 с. Срок «≤ 20 с» относится к `/api/workers`, а не к метрике.
- Запрос идёт без родительского `Activity` и в трейсы не попадает (§5.4).

**Логи сервисов:** `ILogger` → OTel logs → Loki, структурированные, со scope `{JobId, Attempt, WorkerId}`. Категория `Microsoft.EntityFrameworkCore.Database.Command` в координаторе — от `Warning`: Information-лог на каждый SQL-запрос составлял 96% всех логов, а сами запросы и так видны в трейсах (спаны Npgsql). Логи *job-ов* (stdout команды) идут отдельно через RabbitMQ Stream и в Loki не попадают.

**Стек (ADR-36):**
- **Коллектор** `otel-collector` (`otel/opentelemetry-collector-contrib`) — единственная точка входа. Сервисы шлют OTLP только на него (`OTEL_EXPORTER_OTLP_ENDPOINT`), адреса бэкенда у них нет. Конвейеры:
  - `traces`, `metrics`, `logs`: receiver `otlp` (gRPC 4317, HTTP 4318) → processors `memory_limiter` → `resource` (`deployment.environment.name`) → `batch` → exporter `otlp` в бэкенд;
  - `metrics/scraped`: receivers `prometheus` и `postgresql` → те же processors плюс `transform/no-start-time` (выше) → тот же exporter. `prometheus` скрейпит RabbitMQ `:15692`: общие метрики и `/metrics/detailed` с семействами `queue_coarse_metrics`, `queue_consumer_count`, `queue_metrics`, `queue_delivery_metrics`, `exchange_metrics` (по очередям и exchange-ам; бывший `rabbitmq-scraper`). `postgresql` собирает статистику сервера по базе `taskflow` и её таблицам: транзакции, блоки (hit/read), кортежи, блокировки, deadlocks, временные файлы, sequential scans. Пользователь пока `taskflow`; отдельная роль с `pg_monitor` — в списке перед продом (#185);
  - конфиг — `deploy/compose/otelcol/config.yaml`, в k8s — ConfigMap.
- **Бэкенд** — `grafana/otel-lgtm` (Prometheus + Loki + Tempo + Grafana) за коллектором: в compose и в k3d в MVP. Его встроенный коллектор принимает OTLP только от `otel-collector`. Сменить бэкенд (Jaeger, раздельные компоненты) — значит поменять exporter-ы коллектора, а не сервисы (§16, вопрос 16); Jaeger проверен так в конце M5 и не взят. Его Prometheus вычисляет правила алертов из репозитория (свой `prometheus.yaml` поверх файла образа, ADR-38).
- **Браузер** шлёт OTLP/HTTP на тот же origin: шлюз проксирует `/otlp/*` в коллектор (`/otlp/v1/traces` → `:4318/v1/traces`), поэтому CORS не нужен. Это публичная ручка приёма: в проде у неё лимит размера тела и частоты (M13). SDK — OpenTelemetry Web SDK, спаны создаёт interceptor UI (§8.3, ADR-40); ресурс `service.name` = `taskflow-ui`. Решение о сэмплировании принимает браузер (`traceSampleRatio`), а `ParentBased` на координаторе следует флагу из `traceparent`. Значит, любой клиент может попросить сэмплировать свои запросы, и в проде это входит в те же лимиты (M13).
- Версии образов `otel-collector` и `otel-lgtm` зафиксированы (без `:latest`). Tail sampling в MVP не включается; ADR-35 его не блокирует. Если реплик коллектора станет больше одной, для tail sampling нужен `loadbalancing` exporter по trace id.
- **Дашборд дежурного** `TaskFlow Overview` — `deploy/grafana/taskflow-overview.json`. JSON генерирует скрипт `deploy/grafana/taskflow_overview.py`; правится скрипт, а не JSON. Разделы: Health, Jobs, HTTP API по обработчикам, MassTransit по типам сообщений, RabbitMQ по очередям и exchange-ам, Npgsql по сервисам, Postgres по таблицам, .NET runtime по экземплярам (рестарты, CPU, память), логи сервисов из Loki. `busy` считает только воркеры, экспортировавшие метрики за последние 90 с: up-down counter убитого воркера иначе навсегда застыл бы на последнем значении.
- **Не сделано в M5** (список перед продом, #185, после переезда в k8s): метрики контейнеров и подов (в k8s — `kubeletstats`; в compose `docker_stats` требует Docker socket, то есть root на хосте), `pg_stat_statements`, SLO и алерты по error budget, уведомления, самонаблюдение стека телеметрии (в том числе метрики самого Tempo, ниже).
- **Tempo: пустой блок ломает поиск.** После неаккуратной остановки `otel-lgtm` в каталоге блоков Tempo может остаться блок из файлов по 0 байт (`meta.json`, `data.parquet`, `index`, `bloom-0`). Poller на каждом проходе падает (`failed reading unknown blocks: unexpected end of JSON input`), tenant index перестаёт обновляться, и TraceQL-поиск старше `query_backend_after` (15 мин) молча возвращает пустой результат; трейс по id при этом находится. Признак — растущий `tempodb_blocklist_tenant_index_errors_total`, но метрики Tempo никто не собирает, а его логи в `otel-lgtm` выключены (`ENABLE_LOGS_TEMPO`). Лечение — убрать пустой блок из `/data/tempo/blocks/<tenant>/`, индекс пересобирается за один проход poller-а. В k3d — скрейпить метрики Tempo и алертить на этот счётчик (#185).

---

## 10. Разработка и деплой

### 10.1. Dev loop (compose для разработки, k3d — для «как в проде»)

| Режим | Команда | Когда |
|---|---|---|
| **Инфра в compose, сервисы из Rider** | `docker compose up postgres rabbitmq lgtm otel-collector migrator` (сервисы шлют OTLP на `localhost:4317` — порт коллектора) | Каждый день: отладка, брейкпоинты, hot reload |
| **Всё в compose** | `docker compose --profile full up --build --scale worker=3 --scale coordinator=2` (UI и API — через шлюз `gateway`, ниже) | Быстрая проверка нескольких инстансов |
| **k3d** | `make k3d-up && make deploy` | Rolling update, chaos-тесты, Ingress, кластер RabbitMQ |

**Адрес UI и API в compose.** В профиле `full` перед координаторами стоит шлюз `gateway` (Caddy, `deploy/compose/gateway/`) на `http://localhost:${TASKFLOW_API_PORT:-8080}`. Это единственный адрес для браузера, dev-прокси UI (`TASKFLOW_API_URL` по умолчанию, §8.7), README и ручных проверок:
- UI: образ шлюза сам собирает обе локали из исходников (multi-stage: Node → Caddy, `Dockerfile` рядом с `Caddyfile`), поэтому `--build` не требует ручной сборки UI. `/ru/`, `/en/` — статика; всё, что не путь координатора (`/api`, `/healthz`, `/openapi`, `/scalar`), — редирект в локаль (§8.7); новые разделы UI шлюз не перечисляет;
- запросы расходятся по всем репликам `coordinator` (DNS-имя сервиса резолвится во все IP, `round_robin`), реплика без `/healthz/ready` выводится из ротации;
- пока реплика перезапускается, запрос ждёт до 10 с, а не получает `502`;
- SSE идёт без буферизации, таймаута чтения нет; подключение привязано к одной реплике, при её рестарте `EventSource` переподключается (§7, ADR-26).

У каждой реплики остаётся прямой порт из диапазона `8081–8085` — для отладки и e2e-скриптов (`docker compose port coordinator 8080`). Docker выбирает его заново при каждом старте контейнера, поэтому клиенты им не пользуются. По plain HTTP шлюз отдаёт HTTP/1.1, лимит 6 подключений на origin (§7) в dev остаётся; HTTP/2 — требование к раздаче в проде (§8.7).

Воркеру в compose нужна делегированная cgroup v2: `cgroup: private` + `writable-cgroups=true` (§6.3), права описаны в `compose.yaml`. Воркер вне контейнера запускается в делегированной cgroup: `systemd-run --user --scope -p Delegate=yes dotnet run --project src/TaskFlow.Worker` (иначе он падает на старте, §6.3).

RabbitMQ в compose: образ `rabbitmq:4.4-management-alpine` (не ниже 4.3: до неё у quorum-очередей нет строгих приоритетов, ADR-60) с включёнными плагинами `rabbitmq_stream` и `rabbitmq_prometheus`; порты 5672 (AMQP), 5552 (stream), 15672 (management UI), 15692 (метрики).

**Сборка образов.** Dockerfile-ы .NET-сервисов сначала копируют только файлы restore (`global.json`, `Directory.*.props`, `.editorconfig`, `*.csproj` и `packages.lock.json` нужных проектов) и делают `dotnet restore --locked-mode` отдельным слоем; потом копируют исходники только нужных проектов и делают `publish`. Пакеты NuGet лежат в cache mount BuildKit: restore берёт его с `sharing=locked`, потому что параллельная сборка трёх образов без блокировки портит общий кеш, а `publish` — без блокировки, он только читает. У шлюза — кеши npm и Angular. Правка кода сервиса не перекачивает пакеты: пересборка образа координатора — около 7 с вместо 80 с. Пересобирать лучше только изменённые сервисы: `docker compose --profile full up -d --build --no-deps coordinator worker` (`--no-deps` не трогает Postgres, RabbitMQ и остальные зависимости).

Телеметрия в compose (§9, ADR-36): на хост опубликованы порты коллектора 4317/4318 и Grafana 3000; OTLP-порты `lgtm` наружу не публикуются, к нему ходит только коллектор. Отдельного `rabbitmq-scraper` нет — его работу делает коллектор. В профиле `full` шлюз проксирует `/otlp/*` в коллектор. В `lgtm` монтируются `deploy/compose/lgtm/prometheus.yaml` (поверх `/otel-lgtm/prometheus.yaml`) и каталог правил `deploy/prometheus/rules/` (§9, ADR-38).

**Адрес stream-а (ADR-22).** Клиент RabbitMQ Stream после первого подключения переподключается к адресу, который объявляет брокер (`stream.advertised_host`/`advertised_port`). В `deploy/compose/rabbitmq/rabbitmq.conf` объявлен `localhost:5552` — это верно для сервисов, запущенных на хосте (Rider), и неверно для контейнеров. Поэтому у клиента stream есть опция `RabbitMq:StreamAddressResolver` (по умолчанию `false`): при `true` клиент всегда подключается к `RabbitMq:Host`:`RabbitMq:StreamPort` из конфигурации (`AddressResolver` в `StreamSystemConfig`) и объявленный адрес игнорирует. Где она включена:

| Где | `StreamAddressResolver` | Почему |
|---|---|---|
| Сервисы на хосте (`docker compose up postgres rabbitmq …`) | `false` | Объявленный `localhost:5552` достижим |
| `--profile full` | `true` (в `compose.yaml`) | Из контейнера `localhost` — сам контейнер; брокер один, адрес `rabbitmq` |
| Integration-тесты (Testcontainers) | `true` | Порт контейнера проброшен на случайный, объявленный 5552 с хоста недоступен |
| k3d / k8s | `false` | Узлы кластера объявляют свои адреса, клиент подключается к нужному узлу сам (§10.2) |

### 10.2. Kubernetes (k3d)

```
deploy/k8s/
  base/                 # kustomize
    coordinator/        Deployment (replicas 2), Service, ConfigMap, probes
    worker/             Deployment (replicas 3), terminationGracePeriodSeconds: 60, emptyDir, права для cgroup/bwrap (§6.3)
    migrator/           Job (Argo CD PreSync hook)
    ui/                 раздача статики UI — способ выбирается в M13 (§8.7)
    ingress.yaml        Traefik (встроен в k3s)
    otel-collector/     Deployment (replicas 1), ConfigMap с конвейером (§9), Service
    lgtm/               otel-lgtm Deployment; правила алертов из deploy/prometheus/rules/ — ConfigMap или PrometheusRule, по выбору бэкенда (§16, вопрос 16)
    rabbitmq.yaml       RabbitmqCluster (3 узла, плагины stream и prometheus)
  overlays/
    dev/                namespace taskflow-dev, образы из master (обновляет Argo CD Image Updater)
    prod/               namespace taskflow-prod, образы с тегом релиза (меняются только через PR)
  argocd/               Application-ы taskflow-dev и taskflow-prod, настройки Image Updater
```

- Свои сервисы описываем через **kustomize**, сторонние операторы ставим **Helm**-чартами.
- RabbitMQ — официальный **RabbitMQ Cluster Operator** (`RabbitmqCluster`), quorum-очереди и stream реплицируются на 3 узла. Клиенты stream подключаются к объявленным адресам узлов (имена подов в headless-сервисе), без `AddressResolver` (ADR-22); что это работает из подов координатора и воркера — проверить в M13.
- Метрики RabbitMQ коллектор скрейпит **с каждого узла** (обнаружение подов или endpoints, нужен RBAC на чтение), а не через Service: Service отдаёт метрики случайного узла. Проверить в M13.
- Postgres в MVP — простой StatefulSet; позже CloudNativePG-оператор.
- Образы: в «как в проде»-режиме — из GitHub Container Registry, выкатку делает Argo CD (§10.5). Для быстрой локальной проверки без CI — `k3d image import`.
- Post-MVP: **KEDA** со скейлером RabbitMQ масштабирует воркеров по длине очереди `run-job`.

### 10.3. Структура репозитория

```
TaskFlow/
  global.json  Directory.Build.props  Directory.Packages.props  .editorconfig
  TaskFlow.slnx
  src/
    TaskFlow.Coordinator/   Api/ Sagas/ Dispatching/ Logs/ Workers/
    TaskFlow.Worker/        Consumers/ Execution/ Logs/ Hosting/
    TaskFlow.Contracts/     сообщения MassTransit, LogBatch, имена очередей/stream, property фильтра stream-а
    TaskFlow.Persistence/   TaskFlowDbContext, сущности, конфигурации EF Core, миграции; Storage/ — клиент S3 (v1.41.2)
    TaskFlow.ServiceDefaults/ OTel, health checks, общая настройка MassTransit (AddMessaging); ссылается на Contracts (§4.2)
    TaskFlow.Migrator/      применяет миграции EF Core + создаёт stream логов и очередь run-job
  ui/taskflow-ui/           Angular (§8)
    src/app/  core/ shared/ entities/ features/
    public/config.json      runtime-конфиг
    e2e/                    Playwright
  tests/
    TaskFlow.UnitTests/           xUnit, FakeTimeProvider, MassTransit test harness
    TaskFlow.IntegrationTests/    Testcontainers (PostgreSql, RabbitMq)
  deploy/  compose/  k8s/  grafana/ (генератор дашборда и JSON)  prometheus/rules/ (правила алертов и тесты promtool, ADR-38)
  .github/  workflows/ (ci.yml, publish.yml, release.yml)  pull_request_template.md
  docs/  spec.md  git-workflow.md  adr/
```

`Directory.Build.props`: `Nullable=enable`, `TreatWarningsAsErrors=true`, `AnalysisLevel=latest-recommended`, `EnforceCodeStyleInBuild=true`. Версии пакетов — только в `Directory.Packages.props`. MassTransit — ветка **v8** (Apache 2.0); v9 коммерческая.

Новая `ProjectReference` у сервиса — это ещё и строки `COPY` в его Dockerfile (и `*.csproj` с `packages.lock.json` для слоя restore, и каталог исходников, §10.1): Dockerfile-ы копируют только нужные проекты, и сборка образа без них падает.

`src/TaskFlow.Coordinator/openapi.json` создаётся при `dotnet build` координатора и коммитится (ADR-33). Файл лежит рядом с проектом, а не в `docs/`: джоб `changes` считает `docs/*` документацией и не запустил бы проверку для его ручной правки. В publish и Docker-образ он не попадает, в Docker-сборке не генерируется; в git — всегда LF (`.gitattributes`). UI: версия Node зафиксирована (`.nvmrc`, `engines`): 26 LTS — Angular 22 требует Node ≥ 22.22.3; пакеты — npm, `package-lock.json` в репозитории.

### 10.4. Тесты

- **Unit:** `JobStateMachine` через **MassTransit test harness** (`AddMassTransitTestHarness`, in-memory: отправил событие → проверил состояние и отправленные сообщения), правила ретраев, батчинг логов, валидация API. Время подменяем через `FakeTimeProvider`.
- **Integration (Testcontainers):** Postgres + RabbitMQ в контейнерах (клиент stream — с `StreamAddressResolver`, §10.1). Dispatcher с двумя конкурентными инстансами (каждый job разбужен ровно один раз); saga при повторной доставке событий (inbox); одновременные события одного job-а на одном и на двух координаторах (без fault-ов; на одном — и без `40001`, ADR-39), `CorrelationId` у сообщений через bus outbox; воркер: timeout, cancel, правило `Redelivered`.
- **Бенчмарки** (`tests/TaskFlow.Benchmarks`, BenchmarkDotNet, `[MemoryDiagnoser]`): горячие пути без инфраструктуры (LogPump, разбор пачки архиватором). Собираются вместе с решением, в CI не запускаются: `cd tests/TaskFlow.Benchmarks && dotnet run -c Release -- --filter '*'`. Сквозные замеры с брокером и БД — временными тестами в Release; сравнивать только Release со Release.
- **Процессы воркера** (`ProcessRunner`, cgroup, bwrap): только Linux с делегированной cgroup v2 и работающим bwrap, реальные `bash`-процессы; без них — пропуск с явной причиной. В CI пропуск запрещён (`TASKFLOW_REQUIRE_CGROUP=1`, `TASKFLOW_REQUIRE_SANDBOX=1`) и в unit-, и в интеграционных тестах (с M3 там есть сценарии «RabbitMQ + реальный процесс», например cancel `sleep 60`): тесты идут на хосте раннера в cgroup, созданной через `sudo`, с установленным `bubblewrap` (§6.3).
- **UI, unit (Vitest):** store-ы, interceptors, разбор SSE, свёртка, дедупликация и вытеснение строк логов (чистые функции), жизненный цикл `Idempotency-Key`. Время — fake timers. Идут в CI.
- **UI, E2E (Playwright, `ui/taskflow-ui/e2e`, `npm run e2e`):** сценарий M1–M3 мышкой против уже поднятого `docker compose --profile full up --scale worker=3`. **Только локально**, в CI не запускаются: им нужен весь стек с cgroup и bwrap у воркеров.
- **Нагрузка для дашборда** (`tests/e2e/simulate_users.py`, вручную): пользователи создают, смотрят и отменяют job-ы через публичный API (по умолчанию через шлюз), зрители держат SSE-подключения; `--chaos-every N` раз в N секунд убивает случайный контейнер воркера (иначе потерянных попыток не получить). Нужен поднятый `docker compose --profile full up --scale worker=3`.
- **Приёмочные сценарии вех** (`tests/e2e/m1_acceptance.py` … `m6_acceptance.py`, вручную, против поднятого compose): DoD §12 по шагам, `PASS`/`FAIL` на каждый. `m6_acceptance.py` (`--scale worker=3 --scale coordinator=2`, около 8 мин) гоняет `simulate_users.py`, ставит воркер на паузу (`docker pause`), сдвигает `started_at` попытки на час, останавливает и перезапускает воркеров; всё возвращает в `finally`. С M6 сценарий алертов `m5_acceptance.py` не ждёт `JobsStuckRunning`: застрявшую попытку забирает сторож (§5.6), алерт должен молчать (в `pending` он побыть может, §9). `m5_acceptance.py` (`--scale worker=3 --scale coordinator=2`) читает Tempo, Loki и Prometheus через прокси data source-ов Grafana; на время прогона стенд больше никто не использует (минута без трейсов), сценарий алертов идёт около 10 мин: кладёт своё сообщение в `job-state_error` и забирает его, сдвигает `started_at` попытки на час и возвращает, останавливает воркеров. Корень трейса в браузере проверяется в UI, скрипт проверяет только, что серверный `POST /api/jobs` продолжает переданный `traceparent`.
- **E2E/chaos (в k3d, вручную или скриптом):** см. §12.

### 10.5. Процесс разработки: git и CI/CD

**Git — trunk-based** (подробности в `docs/git-workflow.md`):
- одна долгоживущая ветка `master`, всегда зелёная и готовая к выкатке; прямой push запрещён;
- короткоживущие ветки `<тип>/<issue>-<описание>`, PR = одно связное изменение (`Closes #N` или `Part of #N`);
- squash merge, заголовок PR в формате Conventional Commits; правки спеки — отдельными PR;
- контуры задаются окружениями и тегами, а не ветками: **dev** = последний `master`, **prod** = тег `vX.Y.Z`.

**CI** — GitHub Actions, `ci.yml`, на каждый PR и push в `master`:

| Шаг | Что проверяет |
|---|---|
| restore (с кешем NuGet) | зависимости |
| build | компиляция, предупреждения = ошибки |
| `dotnet format --verify-no-changes` | стиль |
| unit + integration тесты (Testcontainers) | поведение; Docker на `ubuntu-latest` есть |
| `docker build` без публикации | Dockerfile-ы не сломаны |
| (с M4) `openapi.json` совпадает с собранным | контракт API для UI не устарел (ADR-33) |
| (с M4) джоб `ui`: `npm ci`, lint, test, build | UI; несовместимое изменение API ломает сборку UI |
| (с M5) `promtool check rules` + `promtool test rules` (образ Prometheus той же версии, что в `otel-lgtm`) | правила алертов разбираются и срабатывают на заданных рядах ровно после `for` (ADR-38) |

Проверки CI — обязательные для merge в `master` (ruleset). Один прогон — не дольше ~10 минут.

**CD, публикация образов** — `publish.yml`, в GitHub Container Registry (`ghcr.io/<owner>/taskflow-<сервис>`):

| Событие | Теги образа |
|---|---|
| merge в `master` | `:master`, `:sha-<короткий sha>` |
| git-тег `vX.Y.Z` | `:X.Y.Z`, `:X.Y` |

**CD, выкатка — GitOps через Argo CD** в k3d. Кластер сам тянет состояние из репозитория и реестра; GitHub до локального кластера доступа не имеет и не должен иметь.

```mermaid
flowchart LR
    PR["PR"] -->|squash merge| MAIN["master"]
    MAIN -->|CI зелёный| PUB["publish.yml"] --> GHCR[("GHCR<br/>:sha-…")]
    GHCR -->|Image Updater| DEV["Argo CD app<br/>taskflow-dev"]
    MAIN -->|git tag vX.Y.Z| REL["release.yml"] --> GHCR2[("GHCR<br/>:X.Y.Z")]
    REL -->|открывает PR:<br/>overlays/prod → X.Y.Z| PRPROD["PR в master"] -->|merge| PROD["Argo CD app<br/>taskflow-prod"]
```

- **dev** (`taskflow-dev`, `overlays/dev`): Argo CD Image Updater следит за `:sha-*` в GHCR и выкатывает новый образ после каждого merge, без коммитов в репозиторий.
- **prod** (`taskflow-prod`, `overlays/prod`): версия образов записана в git. Релиз: тег `vX.Y.Z` → `release.yml` публикует образы и открывает PR, меняющий тег в `overlays/prod` → merge этого PR → Argo CD синхронизирует prod. Откат — PR с предыдущей версией (или `git revert`).
- Миграции БД в k8s выполняются как Argo CD sync hook (Job `migrator` в фазе `PreSync`), чтобы схема и streams обновлялись до выкатки сервисов.
- Если репозиторий и пакеты GHCR приватные — нужен `imagePullSecret` и доступ Argo CD к репозиторию (deploy key только на чтение).

**Кто пишет:** workflow-ы и манифесты Argo CD пишет автор проекта (это часть обучения), Claude ревьюит. Исключение — джоб `ui` в `ci.yml`: его пишет Claude вместе с каркасом UI (#108), потому что UI не учебная цель (§8); автор ревьюит.

---

## 11. ADR (архитектурные решения)

### ADR-1. Брокер и фреймворк: RabbitMQ + MassTransit (пересмотрено в v1.2)
- **Было (v1.0–v1.1):** NATS JetStream для всего — work-queue с `AckProgress`, stream логов, KV.
- **Почему пересмотрели:** MassTransit нужен для работы, а транспорта для NATS у него нет (официальные — RabbitMQ, Azure Service Bus, Amazon SQS). Рабочий стек — RabbitMQ.
- **Решение:** RabbitMQ 4.x + MassTransit v8 (с v1.32 версия зафиксирована на последней v8, ADR-42). Quorum-очереди для команд и событий, RabbitMQ Stream для логов job-ов (через `RabbitMQ.Stream.Client`, мимо MassTransit).
- **Что заменили:**

  | NATS | RabbitMQ + MassTransit |
  |---|---|
  | `AckProgress` (аренда) | соединение + heartbeat; `consumer_timeout` очереди — страховка |
  | `NumDelivered` как номер попытки | `attempt` выдаёт saga, повторная доставка определяется по `Redelivered` (ADR-10) |
  | `Nak(delay)` для backoff | `due_at` + Dispatcher (ADR-4) |
  | `Nats-Msg-Id` + дедупликация | outbox/inbox MassTransit на EF Core (ADR-3) |
  | KV воркеров и отмен | события `WorkerHeartbeat` (таблица `workers`) и `CancelJob` (fanout) |
  | stream логов | RabbitMQ Stream (ADR-11) |
- **Цена:** нет продления аренды — «зависший код при живом соединении» ловился только `consumer_timeout` (с v1.33 — сторож просроченных попыток, ADR-43); два клиента RabbitMQ (MassTransit и Stream).

### ADR-2. Убрать gRPC Worker↔Coordinator
- **Проблема:** стрим привязывал воркера к конкретному координатору; отмену или назначение надо было маршрутизировать к «правильному» инстансу; реестр жил в памяти.
- **Решение:** весь обмен идёт через брокер; воркер не знает адресов координаторов. Сделано в M0 (#3).

### ADR-3. Состояние job-а — saga state machine MassTransit
- **Было:** воркер публикует события, Projector применяет их к Postgres, свой inbox `processed_messages`.
- **Решение:** `JobStateMachine` (MassTransit) — единственный владелец состояния; строка saga = job. EF Core-репозиторий с пессимистичной блокировкой; inbox/outbox MassTransit делают «обновить состояние + отправить сообщения» атомарным и отсекают повторные события.
- **Цена:** eventual consistency — UI видит статус с задержкой в доли секунды (outbox доставляет после COMMIT).

### ADR-4. Отложенный старт и backoff — `due_at` + Dispatcher, а не планировщик MassTransit
- **Рассматривали:** `Schedule` в saga через планировщик MassTransit (плагин delayed message exchange в RabbitMQ или Quartz.NET).
- **Решение:** колонка `due_at` на строке saga; Dispatcher в каждом координаторе поднимает созревшие строки (`FOR UPDATE SKIP LOCKED`) и публикует `JobDue` через bus outbox. Один механизм и для `start_at`, и для backoff ретраев.
- **Почему:** не нужен ещё один компонент или плагин; очередь отложенных job-ов видна SQL-запросом; отмена — просто `due_at = null`.

### ADR-5. Сериализация: JSON (System.Text.Json)
- Сообщения MassTransit — его стандартный JSON-конверт на System.Text.Json, читается глазами в management UI RabbitMQ.
- `LogBatch` для stream — JSON через source-generated `JsonSerializerContext` (без reflection).

### ADR-6. Доступ к данным: EF Core + EF migrations (пересмотрено в v1.2)
- **Было:** Dapper + DbUp.
- **Почему пересмотрели:** готовые хранилище saga и outbox/inbox MassTransit есть для EF Core; Dapper-репозиторий saga в MassTransit рассчитан на SQL Server, а outbox для Dapper нет.
- **Решение:** EF Core (Npgsql) для всего; сырой SQL через EF Core там, где нужен `FOR UPDATE SKIP LOCKED` или `ON CONFLICT`. Миграции — EF Core migrations в `TaskFlow.Persistence`, применяет Migrator.
- **Цена:** переписать репозиторий и миграции; учить EF Core и MassTransit одновременно.

### ADR-7. `Idempotency-Key` в MVP; выполнение at-most-once по умолчанию
- **Цель:** одно действие пользователя → максимум один запуск команды, даже если HTTP-запрос повторился (таймаут, двойной клик, обрыв сети).
- **Решение:** клиент присылает `Idempotency-Key`; уникальный частичный индекс + `ON CONFLICT DO NOTHING` + отпечаток тела дают exactly-once *создание* job-а. Выполнение — at-most-once по умолчанию (`max_attempts = 1`); at-least-once включается для job-а явно.
- **Рассматривали:** ключ на прокси/ingress (не работает: прокси не знает, что два запроса — повтор одного); дедупликацию по содержимому «тот же `command` за N секунд» (ломает законный повторный запуск той же команды).
- **Не гарантируем:** exactly-once *выполнения* произвольной bash-команды — при потере связи с воркером «умер» неотличим от «завис», и приходится выбирать между риском дубля (at-least-once) и риском потери (at-most-once). Эффективный exactly-once достижим только если сама команда идемпотентна (может использовать `TASKFLOW_JOB_ID` как ключ во внешней системе).

### ADR-8. Git: trunk-based, а не Git Flow
- **Рассматривали:** Git Flow с долгоживущей `develop` и релизными PR в `master`.
- **Решение:** trunk-based: `master` + короткие ветки задач, squash merge, контуры dev/prod — окружениями и тегами.
- **Почему:** в одиночном проекте без параллельной поддержки нескольких версий Git Flow даёт в основном накладные расходы: двойные merge-и, расхождение `develop` и `master`, обратное вливание хотфиксов. Разделение dev/prod достигается окружениями.
- **Цена:** `master` обязан быть всегда зелёным — это обеспечивают обязательный CI и защита ветки.

### ADR-9. Выкатка: GitOps (Argo CD), а не push из CI
- **Рассматривали:** self-hosted GitHub runner на локальной машине с `kubectl apply`; Flux; ручной `make deploy`.
- **Решение:** Argo CD в k3d (+ Image Updater для dev), prod меняется только через PR в `overlays/prod`.
- **Почему:** кластеру не нужен входящий доступ из GitHub; состояние кластера = состояние git, видно в UI Argo CD, откат = revert. Self-hosted runner исполнял бы код из репозитория на личной машине. Flux — равноценная альтернатива без UI; Argo CD выбран за наглядность.
- **Цена:** ещё один компонент в кластере; для dev — Image Updater.

### ADR-10. Попытка = сообщение; повторно доставленная попытка не выполняется
- **Проблема:** в RabbitMQ нет аренды и надёжного брокерного счётчика попыток (семантика delivery-count quorum-очередей менялась между версиями 4.x).
- **Рассматривали:** перед запуском воркер запрашивает у saga разрешение (`ClaimAttempt` → `Granted(n)` / `Denied`, request/response через брокер).
- **Решение:** saga отправляет `RunJob(attempt = n)`; воркер, получив сообщение с `Redelivered = true`, его не выполняет, а публикует `AttemptLost(n)`; новую попытку — новым сообщением — выдаёт только saga.
- **Почему:** воркер полностью асинхронный и не зависит от доступности координаторов; все решения о попытках — в одном месте; at-most-once по умолчанию.
- **Цена:** консервативность — попытка считается потерянной, даже если прежний воркер умер до старта процесса; на endpoint `run-job` запрещены retry/redelivery MassTransit.

### ADR-11. Логи job-ов — RabbitMQ Stream мимо MassTransit
- **Рассматривали:** логи сообщениями MassTransit + таблица в Postgres (история + fanout для live); гибрид с NATS только для логов.
- **Решение:** один stream `taskflow.job-logs` (хранение 24 ч), воркер пишет пачки через `RabbitMQ.Stream.Client`, SSE-подключение читает с offset по времени старта попытки.
- **Почему:** схема логов почти не меняется по сравнению с NATS (повтор истории для нового подключения); один брокер; RabbitMQ Streams полезны и на работе.
- **Цена:** второй клиент RabbitMQ; фильтрация по `JobId` на стороне читателя.
- **Уточнено в v1.11:** (1) логи — best-effort. Недоступный stream не делает job `failed` и не тормозит команду: чтение stdout/stderr никогда не ждёт stream, переполнение буфера отбрасывает строки с маркером `[dropped N lines]`, сброс перед `JobFinished` ограничен 2 с в пределах запаса shutdown-а (§6.1, §13). Рассматривали ждать stream (backpressure на команду) — тогда сбой подсистемы логов останавливал бы job-ы, а это хуже потери строк. (2) Читатель не тянет весь stream: серверный фильтр RabbitMQ Streams (`FilterValue` = `JobId` у producer-а, фильтр у consumer-а, RabbitMQ ≥ 3.13) отсекает чанки без нужного `JobId`; проверка на клиенте остаётся обязательной — фильтр вероятностный (Bloom), чанк может содержать чужие пачки (§7). Рассматривали stream на job (super stream / отдельные stream-ы) — тысячи stream-ов и их удаление дороже фильтра. Цена: при сбое stream-а часть вывода теряется насовсем — архива нет (backlog).
- **Пересмотрено в v1.14:** история логов хранится в Postgres 7 дней (ADR-30); stream остаётся транспортом и источником live, SSE больше не перечитывает всю историю.

### ADR-12. `RetryOn` — независимые флаги по причине неудачи (v1.3)
- **Проблема:** до v1.3 переход `running → retrying` по `timed_out` был в диаграмме (§3.1), но не было сказано, какой флаг его разрешает.
- **Рассматривали:** `Lost | Failed`, где таймаут считается разновидностью `failed` — меньше значений в enum и API, но нельзя сказать «ретраить exit ≠ 0, но не таймауты».
- **Решение:** `[Flags] enum RetryOn { None = 0, Lost = 1, Failed = 2, TimedOut = 4 }` в `TaskFlow.Contracts.Jobs`; каждая причина неудачи ретраится только по своему флагу. Нулевое значение — `None` (конвенция .NET, CA1008). В API — строки `lost` / `failed` / `timed_out`, как имена статусов.
- **Почему:** таймаут часто детерминирован (`sleep 60` при `timeout 5` упадёт и во второй раз), поэтому ретраить его стоит только по явному выбору; имена флагов совпадают с `JobResult` и статусами — одно понятие пишется одинаково.
- **Цена:** ещё одно значение в enum, API и форме UI; маппинг `TimedOut` ↔ `"timed_out"` для API пишется явно (camelCase-политика дала бы `timedOut`).

### ADR-13. События попытки могут прийти не по порядку (v1.4)
- **Проблема:** `JobStarted(n)` и `JobFinished(n)` публикуются подряд, но обрабатываются saga в любом порядке: `job-state` читают все координаторы, а ретрай на конфликт БД откладывает одно событие. До v1.4 переходов из `queued` по `JobFinished(succeeded/failed/timed_out)` не было — такой `JobFinished` падал бы с `UnhandledEventException` и уходил в `job-state_error`, а job зависал.
- **Рассматривали:** игнорировать `JobFinished` в `queued` (job зависает навсегда — второго `JobFinished` не будет); оставить исключение и полагаться на ретрай (работает, только пока хватает ретраев; ретрай на `job-state` — для конфликтов БД, а не для упорядочивания); гарантировать порядок — single active consumer на `job-state` или партиционирование по `JobId` (первое убивает масштабирование saga, второе работает только внутри процесса).
- **Решение:** `JobFinished(n)` применяется в `queued` так же, как в `running`; `JobStarted(n)` — только в `queued`, в остальных состояниях игнорируется.
- **Почему:** job никогда не зависает из-за порядка доставки; логика терминальных переходов одна для двух состояний.
- **Цена:** статус `running` иногда пропускается (в SSE и истории); `worker_id` попытки берётся из `JobFinished`; `started_at` попытки при опоздавшем `JobStarted` появляется позже результата (с v1.8 опоздавший `JobStarted` дописывает его без смены статуса, ADR-17).

### ADR-14. Процессы попытки — в cgroup v2, песочница — bwrap (v1.5)
- **Проблема:** до v1.5 §6.3 полагался на `Process.Kill(entireProcessTree: true)`. На Linux он ищет потомков по `ppid` в `/proc`, а `bash -c "sleep 999 &"` оставляет фоновый процесс, переподвешенный к init: дерево его не находит, процесс живёт дальше и держит открытыми pipe-ы stdout/stderr (чтение логов не получает EOF). SIGTERM, отправленный только bash-у, тоже не доходит до его детей. Кроме того, job видел файлы и процессы воркера.
- **Рассматривали:**
  - `entireProcessTree` — не находит сирот, обход `/proc` идёт с гонками;
  - process group (`setsid` + `kill(-pgid)`) — находит сирот, но job выходит из группы своим `setsid`; узнать, что «все умерли», нельзя;
  - cgroup v2 с fallback-ом на process group при отсутствии делегирования — два пути кода и два набора тестов, а гарантия становится «обычно»;
  - `--unshare-pid` у bwrap как единственный механизм остановки (смерть init PID-namespace убивает всех) — не даёт ни признака «все умерли», ни будущих лимитов;
  - bwrap сразу в M1 — большая задача, `ProcessRunner` и песочницу сложнее проверять по отдельности;
  - сеть job-а: без сети (`--unshare-net`) ломает большинство полезных job-ов; флаг на job меняет API, контракт, модель и UI.
- **Решение:** cgroup v2 на попытку — только сдерживание, без лимитов (M1): обёртка помещает себя в cgroup до `exec`; остановка — SIGTERM всем процессам cgroup → grace → `cgroup.kill`; конец — `populated 0`. Нет делегированной cgroup — воркер падает на старте. Песочница bwrap (файлы, процессы; сеть общая с подом) — отдельной задачей в M2; для `ProcessRunner` это только префикс `argv`.
- **Почему:** ядро гарантирует, что в cgroup попадают все потомки и выйти из неё без прав на cgroupfs нельзя; `cgroup.kill` атомарен; `populated 0` — честный признак конца попытки. Та же cgroup потом даёт `memory.max`/`cpu.max` без новых механизмов.
- **Цена:** воркер работает только на Linux с cgroup v2 и делегированным поддеревом (ядро ≥ 5.14); локально — через `systemd-run`; контейнеру нужны дополнительные права (запись в cgroupfs; с M2 — user namespaces и немаскированный `/proc`), точная минимальная конфигурация пока не проверена (§16); тесты процессов требуют делегирования и в CI. Это Linux-инфраструктура, а не C#, — задача #33 заметно растёт.
- **Пересмотрено в v1.10:** `--die-with-parent` убран. Эксперимент (bwrap 0.9): процесс, запущенный из .NET-потока с `--die-with-parent`, получает SIGKILL, когда этот **поток** завершается (`PR_SET_PDEATHSIG`), — внешний bwrap умирает, команда остаётся жить, а .NET считает попытку законченной. С `--unshare-pid` эффекта сейчас нет, но это деталь реализации bwrap; пользы от флага тоже нет — уборку гарантирует `cgroup.kill`. Добавлены скрытие `WorkRoot` и проверка bwrap на старте (§6.3).

### ADR-15. Очередь `run-job` объявляет Migrator, saga шлёт с `bind=false` (v1.6)
- **Проблема:** MassTransit при `Send` на `queue:run-job` объявляет очередь сам, без аргументов, и брокер считает её `classic`. Воркер объявляет `run-job` как quorum (§4.1). RabbitMQ отвечает `PRECONDITION_FAILED` и закрывает канал; вместе с ним координатор теряет consumer-а `job-state`, job-ы застревают в `queued`. В MassTransit 8.5 у send-адреса нет параметра для типа или аргументов очереди, а send-topology настраивает только error/dead-letter-очереди.
- **Рассматривали:**
  - только `?bind=false` в адресе saga — одна строка, но пока на брокере ни разу не стартовал воркер, у exchange `run-job` нет биндинга и `RunJob` молча теряется;
  - `Publish` вместо `Send` — тот же риск потери, и команда превращается в событие (§4.2: «отправляет только saga»);
  - тип очереди по умолчанию `quorum` для vhost — ломает временные auto-delete-очереди (`worker-control-*`, `coordinator-ui-*`), которые не могут быть quorum.
- **Решение:** Migrator объявляет exchange `run-job` (fanout) → quorum-очередь `run-job` с `x-consumer-timeout`, так же, как endpoint воркера; saga шлёт на `queue:run-job?bind=false` и объявляет только exchange. Аргументы очереди — в `TaskFlow.Contracts` (`RunJobQueue`), одни для Migrator и воркера.
- **Почему:** `RunJob`, отправленный до первого старта воркера, ждёт в очереди; тип и аргументы очереди задаются в одном месте до старта сервисов — так же, как stream логов.
- **Цена:** топология `run-job` описана в двух местах (Migrator и `RunJobConsumerDefinition`), их расхождение — 406 на старте воркера (нужен интеграционный тест на совместимость); координатор зависит от того, что Migrator уже отработал (в k8s он идёт `PreSync`-хуком, в compose — `depends_on`); существующую classic-очередь `run-job` нужно удалить вручную.

### ADR-16. `startAt` в прошлом приводится к времени создания (v1.7)
- **Проблема:** что делать с `startAt` раньше «сейчас». Отказ кажется естественным, но ломает идемпотентность: клиент шлёт `startAt = now + 5 s`, ответ теряется, через 10 с повторяет **тот же** запрос — валидация тела идёт до `INSERT` (§7) и отвечает `400` на запрос, который уже выполнен, вместо `200`.
- **Рассматривали:**
  - `400` на `startAt < now` — ломает повторы (выше) и срабатывает на расхождении часов клиента и сервера («запустить сейчас» из UI превращается в `400`);
  - `400` с допуском (`startAt < now − 1 мин`) — та же проблема, только реже;
  - проверять время только для нового ключа (сначала искать существующий job) — отступление от порядка проверок §7 и лишний запрос на каждый `POST` с ключом;
  - хранить как есть — `start_at` в прошлом без смысла, Dispatcher и так будит job сразу.
- **Решение:** `start_at = due_at = max(startAt ?? now, now)`; отпечаток считается от запроса как пришёл (§5.3), поэтому повтор совпадает. Инвариант закреплён в БД: CHECK `start_at >= created_at` (§5.1).
- **Цена:** клиент не узнаёт, что его `startAt` проигнорирован (видно только по `startAt = createdAt` в ответе); вставка в обход сервиса с прошлым `start_at` упадёт на CHECK (`23514`).

### ADR-17. Данные попытки — только в `job_attempts`, с M1 (v1.8)
- **Проблема:** приёмке M1 (#35) нужен момент старта попытки («`startAt` через 10 с → старт через 10 ± 1 с»). `JobStarted.StartedAt` приходил в saga, но не сохранялся. Данные попытки (`worker_id`, `exit_code`, `error`) жили в `jobs`, а таблица `job_attempts` с теми же полями была запланирована на M2 — в M2 одни и те же данные лежали бы в двух местах.
- **Рассматривали:**
  - колонка `jobs.started_at` рядом с `worker_id`/`exit_code` — одна миграция, но второе место хранения для M2; при ретрае (`retrying → queued`) в API до нового `JobStarted` виден `startedAt` прошлой попытки при статусе `queued`;
  - суррогатный `attempt_id` в `jobs` как ссылка на текущую попытку — не нужен: естественный ключ `(job_id, attempt)` уже есть, номер попытки ходит во всех сообщениях и служит fencing-токеном (§4.2), а `CurrentAttempt` и есть ссылка;
  - строка попытки на первом из `JobStarted`/`JobFinished` — нет признака «попытка выдана, воркер не отозвался», а `AttemptLost` (M2) пришлось бы обрабатывать отдельно.
- **Решение:** `job_attempts` пишется с M1. Строку создаёт saga на `JobDue` (вместе с `RunJob`); `JobStarted`/`JobFinished`/`AttemptLost` её заполняют. `worker_id`, `exit_code`, `error` из `jobs` удалены; `jobs.finished_at` — время терминального статуса по часам saga, `job_attempts.started_at`/`finished_at` — по часам воркера. Saga загружает попытки через `Include` под той же пессимистичной блокировкой строки `jobs` (§5.1). Опоздавший `JobStarted(n)` дописывает `started_at` без смены статуса (закрывает §16 вопрос 8). API: `attempts` только в `GET /api/jobs/{id}` (§7). В M2 модель не меняется — добавляются только следующие попытки.
- **Почему:** одно место для каждого факта; история попыток готова до ретраев; закрытие вопроса 8 даётся бесплатно; лишней миграции «добавить колонку → перенести → удалить» в M2 не будет.
- **Цена:** часть M2 переехала в M1; каждая загрузка saga тянет попытки (join); `Include` проверяется только интеграционным тестом (in-memory harness MassTransit его не требует); из ответов job-а пропали `workerId`/`exitCode` (ломающее изменение API до первого релиза); в списке job-ов нет воркера и кода выхода.

### ADR-18. Опоздавшие события попытки: результат не переписывается, `started_at` дописывается всегда (v1.9)
- **Проблема:** с ретраями (M2) у попытки появляется второй «закрывающий» сигнал — `AttemptLost(n)`. Если воркер упал между публикацией `JobFinished(n)` и ack, saga получает оба, в любом порядке (ADR-13). До v1.9 не было сказано, что делать с `JobFinished(n)`/`AttemptLost(n)` в `retrying` при `n == CurrentAttempt`. Кроме того, §5.2 велел игнорировать опоздавший `JobStarted(n)` в `retrying`, а в терминальном статусе — дописывать `started_at`: два правила для одной ситуации.
- **Рассматривали:**
  - в `retrying` принимать поздний `JobFinished(n)` поверх `lost` (настоящий результат, ретрай отменяется) — меньше лишних повторов, но результат попытки перестаёт быть окончательным, а в терминальном `lost` так сделать нельзя (терминальный статус не меняется) — правила для `retrying` и `lost` разошлись бы;
  - дописывать в попытку `lost` поля из позднего `JobFinished` (`exit_code`, `finished_at`) без смены результата — история показывает «lost с кодом выхода 0», что путает больше, чем помогает.
- **Решение:** `JobFinished(n)` и `AttemptLost(n)` меняют job только в `queued` и `running`; в `retrying` и терминальных статусах они игнорируются — первый обработанный сигнал определяет результат попытки. `JobStarted(n)` при `n == CurrentAttempt` во всех состояниях, кроме `queued`, только дописывает `started_at ??=`, `worker_id ??=`.
- **Почему:** одно правило на каждое событие; результат попытки записывается один раз; консервативность совпадает с ADR-10.
- **Цена:** попытка, которая на самом деле доработала, может остаться `lost`, а при `retry_on: [lost]` команда выполнится ещё раз (это и есть at-least-once, §6.4).

### ADR-19. Self-fencing: сразу `cgroup.kill`, без `JobFinished` (v1.9)
- **Проблема:** §6.4 требовал, чтобы воркер, потеряв соединение с RabbitMQ, убил процесс, но не говорил, как и что публиковать. Остановка по §6.3 (SIGTERM → 10 с grace → `cgroup.kill`) удлиняет окно, когда попытки `n` и `n+1` идут одновременно. Публикация `JobFinished(failed)` после переподключения соревнуется с `AttemptLost(n)` от повторной доставки: от порядка обработки зависит, по какому флагу `RetryOn` (`failed` или `lost`) saga решает о ретрае.
- **Рассматривали:**
  - останавливать как при таймауте (SIGTERM → grace) — job успевает прибраться, но окно двойного выполнения растёт на grace;
  - публиковать `JobFinished(failed, error = connection_lost)` после переподключения — в истории видна причина, но два сигнала о попытке и гонка между ними;
  - новый результат `JobFinished(lost)` от воркера — то же самое, плюс ещё одно значение в контракте воркера.
- **Решение:** при потере соединения воркер сразу пишет `1` в `cgroup.kill` попытки, ждёт `populated 0`, `JobFinished` не публикует; `Consume` завершается без ack. Попытку закрывает `AttemptLost(n)` от воркера, получившего `RunJob(n)` повторно.
- **Почему:** у потерянной попытки один сигнал и одна причина (`lost`); окно двойного выполнения минимально (остаётся только разница между моментами, когда обрыв замечают брокер и клиент).
- **Цена:** job не может прибраться по SIGTERM; если повторная доставка не случится (очередь удалена), попытка останется без результата до алерта «застрял в `running`» (§9); причина «воркер потерял соединение» видна только в логах воркера, не в `job_attempts`.
- **Уточнено в v1.10 (по замерам M2):** сигнал — закрытие канала доставки `RunJob` не по инициативе приложения (§6.2); обрыв обнаруживается примерно за три интервала heartbeat (~29 с при 10 с), а не за 10–15 с. Если процесс успел завершиться сам, но обрыв замечен до публикации, результат тоже отбрасывается: у потерянной попытки один сигнал — `lost`.

- **Уточнено в v1.18:** сигнал — событие закрытия канала **или** опрос раз в 1 с `CloseReason` канала и соединения (§6.2): событие иногда не доходит до fence (воспроизведено после перезапуска воркера), и попытка жила до конца команды. Рассматривали глобальный обработчик `ConnectionShutdownAsync` — он вызывается тем же механизмом событий, что и не сработавший; ждать корня в клиенте — e2e M2 падает уже сейчас. Цена: таймер на попытку и до +1 с к обнаружению обрыва.
### ADR-20. Дедлайн graceful shutdown — свой токен воркера, а не `ConsumerStopTimeout` (v1.10)
- **Проблема:** при остановке воркера текущая попытка должна получить `ShutdownJobWait` на завершение, затем остановиться и честно отчитаться `JobFinished(failed, worker_shutdown)` с ack (§6.2). Нужно понять, кто отсчитывает `ShutdownJobWait` и как consumer узнаёт, что причина остановки — именно shutdown.
- **Рассматривали:**
  - `MassTransitHostOptions.ConsumerStopTimeout = ShutdownJobWait` — MassTransit сам отменит `ConsumeContext.CancellationToken`. Проверено экспериментом и интеграционным тестом на RabbitMQ: после отмены токена consumer-а MassTransit **не делает ack**, даже если `Consume` завершился нормально и `JobFinished` опубликован; `RunJob` возвращается в очередь, следующий воркер присылает `AttemptLost` — job становится `retrying`/`lost` вместо `failed/worker_shutdown`;
  - выводить причину из «токен отменён» (`Canceled` + `ct.IsCancellationRequested`) — тот же токен отменяется при обрыве соединения (self-fencing, ADR-19) и по жёстким дедлайнам; причина становится догадкой.
- **Решение:** `WorkerShutdownSignal` — свой `CancellationTokenSource` на `TimeProvider`; `ApplicationStopping` запускает `CancelAfter(ShutdownJobWait)`. Этот токен — «вежливая» остановка процесса попытки; `worker_shutdown` ставится, только если процесс остановлен им. `ConsumerStopTimeout` не задаётся, поэтому токен consumer-а не отменяется и ack проходит. `StopTimeout` MassTransit и `HostOptions.ShutdownTimeout` выводятся из опций воркера; на старте проверяется `ShutdownJobWait + KillGrace + CgroupDrainTimeout + запас < HostShutdownTimeout`.
- **Почему:** ack после `JobFinished` гарантирован; причина остановки явная; отсчёт времени тестируется через `FakeTimeProvider`.
- **Цена:** таймаут хоста задаётся только через опции воркера (штатный `shutdownTimeoutSeconds` перекрывается); поведение MassTransit при отмене токена consumer-а закреплено интеграционным тестом, а не документацией — при обновлении MassTransit тест нужно держать.

### ADR-21. Права bwrap в compose: свой seccomp-профиль, `apparmor=unconfined`, `systempaths=unconfined` (v1.10)
- **Проблема:** non-root воркеру в контейнере нужно создавать user/PID/mount namespace и монтировать свежий `/proc` для bwrap (§6.3). По умолчанию это блокируют три механизма Docker по очереди: seccomp (namespace-вызовы и `mount` только при `CAP_SYS_ADMIN`), AppArmor `docker-default` (любой `mount`), маскировка `/proc` (ядро не монтирует procfs поверх частично скрытого).
- **Рассматривали:**
  - `privileged` или `cap_add: SYS_ADMIN` — почти root на хосте;
  - `seccomp=unconfined` — снимает фильтр со всех syscalls, а нужно пять;
  - свой AppArmor-профиль (`docker-default` + `userns`, `mount`, `umount`, `pivot_root`) — уже, чем `unconfined`, но профиль нужно загружать `apparmor_parser` на каждом хосте (root), compose этого не умеет;
  - `--ro-bind /proc /proc` вместо `--proc` — job видел бы процессы воркера, смысл `--unshare-pid` пропадает.
- **Решение:** свой seccomp-профиль (профиль Docker + `clone`, `unshare`, `mount`, `umount2`, `pivot_root` без условия, с v1.54 и `setns` для терминала (§19.2); `deploy/compose/seccomp/`), `apparmor=unconfined`, `systempaths=unconfined`; права подобраны вычитанием — по одному ослаблению на ошибку.
- **Почему:** без `privileged` и capabilities; seccomp ослаблен точечно; работает на хостах без настройки — на Ubuntu с ограничением user namespaces bwrap получает их через штатный профиль хоста `bwrap-userns-restrict`.
- **Цена:** AppArmor снят со всего контейнера воркера, а не только с bwrap (в M1 этот вариант для cgroupfs отвергался); на хостах с ограничением user namespaces и **без** профиля `bwrap-userns-restrict` нужен `sysctl`; job-ам видна часть информации хоста из немаскированного `/proc` и `/sys/firmware` (§6.3); копия seccomp-профиля Docker расходится с Docker при обновлениях — её нужно пересобирать (README рядом с профилем).

### ADR-22. Адрес RabbitMQ Stream: `AddressResolver` только для одного узла (compose, тесты), в кластере — объявленный адрес (v1.11)
- **Проблема:** клиент `RabbitMQ.Stream.Client` берёт с первого подключения метаданные и подключается к адресу, который объявляет брокер (`stream.advertised_host`/`advertised_port`), — к лидеру stream-а для producer-а, к реплике для consumer-а. В compose объявлен `localhost:5552`: сервисы на хосте подключаются, контейнеры (`--profile full`) — нет. В Testcontainers ломается и порт: снаружи он случайный, а объявлен 5552. Один объявленный адрес не годится сразу для хоста и для контейнеров.
- **Рассматривали:**
  - `AddressResolver` всегда — просто и одинаково везде, но в кластере (M13) клиент перестаёт выбирать узел: каждое подключение идёт на один адрес (балансировщик), и клиент переподключается, пока не попадёт на лидера или реплику;
  - `advertised_host = rabbitmq` + `127.0.0.1 rabbitmq` в `/etc/hosts` разработчика — без кода, но ручной шаг на каждой машине, и Testcontainers это не чинит;
  - разные `rabbitmq.conf` для режимов compose — два файла конфигурации брокера, которые расходятся, и всё равно не помогает Testcontainers.
- **Решение:** опция клиента `RabbitMq:StreamAddressResolver` (по умолчанию `false`). При `true` клиент всегда подключается к `RabbitMq:Host`:`RabbitMq:StreamPort` из конфигурации. Включается там, где брокер один и объявленный адрес недостижим: `--profile full` и integration-тесты. На хосте и в k8s выключена: брокер объявляет достижимый адрес (`localhost` в compose, имя пода у Cluster Operator).
- **Почему:** в кластере сохраняется подключение к нужному узлу; dev и тесты работают без ручной настройки; `rabbitmq.conf` один.
- **Цена:** у клиента stream два режима подключения, и тот, что работает в k8s, проверяется только в k3d (M13). Включённый `StreamAddressResolver` перед кластером из нескольких узлов — ошибка конфигурации (лишние переподключения), а не отказ: её ловит только ревью manifest-ов.

### ADR-23. Cancel отменяет ретрай; у попытки остаётся настоящий результат (v1.11)
- **Проблема:** до v1.11 saga после запроса отмены ждала только `JobFinished(canceled)`. Но попытка может закончиться иначе, пока `CancelJob` идёт до воркера: команда сама падает или выходит по таймауту, воркер пропадает (`AttemptLost`). По правилам §5.2 такой job ушёл бы в `retrying`, и следующая попытка запустила бы команду, которую пользователь отменил. Кроме того, `canceled` не был явно включён в правила опоздавших событий ADR-18.
- **Рассматривали:**
  - ретрай как обычно, а отменять ещё раз на `JobDue` — пользователь видит `retrying` после нажатия Cancel, а между попытками есть окно, в котором команда снова стартует;
  - записывать попытке результат `canceled` — история врёт: процесс упал сам, а не был остановлен;
  - `JobFinished(succeeded)` после запроса → тоже `canceled` — команда реально отработала, её побочные эффекты есть; `canceled` скрыл бы это.
- **Решение:** при `CancelRequestedAt != null` ретрай не выдаётся: `JobFinished(failed | timed_out)` и `AttemptLost(n)` → `canceled`, попытка сохраняет свой результат; `JobFinished(succeeded)` → `succeeded`; `JobFinished(canceled)` → `canceled`. `canceled` подчиняется ADR-18 наравне с другими терминальными статусами: поздние `JobFinished`/`AttemptLost`/`JobDue`/`CancelJobRequested` игнорируются, `JobStarted(n)` только дописывает `started_at`/`worker_id`.
- **Почему:** после Cancel команда не запускается снова ни при каких событиях; статус job-а отражает решение пользователя, результат попытки — правду о процессе; одно правило для всех терминальных статусов.
- **Цена:** статус job-а и результат последней попытки могут различаться (`canceled` / `failed`) — UI и клиенты API должны это учитывать (§7); `succeeded` после нажатия Cancel может удивить — `202` на cancel означает «запрос принят», а не «отменено».

### ADR-24. Конец потока логов — маркер `LogBatch.IsLast` + терминальный статус, страховка по таймауту (v1.11)
- **Проблема:** SSE логов должен закрываться сам, когда job закончился (DoD M3), но не терять хвост: воркер сбрасывает последние строки в stream, а `JobFinished` идёт по другому пути (MassTransit → saga → `JobStatusChanged`), и терминальный статус может прийти в координатор раньше последних пачек. При ретраях конец попытки — ещё не конец job-а.
- **Рассматривали:**
  - закрывать по терминальному статусу через фиксированную паузу — либо теряется хвост (пауза мала), либо каждое подключение висит лишние секунды (пауза велика);
  - только маркер — у попытки `lost` и при self-fencing маркера нет, поток не закрылся бы никогда;
  - отдельное событие «логи попытки закончились» через MassTransit — порядок относительно пачек в stream не гарантирован, проблема та же;
  - SSE на одну попытку (`?attempt=n`) — правило закрытия проще, но UI сам переподключается при ретрае и теряет историю прошлых попыток в одном окне;
  - номер попытки при терминальном статусе читать из Postgres — запрос на каждое событие, хотя saga этот номер уже знает.
- **Решение:** воркер пишет пачку с `IsLast = true` после сброса логов и до `JobFinished`, при любом результате. Одно SSE-подключение отдаёт все попытки (offset — §7); закрывается, когда job терминальный и получен маркер его текущей попытки (номер — `JobStatusChanged.Attempt`), сразу при `Attempt = 0`, иначе по страховочному таймауту (§13). Перед закрытием — событие `end`, чтобы `EventSource` не переподключался.
- **Почему:** в обычном случае поток закрывается сразу после последней строки; хвост не теряется — маркер в stream стоит после всех строк попытки; случаи без маркера ограничены таймаутом.
- **Цена:** новое поле в контракте `LogBatch` и в `JobStatusChanged`; у попыток без маркера последние строки, дошедшие позже таймаута, в этом подключении не видны (новое подключение их покажет из истории); клиент обязан обрабатывать `end`.

### ADR-25. Heartbeat воркера: время — по часам координатора, сообщение — с TTL (v1.11)
- **Проблема:** «живой» = `last_seen_at > now − 15 s`. Если `last_seen_at` брать из `At` воркера, расхождение часов воркера и координатора на десяток секунд делает живой воркер мёртвым или наоборот. Если координаторы какое-то время не читали очередь, после старта они обработают пачку старых heartbeat-ов и «оживят» воркеры, которые уже убиты. После rolling update в k8s строки старых подов остаются навсегда.
- **Рассматривали:**
  - `At` воркера + требование NTP — расхождение часов в контейнерах и k3d не под нашим контролем, ошибка проявляется молча;
  - отбрасывать heartbeat, если `now − At > 15 s`, — снова зависит от часов воркера;
  - TTL на очереди (`x-message-ttl`) вместо TTL сообщения — тот же эффект, но аргумент очереди объявляет и сверяет MassTransit, при изменении — `PRECONDITION_FAILED`;
  - удалять строку на штатной остановке воркера — не помогает при `kill -9`, уборка всё равно нужна.
- **Решение:** `last_seen_at` = `TimeProvider` координатора при обработке; `WorkerHeartbeat` публикуется с `TimeToLive` = интервалу heartbeat-а (5 с; с TTL = окну «живой» залежавшийся heartbeat продлевал бы жизнь мёртвого воркера до 30 с); строки старше 1 ч удаляет идемпотентная фоновая уборка в каждом координаторе.
- **Почему:** все сравнения времени — в одних часах (координатора); просроченный heartbeat не доходит до таблицы; таблица не растёт.
- **Цена:** `last_seen_at` позже реального heartbeat-а на время в очереди (обычно миллисекунды, не больше TTL); `running_job_id` может отставать на интервал из-за обработки не по порядку; часы разных координаторов тоже могут расходиться — терпимо, пока это меньше окна в 15 с.

- **Уточнено в v1.17:** upsert строки — «последний обработанный побеждает», без условия на время: сравнение `last_seen_at` двух записей сравнивало бы часы разных координаторов, сравнение `At` замораживало бы строку при шаге часов воркера назад (§5.1). Окно «живой» ≥ 3 интервалов — правило конфигурации (§13), не проверка на старте.
### ADR-26. Медленный подписчик `/api/events/stream` отключается (v1.11)
- **Проблема:** один consumer `JobStatusChanged` на координатор раздаёт события всем SSE-подключениям. Клиент с медленной сетью или заснувшей вкладкой не успевает читать, и нужно решить, что делать с его событиями.
- **Рассматривали:**
  - ждать запись в каждое подключение — один медленный клиент тормозит раздачу всем, а дальше — consumer и очередь координатора;
  - неограниченный буфер на подключение — память координатора растёт без предела;
  - молча выбрасывать события медленному клиенту — его список job-ов устаревает, и он об этом не знает;
  - `Last-Event-ID` и повтор с позиции — нужен журнал событий на сервере (не в MVP).
- **Решение:** ограниченный буфер на подключение, `TryWrite`; переполнение → подключение закрывается. `EventSource` переподключается сам, UI на `open` перезапрашивает список.
- **Почему:** раздача никогда не ждёт клиента; клиент не остаётся с устаревшим состоянием молча — разрыв для него явный, восстановление — обычный запрос списка.
- **Цена:** при всплеске событий медленный клиент переподключается и делает лишний `GET /api/jobs`; клиент API должен перезапрашивать состояние на каждом `open`, а не только на первом.

- **Уточнено в v1.15:** keep-alive — событие `ping` (комментарии SSE в ASP.NET Core 10 не поддерживаются), заголовки ответа отправляются явно в начале потока (`StartAsync` + `FlushAsync`), иначе подключение без событий выглядит зависшим; рассматривали SignalR — двусторонний канал не нужен, `curl -N` из DoD не работает, при нескольких координаторах нужны sticky sessions или backplane; ограничение браузера на HTTP/1.1-подключения снимает HTTP/2 на Ingress (§7).
- **Уточнено в v1.16:** та же цель — «не оставлять клиента молча с устаревшим состоянием» — после разрыва с брокером: временная очередь координатора пересоздаётся, события между разрывом и пересозданием теряются, поэтому координатор закрывает все свои SSE-подключения, когда очередь снова готова (§7). Рассматривали durable-очередь на экземпляр — переживает разрыв, но остаётся у брокера после гибели пода и копит события без читателя; событие «reset» клиенту — требует от клиента отдельной обработки, тогда как переподключение и перезапрос списка он уже умеет.
### ADR-27. `JobStatusChanged(scheduled)` публикует API через bus outbox (v1.11)
- **Проблема:** SSE событий (§7) должен показывать и появление job-а, но строку `scheduled` вставляет API напрямую (§5.3), saga о ней узнаёт только на `JobDue` — возможно, через часы (`startAt` в будущем).
- **Рассматривали:**
  - создавать job событием saga (`JobSubmitted` → saga вставляет строку и публикует) — ломает схему `Idempotency-Key` (§5.3): ответ `201` пришлось бы отдавать до того, как строка существует, а повтор не мог бы вернуть текущее состояние;
  - `Publish` напрямую после COMMIT — падение между COMMIT и публикацией теряет событие, а публикация до COMMIT — сообщает о job-е, которого может не быть;
  - не публиковать, UI сам перезапросит список после своего `POST` — другие вкладки и клиенты нового job-а не увидят.
- **Решение:** API публикует `JobStatusChanged(id, "scheduled", 0)` через bus outbox MassTransit в одной транзакции со вставкой, только на `201`.
- **Почему:** событие есть тогда и только тогда, когда есть строка; схема создания с `Idempotency-Key` не меняется; тот же outbox, что у Dispatcher-а и cancel.
- **Цена:** создание job-а — теперь явная транзакция в execution strategy, а не один autocommit-запрос, и повтор лямбды после потерянного COMMIT нужно распознавать по своему `correlation_id` (§5.3; с v1.36 записано, что стратегия ретраев не делает, и распознавание пока не исполняется); `JobStatusChanged` публикуют два места (API и saga) — правило «статусы меняет только saga» не нарушено (API статус не меняет, а создаёт), но его нужно помнить.

### ADR-28. Отмена на воркере: реестр отмен, запомненные отмены с TTL, приоритет причин остановки (v1.12)
- **Проблема:** `CancelJob` приходит fanout-ом на все воркеры (§4.1) и может опередить `RunJob` (отмена `queued` job-а, пока его `RunJob` ещё в очереди) или совпасть с другой причиной остановки — таймаутом, shutdown-ом, потерей соединения. Нужно: не потерять отмену в гонке с регистрацией job-а, ограничить память под «отменённые на будущее» и однозначно выбрать результат попытки при совпадении причин.
- **Рассматривали:**
  - два потокобезопасных словаря (`ConcurrentDictionary`) без общей блокировки — каждая операция атомарна, а составная «проверить отменённые + зарегистрировать текущий» нет; та же гонка, что у проверки и регистрации под разными блокировками, — на ней тест гонки падает уже на первых итерациях;
  - удалять запомненную отмену, как только пришёл её `RunJob`, — экономит память, но ничего не даёт: после запроса отмены saga новых попыток не выдаёт (ADR-23), повторный `RunJob` того же job-а возможен только как redelivery, а он идёт веткой `AttemptLost`;
  - TTL 10 мин — меньше, чем `RunJob` реально может ждать в очереди при занятых воркерах; отмена истекла бы, и команда стартовала бы;
  - при cancel + shutdown ставить `worker_shutdown` — история попытки показала бы сбой воркера, хотя процесс остановлен по просьбе пользователя; «кто первый» по токенам надёжно не определить.
- **Решение:** реестр отмен воркера — одна блокировка на «текущий job» и «отменённые»; отмена источника — вне блокировки. Запомненные отмены живут TTL 24 ч, ёмкость 100 000, вытесняются самые старые (§13). Отмена текущего job-а — вежливая остановка через grace, как таймаут и shutdown. Приоритет результата попытки: потеря соединения (без `JobFinished`) > собственный выход процесса > `timed_out` > `canceled` > `worker_shutdown` (§6.2).
- **Почему:** отмена не теряется в гонке со стартом (закреплено тестом, который ловит разбитую блокировку); память ограничена при любом потоке отмен со всего кластера; статус job-а при запрошенной отмене всё равно `canceled` (кроме `succeeded`, ADR-23), а результат попытки остаётся правдой о процессе.
- **Пересмотрено в v1.34 (ADR-44):** запомненные отмены убраны — отменённую до старта попытку отсекает ответ saga на `AttemptStarting`. Реестр держит только текущую попытку; приоритет причин остановки не изменился.
- **Цена:** `RunJob`, простоявший в очереди дольше TTL, стартует — до повторного `CancelJob` на `JobStarted` (§16 вопрос 11); `worker-control-*` — exclusive-очередь соединения воркера: отмены, пришедшие, пока соединения нет (обрыв, self-fencing), теряются — их закрывает тот же повторный `CancelJob`; корректность «запомненная отмена не удаляется» опирается на ADR-23 — при его пересмотре реестр нужно пересмотреть тоже.

### ADR-29. Путь логов воркера: решения по замерам (v1.13)
- **Проблема:** первая реализация LogPump (`Channel<LogLine>`, одна пачка в полёте) при быстром выводе доставляла 10–15% строк (1 млн коротких строк) и 4–9% (100 тыс. строк по 80 байт), остальное — `[dropped N lines]`. Нужно понять, где теряется пропускная способность, и не оптимизировать вслепую.
- **Замеры:** сквозной прогон «процесс в песочнице → LogPump → RabbitMQ Stream» (Testcontainers) и поэтапный — без сети; трассы CPU — `dotnet-trace` (формат speedscope). Сравнивать только в Release: в Debug картина заметно другая.
- **Рассматривали:**
  - lock-free очереди вместо блокировки — по трассе блокировки не главная цена: у `Channel` своя блокировка внутри, писателей два, и каждый между строками делает `read` из pipe;
  - оставить одну пачку в полёте — пропускная способность попытки упирается в RTT до брокера;
  - пул и для текста строк (байты без перекодирования UTF-8 → UTF-16 → UTF-8) — меняет контракт `LogLine.Text` и сериализацию; по трассе после остальных правок путь строки внутри воркера — меньше 1% CPU.
- **Решение:**
  - несколько пачек в полёте (`MaxBatchesInFlight`, §13), подтверждения собираются при сбросе: в том же замере доставленного стало в 3–7 раз больше;
  - буфер — два списка под одной блокировкой вместо `Channel<LogLine>`: одна блокировка на запись строки и одна на всю пачку у отправителя;
  - время строки — от монотонного таймера (§6.1): чтение настенных часов было основной ценой записи строки;
  - `LogLine` — `readonly record struct`: без объекта на строку, JSON не меняется;
  - JSON пачки — в массив из `ArrayPool`, без копии отдаётся клиенту stream; массив возвращается в пул **только** в callback-е подтверждения producer-а: до подтверждения producer может повторно отправить сообщение после переподключения. Сериализация выделяла ~60 MB на 1 млн строк, после — ~2 MB.
- **Почему:** каждое решение снимает измеренную цену; память пути логов на 1 млн коротких строк — со ~150 до ~70 MB. Итог в Release при всплеске: 48–57% доставленного для 1 млн строк по 1 байту, 35–59% для 100 тыс. строк по 80 байт (разброс большой — всплеск длится 0,1–0,5 с); обычный вывод (тысячи строк) доходит целиком.
- **Цена:** при всплеске быстрее ~1 млн строк/с строки всё равно отбрасываются: дальше упирается в клиент stream (~23% CPU) и JSON (~17%) — строка в 1 байт становится ~60 байтами JSON с `ts` на каждую строку. Следующие шаги меняют контракт (одно время на пачку + смещения, пачки по байтам, больший буфер) и требуют новой версии спеки. Владение буфером пула — неочевидное место: при отменённом ожидании подтверждения массив отдаётся GC, а не в пул.

### ADR-30. Архив логов job-ов в Postgres: история страницами, SSE — хвост и live (v1.14)
- **Проблема:** до v1.14 каждое SSE-подключение перечитывало из stream-а всю историю логов job-а (до 10 MiB на попытку, до 10 попыток). У «болтливого» job-а открытие или перезагрузка окна логов грузит сотни тысяч строк разом, а окно, открытое надолго, копит их в браузере. История живёт только 24 ч (срок stream-а), а stream читается только вперёд — «предыдущие 200 строк» из него не взять.
- **Рассматривали:**
  - страницы истории сканированием stream-а вперёд с фильтром по `JobId` — без новой инфраструктуры, но каждая страница читает всю историю job-а до этого места, и история по-прежнему 24 ч;
  - индекс «(job, attempt, seq) → offset stream-а» в Postgres без самих строк — страница быстрая, но строки всё равно читаются из stream-а и живут 24 ч;
  - архив в объектном хранилище (MinIO/S3) — дешёвое долгое хранение, но новая инфраструктура и свой формат страниц; остаётся в backlog для сроков дольше 7 дней;
  - воркер пишет логи прямо в Postgres — нарушает «воркер не ходит в БД» (§2.1) и делает выполнение job-а зависимым от БД.
- **Решение:** архиватор координатора — single active consumer stream-а — переносит пачки в `job_log_batches` (строка на пачку, `jsonb`, `stream_offset`), идемпотентно, с offset на брокере после COMMIT (§7). Хранение 7 дней с уборкой (§13). История — `GET /api/jobs/{id}/logs` страницами по ключу `(attempt, seq)`. SSE отдаёт только то, чего нет в архиве: с `наибольший stream_offset job-а + 1`, а для job-а без пачек в архиве — по времени, как раньше. Терминальный job с заархивированным маркером закрывает SSE сразу.
- **Почему:** окно логов открывается за одну страницу при любом объёме вывода; стык истории и live точный — по offset stream-а, без временного запаса; архив переживает рестарты (идемпотентная вставка, offset на брокере); воркер и путь выполнения job-а не меняются.
- **Цена:** вторая копия логов в Postgres (до 7 дней; объём ограничен лимитом попытки); ещё один фоновый consumer и уборка; архив отстаёт от stream-а на время вставки (стык это учитывает, клиент сводит повторы по `(attempt, seq)`); single active consumer требует RabbitMQ ≥ 3.11 (у нас 4.x); формат `lines` в `jsonb` повторяет `LogLine` — его изменение затрагивает и архив.

- **Уточнено в v1.15:** «хвост» архива — две выборки по PK с `LIMIT 1` вместо `max(stream_offset)` и списка маркеров по всем пачкам job-а (на job-е из 20 000 пачек: чтение всех строк, ~2 мс → 3 страницы индекса, ~0,15 мс); пачки, отвергнутые Postgres, пропускаются по одной; `lines` сжимается `lz4` (+8–10% к скорости архивации); недоступный stream не закрывает SSE логов (§7).

### ADR-31. Один поток событий на все job-ы (v1.16)
- **Проблема:** таблице job-ов (§8) и странице run-а (§15) нужны изменения статусов многих job-ов сразу, в том числе job-ов, созданных после открытия страницы (в другой вкладке, другим пользователем, через API).
- **Рассматривали:**
  - SSE на каждый job (`/api/jobs/{id}/events`) — о новом job-е клиент не узнает (не знает его id); 50 строк на странице — 50 подключений, по HTTP/1.1 браузер держит не больше 6 на origin;
  - опрос `GET /api/jobs` раз в N секунд — 100 вкладок при N = 2 с дают 50 запросов в секунду к Postgres, почти все без изменений, и задержку до N;
  - один поток с фильтром на сервере (`?status=`, `?runId=`) — меньше лишних событий, но фильтр нужно держать в согласии с фильтром списка; в MVP не нужен.
- **Решение:** `/api/events/stream` отдаёт `job-updated` по каждому `JobStatusChanged` всех job-ов; одно подключение на вкладку; клиент сам решает, касается ли событие того, что он показывает. Событие значит «что-то изменилось», источник правды — список (§7, §3.2).
- **Почему:** новые job-ы видны без опроса; одно подключение на вкладку; Postgres не нагружается — события идут из шины. Событие ~100 байт: при тысяче изменений в минуту это ~100 КБ в минуту на вкладку. Рассылка в hub-е — ~22 нс на подключение (1000 подключений — ~22 мкс на событие, замер M3).
- **Цена:** клиент получает события и про невидимые ему job-ы; при очень высоком темпе изменений медленные клиенты чаще отключаются по переполнению (ADR-26). С появлением пользователей и тенантов события придётся фильтровать на сервере по владельцу. Пересмотреть (фильтр в запросе), если темп изменений вырастет на порядки.

### ADR-32. Стейт UI — NgRx SignalStore и общий кеш job-ов (v1.19)
- **Проблема:** UI держит данные многих job-ов, которые меняются по событиям SSE. Список, карточка, а с DAG-ом и граф run-а до 500 узлов (§15) показывают одни и те же job-ы. Нужна предсказуемая структура стейта без лишних перерисовок.
- **Рассматривали:**
  - классический NgRx Store (actions, reducers, effects, selectors, DevTools) — много шаблонного кода на каждое действие, модель построена на RxJS, а UI — на signals; для четырёх страниц избыточен;
  - сервисы на signals без библиотеки — меньше зависимостей, но нормализацию сущностей, статус запросов и связку с RxJS пришлось бы писать и поддерживать самим;
  - store на страницу со своими копиями job-ов — одно событие обновляет несколько копий, список и карточка расходятся, граф run-а добавит ещё одну копию.
- **Решение:** NgRx SignalStore. Один нормализованный кеш job-ов на приложение (`withEntities`); его обновляют ответы API и одно подключение к потоку событий (ADR-31). Store-ы страниц хранят только представление: `id`, курсоры, фильтры. Общие части — свои features (`withRequestStatus`).
- **Почему:** signals в zoneless-приложении дают точечные обновления: событие меняет одну сущность, и перерисовываются только её читатели (§8.4). DAG добавит `entities/run`, не перестраивая существующее.
- **Цена:** зависимость от `@ngrx/signals`. Кеш живёт всё время работы вкладки, и job-ы, на которые никто не смотрит, нужно из него вычищать. Правило «не откатываться назад» живёт в одном месте и должно совпадать с правилами saga (ADR-13, ADR-18).

### ADR-33. Контракт API для UI — `openapi.json` в репозитории (v1.19)
- **Проблема:** TS-клиент генерируется из OpenAPI (§8.1). Откуда брать документ, чтобы клиент не разошёлся с кодом?
- **Рассматривали:**
  - скачивать `/openapi/v1.json` с запущенного координатора — для сборки UI нужен работающий сервис, расхождение легко пропустить, изменение API не видно в PR;
  - коммитить ещё и сгенерированный TS-клиент — шум в диффах и ещё одно место, где можно разойтись.
- **Решение:** документ создаётся при `dotnet build` координатора (`Microsoft.Extensions.ApiDescription.Server`) и коммитится; CI падает, если файл устарел. TS-клиент генерируется из файла перед сборкой UI и не коммитится, поэтому несовместимое изменение API ломает сборку UI в CI.
- **Почему:** изменение контракта видно в диффе PR; UI собирается без запущенного бэкенда; источник один.
- **Цена:** генератор (`GetDocument.Insider`) выполняет `Program` координатора и **стартует хост**: срабатывают `ValidateOnStart` и hosted-сервисы. Поэтому в режиме генерации (`BuildTimeOpenApi.IsGenerating`) координатор подставляет заглушки для обязательных настроек RabbitMQ и Postgres (хост в зоне `.invalid`) и убирает свои фоновые сервисы — шину, Dispatcher, архиватор. Регистрации остальных сервисов не трогаются: по ним Minimal API решает, что параметр берётся из DI, а не из тела запроса, и без них документ разошёлся бы с runtime (это проверяет интеграционный тест: документ сборки = документ работающего сервиса). Документ должен быть детерминированным, иначе проверка в CI будет мигать: пути и схемы сортируются, Release и Debug дают один файл. Ошибка в описании документа (например, enum для свойства, которого больше нет) ломает сборку, а не молча теряет описание.

### ADR-34. i18n UI — `@angular/localize` (v1.19)
- **Проблема:** UI будет на двух языках (ru, en). Подход влияет на шаблоны уже с M4.
- **Рассматривали:**
  - Transloco (runtime) — язык меняется без перезагрузки, один билд, переводы грузятся лениво по фичам; но перевод вычисляется в runtime в каждом шаблоне и добавляется зависимость;
  - ngx-translate — то же, и развивается менее активно.
- **Решение:** встроенный `@angular/localize`. Строки помечаются `i18n`/`$localize`, перевод подставляется при сборке, на каждый язык своя сборка. Язык меняется переходом на `/ru/` или `/en/`.
- **Почему:** в runtime на перевод нет ни затрат, ни перерисовок — это совпадает с приоритетом §8.4. Инструмент — часть Angular: извлечение строк (`ng extract-i18n`), ICU.
- **Цена:** сборка на каждый язык (время CI растёт с числом языков); язык меняется перезагрузкой страницы; раздача в проде должна маршрутизировать локали (§8.7, §16); `ng serve` показывает одну локаль за раз.
- **Уточнено в v1.21:** английская версия сделана в M4; в compose локали маршрутизирует шлюз Caddy (§10.1), выбор языка — в cookie, чтобы раздача знала его до загрузки приложения (§8.5).

### ADR-35. Трейсы через Dispatcher: контекст в `jobs.trace_parent`, попытка — свой трейс с link-ом (v1.22)
- **Проблема:** §9 до v1.22 обещал один трейс `POST → Dispatcher → saga → worker → saga`. Но `POST` только вставляет строку `jobs`, а Dispatcher поднимает её позже из `BackgroundService`, где `Activity.Current == null`. Строка в БД заголовков не несёт, поэтому `JobDue` начинал новый трейс без связи с `POST`. К тому же каждый пустой тик (несколько запросов в секунду с каждого координатора) давал корневые Npgsql-спаны.
- **Рассматривали:**
  - только атрибут `taskflow.job.id` без хранения контекста — трейсы находятся поиском, но UI не связывает их между собой;
  - контекст в `jobs.trace_parent`, спан Dispatcher-а **дочерний** к `POST` — один трейс на весь job, как в старом DoD; но его длина не ограничена (`startAt` через сутки, до 10 попыток с backoff до часа), трейс с часовыми дырами ломает tail sampling (решение принимается через секунды) и поиск по длительности;
  - писать контекст заново на каждом ретрае (saga сохраняет контекст `JobFinished`), чтобы получилась цепочка попыток — лишнее поле, которое меняет saga, ради связи, которую и так даёт `taskflow.job.id`.
- **Решение:** API пишет `traceparent` запроса в `jobs.trace_parent` и больше её не трогает. Dispatcher на каждый job открывает спан `dispatch job` — корень нового трейса с links на `trace_parent` и на спан тика, и публикует `JobDue` внутри него. Спаны job-а несут `taskflow.job.id`. Команды Npgsql без родительского `Activity` не трейсятся (§5.4, §9).
- **Почему:** трейс соответствует единице работы — созданию или одной попытке (ADR-10: попытка = сообщение), его длина ограничена timeout + grace. Links для отложенных задач — обычная практика (например, в OTel-инструментации Sidekiq это режим по умолчанию). Saga не меняется: links «звездой» на `POST` не требуют хранить что-то на ретраях.
- **Цена:** нет одного трейса на весь job: путь от `POST` до результата — это переход по link-у или поиск по `taskflow.job.id`. Новая колонка (миграция). Корень трейса внутри открытого спана тика нужно создавать явно: `StartActivity` с `parentContext: default` берёт родителем `Activity.Current`. Фоновые запросы без родителя в трейсах не видны; если такой запрос нужно разобрать, он должен открыть свой спан.
- **Дополнено в v1.23:** heartbeat-ы воркеров (каждый воркер раз в 5 с: send → consume → upsert) давали больше трейсов, чем job-ы. Рассматривали: подавить инструментирование на воркере (`SuppressInstrumentationScope`) — `traceparent` не уходит, и consume на координаторе становится новым корнем, мусор переезжает; фильтр в коллекторе по имени спана — upsert остаётся сиротой без родителя, а убирать трейс целиком умеет только tail sampling. Решение — sampler корня в `ServiceDefaults` (§9): решение «не записывать» принимается один раз у корня и по `traceparent` доходит до всех участников.

### ADR-36. Единый OTel Collector перед бэкендом, бэкенд пока `otel-lgtm` (v1.22)
- **Проблема:** до v1.22 сервисы слали OTLP прямо во встроенный коллектор `otel-lgtm`, а метрики RabbitMQ собирал отдельный `rabbitmq-scraper`. Адрес бэкенда был прописан в каждом сервисе, встроенный коллектор не настроить (CORS для браузера, фильтры, sampling, второй exporter), образы шли с `:latest`.
- **Рассматривали:**
  - оставить как есть — смена бэкенда или эксперимент с Jaeger трогают конфигурацию всех сервисов, трейсы из браузера требуют CORS на чужом коллекторе;
  - коллектор Grafana Alloy — есть Faro-receiver и рецепты для k8s, но свой язык конфигурации и привязка к Grafana;
  - свой дистрибутив через OpenTelemetry Collector Builder (`ocb`) — маленький образ, но ещё одна сборка в CI;
  - сменить бэкенд сразу: Jaeger (лучше UI одного трейса, но нет exemplars и нужна отдельная БД в k3d), раздельные Prometheus / Loki / Tempo / Grafana («как в проде», но больше YAML уже в compose), один store на ClickHouse (SigNoz и т. п. — менее переносимые знания, тяжёлая БД).
- **Решение:** один `otel-collector` (`otelcol-contrib`, версия зафиксирована) принимает OTLP от сервисов и браузера (через шлюз, `/otlp`), скрейпит RabbitMQ и отправляет всё в `otel-lgtm` (§9). `rabbitmq-scraper` удаляется. Бэкенд не меняется; выбор бэкенда в k3d и места алертов — §16, вопрос 16.
- **Почему:** сервисы зависят только от OTLP и адреса коллектора, поэтому бэкенд меняется одним YAML, а Jaeger проверяется добавлением exporter-а. `otelcol-contrib` — стандартный дистрибутив, знания о нём не привязаны к бэкенду; он уже используется в проекте.
- **Цена:** ещё один процесс на пути телеметрии: упавший коллектор — это пропавшая телеметрия (SDK сервисов держат её в ограниченном буфере, что не влезло — теряется). Двойной коллектор (наш + встроенный в `otel-lgtm`) — пока бэкенд `otel-lgtm`. Образ contrib большой. Публичная ручка `/otlp` требует лимитов в проде.

### ADR-37. Метрики saga пишутся до `COMMIT`; редкий двойной счёт допустим (v1.24)
- **Проблема:** `taskflow.jobs.finished` и `taskflow.job.schedule_lag` пишет saga в `Then`/`WhenEnter`, то есть до `COMMIT` транзакции saga и outbox. У endpoint-а `job-state` включён `UseMessageRetry` на транзиентные ошибки Postgres. Если `COMMIT` упадёт и сообщение повторится внутри той же доставки, переход выполнится второй раз, и значение будет записано дважды. Повторную *доставку* отсекает inbox, повтор внутри доставки — нет.
- **Рассматривали:**
  - писать метрику после `COMMIT` по `JobStatusChanged` из outbox: его получает consumer SSE на каждом координаторе (fanout), и счёт умножился бы на N. Нужен отдельный endpoint с конкурирующими consumer-ами и inbox — ещё одна очередь ради метрики;
  - observer MassTransit (`IStateObserver`, `IConsumeObserver`): state observer срабатывает тоже до `COMMIT`; у consume observer после обработки нет перехода, который надо записать;
  - scoped-буфер «отложенных метрик», который сбрасывается после успешной обработки: зависит от порядка фильтров (retry → outbox → saga) и от того, создаёт ли retry новый scope. Хрупко.
- **Решение:** писать в saga как есть. Двойной счёт возможен только при транзиентной ошибке БД на `COMMIT`, то есть редко, и он ограничен числом повторов (`Intervals(100, 500, 1000, 2000)`).
- **Почему:** метрики — это тренды и алерты, а не учёт. Редкая погрешность в `finished` не меняет ни rate, ни p95 `schedule_lag`. Точное число завершённых job-ов даёт таблица `jobs`.
- **Цена:** при сбоях БД `finished` может быть чуть больше `dispatched`-ов, ставших финальными. Если понадобится точный счёт, решение — отдельный endpoint по `JobStatusChanged` (первый вариант).

### ADR-38. Алерты — правила Prometheus в репозитории с тестами `promtool` (v1.26)
- **Проблема:** алерты §9 должны где-то жить и проверяться. В `otel-lgtm` 0.41 Prometheus запускается с фиксированным конфигом без `rule_files` и без `alerting`, Alertmanager-а в образе нет. Grafana поддерживает provisioning своих алертов из YAML.
- **Рассматривали:**
  - **Grafana-managed алерты** (provisioning в `conf/provisioning/alerting`): работают в `otel-lgtm` как есть, есть контакт-точки для уведомлений. Но формат громоздкий: запрос, reduce и threshold отдельными узлами, `datasourceUid` и `uid` — порядка 40 строк на правило, обычно экспортируется из UI. Проверить «правило → алерт» без запущенной Grafana нельзя. Правила привязаны к Grafana;
  - **отдельные Prometheus + Alertmanager** в compose: «как в проде», с маршрутами уведомлений. Но это ещё два контейнера, экспорт коллектора перенаправляется, и по сути решается вопрос 16 (бэкенд k3d) раньше времени.
- **Решение:** правила алертов Prometheus лежат в `deploy/prometheus/rules/taskflow.rules.yaml`, тесты к ним — в `taskflow.rules.test.yaml`. CI запускает `promtool check rules` и `promtool test rules`. Правил пять: четыре из §9 и `absent` для ряда `taskflow.workers.alive`. Вычисляет правила Prometheus из `otel-lgtm`: в compose поверх файла образа монтируется свой `prometheus.yaml` (копия конфига образа плюс `rule_files`). Alertmanager-а в MVP нет (§9).
- **Почему:** правила — код, ревьюятся в PR и проверяются тестами. «Алерт срабатывает на сбое и не срабатывает раньше `for`» становится автоматической проверкой, а не ручной. Формат — PromQL, около 8 строк на правило. Тот же YAML без изменений переезжает в k3d: файл правил в `otel-lgtm` или `PrometheusRule` в kube-prometheus-stack. Вопрос 16 не надо решать сейчас.
- **Цена:** копию конфига Prometheus из образа надо сверять при каждом обновлении `otel-lgtm`. Уведомлений нет до M13 — алерты видны только в UI Prometheus и Grafana. В Grafana эти правила только для чтения: менять их можно только через PR.

---

### ADR-39. Saga обрабатывает сообщения одного job-а по очереди: разбивка по `CorrelationId` (v1.27)

- **Проблема:** на старте координатора в логах были `40001` (`could not serialize access due to concurrent update`). Тест воспроизвёл их: 30 одновременных `JobStarted` одного job-а на одном координаторе — 24 сообщения в `job-state_error`. Так может потеряться `JobFinished`: job останется в `running`, пока кто-то не разберёт `job-state_error` (алерты `MessagesInErrorQueues`, затем `JobsStuckRunning`). Причина — уровень изоляции. Транзакцию saga открывает outbox MassTransit (`UseEntityFrameworkOutbox`) на `RepeatableRead`: так в 8.5.12, проверено по сборке. На этом уровне `SELECT … FOR UPDATE`, дождавшийся строки, которую другая транзакция изменила и закоммитила, падает с `40001`. До 16 сообщений одного job-а на одном координаторе обрабатывались параллельно, и такие столкновения были обычным делом (§5.1).
- **Рассматривали:**
  - **`ReadCommitted`.** Не подходит: saga грузит job вместе с попытками одним `SELECT … JOIN`, после ожидания блокировки попытки берутся из старого снимка, и saga вставила бы дубль попытки (§5.1). `40001` здесь — защита. *Пересмотрено в v1.40 (ADR-48): попытки грузятся отдельным запросом после блокировки, и `ReadCommitted` становится безопасным;*
  - **retry на обёртку EF** (`InvalidOperationException` «likely due to a transient failure» с `NpgsqlException` внутри). Эксперимент показал, что такой обработчик ничего не меняет, поэтому его не добавили; повторы всё равно не лечат то, что внутри координатора конфликтов не должно быть. Почему не менял (выяснено в v1.35, §5.1): обёртку уже ловил `Handle<NpgsqlException>(e => e.IsTransient)` — MassTransit проверяет и самое внутреннее исключение (`GetBaseException()`), а это `PostgresException 40001`;
  - **`ConcurrentMessageLimit = 1` на endpoint-е saga.** Убирает конфликты, но обрабатывает все job-ы координатора по одному;
  - **разбивка по job-у** — выбрано.
- **Решение:**
  - `UsePartitioner(32, ctx => ctx.CorrelationId)` на endpoint-е saga, до outbox-а;
  - ключ — заголовок `CorrelationId` = `JobId`, его ставит send topology для всех сообщений job-а (`JobCorrelation` в `AddMessaging`, §4.2). Поэтому `ServiceDefaults` ссылается на `TaskFlow.Contracts` (§10.3): в `Contracts` MassTransit-а нет, а копия списка в каждом сервисе разошлась бы;
  - тесты: конкурентные события одного job-а на одном и на двух координаторах; все типы сообщений job-а (рефлексией) и путь через bus outbox несут `CorrelationId`.
- **Цена:**
  - разные job-ы, попавшие в один из 32 разделов, ждут друг друга;
  - сообщение без `CorrelationId` попадает в общий раздел `Guid.Empty` — медленно, но корректно;
  - новый тип сообщения job-а надо внести в `JobCorrelation`, тест падает на забытом;
  - между координаторами конфликты остаются: их повторяет `UseMessageRetry`, fault-ов нет (механизм — §5.1, v1.35).

### ADR-40. Трейсы из браузера — OpenTelemetry Web SDK, спан создаёт свой interceptor (v1.28)

- **Проблема:** трейс job-а начинается на сервере, поэтому не видно, сколько запрос занял для пользователя: сеть, шлюз, ретраи interceptor-а. Нужен спан браузера, который продолжается в координаторе через `traceparent`. Ограничения:
  - initial bundle уже на пределе (557 kB при предупреждении 550 kB);
  - заголовок нельзя отдавать чужим origin-ам;
  - трейсинг не должен вызывать перерисовок (§8.4).
- **Рассматривали** (размеры замерены: esbuild, минификация + gzip; все варианты — ленивый чанк вне initial bundle):
  - **OTel Web SDK, спан в своём interceptor-е** — около 18 kB. Глобальные API не патчатся; трейсятся ровно те запросы, которые выберем; спан охватывает запрос вместе с ретраями; имя — шаблон пути из OpenAPI;
  - **OTel Web SDK + автоинструментация** (`instrumentation-fetch`: в Angular 22 HttpClient работает на fetch) — около 23 kB. Патчит глобальный `fetch` и трейсит всё, что через него идёт, кроме отфильтрованного по URL. Каждый ретрай становится отдельным спаном, имена — без шаблона пути;
  - **Grafana Faro** — около 100 kB с трейсингом (42 kB без него). Даёт RUM из коробки: web vitals, ошибки JS, сессии. Нужен receiver `faro` в коллекторе (есть в 0.165, alpha) и маршрут в шлюзе. Внутри — тот же OTel; RUM в #166 не требуется.
- **Решение:**
  - OTel Web SDK, OTLP/HTTP на `/otlp/v1/traces` (шлюз и коллектор уже готовы, §9), чанк загружается после старта приложения;
  - спан и `traceparent` ставит самый внешний interceptor, только для запросов к своему API и не для фоновых (§8.3);
  - выключается пустым `tracesEndpoint` в `config.json` (§8.2), доля сэмплирования — `traceSampleRatio`.
- **Цена:**
  - свой код interceptor-а вместо готовой инструментации;
  - запросы, ушедшие до загрузки чанка (первые секунды после открытия страницы), не трейсятся;
  - RUM нет;
  - OTel JS сейчас между 2.x и 3.x, поэтому версии закреплены на линии 2.x и обновляются вместе.

### ADR-41. Имя, описание и теги job-а; фильтры списка без отдельного поиска (v1.30)

- **Проблема:** job-ы различаются только командой. Список нельзя сузить ни до «ночных бэкапов», ни до job-ов команды, ни по тексту, ни по времени. Нужны имя, описание, несколько тегов и фильтры по ним. При этом список остаётся keyset-пагинацией по `id` без `COUNT(*)` (§7), а строку `jobs` saga загружает на каждое событие (§5.1).
- **Рассматривали:**
  - **теги:**
    - `text[]` в `jobs` с GIN-индексом — выбрано;
    - таблица `job_tags (job_id, tag)` — нормальная форма, но фильтр «все теги» превращается в `GROUP BY … HAVING count = n` или n join-ов;
    - метки `ключ=значение` (`jsonb`, как labels в k8s) — гибче, но форма и фильтр сложнее, а нужны простые теги;
  - **поиск по тексту:**
    - `ILIKE '%q%'` по `name` и `command` с триграммными GIN-индексами (`pg_trgm`) — выбрано;
    - полнотекстовый поиск (`tsvector`) — разбивает текст на слова и приводит их к основе, а в командах пути, флаги и куски слов (`backup.sh`, `--dry`) так не находятся;
    - внешний поиск (OpenSearch и т. п.) — ещё один stateful-сервис ради одного поля;
  - **время создания:**
    - только условие по `created_at` — для старого диапазона Postgres читает PK от новых job-ов и отбрасывает всё, что новее;
    - индекс по `created_at` — порядок списка по `id`, понадобилась бы сортировка;
    - условие по `created_at` плюс границы `id` — выбрано: `id` — UUIDv7 от того же момента, что `created_at` (§5.3), и его первые 48 бит — миллисекунды;
  - **подсказки тегов:**
    - `unnest(tags)` по всей таблице — растёт вместе с историей;
    - отдельная таблица тегов со счётчиками — ещё одна запись на каждый `POST` и уборка;
    - теги последних N job-ов — выбрано.
- **Решение:**
  - `name` (1–100), `description` (до 2 000), `tags text[]` (до 7, `^[a-z0-9][a-z0-9._-]{0,31}$`) в `jobs`. Пишет только API при создании, saga их не меняет. Сервер не нормализует значения, неподходящее — `400` (§7).
  - Индексы (§5.1): GIN по `tags` (`@>` для «все теги»), `gin_trgm_ops` по `name` и по `command` (`ILIKE` по двум полям — `BitmapOr` двух индексов).
  - `createdFrom`/`createdTo` — условие по `created_at` и границы `id`: от минимального UUIDv7 миллисекунды `createdFrom` до минимального UUIDv7 миллисекунды после `createdTo`. Граница `id` только сужает чтение PK, точное условие даёт `created_at`.
  - Подсказки — теги последних 5 000 job-ов (§13).
  - Отпечаток `Idempotency-Key` — версия 2 только для запросов с новыми полями. Без них JSON тот же, что в версии 1, и сохранённые отпечатки старых ключей совпадают (§5.3).
- **Цена:**
  - описание до 2 000 символов загружается saga на каждое событие job-а;
  - каждый `POST` обновляет три GIN-индекса. У GIN есть pending list (`fastupdate`), поэтому вставка дешёвая, но поиск сканирует и pending list, пока его не сольёт autovacuum;
  - поиск короче 3 символов триграммы не ускоряют: это скан;
  - тег, который давно не использовался, пропадает из подсказок, хотя фильтр по нему работает;
  - имя, описание и теги после создания не меняются; редактирование — post-MVP.

### ADR-42. MassTransit остаётся на v8 (v1.32)

- **Проблема:** с v9 MassTransit коммерческий, а поддержка открытой v8 заканчивается 31.12.2026 (§16, вопрос 7). До DAG-а нужно решить, на чём остаёмся: новая saga и новые сообщения увеличат цену любого переезда. MassTransit в проекте затрагивает 56 файлов:
  - saga на EF Core с пессимистичной блокировкой;
  - inbox/outbox и bus outbox;
  - `UsePartitioner` по `CorrelationId` (ADR-39);
  - `UseMessageRetry`;
  - test harness и consume-observer-ы в тестах.
- **Факты** (проверено 2026-12-25 по massient.com, masstransit.massient.com и NuGet):
  - v8 и раньше остаются под исходными открытыми лицензиями. Поддержка v8 заканчивается 31.12.2026. Будут ли после этой даты исправления безопасности, Massient не пишет;
  - последняя v8 — 8.5.13. От 8.5.12 она отличается только обновлением зависимостей (теги `v8.5.12…v8.5.13` в репозитории MassTransit);
  - v9 и новее требуют лицензию. Ключ нужен в рантайме на каждой машине и в каждом контейнере (`MT_LICENSE`, `MT_LICENSE_PATH` или `SetLicense`), проверяется локально. С истёкшей подпиской v9 пишет предупреждение и работает дальше. Что происходит без ключа, в документации не сказано;
  - организации с выручкой меньше $1 млн в год «могут получить» 100 % скидку, без коммерческой поддержки;
  - между v8 и v9 мало ломающих изменений: `TransactionalBus` удалён, переименованы `AddSendEndpointConvention`, в 9.1 нужна миграция таблиц outbox, в 9.3 изменилась сигнатура redelivery. Но 9.3 собирается только под `netstandard2.0` и `net10.0`.
- **Рассматривали:**
  - **v9 с бесплатной лицензией** — исправления и новые версии, но ключ становится секретом в compose, CI и k8s, его надо получить и продлевать, а условия зависят от вендора;
  - **Wolverine** (MIT) — saga на EF Core, outbox, RabbitMQ, но другая модель (обработчики вместо state machine). Пришлось бы переписать `JobStateMachine`, outbox, разбиение по job-у и тесты;
  - **Rebus** (MIT) — у его saga оптимистичная конкурентность, а не пессимистичная блокировка, на которую опирается §5.1;
  - **NServiceBus** — тоже коммерческий;
  - **свой слой на `RabbitMQ.Client`** — пришлось бы писать то, что сейчас даёт фреймворк: inbox/outbox, saga-репозиторий, retry.
- **Решение (владелец, 2026-12-25):** остаёмся на MassTransit 8.5.13, версия зафиксирована в `Directory.Packages.props`. DAG (`RunStateMachine`, M7) тоже пишется на v8.
- **Когда вопрос возвращается:**
  - уязвимость в MassTransit v8 или в зависимости, которую нельзя обновить без новой v8;
  - новая версия .NET, на которой v8 не работает;
  - конфликт версий с `RabbitMQ.Client`, Npgsql или EF Core, который не решается центральной версией пакета (как EF Core 10.0.16 для 8.5.13).
- **Цена:**
  - после 2026 года исправлений от вендора может не быть, и обновления зависимостей ложатся на нас;
  - каждая новая saga и сообщение делают переезд дороже;
  - знания о v9 (dashboard, новые API) проект не даёт.

### ADR-43. Зависшая попытка — сторож по просрочке, а не lease (v1.33)

- **Проблема:** код попытки на воркере может зависнуть при живом соединении (дедлок, ошибка в коде) или потерять свой `JobFinished`. Тогда job стоит в `running` до `consumer_timeout` (25 ч), в DAG-е — весь run. План v1.31 называл это «lease попытки».
- **Замер на стенде (2026-12-25).** Воркер, замороженный целиком (`docker pause`, посреди `sleep 600`, `retryOn: ["lost"]`):
  - через 28 с попытка `lost`, ретрай уже на другом воркере. Брокер закрыл соединение по AMQP heartbeat (10 с), `RunJob` вернулся в очередь, сработал путь `Redelivered → AttemptLost` (M2);
  - после разморозки старый воркер увидел закрытый канал, убил процесс без SIGTERM и не опубликовал `JobFinished` (ADR-19);
  - значит, «зависший процесс» уже покрыт. Без защиты остаётся зависший код попытки при живых heartbeat-ах.
- **Рассматривали:**
  - **сторож по просрочке** — выбрано. Попытка, у которой нет результата через `timeout + grace`, — `lost`. Ту же границу уже считает алерт `JobsStuckRunning`. Новых сообщений от воркера нет, в saga попадает только одно событие на зависшую попытку;
  - **lease через `WorkerHeartbeat`.** Код попытки отмечает «жива», отметки едут в heartbeat-е воркера (раз в 5 с), координатор пишет их в таблицу lease, проверка ищет отметки старше окна (~30 с). Обнаруживает быстрее и ловит зависание до `JobStarted`, но кода больше: таблица, upsert на каждый heartbeat, сторож на воркере. Отложено — по признакам из §16, вопрос 2;
  - **heartbeat попытки через saga** — транзакция saga с блокировкой строки на каждую работающую попытку каждые несколько секунд;
  - **`CancelJob` вместо `StopAttempt`** — он адресован job-у и убил бы и ретрай `n + 1` на другом воркере. К тому же это отмена с SIGTERM и результатом `canceled`, а не «убить без отчёта».
- **Решение:**
  - сторож в каждом координаторе публикует `AttemptOverdue`, решение принимает saga по своим часам (§5.6);
  - saga переводит попытку в `lost` (ретрай по `RetryOn.Lost`) и публикует `StopAttempt(jobId, attempt)`;
  - воркер убивает cgroup попытки из consumer-а `worker-control`, а не из кода попытки, и не даёт ей опубликовать `JobFinished`.
- **Цена:**
  - зависание ловится не раньше `timeout + grace` (для job-а с таймаутом 24 ч — через сутки);
  - зависание до `JobStarted` не ловится;
  - слот зависшего воркера занят до `consumer_timeout` или перезапуска;
  - `started_at` — часы воркера, `now` — часы координатора, поэтому расхождение часов сдвигает границу; `grace` даёт запас.


### ADR-44. Отмена до старта — запрос к saga перед стартом попытки (v1.34)
- **Проблема:** воркер узнаёт об отмене только из fanout-а `CancelJob`. Отмена `queued` job-а, пока живых воркеров нет, уходит в никуда, а запомненная воркером отмена живёт TTL 24 ч (ADR-28). В обоих случаях воркер **запускает** отменённую команду, её останавливает только повторный `CancelJob` на `JobStarted`, и побочные эффекты начала команды успевают случиться (§16 вопросы 10, 11).
- **Рассматривали:**
  - **отмены в RabbitMQ Stream**: exchange `CancelJob` привязан ещё и к stream-у с хранением N дней, воркер при старте дочитывает его до конца и только потом берёт `RunJob`. Нет запроса на каждую попытку, воркер не зависит от координатора. Но у воркера второе подключение к stream-у и чтение хвоста при старте, а состояние отмен — копия на каждом воркере. Вопрос 11 не уходит, а сдвигается: TTL становится сроком хранения stream-а;
  - **флаг в `RunJob`**: отмена приходит после отправки `RunJob`, флаг её не увидит;
  - **fail-closed при молчании saga** (попытка `lost`, ретрай по `RetryOn`): отменённую команду не запустит никогда, но пока координаторы перегружены, сгорают все попытки.
- **Решение:** перед `JobStarted` воркер отправляет запрос `AttemptStarting(jobId, attempt, workerId)` в `job-state` и ждёт `AttemptStartDecision` не дольше `JobCancellation:StartCheckTimeout` (30 с, §13). Saga отвечает по своему состоянию (§5.2): `Start` — `queued`, текущая попытка, отмены нет, старт ещё никому не разрешён (или разрешён этому же воркеру; `worker_id` попытки записывается при разрешении); `Canceled` — `queued` с запросом отмены; `Stale` — всё остальное. Ответ уходит через outbox saga сразу после COMMIT. Нет ответа — воркер запускает команду (fail-open), повторный `CancelJob` на `JobStarted` остаётся страховкой. Запомненные отмены на воркере (TTL и ёмкость, ADR-28) убраны: попытка регистрируется в реестре до запроса, поэтому `CancelJob`, пришедший во время ожидания, её тоже останавливает.
- **Почему:** о том, отменён ли job, знает только saga — отдельной копии с TTL на воркерах нет, и ответ верен для `RunJob` любого возраста. Кода мало: обработчик в saga и запрос в `RunJobConsumer`. Заодно saga разрешает старт попытки только одному воркеру — дубль `RunJob(n)` (outbox доставляет at-least-once) больше не запускает команду второй раз.
- **Цена:**
  - на каждую попытку — ещё один круг через брокер и транзакция saga с блокировкой строки job-а (миллисекунды; по замеру в PR реализации);
  - старт зависит от координаторов: пока они не отвечают, воркер ждёт до 30 с, а потом запускает без проверки — гарантия «отменённое не стартует» действует, пока координаторы отвечают;
  - `worker_id` попытки появляется до `JobStarted` (при разрешении старта), `started_at` — как раньше, по `JobStarted`.


### ADR-45. Задачи run-а разблокирует `JobStateMachine` по командам `RunStateMachine` (v1.37)

- **Проблема:** когда задача run-а завершилась, нужно решить про её детей: запустить (`blocked → scheduled`) или отметить `upstream_failed`. Решение зависит от статусов всех родителей, а родители завершаются параллельно на разных координаторах. Набросок §15.4 (до v1.37) предлагал `RunStateMachine` менять строки детей прямо в своей транзакции.
- **Рассматривали:**
  - **`RunStateMachine` пишет строки детей** (как в наброске): одна транзакция, весь каскад сразу, меньше сообщений. Но нарушается правило «статусы job-а меняет только `JobStateMachine`» (§15.9), а saga run-а берёт блокировки чужих строк. С отменой задачи в `blocked` (её saga держит ту же строку) порядок блокировок «run → job» и «job → …» даёт дедлоки, и статус задачи меняли бы два места;
  - **ребёнок сам проверяет родителей:** `JobStateMachine` ребёнка на каждое завершение родителя читает строки родителей. Два родителя на двух координаторах читают снимки друг без друга — ребёнок может не запуститься вовсе или запуститься дважды, нужна общая точка сериализации, и это та же строка run-а;
  - **команды** — выбрано.
- **Решение:** `JobStateMachine` при терминальном статусе задачи публикует `JobCompleted(runId, jobId, status)`. `RunStateMachine` под блокировкой строки run-а записывает статус в свою копию `run_tasks` и для готовых детей шлёт через outbox `UnblockJob` или `SkipJob`; переход делает `JobStateMachine` ребёнка, только из `blocked`. Каскад `upstream_failed` идёт по шагу: `SkipJob` → терминальный статус → `JobCompleted`. `JobCompleted` коррелируется по `RunId` (§15.4).
- **Почему:** точка сериализации одна — строка run-а, поэтому ребёнок разблокируется ровно один раз (`released` в `run_tasks`); каждая saga блокирует только свою строку; правило §15.9 остаётся правдой, а отмена задачи в `blocked` — обычный переход её saga.
- **Цена:**
  - круг через брокер на каждое разблокирование и каждый шаг каскада (миллисекунды; цепочка из 500 задач — секунды);
  - `run_tasks` дублирует статусы задач: копию обновляет только `JobCompleted`, поэтому она отстаёт от `jobs` на время доставки;
  - строка run-а — узкое место run-а: все `JobCompleted` одного run-а обрабатываются по очереди. При 500 задачах это сотни транзакций за run — терпимо; для очень широких run-ов позже — шардирование `run_tasks` по ветке.

### ADR-46. Граф run-а в UI — elkjs в Web Worker, позиции не храним (v1.37)

- **Проблема:** страница run-а показывает граф до 500 узлов слоями, обновляется live и не должна подвисать (§8.4); начальный бандл не должен расти.
- **Рассматривали:**
  - **dagre** (`@dagrejs/dagre`): лёгкая (около 100 кБ), синхронная. Раскладка широких графов заметно хуже (больше пересечений рёбер), проект развивается медленно;
  - **хранить позиции на сервере**: нужно только с редактором, где пользователь двигает узлы, — это M9 вместе с шаблонами (до v1.41 — M8).
- **Решение:** elkjs (`layered`) в Web Worker; отрисовка — свой SVG. В чанке страницы run-а — только `elk-api` (около 18 кБ); worker — готовый `elkjs/lib/elk-worker.min.js`, сборка копирует его как asset (`elk/`), имя без хеша, шлюз отдаёт его с `no-cache` (перепроверка по ETag). Worker, собранный Angular из `elk.bundled.js`, весит 1,5 МБ одним скриптом и не проходит бюджет `anyScript` (§8.4) (v1.38.1). Раскладка считается при открытии: структура run-а неизменна, статусы меняют только классы узлов.
- **Почему:** лучшая раскладка слоями из доступных в JS; тяжёлая библиотека (около 1,4 МБ) не трогает начальный бандл и главный поток.
- **Цена:** большой чанк при первом открытии run-а (кешируется браузером); раскладка 500 узлов — сотни миллисекунд в worker-е, страница в это время показывает загрузку.
### ADR-47. Ручной повтор — новая попытка того же job-а, а не новый job (v1.39)

- **Проблема:** упавший job (или задачу run-а) хочется запустить ещё раз кнопкой. До v1.39 терминальный статус окончательный, а «Клонировать» создаёт новый job и не встраивается в граф run-а.
- **Рассматривали:**
  - **новый job со ссылкой `retryOf`:** не трогает инвариант «терминальный — навсегда», но история расползается по карточкам, а задача run-а не может стать новым job-ом — у run-а неизменная структура;
  - **повтор без сброса потомков:** у упавшей задачи дети уже `upstream_failed`, run — `failed`; без сброса повтор ничего не даёт.
- **Решение:**
  - `failed` / `timed_out` / `lost` → `retrying` командой `RetryJob(n)` (`n` — попытка, которую видел пользователь), дальше обычный путь `JobDue` → попытка `n+1`. Повтор даёт ровно одну попытку: `attempt_limit = n + 1`;
  - задачу run-а повторяет `RunStateMachine` (`RetryRunTask`): она сбрасывает потомков (`upstream_failed` или, по выбору пользователя, все завершённые) командой `ResetJob` и возвращает run в `running` (§15.6). Статусы по-прежнему меняет только `JobStateMachine` (ADR-45);
  - `jobs.reopens` растёт при каждом выходе из терминального статуса и идёт в `JobStatusChanged` и SSE: UI сравнивает прогресс по `(reopens, attempt, статус)`.
- **Почему:**
  - одна карточка — все попытки и логи вместе (вкладки попыток уже есть);
  - опоздавшие события закрытой попытки уже отсекаются правилами `retrying` (§3.1, ADR-18), новых правил fencing-а не нужно;
  - `attempt_limit` отделяет политику ретраев (`maxAttempts`, её видно в карточке) от эффективного предела: у повторённого job-а он `n + 1`, у сброшенного потомка — текущая попытка + `maxAttempts` (пропущенная задача, которая ни разу не запускалась, получает свою обычную политику).
- **Цена:**
  - терминальный статус больше не окончательный: `taskflow.jobs.finished` и `taskflow.runs.finished` могут посчитать один job или run несколько раз, `finished_at` переписывается;
  - новые поля в контракте (`reopens`, `attemptLimit`) и правило сравнения прогресса в UI;
  - `downstream = all` перезапускает уже успешные задачи — это выбор пользователя, а не умолчание.

### ADR-48. Транзакции saga на `ReadCommitted`, связанные строки — отдельными запросами (v1.40)

- **Проблема:** на приёмке M7 (#226, два координатора, три воркера) run из 500 задач завис в `running`: все задачи `succeeded`, а один `JobCompleted` лежал в `run-state_error`. Транзакция saga шла на `RepeatableRead`, и `SELECT … FOR UPDATE` строки run-а, дождавшийся коммита другого координатора, падал с `40001`. Строка большого run-а горячая: около 380 повторов на ~1000 сообщений, и одно сообщение проиграло все 5 попыток `SagaRetryPolicy` (0,1–2 с). Потерянный `JobCompleted` не даёт run-у закончиться никогда. Допущение v1.35 «между координаторами сообщение спорит максимум с одним другим» верно для job-а, но не для run-а. Тест: 300 одновременных `JobCompleted` одного run-а на двух координаторах — 360 записей с `40001`.
- **Рассматривали:**
  - **больше повторов** (15–20, экспоненциально) — потеря становится редкой, а не невозможной, работа впустую остаётся и растёт с размером run-а;
  - **single active consumer на `run-state`** — гонок нет, но saga run-ов не масштабируется на координаторы, а аргумент существующей quorum-очереди не меняется: при деплое её пришлось бы пересоздавать; к тому же §15.4 описывает гонку двух родителей на разных координаторах как штатную;
  - **`ReadCommitted` + связанные строки отдельными запросами** — выбрано.
- **Решение:**
  - `AddEntityFrameworkOutbox(o => o.IsolationLevel = IsolationLevel.ReadCommitted)`. В MassTransit 8.5.13 это одна настройка `EntityFrameworkOutboxOptions<TaskFlowDbContext>` на все endpoint-ы с этим `DbContext` (транзакция consume-outbox-а) и на доставку bus outbox-а (`FOR UPDATE SKIP LOCKED`, от уровня не зависит) — проверено по сборке;
  - job-saga: `Include(j => j.Attempts).AsSplitQuery()`, run-saga — `Include(Tasks).Include(Edges).AsSplitQuery()` (было и раньше). Первый запрос берёт блокировку строки saga, следующие выполняются после неё и видят свежие строки;
  - разбивка по `CorrelationId` внутри координатора остаётся (ADR-39), `SagaRetryPolicy` — тоже (`40P01`, обрывы соединения, гонка вставки в inbox);
  - тесты: 300 `JobCompleted` одного run-а и 200 `JobStarted` одного job-а на двух координаторах — ни `40001`, ни fault-ов, итоговое состояние верное.
  - приёмка M7 после фикса: run из 500 задач — 10 с, в логах обоих координаторов ни одного `40001`.
- **Цена:**
  - инвариант: связанные строки saga меняются только под блокировкой её строки и грузятся отдельными запросами. Новая связанная коллекция без `AsSplitQuery` вернула бы проблему старого снимка;
  - конфликт между координаторами теперь — ожидание блокировки: сообщения горячего run-а на двух координаторах фактически идут по одному. Это и есть нужная сериализация, но пропускная способность одного run-а не растёт с числом координаторов.

### ADR-49. Ресурсы — неизменяемые объекты в S3-хранилище (SeaweedFS), доступ воркера — presigned URL от saga (v1.41)

- **Проблема:** задачам run-а нечем передать друг другу данные: дети знают только статусы родителей. Нужны и входные данные job-а (датасет, архив с кодом), и выходы (сборка, отчёт), а у ребёнка с несколькими родителями — выходы всех.
- **Рассматривали:**
  - **`$TASKFLOW_OUTPUT` ≤ 64 KiB в `JobFinished`** (план §15.8 до v1.41) — хватает на строки и id, но не на файлы; большие данные всё равно пришлось бы класть куда-то ещё;
  - **общий том у воркеров** — в compose просто, в k8s нужен RWX-том; данные живут дольше job-а, но без учёта, кто их создал и когда удалить;
  - **Postgres `bytea` / large objects** — без нового сервиса, но гигабайты в основной базе ухудшают бэкапы и `VACUUM`;
  - **ключи хранилища у воркера** — проще, но воркер получает доступ ко всему бакету, а отменённая или устаревшая попытка всё ещё может писать;
  - **объекты S3-хранилища + presigned URL от saga** — выбрано.
- **Сервер S3 (v1.41.1).** Код работает через S3 API (AWSSDK.S3) и от сервера не зависит; сервер — для compose, тестов и k3d:
  - **MinIO** — планировали в v1.41, но с конца 2025 года community-версия выходит только исходниками: образов `minio/minio` на Docker Hub и quay.io больше нет (проверено 2026-12-28), сборка своего форка — своя поддержка;
  - **RustFS** (Apache-2.0) — замена MinIO с теми же переменными, но молодой (альфа/бета);
  - **Garage** (AGPL-3.0) — лёгкий, но после старта нужен ручной шаг (layout, ключи через CLI);
  - **Ceph RGW** — эталон, но для compose тяжёлый;
  - **SeaweedFS** (Apache-2.0, с 2015 года) — выбрано: один контейнер (`weed server -s3`), presigned URL и multipart, Helm-чарт для k3d; ключи S3 — в JSON-конфиге.
- **Решение:**
  - ресурс неизменяем, ключ объекта — `resources/<id>`; строка в `resources` — источник правды о статусе, создателе и сроке (§17.1);
  - URL на скачивание входов и загрузку выходов выдаёт saga в ответе на `AttemptStarting` (ADR-44), строки выходов создаются в той же транзакции. Права решает тот же, кто решает, можно ли стартовать попытку;
  - выход попытки — по имени из `outputs`; хранится вывод последней попытки при любом результате;
  - в run-е выходы идут командами ADR-45: `JobCompleted` → `run_task_outputs` → `UnblockJob` / `ResetJob`; по умолчанию ребёнку — выходы всех родителей, `parentOutputs` сужает;
  - браузер и `curl` — тоже напрямую, по presigned URL на публичный адрес хранилища (`Storage:PublicEndpoint`; в compose — шлюз, путь бакета `/taskflow/*`, тот же origin, что у UI, без CORS). Подпись S3 включает хост и путь, поэтому URL для воркера и для браузера подписываются разными клиентами (v1.42). Целостность загрузки проверяет само хранилище: клиент заранее присылает `sha256`, presigned PUT подписан вместе с `x-amz-checksum-sha256`, и хранилище отвергает другие байты (`BadDigest`);
- **Цена:**
  - новый сервис в compose и (M13) в кластере, ещё одна зависимость старта попытки с входами;
  - fail-open ADR-44 больше не действует для job-ов с входами или выходами: без ответа saga такой job не стартует (`AttemptLost`);
  - клиент считает `sha256` до загрузки (UI — в Web Worker, `curl` — `sha256sum`); `pending`-ресурс, удалённый до загрузки, может оставить объект-сироту, если клиент всё же загрузит его по выданному URL (v1.42);
  - `JobCompleted`, `UnblockJob`, `ResetJob`, `AttemptStartDecision`, `JobFinished` получают новые поля (в конце, с умолчаниями — старые читатели их пропускают).

### ADR-50. Cron-триггеры — строки в Postgres и цикл как у Dispatcher (v1.41)

- **Проблема:** запускать job или run по расписанию ровно один раз, когда работают несколько координаторов и любой из них может упасть посреди срабатывания.
- **Рассматривали:**
  - **Quartz.NET с хранилищем в Postgres** — кластерный режим есть, но это свои таблицы, свои потоки и своя модель «пропусков»; для одной таблицы триггеров — тяжеловато;
  - **планировщик сообщений MassTransit** (`ScheduleSend`) — нужен Quartz или отложенный обмен RabbitMQ, а расписание живёт в брокере, а не в базе;
  - **строки `triggers` + цикл `FOR UPDATE SKIP LOCKED`** (как Dispatcher, §5.4, ADR-4) — выбрано.
- **Решение:**
  - `next_fire_at` в строке триггера; координаторы забирают созревшие строки `SKIP LOCKED`, создают job или run тем же кодом, что API, в той же транзакции и сдвигают `next_fire_at`;
  - `Idempotency-Key = trigger:<id>:<scheduled_at>` — повтор транзакции после сбоя не создаст дубль (§5.3);
  - пропуски после простоя — один запуск; наложение — `overlap: skip | allow`; расписание — в IANA-поясе триггера; разбор cron и правила летнего времени — библиотека **Cronos** (MIT).
- **Цена:**
  - точность — шаг цикла (как у Dispatcher-а, 1 с, §13), а не секунды;
  - `overlap = skip` смотрит на последний запуск триггера: ручной запуск того же определения мимо триггера наложением не считается.


### ADR-51. Шаблоны run-ов — неизменяемые версии, параметры — переменные окружения (v1.44)

- **Проблема:** сохранить определение run-а (задачи, рёбра, правила, входы и выходы, позиции узлов) и запускать его много раз — руками, по cron, с разными значениями (ветка, окружение) — так, чтобы запуск можно было повторить и понять, что именно выполнялось.
- **Рассматривали:**
  - **один изменяемый шаблон, run хранит снимок определения** — проще API, но нельзя запустить прошлую версию, сравнить версии или привязать триггер к проверенной версии;
  - **неизменяемые версии** (как DAG-и Argo Workflows, версии в Airflow) — выбрано;
  - **параметры подстановкой `{{ params.x }}` в текст команды** — наглядно, но значение попадает в bash как текст: инъекции и кавычки, правила экранирования для каждого поля;
  - **параметры переменными окружения** — выбрано.
- **Решение:**
  - `templates` (имя, описание) и `template_versions` (`template_id`, `version` 1, 2, 3…, определение = тело `POST /api/runs`, объявления параметров, позиции узлов); «Сохранить» в редакторе создаёт новую версию, старые не меняются; новая версия указывает базовую (`baseVersion`) — если за это время появилась другая, `409` (оптимистичная блокировка вместо потерянного сохранения);
  - run из шаблона помнит `template_id`, `template_version` и значения параметров; триггер ссылается на конкретную версию или на «последнюю»;
  - параметр приходит в процесс каждой задачи run-а как `TASKFLOW_PARAM_<имя>`; текст команды не меняется, поэтому значения не могут сломать или подменить команду; значения — строки.
- **Цена:**
  - параметр нельзя подставить в имя, теги, пути входов и выходов — только прочитать в команде (`"$TASKFLOW_PARAM_branch"`);
  - версии копятся без ограничения (с v1.46; до неё — до 1000 на шаблон) и не удаляются: на них ссылаются run-ы (ссылки — по id, без внешнего ключа: run переживает шаблон).

### ADR-52. Терминал попытки — shell в песочнице, байты через RabbitMQ (v1.47)

- **Проблема:** отлаживать запущенный job можно только по логам. Нужен вход в его окружение: файлы, процессы, переменные — как `docker exec -it`.
- **Рассматривали, куда подключаться:**
  - **stdin и stdout самой команды** (как `docker attach`) — виден только её ввод-вывод, а осмотреться рядом нельзя; stdin команды закрыт, stdout — это логи;
  - **новый bash в namespace-ах и cgroup попытки** (как `docker exec`) — выбрано.
- **Рассматривали, как передавать байты:**
  - **воркер слушает порт, координатор подключается к нему** — меньше задержка, но воркеру нужен адрес, достижимый для координаторов, и своя защита порта; возвращает прямую связь, убранную в ADR-2;
  - **воркер сам подключается к координатору** — порта у воркера нет, но он узнаёт адрес конкретной реплики, а это то, от чего ушли в ADR-2;
  - **временные очереди RabbitMQ на сеанс** — выбрано: новых сетевых путей нет, WebSocket может держать любой координатор.
- **Решение:** §19. С v1.56 включён по умолчанию (до этого был выключен), выключается `Terminal:Enabled = false` у координатора и воркера; `Origin` проверяется по списку; вывод ограничен окном неподтверждённых байтов.
- **Цена:**
  - каждое нажатие клавиши проходит через брокер, байты в JSON — base64 (+33 %): для терминала приемлемо, для передачи файлов — нет;
  - seccomp-профиль воркера ослаблен ещё на один вызов, `setns` (ADR-21);
  - через терминал можно изменить результат job-а, поэтому попытка с терминалом помечается (`terminal_opened_at`);
  - пока нет auth, терминал получает любой, кто дотянулся до API. Команду он может запустить и сейчас (§1.3), но терминал открывает ещё и чужой уже запущенный job.

### ADR-53. Слоты воркера — параллельные попытки в одном процессе (v1.48)

- **Проблема:** воркер выполняет один job за раз. Короткие и ждущие сеть job-ы оставляют машину пустой, а один долгий (`sleep infinity` для отладки, §19) занимает воркер целиком.
- **Рассматривали:**
  - **больше реплик воркера** — ничего не меняет в коде, но на каждый слот — свой процесс .NET, соединения и heartbeat; общий кеш ресурсов (M10) между ними невозможен;
  - **слоты: до N сообщений `RunJob` одновременно в одном процессе** — выбрано. Изоляция уже поштучная: cgroup, каталог, песочница и LogPump создаются на попытку;
  - **число слотов по ядрам CPU** — на мощной машине три воркера compose дали бы десятки слотов; число зависит от job-ов, а не только от машины.
- **Решение:**
  - `Worker:Slots`, по умолчанию 4; из него выводятся `PrefetchCount` и `ConcurrentMessageLimit`;
  - реестр попыток — по ключу `(jobId, attempt)`. Ключа `jobId` мало: зависшая попытка `n` (§5.6) и новая `n + 1` могут оказаться на одном воркере;
  - **дубль `RunJob(n)` у того же воркера.** Outbox доставляет at-least-once, а saga на повторный `AttemptStarting` того же воркера отвечает `Start` (§5.2). С одним слотом дубль ждал конца первого, со слотами он запустил бы команду второй раз. Поэтому попытка, которая уже есть в реестре, второй раз не регистрируется: ack, ничего не публикуется;
  - дедлайн shutdown-а один на все попытки, останавливаются они параллельно: бюджет остановки (§13) прежний;
  - heartbeat несёт `Slots` и `RunningJobIds` вместо `RunningJobId`.
- **Цена:**
  - обрыв соединения или падение воркера теряет до N попыток сразу;
  - до лимитов памяти и CPU (M10, следующий шаг) попытки одного воркера мешают друг другу;
  - буферы логов — на попытку: память воркера растёт с числом слотов (до 8 MiB на слот, §13);
  - при rolling update несколько секунд воркер старой версии виден как свободный с одним слотом, а координатор старой версии после миграции не может ни записать, ни прочитать `workers`. Решений по этой таблице никто не принимает, поэтому совместимость колонок не держим.

### ADR-54. Лимиты памяти и CPU — поля job-а, потолок у воркера (v1.49)

- **Проблема:** со слотами (ADR-53) попытки делят машину. Один job с утечкой памяти доводит до OOM весь контейнер, и воркер теряет все попытки сразу.
- **Кто задаёт:** только воркер — тяжёлой сборке нельзя дать больше; только job — забытый лимит оставляет соседей без защиты. **Выбрано:** необязательные поля job-а, умолчание и потолок — настройки воркера.
- **Выше потолка:**
  - `400` при создании — ошибка видна сразу, но потолок пришлось бы держать и у координатора, а настройки могли бы разойтись;
  - молча урезать — job падает по памяти, хотя просил достаточно;
  - **`failed` на воркере с понятным текстом** — выбрано: у настройки один хозяин, и у разных воркеров потолок может быть разным.
- **Результат `out_of_memory`** отдельно от `failed`: видно, что делать — поднять лимит, а не искать ошибку в команде. Флага в `RetryOn` нет: повтор с тем же лимитом обычно падает снова.
- **Единицы** — целые `memoryMiB` и `cpuMillis` (как millicores в k8s).
- **Как их увидеть (v1.50):**
  - продублировать умолчания в настройках координатора — просто, но числа однажды разойдутся с воркерами, и форма будет врать;
  - **воркер присылает свои умолчания и потолки в heartbeat** — выбрано: хозяин настройки остаётся один. Это подсказка для человека, решений координатор по ней не принимает;
  - у попытки хранятся лимиты из `JobStarted`: умолчание могли поменять после запуска, и текущее число в карточке было бы неправдой.
- **Цена:**
  - ошибку «больше потолка» отложенного job-а видно только в момент запуска;
  - с `RetryOn.Failed` такой job потратит на неё все попытки;
  - job-ы, которым раньше хватало памяти машины, теперь по умолчанию получают 1 GiB и 1 ядро (v1.49.1);
  - сумма лимитов слотов может превышать память машины: лимит защищает от одного job-а, а не резервирует;
  - новый код результата не понимает координатор старой версии: координаторы обновляются раньше воркеров.

### ADR-55. Кеш ресурсов — в своём томе каждого воркера, переживает рестарт (v1.51)

- **Проблема:** каждая попытка скачивает входы заново. Десять задач run-а с одним входом в 1 GiB — десять скачиваний, хотя байты с одним `sha256` не меняются (ADR-49).
- **Что хранить:** архив `tar`, а не распакованное дерево: одна проверка `sha256` на файл, и job получает свою копию. Цена — распаковка на каждую попытку.
- **Где и что при рестарте:**
  - общий том на машину — вход скачивается один раз на все реплики и переживает обновление образа, но скачивание и вытеснение надо согласовывать файловыми блокировками между процессами, а в k8s нужен `hostPath`;
  - свой том, чистить на старте — самый простой код, но любой рестарт обнуляет кеш;
  - **свой том, кеш остаётся** — выбрано: анонимный том в compose, `emptyDir` в k8s (M13). Согласование — внутри одного процесса, доверие старым файлам даёт повторная проверка `sha256`.
- **Два воркера в одном каталоге** (запуск из IDE) — каталог принадлежит тому, кто первым взял блокировку файла `.lock`; второй пишет предупреждение и работает без кеша.
- **Цена:**
  - пересозданный контейнер (новый образ) или под начинает с пустого кеша;
  - три реплики на машине — до 15 GiB диска и до трёх скачиваний одного входа;
  - брокер не знает, у кого вход уже в кеше: job может попасть к воркеру без него;
  - первое использование файла после рестарта читает его целиком ради `sha256`.

### ADR-56. Инструменты для job-ов — в образе воркера (v1.52)

- **Проблема:** в образе были только `bash`, `curl` и `ps`, а job-ам нужны Python, компиляторы, клиенты БД. Поставить пакет из команды нельзя: корень песочницы read-only, root нет (§6.3).
- **Варианты:**
  - настоящий `apt install` в попытке: свой rootfs, overlay и uid 0 в user namespace. Каждая попытка и каждый ретрай качают пакеты заново, пакеты с `chown` на других пользователей при одном uid не ставятся, а overlay в tmpfs съедает лимит памяти;
  - поле `packages` у job-а и кеш слоёв на воркере — то же плюс контракт, миграция, UI и очистка кеша;
  - **фиксированный набор в образе воркера** — выбрано: старт попытки не зависит от сети, API не меняется.
- **Python-библиотеки** зафиксированы с хешами (`uv pip compile`) и ставятся в системный Python; байткод компилируется при сборке, потому что в read-only корне его не сохранить. Свои версии job ставит в `venv`.
- **CI:** `e2e` собирает образ воркера, читая кеш слоёв job-а `docker (Worker)`, и проверяет инструменты внутри bwrap (`tests/e2e/job_tools_smoke.sh`).
- **Цена:**
  - сжатый образ вырос со 107 до 762 МБ: первая загрузка на новую машину дольше;
  - новый пакет — это PR и новый образ;
  - набор общий для всех job-ов, версии обновляются вручную.

### ADR-57. Логи старше 7 дней — в S3-хранилище, объект на попытку (v1.53)

- **Проблема:** через 7 дней лог удалялся (ADR-30). Держать месяц логов в Postgres дорого: они раздувают таблицу и резервные копии, а читают их редко.
- **Единица:** объект на job пришлось бы переписывать при новой попытке и ручном повторе (ADR-47). Объект на попытку пишется один раз.
- **Формат:**
  - один gzip на попытку — индекс не нужен, но каждая страница распаковывает лог с начала, до 10 MiB текста;
  - **независимые gzip-блоки, смещения в Postgres** — выбрано: страница читает только свои блоки, а объект целиком остаётся обычным `.gz`.
- **Срок:** от переноса — настройки независимы, но при простое хранилища срок растёт; **от записи лога** — выбрано: «лог живёт 30 дней».
- **Несколько координаторов:** блокировка на попытку (`pg_try_advisory_xact_lock`) живёт до конца транзакции и снимается сама, если координатор упал. Выделенный «переносчик» не нужен.
- **Цена:**
  - транзакция открыта, пока пишется объект;
  - перенос по одной попытке: после долгого простоя хранилища проход будет долгим;
  - после обрыва загрузки объект может остаться без строки, если до повтора у попытки появились новые пачки: ключ будет другим;
  - потерянный объект — потерянный лог: копии в Postgres уже нет.

### ADR-58. Песочница упавшей попытки: job закончен, песочницу хранит воркер (v1.57)

- **Проблема:** чаще всего отлаживать нужно упавший job, а его рабочий каталог к этому моменту удалён (§16 вопрос 20).
- **Рассматривали, в каком статусе job, пока песочница хранится:**
  - **job остаётся `running`** (или получает новый статус) — терминал работает без изменений, но `JobFinished` приходит на минуты позже: дети в DAG-е ждут, слот занят, сторож (§5.6) и `x-consumer-timeout` должны знать о продлении;
  - **job заканчивается сразу** — выбрано: песочница становится свойством законченной попытки. Saga, сторож и DAG о ней не знают.
- **Рассматривали, что хранить:**
  - **процессы команды** — bash уже завершился, а с ним и его PID namespace: хранить нечего;
  - **рабочий каталог и `/tmp`** — выбрано. Воркер запускает в той же cgroup новую песочницу с `sleep infinity`, терминал входит в неё как обычно.
- **Рассматривали, при каких результатах:** ретрай важнее отладки, поэтому хранится только попытка, после которой ретрая не будет: `failed`, `timed_out`, `out_of_memory`. Решает saga при выдаче попытки: воркер политику ретраев не знает. `canceled` не хранится — job остановил сам пользователь; `lost` — нечем.
- **Место:** вне слотов, до `SandboxHold:MaxHeld` на воркер. В слоте два упавших job-а забирали бы половину воркера на час. Мест нет — песочница удаляется, как обычно, а в карточке это написано.
- **Цена:**
  - память и диск сверх слотов: сохранённая песочница остаётся со своими лимитами, но в сумму слотов не входит;
  - `/tmp` на диске, а не в памяти: иначе он исчез бы вместе с первой песочницей;
  - воркер упал или потерял RabbitMQ — песочницы нет. Если он упал без отчёта, карточка показывает её до конца срока, а терминал отвечает `no-answer`.

### ADR-59. Пауза попытки: `cgroup.freeze` только для команды, статус остаётся `running` (v1.58)

- **Проблема:** терминал показывает команду на ходу. Чтобы рассмотреть её состояние, команду нужно остановить так, чтобы потом она продолжилась с того же места.
- **Рассматривали, чем останавливать:**
  - **`SIGSTOP` всем процессам** — родитель видит остановку детей (`SIGCHLD`, `waitpid`), новый `fork` можно не успеть остановить, а команда может сама послать `SIGCONT`;
  - **`cgroup.freeze` на всю попытку** — команда ничего не замечает, но замирает и терминал;
  - **`cgroup.freeze` на вложенную cgroup команды** — выбрано: терминал в соседнем листе работает, лимиты и `cgroup.kill` остаются на родителе.
- **Рассматривали статус:** новый `paused` в `JobStateMachine` затронул бы все переходы, DAG, фильтры и метрики. Выбрали поле попытки: job по-прежнему занимает слот и память, то есть `running` — правда.
- **Кто считает время:** воркер. У него таймаут попытки и `cgroup.freeze`, поэтому пауза, остаток таймаута и автоматическое продолжение живут в одном месте под одной блокировкой. Saga только записывает то, что он сообщил, по `Revision`.
- **Лимит 30 мин на попытку, а не на одну паузу:** иначе попытку можно держать бесконечно, а `RunJob` всё это время unacked и ограничен `x-consumer-timeout` (25 ч).
- **Сторож** прибавляет весь лимит, а не точную длину паузы (§5.6).
- **Цена:** замороженная команда занимает слот и память; часы внутри неё идут (§19.7).

### ADR-60. Приоритет job-а: три уровня, строгий порядок в очереди `run-job` (v1.59)

- **Проблема:** когда все слоты заняты, попытки ждут в `run-job` по порядку прихода. Срочный job стоит за сотней фоновых.
- **Решение:** `priority` — `low`, `normal` (по умолчанию), `high`. Saga ставит его в свойство `priority` сообщения `RunJob`; quorum-очередь отдаёт ждущие сообщения строго по приоритету, внутри уровня — по порядку прихода.
- **Рассматривали:**
  - **очередь на каждый уровень** — воркеру пришлось бы делить слоты между очередями, а строгий порядок всё равно не получить;
  - **ждать в Postgres и отдавать в очередь по числу свободных слотов** — координатору нужен точный учёт слотов, это свой планировщик;
  - **приоритет сообщения в той же очереди** — выбрано: меняется одно свойство при отправке.
- **Нужен RabbitMQ не ниже 4.3.** Проверено 2026-12-31:
  - на 4.4.1 двенадцать сообщений с приоритетами 0–31 вышли строго по убыванию, внутри уровня — по порядку прихода;
  - на 4.2.9 порядок другой: уровней только два, и они чередуются;
  - очередь, созданную на 4.2, после обновления до 4.4 пересоздавать не нужно: её аргументы не меняются, `x-max-priority` quorum-очереди не нужен.
- **Числа в сообщении и в колонке:** `low` = 1, `normal` = 4, `high` = 7. Сообщение без приоритета брокер ставит наравне с 4, поэтому попытки, отправленные до обновления, идут как `normal`. Между уровнями есть место для новых.
- **Голодание допустимо:** пока идут `high`, `normal` и `low` ждут сколько угодно. Строгий порядок легко предсказать; старения приоритета нет.
- **Запущенные попытки не вытесняются:** `high` ждёт, пока освободится слот. Порядок строгий для сообщений, которые уже в очереди: попытку, выданную воркеру, более поздний `high` не обгоняет.
- **Run:** `priority` run-а — умолчание для его задач, своё значение задачи важнее. У шаблона он лежит в `definition.priority`; `priority` при запуске шаблона и в триггере шаблона важнее значения из шаблона, но не важнее своего значения задачи.
- **Повторы** — автоматические и ручные — идут с тем же приоритетом: он хранится в строке job-а.
- **После создания приоритет не меняется:** сообщение в очереди изменить нельзя.
- **`max_parallel` на run** из M11 убран в backlog (#336): это отдельная возможность, приоритетам она не нужна.

---

## 12. План работ и критерии готовности

| Веха | Содержание | Готово, когда… |
|---|---|---|
| **M0. Фундамент** | `src/` + CPM + `Directory.Build.props`; удалён gRPC; контракты сообщений; compose: RabbitMQ (stream, prometheus), otel-lgtm; `TaskFlow.Persistence` + EF Core-миграции; Migrator применяет миграции и создаёт stream; `ServiceDefaults`; тестовые проекты; **CI** и защита `master` | `docker compose up` поднимает всё; схема в Postgres создана миграциями EF Core; в management UI виден stream `taskflow.job-logs`; интеграционный тест на это проходит; PR не мержится без зелёного CI |
| **M1. Happy path** | `JobStateMachine` (saga, EF Core, inbox/outbox); попытки в `job_attempts` (ADR-17); `POST/GET /api/jobs` с `Idempotency-Key`; Dispatcher (`due_at`); воркер выполняет `bash -c` с таймаутом в cgroup попытки (§6.3); очередь `run-job` (quorum, `x-consumer-timeout`) объявляет Migrator; **публикация образов в GHCR** (`publish.yml`) | `echo hi` доходит до `succeeded`, у попытки заполнены `workerId` и `exitCode = 0` (порядок переходов, включая `JobFinished` раньше `JobStarted`, проверяют unit-тесты saga); job со `startAt` через 10 с стартует через 10 ± 1 с (`startedAt` попытки − `startAt`); 10 параллельных `POST` с одним ключом → ровно один job; `sleep 60` с timeout 5 → `timed_out` за ≤ 16 с; после `bash -c "sleep 999 &"` и после таймаута в cgroup попытки не осталось процессов, сама cgroup удалена; merge в `master` публикует образы `:master` и `:sha-*` |
| **M2. Надёжность** | Правило `Redelivered` → `AttemptLost`; ретраи per-job с backoff через `retrying` + `due_at` (новые строки `job_attempts`); self-fencing при потере соединения (ADR-19); graceful shutdown; песочница **bwrap** (§6.3); границы `timeoutSeconds`/`maxAttempts`/`backoffSeconds` в API (§7) | `kill -9` воркера посреди job-а с `max_attempts=2` → job доделывает другой воркер; с `max_attempts=1` → `lost`, команда **не** запускается повторно; отрезанный от RabbitMQ воркер убивает процесс; остановка воркера (`docker compose stop`) во время короткого job-а → job доделан (`succeeded`), во время длинного → `failed` с `error = worker_shutdown` за ≤ 40 с, контейнер завершается сам, без SIGKILL; в job-е `ps aux` показывает только его процессы, запись вне workdir и `/tmp` запрещена, `curl` наружу работает |
| **M3. Cancel + логи + воркеры** | `CancelJobRequested` → `CancelJob` (fanout); логи через RabbitMQ Stream; SSE логов и событий; heartbeat-ы и `/api/workers` | Cancel запущенного `sleep 60` (команда не перехватывает SIGTERM): от `POST …/cancel` до пустой cgroup попытки ≤ 2 с, до статуса `canceled` ≤ 2 с при доступном stream (иначе + `LogFlushTimeout`, §13); с `trap '' TERM` отмена занимает kill grace (10 с) + `cgroup.kill` (§13), job тоже → `canceled`; cancel `scheduled` job-а → `canceled` без попытки (`attempts: []`); строки логов появляются в `curl -N` за < 1 с, поток закрывается сам после конца job-а (событие `end`); история логов всех попыток доступна страницами из архива (`GET /api/jobs/{id}/logs`), SSE отдаёт хвост, не попавший в архив, и live — без пропусков на стыке; архив переживает рестарт координатора (повтор пачек не даёт дублей); `/api/workers` показывает 3 воркера после `--scale worker=3` и 2 через ≤ 20 с после `kill` одного (heartbeat 5 с + окно «живой» 15 с) |
| **M4. Angular UI** | 4 страницы (§8.6); клиент из `openapi.json` в репозитории (ADR-33); общий кеш job-ов и одно подключение к потоку событий (ADR-32); interceptors (§8.3); тема «системная / светлая / тёмная»; интерфейс на русском и английском, переключатель языка (§8.5); Vitest и джоб `ui` в CI; Playwright-сценарий — локально | Весь сценарий M1–M3 можно пройти мышкой: создать job (сразу и с `startAt`, at-most-once и at-least-once), увидеть смену статуса в списке и карточке без перезагрузки, live-логи с историей при прокрутке вверх без повторов и пропусков на стыке, отменить запущенный и отложенный job, увидеть живых воркеров; `npm run e2e` проходит это против `docker compose --profile full` 3 раза подряд; событие одного job-а перерисовывает одну строку (профайлер, §8.4); в CI зелёные lint, test, build UI и проверка `openapi.json` |
| **M5. Observability** | Трейсы job-а: контекст `POST` в `jobs.trace_parent`, спаны Dispatcher-а с links (ADR-35), MassTransit + свой `ActivitySource`; единый коллектор вместо `rabbitmq-scraper` (ADR-36); метрики и алерты из §9 (правила Prometheus в репозитории, `promtool test rules` в CI, ADR-38); дашборд дежурного (§9) | В Tempo трейс попытки идёт от `dispatch job` до финального `JobStatusChanged` через saga, `RunJob` и worker, link из него ведёт на трейс `POST /api/jobs`; TraceQL по `taskflow.job.id` находит трейс создания и трейс каждой попытки (`exit 1` с `maxAttempts = 2` и `retryOn: ["failed"]` → 3 трейса); пустые тики Dispatcher-а и heartbeat-ы воркеров трейсов не дают; «Создать job» в UI → трейс, корень которого — спан браузера, а серверный `POST /api/jobs` — его ребёнок (ADR-40); на дашборде schedule lag p95, throughput, длины очередей, exemplar p95 schedule lag ведёт в трейс попытки; из спана открываются логи сервисов в Loki со scope `JobId`, `Attempt`, `WorkerId`; алерты «job долго в `queued`», «застрявший job», «нет воркеров», «сообщение в `_error`» срабатывают и гаснут |
| **M6. Надёжность попыток** | Сторож просроченных попыток: попытка без результата через `timeout + grace` → `lost` и ретрай по `RetryOn`, `StopAttempt` убивает её на воркере (§5.6, ADR-43, §16 вопрос 2); воркер не запускает команду отменённого job-а: перед стартом он спрашивает saga (§6.2, ADR-44, §16 вопросы 10, 11); решение по MassTransit v8 (§16 вопрос 7, ADR-42); объяснение повторов `40001` между координаторами (§16 вопрос 18) | Замороженный воркер (`docker pause`) теряет попытку по heartbeat брокера (≈ 30 с, §3.3), ретрай идёт на другом воркере, а после разморозки старый процесс убит. Попытка, у которой код завис при живом соединении (тест: consumer получает `RunJob`, шлёт `JobStarted` и молчит), становится `lost` не позже `timeout + grace + интервал` сторожа, ретрай — на другом воркере, `StopAttempt` убивает её cgroup. Cancel `queued` job-а без живых воркеров → поднятый позже воркер команду не запускает (в логах попытки ни одной строки), job `canceled`. Дубль `RunJob` у второго воркера не запускается (тест). Решения по вопросам 7 и 18 записаны в спеке. **Приёмка (v1.36, #208, `m6_acceptance.py` — 6/6):** нагрузка `simulate_users.py` 120 с — 410 попыток, ни одной `lost`; `docker pause` воркера — попытка `lost`, ретрай на другом воркере через 21 с, после разморозки попытка 1 так и осталась `lost`, её процессов нет; `started_at` сдвинут на час — попытка `lost` как просроченная через 5 с, `StopAttempt` убил её, ретрай пошёл; отмена `queued` job-а без живых воркеров и отмена, которую воркеры «забыли» (перезапуск после отмены — то же, что истёкший TTL до v1.34), — поднятый воркер команду не запустил, строк в логах 0 |
| **M7. DAG** | Run-ы по §15.1–§15.7 без редактора (разблокировка командами — ADR-45, граф — ADR-46): `POST/GET /api/runs`, `RunStateMachine`, рёбра, правила `all_success`/`all_done`, каскад `upstream_failed`, cancel run-а, метрики и трейсы run-а; UI: список run-ов, страница run-а с графом (раскладка в Web Worker), панель узла — карточка job-а | Run из §15.2 проходит целиком; два родителя, завершившихся одновременно на разных координаторах, запускают ребёнка ровно один раз; упавший `test` → `report` (`all_done`) запускается, остальные дети — `upstream_failed`; cancel run-а останавливает запущенные и `blocked` задачи; граф run-а из 500 задач обновляется live без подвисаний (события пачками, §8.4) |
| **M8. Ресурсы и расписания** | Ресурсы — неизменяемые файлы и каталоги в S3-хранилище (SeaweedFS; §17, ADR-49): загрузка и скачивание через API, входы (`inputs`) и именованные выходы (`outputs`) job-а и задачи run-а, presigned URL воркеру от saga, вывод последней попытки при любом результате, передача выходов родителей детям (`parentOutputs`), TTL и уборка; cron-триггеры для job-ов и run-ов (ADR-50): IANA-пояс, один запуск за пропуски, `overlap: skip \| allow`; UI: «Ресурсы», «Расписания», входы и выходы в Job details | Ребёнок `all_done` получает отчёт упавшего родителя и выход успешного в `inputs/<parentKey>/…`, а `parentOutputs: "none"` — ничего; повтор попытки скачивает те же байты (sha256); job с входами не стартует без ответа saga; cron-триггер «каждую минуту» при двух координаторах за 10 минут даёт ровно 10 запусков, после остановки координаторов на 5 минут — один догоняющий; `overlap: skip` не запускает второй, пока идёт первый |
| **M9. Шаблоны и редактор** | Шаблоны run-ов с неизменяемыми версиями и параметрами (§18, ADR-51): API шаблонов и версий, запуск run-а из версии с параметрами (`$TASKFLOW_PARAM_<имя>`), триггер вида `template`; UI: «Шаблоны», запуск с формой параметров, редактор графа на своём SVG (узлы перетаскиваются, рёбра тянутся от узла к узлу, свойства задачи — форма New job, позиции хранятся с версией) | Run, собранный мышкой в редакторе, сохраняется шаблоном и запускается с параметрами; cron-триггер шаблона запускает его по расписанию |
| **M10. Воркер** | Несколько попыток одновременно на воркере (слоты); `memory.max`/`cpu.max` попытки (§6.3); кеш ресурсов на воркере по `sha256`; архив логов дольше 7 дней — в S3-хранилище; после слотов — терминал попытки (§19, ADR-52), вторым шагом — «держать песочницу при ошибке» (§19.6, ADR-58); пауза запущенной попытки (§19.7, ADR-59) | Воркер с N слотами выполняет N job-ов параллельно, у каждого своя cgroup; превышение памяти даёт отдельный результат и не задевает соседей; логи старше 7 дней читаются из S3-хранилища той же историей страницами; в терминале `running` job-а видны его процессы, рабочий каталог и `/tmp`, работают Ctrl+C и смена размера окна; cancel `sleep 60` с открытым терминалом — по-прежнему ≤ 2 с; WebSocket с чужим `Origin` получает `403`; команда на паузе стоит, терминал в ней открывается, после «Продолжить» она идёт дальше с того же места, а cancel на паузе — ≤ 2 с |
| **M11. Приоритеты** | Приоритет job-а и run-а: `low`, `normal`, `high` (ADR-60) | Job с высоким приоритетом стартует раньше уже ждущих обычных; внутри уровня порядок прежний; повтор идёт с тем же приоритетом |
| **M12. Редизайн UI** | Одно из трёх направлений, отложенных в M4 (табло / самописец / консоль); панель узла DAG-а — в общем стиле | Все страницы в новом стиле; бюджеты бандла и правила §8.4 соблюдены |
| **M13. k3d** | kustomize; RabbitMQ Cluster Operator (3 узла); 2 координатора, 3 воркера; Ingress; **Argo CD** (dev + prod, Image Updater, `release.yml`); SeaweedFS в кластере; KEDA (масштабирование воркеров по `run-job`) | Rolling update координаторов без потери job-ов и run-ов; `kubectl delete pod` воркера → поведение как в M2 и M6; merge в `master` сам доезжает до `taskflow-dev`; тег `v0.12.0` → PR → merge → `taskflow-prod` |

**После MVP** (с v1.31): весь бэкалог MVP, кроме того, что требует кластера, делается до k3d — вехи M6–M12, k3d — последняя веха M13 (с v1.41: ресурсы и cron — M8, шаблоны — M9, всё дальше сдвинулось на одну веху). После неё: Keycloak/OIDC, CloudNativePG, список готовности к проду (#185), динамический fan-out и правила `one_failed`/`none_failed` (§15.5, §15.8).

---

## 13. Ключевые таймауты (одна таблица, чтобы не искать)

| Параметр | Значение | Почему |
|---|---|---|
| Dispatcher poll | 1 с (+ NOTIFY) | Точность `start_at` и backoff |
| Dispatcher batch | 50 | Короткие транзакции |
| `idle_in_transaction_session_timeout` (соединения Dispatcher-а) | 30 с | Страховка на случай зависания процесса |
| Опрос fence self-fencing | 1 с | Подстраховка к событию закрытия канала (§6.2, ADR-19): потеря соединения замечается не позже чем через 1 с после того, как её заметил клиент |
| Heartbeat соединения RabbitMQ | 10 с | Тихий обрыв (без TCP RST) обе стороны замечают примерно через три интервала — ~29 с (замер в M2: клиент 28,6 с, брокер ~29 с); громкий — сразу. Минимум в опциях — 5 с (~15 с до обнаружения) |
| `x-consumer-timeout` очереди `run-job` | 25 ч | Выше максимального таймаута job-а (`timeoutSeconds` ≤ 24 ч, §7) + grace; ловит зависший код воркера |
| Слоты воркера (`Worker:Slots`) = `PrefetchCount` = `ConcurrentMessageLimit` на `run-job` | 4 (1–64) | M10, ADR-53. Равны, чтобы занятый воркер не держал сообщения, которые мог бы взять свободный. До M10 — 1 |
| Память попытки: умолчание / потолок воркера (`Limits:DefaultMemoryMiB` / `Limits:MaxMemoryMiB`) | 1 024 / 8 192 MiB | v1.49.1, ADR-54. 12 слотов compose без явных лимитов — не больше 12 GiB |
| CPU попытки: умолчание / потолок воркера (`Limits:DefaultCpuMillis` / `Limits:MaxCpuMillis`) | 1 000 / 4 000 (1 / 4 ядра) | v1.49, ADR-54. Время работы предсказуемо и не зависит от соседей |
| Kill grace (SIGTERM → `cgroup.kill`) | 10 с | Таймаут, cancel, shutdown. Self-fencing — без grace (ADR-19). Команда, которая не перехватывает SIGTERM, умирает сразу — отсюда «≤ 2 с» в DoD M3; с `trap '' TERM` cancel занимает весь grace (§12) |
| Backoff ретрая (`backoffSeconds`) | 0–3 600 с, постоянный | Задаётся на job (§7) |
| Ожидание `populated 0` после `cgroup.kill` | 5 с | Процесс в D-состоянии (непрерываемое ожидание I/O) может умирать долго; по истечении — предупреждение в лог, результат публикуется, cgroup удаляет уборка при следующем старте воркера |
| Ожидание ответа saga перед стартом попытки (`JobCancellation:StartCheckTimeout`) | 30 с | Обычно ответ приходит за миллисекунды (одна транзакция saga и outbox). Нет ответа — воркер запускает команду без проверки (fail-open, ADR-44): координаторы лежат или перегружены, а слот воркера не должен стоять дольше. Меньше `ShutdownJobWait` не обязательно: ожидание прерывает дедлайн shutdown-а (§6.2). До v1.34 здесь были запомненные отмены (24 ч / 100 000) |
| Скачивание входов попытки (`Resources:DownloadTimeout`) | 10 мин | Отдельно от `timeoutSeconds`: команда не теряет своё время на сеть; не успели — `AttemptLost` (§17.2) |
| Загрузка выходов (`Resources:UploadTimeout`) | 10 мин | После команды; не успели — выход `failed`, результат попытки не меняется |
| Параллельных передач на попытку (`Resources:TransferConcurrency`) | 4 | Входы скачиваются и выходы загружаются не по очереди, а до N одновременно (v1.42.2); первая ошибка скачивания отменяет остальные |
| Кеш ресурсов воркера (`Resources:CacheMaxBytes`) | 5 GiB | v1.51, ADR-55. На воркер, вместе с идущими в кеш скачиваниями; `0` — кеш выключен |
| Каталог кеша (`Resources:CacheRoot`) | `/var/lib/taskflow/cache` в образе | v1.51. Свой у каждого воркера: второй воркер в том же каталоге работает без кеша |
| Срок presigned URL попытки (координатор, `Resources:AttemptTransferWindow`) | `timeoutSeconds` + 25 мин | Скачивание 10 + загрузка 10 + 5 запаса; URL не должен истечь, пока воркер ещё грузит выход (§17.3, v1.42.1) |
| Ресурс / входов / выходов на job | ≤ 1 GiB / 16 / 8 | Одна presigned-загрузка (до 5 GiB по S3); список входов и URL — в одном ответе saga (§17.1, §17.3) |
| Presigned URL загрузки / скачивания для клиента (`Resources:UploadUrlLifetime` / `DownloadUrlLifetime`) | 1 ч / 5 мин | Загрузка большого файла по медленной сети; скачивание — сразу после `302` (§17.6, v1.42) |
| TTL ресурса (`ttlDays`) | 1–365, по умолчанию 7 | Как архив логов; вход не запущенной задачи не удаляется (§17.1) |
| Cron-триггеры | ≤ 100, интервал ≥ 1 мин | Цикл триггеров — как Dispatcher, шаг 1 с (§17.5) |
| Параметров версии | ≤ 32 | Значение параметра ≤ 1000 символов; задачи версии — те же лимиты, что у `POST /api/runs` (§18). Ни числа шаблонов, ни числа версий шаблона не ограничено (v1.46; до неё — 200 активных шаблонов и 1000 версий): список шаблонов листается keyset-ом, форма расписания ищет шаблон по имени, а версии сохраняются под блокировкой строки шаблона |
| Worker heartbeat / «живой», если (`Heartbeat:Interval` у воркера / `Workers:AliveWindow` у координатора) | 5 с / 15 с | `last_seen_at` — часы координатора при обработке (§5.1); убитый воркер пропадает из `/api/workers` за ≤ 20 с. Окно — не меньше трёх интервалов: один потерянный heartbeat не делает воркер мёртвым. Это правило конфигурации, а не проверка на старте: настройки живут в разных сервисах, и копия интервала у координатора только создавала бы видимость проверки. Минимум окна в опциях — 3 с |
| TTL сообщения `WorkerHeartbeat` | 5 с (= интервал heartbeat-а) | Залежавшийся heartbeat мёртвого воркера не «оживляет» его: интервал 5 с + окно 15 с = убитый воркер пропадает за ≤ 20 с (§5.1) |
| Хранение строк `workers` / период уборки (`Workers:Retention` / `Workers:CleanupInterval`) | 1 ч / 5 мин | Имена подов меняются при rolling update; уборка идемпотентна, её делают все координаторы |
| Обновление метрик из Postgres (`StateGauges:RefreshInterval`) / снимок устарел | 15 с / 3 интервала (45 с) | Чаще, чем экспорт OTLP (60 с), поэтому каждый экспорт видит свежее значение. Устаревший снимок не отдаётся — ряд пропадает, а не застывает (§9) |
| Grace застрявшего `running` (`StateGauges:StuckRunningGrace`) | 30 с | После таймаута воркеру нужно: kill grace 10 с + `populated 0` 5 с + сброс логов 2 с + публикация `JobFinished`; остальное — запас (§9). Та же граница у сторожа просроченных попыток (§5.6) |
| Проход сторожа (`AttemptWatchdog:Interval`) | 15 с | Попытка без результата становится `lost` не позже `timeout + grace + интервал` + время saga после `started_at` (§5.6) |
| `ShutdownJobWait` / `terminationGracePeriodSeconds` (в compose — `stop_grace_period`) | 25 с / 60 с | Остановка воркера: ожидание job-а 25 с + grace 10 с + `populated 0` 5 с + запас на публикацию `JobFinished` 5 с (в нём сброс логов ≤ 2 с) = 45 с — это `StopTimeout` MassTransit; `HostOptions.ShutdownTimeout` = 50 с (по умолчанию 30 с — мало); цепочка 45 < 50 < 60 проверяется на старте воркера (ADR-20). `ConsumerStopTimeout` не задаётся. По умолчанию Docker ждёт 10 с и шлёт SIGKILL |
| Хранение stream логов | 24 ч / 1 GiB | Транспорт и live; история дольше — в архиве Postgres (ADR-30) |
| Хранение архива логов в Postgres / период уборки | 7 дней / 1 ч | Объём ограничен лимитом 10 MiB на попытку (§6.1); уборка порциями (§5.1, ADR-30) |
| Логи всего (`LogArchive:TotalRetention`) | 30 дней от записи | v1.53, ADR-57: 7 дней в Postgres, остальное — в хранилище. Не больше `LogArchive:Retention` — в хранилище ничего не переносится, логи удаляются по этому сроку |
| Вставка архиватора | до 256 пачек или 500 мс | Один многострочный `INSERT` вместо строки на пачку; offset на брокере сохраняется после COMMIT (§7) |
| Страница истории логов (`limit`) | 1–1000, по умолчанию 200 строк | `GET /api/jobs/{id}/logs` (§7) |
| Окно строк терминала логов в UI | 10 000 строк: 9 000 — окно выбранной попытки, 1 000 — свежие строки остальных | Память вкладки ограничена; вытесненные строки подгружаются снова при прокрутке; буфер нужен, чтобы при переключении вкладки попытки не терялись строки, пришедшие, пока она была не выбрана (§8.6) |
| Перезапрос первой страницы Jobs при возврате на вкладку | вкладка была скрыта ≥ 60 с | Пока вкладка скрыта, поток событий держит список свежим; после долгого отсутствия браузер может заморозить фоновую вкладку (§8.6) |
| Ретраи HTTP в UI | до 3 повторов: 0,5 / 1 / 2 с с джиттером или `Retry-After` | Переживает рестарт координатора; повторяются только безопасные запросы (§8.3). Значения — в `config.json` |
| Подсказки тегов (`GET /api/jobs/tags`) | теги последних 5 000 job-ов | Запрос читает PK с конца и не растёт вместе с историей (§7, ADR-41) |
| Поиск в списке Jobs | запрос через 300 мс после последнего ввода | Ввод не порождает запрос на каждую букву; курсор и страница сбрасываются (§8.6) |
| Опрос `/api/workers` в UI | 5 с, на скрытой вкладке стоит | Равен интервалу heartbeat-а (§5.1); чаще список не меняется |
| Лог-батч | 64 строки или 200 мс | |
| SSE keep-alive | 15 с | Меньше таймаутов прокси (nginx — 60 с); сервер замечает ушедшего клиента (§7). Настройки `EventStream:KeepAliveInterval` и `LogStream:KeepAliveInterval` |
| Run DAG-а: задач / рёбер | 500 / 2 000 | Граф из 500 узлов в SVG и `run_tasks` с рёбрами в одной строке saga — на каждое `JobCompleted` грузятся вместе с run-ом (§15.2, §15.3) |
| Буфер подключения `/api/events/stream` (`EventStream:ConnectionBuffer`) | 256 событий | Переполнен → подключение закрывается, клиент переподключается и перезапрашивает список (§7) |
| Буфер статусов подписки SSE логов | 16 событий, вытесняются старые | Подписке логов нужен последний статус job-а, а не все промежуточные; переполнение не закрывает подключение (§7) |
| Закрытие SSE логов без маркера `IsLast` | 5 с после терминального статуса | Попытка `lost`, self-fencing, старый воркер — маркера не будет (§7, ADR-24) |
| Запас offset-а SSE логов | 1 мин | Offset = `start_at − запас`: расхождение часов координатора и брокера; лишние пачки отсекает фильтр по `JobId` (§7) |
| Лимит строки / логов на попытку | 8 KiB / 10 MiB | Дальше маркер `[truncated]`; остаток вывода читается и отбрасывается (§6.1) |
| Буфер LogPump | 1 024 строки (≤ 8 MiB) | Переполнение → строки отбрасываются, маркер `[dropped N lines]`; чтение pipe-ов не ждёт stream (§6.1) |
| Сброс логов перед `JobFinished` (`LogFlushTimeout`) | 2 с | Укладывается в запас 5 с на публикацию `JobFinished` в цепочке shutdown-а; цепочка 45 < 50 < 60 не меняется (ADR-20) |
| Хранение песочницы упавшей попытки (`holdMinutes`) / мест на воркере (`SandboxHold:MaxHeld`) | 1–60 мин / 2 (0–16) | v1.57, §19.6. Вне слотов; `0` мест — воркер ничего не хранит |
| Пауза попытки: всего на попытку | 30 мин | v1.58, §19.7, ADR-59. Дальше команда продолжается сама. Сторож добавляет столько же к сроку попытки, которую ставили на паузу (§5.6) |
| Терминал: ожидание `TerminalReady` (M10) | 5 с | Fanout воркерам и запуск bash; никто не ответил — попытка закончилась или терминал на воркере выключен (§19.3) |
| Терминал: keep-alive / тишина до закрытия (M10) | 10 с / 30 с | Три пропуска; shell пропавшего координатора не живёт до конца попытки (§19.3) |
| Терминал: неподтверждённый вывод на сеанс (M10) | 256 KiB | `yes` не заполняет брокер и память: воркер перестаёт читать PTY, и ждёт только shell (§19.3) |
| Терминал: сеансов на попытку (M10) | 4 | Защита от забытых вкладок (§19.4) |
| Неподтверждённых пачек логов на попытку (`MaxBatchesInFlight`) / размер сообщения stream-а | 32 / ≤ 512 KiB | Конвейер подтверждений: при одной пачке в полёте пропускная способность попытки — 64 строки за RTT до брокера (ADR-29); 32 × 512 KiB ограничивают память в полёте. Сообщение ниже фрейма 1 MiB, бо́льшая пачка делится (§4.2) |

---

## 14. Что попрактиковать в C# (для перехода с C++)

| Тема | Где в проекте | Аналог в C++ |
|---|---|---|
| `async`/`await`, `CancellationToken`, linked CTS | Везде; таймаут + cancel + shutdown в воркере | корутины C++20 / `std::stop_token` |
| `Channel<T>`, `IAsyncEnumerable<T>` | LogPump, SSE | lock-free очереди, генераторы |
| `BackgroundService`, DI, Options + `ValidateOnStart` | Dispatcher, heartbeat, consumers MassTransit | ручной wiring |
| `record`, pattern matching, switch expressions | Контракты, обработка результата процесса | `std::variant` + `std::visit` |
| `IDisposable`/`IAsyncDisposable`, `using` | `DbContext`, транзакции, stream-клиенты, процессы | RAII |
| P/Invoke (`[LibraryImport]`) | `kill(pid, SIGTERM)`; PTY терминала — `posix_openpt`, `ioctl(TIOCSWINSZ)` (M10, §19.2) | прямой вызов libc |
| Файловый ввод-вывод, `FileSystemWatcher`/опрос | cgroupfs: `cgroup.procs`, `cgroup.kill`, `cgroup.events` | `open`/`write`/`inotify` |
| `Span<T>`/`Memory<T>` | Разбор потока stdout на строки без лишних аллокаций | `std::span` |
| Source generators (STJ, `LibraryImport`) | Сериализация, interop | constexpr/шаблонная кодогенерация |
| `TimeProvider` / `FakeTimeProvider` | Тестируемость таймаутов | инъекция часов |
| `Activity` / `Meter`, `ActivityContext` / `ActivityLink` | Трейсы и метрики; контекст через строку `jobs` в Dispatcher-е (ADR-35) | `Activity.Current` — `AsyncLocal<T>`: как `thread_local`, но идёт за продолжением `await`, а не за потоком |
| EF Core: LINQ, change tracking, миграции | `TaskFlow.Persistence`, saga-репозиторий | ORM (ODB, sqlpp11), но с отслеживанием изменений и генерацией SQL из выражений |
| State machine MassTransit | `JobStateMachine`, `RunStateMachine` | Boost.SML / Boost.Statechart, только состояние живёт в БД |

---

## 15. DAG задач (то самое «Flow» в TaskFlow) — M7

> С v1.37 — спецификация вехи M7 (до этого раздел был наброском). Ресурсы, передача данных между задачами и cron — M8 (§17), редактор run-а и шаблоны — M9 (§15.8).

### 15.1. Идея

**Run** — один запуск DAG-а: набор job-ов (задач) и рёбер «родитель → ребёнок». Задача стартует, когда её родители завершились так, как требует её **правило запуска** (trigger rule).

Главный принцип: **DAG живёт только в координаторе.** Dispatcher, очереди `run-job`, воркер, ретраи, таймауты, cancel и логи не меняются. Для воркера задача DAG-а — обычный job. «Разблокировать задачу» — перевести её из `blocked` в `scheduled` с `due_at`, дальше работает существующий конвейер.

**Статусы задач меняет только `JobStateMachine`** (ADR-45). `RunStateMachine` решает, кого разблокировать, и посылает команду; переход делает saga самой задачи. Каждая saga блокирует только свою строку.

```mermaid
flowchart LR
    API["POST /api/runs"] -->|"1 транзакция:<br/>run + задачи + рёбра"| PG[("Postgres")]
    PG -->|"корни: scheduled"| D["Dispatcher"]
    D --> MQ{{"RabbitMQ"}} --> W["Worker"]
    W -->|"JobFinished"| JS["JobStateMachine"]
    JS -->|"терминальный статус →<br/>JobCompleted"| RS["RunStateMachine"]
    RS -->|"UnblockJob / SkipJob"| JS
    JS -->|"blocked → scheduled"| D
```

### 15.2. Определение DAG-а

```json
POST /api/runs
Idempotency-Key: …            (один ключ на весь run)
{
  "name": "nightly",
  "tasks": [
    { "key": "fetch",  "command": "./fetch.sh", "timeoutSeconds": 600 },
    { "key": "build",  "command": "make",        "timeoutSeconds": 1800, "dependsOn": ["fetch"] },
    { "key": "test",   "command": "make test",   "timeoutSeconds": 1800, "dependsOn": ["build"] },
    { "key": "lint",   "command": "make lint",   "timeoutSeconds": 600,  "dependsOn": ["fetch"] },
    { "key": "report", "command": "./report.sh", "timeoutSeconds": 60,   "dependsOn": ["test", "lint"],
      "triggerRule": "all_done" }
  ]
}
```

- **Задача** — тело `POST /api/jobs` (§7: `command`, `timeoutSeconds`, `memoryMiB`, `cpuMillis`, `retry`, `startAt`, `name`, `description`, `tags` с теми же границами) плюс `key`, `dependsOn` и `triggerRule` (`all_success` по умолчанию, `all_done`, `any_success`, `any_done`; §15.5). `name` задачи по умолчанию — её `key`.
- **Валидация до вставки** (→ `400` ProblemDetails с путём поля, например `Tasks[3].DependsOn[0]` — PascalCase, как ключи ошибок `POST /api/jobs`):
  - `key` — 1–64 символа `[a-z0-9_-]`, уникален в run-е;
  - `dependsOn` ссылается только на ключи этого run-а, без повторов и без ссылки на себя;
  - **циклов нет** — сортировка Кана: если в порядок попали не все задачи, оставшиеся образуют цикл, их ключи — в ответе;
  - 1–500 задач, до 2 000 рёбер (§13);
  - `name` run-а — как у job-а (≤ 100 символов, `JobLimits.NameMaxLength`, необязательно).
- **`priority`** (v1.59) — у run-а и у задачи: `low`, `normal`, `high`. Значение run-а получают задачи без своего (ADR-60).
- **`Idempotency-Key`** — как у `POST /api/jobs` (§5.3): `201` при создании, тот же ключ с тем же телом → `200` с этим run-ом, с другим телом → `422`. Отпечаток — SHA-256 канонической формы запроса (задачи в порядке запроса, `dependsOn` — сортированы, версия формата `1`).
- **Одна транзакция:** строка run-а, строки задач в `jobs` (корни — `scheduled` с `due_at = start_at`, остальные — `blocked` без `due_at`), рёбра, `run_tasks`, событие `RunStatusChanged(running)` через bus outbox. Сервер транзакцию не повторяет (§5.3): транзиентная ошибка → `503`, повторяет клиент с тем же ключом.
- **События создания.** API публикует одно `RunStatusChanged`, а не `JobStatusChanged` на каждую задачу: 500 событий разом переполнили бы буфер SSE-подключения (256, §13). Первое `job-updated` задачи — с её первым переходом в saga.

### 15.3. Модель данных

- **`runs`** — строка `RunStateMachine` (`RunState`): `correlation_id` (= RunId, UUIDv7), `current_state` (`running` / `succeeded` / `failed` / `canceled`), `name`, `priority` (v1.59), `idempotency_key` (уникальный, nullable), `request_hash`, `trace_parent`, `cancel_requested_at`, `created_at`, `updated_at`, `finished_at`.
- **`run_tasks`** — копия задач у saga run-а, грузится вместе со строкой run-а: `(run_id, job_id)` PK, `task_key`, `trigger_rule`, `status` (терминальный статус задачи из `JobCompleted` или `null`), `released` (команда `UnblockJob`/`SkipJob` уже отправлена). Saga run-а решает только по ней и строки `jobs` не читает: `jobs` меняет другая saga, и чтение чужой строки в чужой транзакции дало бы гонки.
- **`job_edges (run_id, parent_id, child_id)`** — PK `(parent_id, child_id)`, индекс по `(run_id)`; грузится вместе с run-ом.
- **`jobs`**: `run_id` (nullable, FK на `runs`), `task_key`, `trigger_rule`; уникальный индекс `(run_id, task_key)`. Новые состояния `blocked`, `upstream_failed` — строки, как остальные, enum в БД менять не нужно.
- `trace_parent` задач run-а — контекст `POST /api/runs` (ADR-35): трейс каждой попытки ссылается на создание run-а.

Одиночный job — это job с `run_id = null`; для него ничего не меняется.

### 15.4. Разблокировка детей

**`JobStateMachine`** (новое в M7):

```
событие UnblockJob(jobId):     blocked → scheduled, DueAt = max(StartAt, now); иначе игнорировать
событие SkipJob(jobId):        blocked → upstream_failed, FinishedAt = now;   иначе игнорировать
CancelJobRequested в blocked:  → canceled, FinishedAt = now
вход в терминальный статус при RunId != null (succeeded, failed, timed_out, out_of_memory, lost, canceled, upstream_failed):
                               Publish JobCompleted(RunId, JobId, статус)   — в общем блоке WhenEnter (§15.9)
остальные события в blocked и upstream_failed → Ignore (без `_error`)
```

**`RunStateMachine`**, событие `JobCompleted(runId, jobId, status)`, в одной транзакции со строкой run-а:

```
task = run_tasks[jobId]; task.status уже записан → игнорировать (дубль)
task.status = status
для каждого ребёнка C задачи (по job_edges):
    if C.released или C.status != null: continue
    решение = trigger_rule(C)(статусы родителей C, известные сейчас; null — родитель ещё идёт)   — §15.5
    if решение = ждать: continue
    C.released = true
    if run.CancelRequestedAt != null: continue          — отмена уже разослана (§15.6)
    if решение = запустить → Send UnblockJob(C.jobId)
    else                    → Send SkipJob(C.jobId)
у всех задач есть status → итог run-а (§15.6)
```

- **Каскад по шагу.** `SkipJob` переводит задачу в `upstream_failed`, а вход в этот терминальный статус публикует `JobCompleted` — и saga run-а решает про её детей тем же кодом. Отдельного обхода «вниз по графу» нет. Цепочка из N задач даёт N кругов через брокер (миллисекунды каждый).
- **Гонка двух родителей.** A и B — родители C, завершились одновременно, их `JobCompleted` обрабатывают разные координаторы. Оба события относятся к одной строке run-а, saga-репозиторий берёт её пессимистичной блокировкой: второй ждёт, читает свежую строку и задачи (`ReadCommitted`, задачи и рёбра — отдельными запросами, ADR-48), видит `C.released = true` и команду не шлёт. Строка run-а горячая: у run-а из сотен задач `JobCompleted` идут десятками в секунду с обоих координаторов, поэтому конфликт здесь — ожидание блокировки, а не ошибка с повтором. Повторная доставка `JobCompleted` отсекается inbox-ом, а дубль с новым `MessageId` — проверкой `task.status`. Команды идемпотентны и в `JobStateMachine`: только из `blocked`.
- **Ретраи задачи** прозрачны для DAG-а: `retrying` не терминален, дети ждут финального статуса.
- **Endpoint `run-state`:** quorum, inbox/outbox на EF Core, разбивка по `CorrelationId` = `RunId` (ADR-39), та же политика повторов, что у `job-state` (`SagaRetryPolicy`). `JobCompleted` несёт и `JobId`, и `RunId`; в `JobCorrelation` для него `CorrelationId` — `RunId`, иначе события одного run-а разошлись бы по разделам.

### 15.5. Правила запуска (trigger rules)

Правило — функция от статусов родителей, известных saga run-а сейчас (`null` — родитель ещё идёт). Она возвращает «запустить», «пропустить» (`upstream_failed`) или «ждать» и вызывается на каждое `JobCompleted` родителя, пока по ребёнку нет решения (`released`).

| Правило | Запустить | Пропустить (`upstream_failed`) | Ждать | Зачем |
|---|---|---|---|---|
| `all_success` (по умолчанию) | все родители `succeeded` | все терминальны, не все `succeeded` | кто-то ещё идёт | обычная цепочка |
| `all_done` | все терминальны, любой исход (в том числе `upstream_failed`, `canceled`) | — | кто-то ещё идёт | cleanup, отчёт, уведомление |
| `any_success` (v1.38) | хотя бы один `succeeded` — **сразу**, остальные могут ещё идти | все терминальны, ни одного `succeeded` | ни одного `succeeded`, кто-то ещё идёт | «первый успешный»: зеркальные источники, резервный путь |
| `any_done` (v1.38) | первый терминальный родитель, любой исход — **сразу** | — | — (решается на первом же `JobCompleted` родителя) | «кто первый»: таймер-сторож, ранний сигнал |
| позже: `one_failed`, `none_failed` | … | … | … | обработчики ошибок, ветки «на случай сбоя» |

- `all_*` ждут всех родителей и решают один раз; `any_*` решают по первому подходящему родителю, поэтому ребёнок может идти одновременно с другими своими родителями. Их поздние `JobCompleted` по уже решённому ребёнку ничего не меняют (`released`).
- `upstream_failed` идёт каскадом вниз: ребёнок пропущенной задачи получает «пропустить», если его правило иначе не выполнится (`all_success`; `any_success`, когда успешных родителей не осталось). `all_done` и `any_done` выполняются на любом исходе. Независимые ветки продолжают работать. Режим «fail fast» — опция на будущее.

### 15.6. Итог и отмена run-а

- **Итог.** Когда у всех задач в `run_tasks` есть статус: `canceled`, если была отмена run-а; `succeeded`, если все задачи `succeeded`; иначе `failed` — даже если `report` с `all_done` прошёл. `FinishedAt = now`, `RunStatusChanged` в outbox.
- **Отмена run-а.** `POST /api/runs/{id}/cancel` → `202`, для терминального run-а — `409`. API публикует `CancelRunRequested(runId)`. Saga run-а (только в `running`): `CancelRequestedAt = now`, `CancelJobRequested` каждой задаче без статуса — дальше обычная отмена job-а (§5.5), `blocked` → сразу `canceled`. Новых `UnblockJob` после отмены нет. Run → `canceled`, когда все задачи терминальны. Повторная отмена шлёт `CancelJobRequested` ещё раз, как у job-а.
- **Отмена одной задачи** через `POST /api/jobs/{id}/cancel` разрешена: задача `canceled`, её дети с `all_success` — `upstream_failed`, run продолжается и закончится `failed`.
- **Ручной повтор задачи (v1.39, ADR-47).** `POST /api/jobs/{id}/retry` задачи run-а → `RetryRunTask(runId, jobId, attempt, downstream)`. Saga run-а (в `running` и `failed`, без запроса отмены; иначе — игнорировать с логом):
  1. задача должна иметь в `run_tasks` статус `failed` / `timed_out` / `out_of_memory` / `lost`, иначе — игнорировать (повтор уже принят). Её `status = null` (`released` остаётся), `RetryJob(jobId, attempt)`;
  2. потомки: обход от задачи по рёбрам. Сбрасываются потомки со статусом `upstream_failed` (`downstream = skipped`) или с любым терминальным статусом (`all`); дальше обход идёт только через сброшенных. Незавершённые потомки (`blocked`, идущие) не трогаются;
  3. у всех сброшенных сначала `status = null`, `released = false`; затем в топологическом порядке — решение правила по текущим статусам родителей в `run_tasks`: `Wait` → `ResetJob(start: false)` (`blocked`); `Start` → `released = true`, `ResetJob(start: true)` (сразу `scheduled`: `any_*` может быть уже выполнено другим родителем); `Skip` → задаче возвращается прежний статус, команды нет. Одна команда на задачу: две (`ResetJob` + `UnblockJob`) могли бы обработаться в обратном порядке;
  4. run `failed` → `running`, `FinishedAt = null`, `RunStatusChanged`. Дальше обычный путь: `JobCompleted` → `UnblockJob` / `SkipJob`. Итог run-а считается заново; `taskflow.runs.finished` и `taskflow.run.duration` (от `created_at`) пишутся при каждом входе в терминальный статус.

  `downstream = all` перезапускает и успешные задачи ниже — например, `report` с `all_done`, который уже отработал на старом результате. Выбирает пользователь (§15.7).

### 15.7. API, события, UI, метрики

| Метод | Путь | Описание |
|---|---|---|
| POST | `/api/runs` | Создать run (§15.2) → `201` / `200` / `400` / `422` / `503` |
| GET | `/api/runs?status=&templateId=&limit=50&after=<id>` | Список run-ов, keyset по UUIDv7, новые сверху → `{ items, nextAfter }`; в элементе — `id`, `name`, `status`, `createdAt`, `finishedAt`, `taskCount`, `taskStatusCounts` (`{ статус: число }`) |
| GET | `/api/runs/{id}` | Run + задачи (`jobId`, `key`, `name`, `status`, `triggerRule`, `currentAttempt`, `reopens` — v1.39) + рёбра (`[parentKey, childKey]`); `404`, если нет |
| POST | `/api/runs/{id}/cancel` | `202`; `409`, если run терминальный |
| POST | `/api/jobs/{id}/retry` | Ручной повтор задачи с `downstream` (§7, §15.6), v1.39 |
| GET | `/api/jobs?runId=<id>` и `?standalone=true` | Задачи одного run-а / только job-ы без run-а (фильтры §7) |

**События.** `JobStatusChanged` получает `RunId` (nullable, последним полем с умолчанием `null`: старые читатели его пропускают) → SSE `job-updated {jobId, status, attempt, runId}`. Новое `RunStatusChanged(runId, status)` (API — при создании, saga run-а — на каждую смену статуса) → SSE `run-updated {runId, status}` в том же `/api/events/stream` (ADR-31).

**UI (§8.6):**
- **Runs** — список: статус, имя, время, задачи по статусам (полоска). Live — по `run-updated`; счётчики задач перезапрашиваются с первой страницей при `run-updated` и на `open` потока.
- **Run** — граф и боковая панель:
  - раскладка — **elkjs** (`layered`) в **Web Worker**: ленивый чанк страницы run-а несёт только `elk-api`, сам worker — готовый `elk-worker.min.js` из пакета, копируется сборкой как asset и грузится при первой раскладке; в начальный бандл не попадает (ADR-46). Позиции не хранятся: структура run-а неизменна, раскладка детерминирована и пересчитывается при открытии (§16 вопрос 14);
  - отрисовка — свой SVG: узел — имя задачи и статус, у правила не по умолчанию — ещё его короткое название (полное — в подсказке) (цвета темы, §8.1), рёбра — ломаные из раскладки; панорамирование, масштаб колесом и кнопками («Приблизить», «Отдалить», «Показать целиком») — v1.40.1: предел масштаба в пикселях экрана на единицу графа (от половины вписанного вида до 2 px/ед.), а не относительно вписанного вида; граф, который во вписанном виде нечитаем (< 0,6 px/ед.), открывается в масштабе 1:1 у левой верхней задачи; кнопки ведут масштаб плавно (200 мс, без анимации при `prefers-reduced-motion`); «Во весь экран» разворачивает граф вместе с панелью на всё окно и переводит документ в полноэкранный режим браузера — весь документ, чтобы диалоги CDK overlay оставались видны;
  - клик по узлу открывает в боковой панели ту же карточку job-а с live-логами (§8.6, Job details); над ней — условие запуска задачи коротко и именем правила из API (v1.40.1: «все успешны» `all_success`, «все завершены» `all_done`, «первый успех» `any_success`, «первый финиш» `any_done`; полная формулировка — в подсказке), родители и дети со статусами (клик переключает панель) и объяснение: `blocked` — каких родителей ждёт, `upstream_failed` — какой родитель сделал правило невыполнимым (§15.5);
  - live — `job-updated` с `runId` этого run-а и `run-updated` из общего потока событий; применяются пачками раз в кадр (§8.4), меняется только класс статуса узла, перераскладки нет. На `open` потока run перезапрашивается.
- **Run-ы создаются через API** (`curl`, скрипты) или cron-триггером (M8, §17.5); редактор — M9.
- Список Jobs по умолчанию показывает только job-ы без run-а (`standalone=true`); переключатель «и задачи run-ов» снимает фильтр. Задача в списке и в Job details ссылается на свой run.

**Метрики и трейсы (§9):** `taskflow.runs.finished{status}` и `taskflow.run.duration` (`created_at` → `finished_at`, histogram) — saga run-а при входе в терминальное состояние, до `COMMIT` (ADR-37); `taskflow.runs.submitted` — API, только `201`. Спаны: `POST /api/runs`, saga run-а — как у job-ов; задачи ссылаются на трейс создания run-а через `trace_parent` (ADR-35).

### 15.8. Дальше (после M7)

| Тема | Идея |
|---|---|
| Передача данных между задачами | С v1.41 — ресурсы в M8 (§17, ADR-49). Маленький вывод через `$TASKFLOW_OUTPUT` (≤ 64 KiB в `JobFinished`) не делаем |
| Шаблоны и редактор | С v1.44 — M9 (§18, ADR-51) |
| Расписания | С v1.41 — cron-триггеры в M8 (§17.5, ADR-50); с v1.44 триггер запускает и версию шаблона (§18.4) |
| Динамический fan-out | «map» по списку из вывода родителя: N параллельных задач |
| Ограничения | `max_parallel` на run (#336); приоритет run-ов — с v1.59 (ADR-60) |
| Метрики | критический путь run-а |

### 15.9. Что заложено в MVP

1. **Все переходы job-а — только в `JobStateMachine`.** `blocked`/`upstream_failed` добавляются туда же, команды от run-а — тоже события этой saga (ADR-45).
2. **Терминальные переходы — в одном месте state machine** (`WhenEnter` терминальных состояний): `JobCompleted` публикуется там одной строкой.
3. **Dispatcher знает только `due_at <= now()`.** DAG только выставляет `due_at` через `UnblockJob`; Dispatcher не трогаем.

---

## 16. Открытые вопросы

Не блокируют старт MVP; решаются по ходу реализации и фиксируются в следующих версиях спеки.

1. Считать ли попыткой убийство job-а при штатном shutdown воркера? (MVP: да — воркер публикует `JobFinished(failed, worker_shutdown)`; позже — отдельный результат, который не тратит попытку.)
2. ~~Нужен ли watchdog для job-ов, застрявших в `running`?~~ **Решено в v1.33 (§5.6, ADR-43):** сторож просроченных попыток в координаторе, без heartbeat-а попытки. Lease по heartbeat-ам — если понадобится ловить зависание быстрее, чем за `timeout + grace`, или зависание до `JobStarted`.
3. Вынести saga и Dispatcher из `Coordinator` в отдельный сервис, когда API и обработка событий начнут мешать друг другу при масштабировании?
4. Хранить ли `command` целиком в UI-списке или обрезать (секреты в командах)?
5. Сколько хранить `Idempotency-Key`: бессрочно вместе с job-ом (MVP) или с TTL (например, 24 ч, как у Stripe)?
6. Сделать ли `Idempotency-Key` обязательным для `POST /api/jobs` (`400` без него) или оставить необязательным?
7. ~~Поддержка MassTransit v8 (open source) заканчивается в конце 2026 года: переходить на коммерческую v9 или на другой фреймворк?~~ **Решено в v1.32 (ADR-42):** остаёмся на 8.5.13; когда вопрос возвращается — в ADR-42.
8. ~~Заполнять ли `job_attempts.started_at` из опоздавшего `JobStarted(n)` (пришёл после `JobFinished(n)`, ADR-13) без смены статуса?~~ **Решено в v1.8:** да, при `n == CurrentAttempt` в терминальном статусе (§5.2, ADR-17).
9. Как дать контейнеру воркера делегированную cgroup v2 (M1) и user namespaces + немаскированный `/proc` для bwrap (M2) с минимальными правами — в k8s (securityContext, seccomp-профиль, cgroupns, `procMount`, `hostUsers: false`)? Проверить экспериментом в M13; `privileged` — только как временная мера. **Compose, cgroup (v1.6):** `cgroup: private` + `writable-cgroups=true`, без `privileged` и capabilities. **Compose, bwrap (v1.10):** свой seccomp-профиль, `apparmor=unconfined`, `systempaths=unconfined` (ADR-21). **CI (v1.10):** cgroup через `sudo` на хосте раннера, `bubblewrap` работает через профиль `bwrap-userns-restrict` (§6.3). Открытым остаётся только k8s.
10. ~~Cancel `queued` job-а, пока живых воркеров нет~~ **Решено в v1.34 (ADR-44):** воркер перед стартом спрашивает saga (`AttemptStarting`), отменённую попытку не запускает. Было: `CancelJob` (fanout) уходит в никуда, воркер, поднявшийся позже, отмену не видит (его `worker-control-{id}` создаётся после fanout-а) и **запускает** команду — её убьёт только повторный `CancelJob` на `JobStarted` (§5.5). Нужен ли воркеру перед стартом запрос «не отменён ли job» или флаг в `RunJob`? (MVP: нет, известное ограничение.)
11. ~~Отмена, пришедшая раньше `RunJob`, на воркерах живёт TTL~~ **Решено в v1.34 (ADR-44):** ответ saga не зависит от возраста `RunJob`, запомненные отмены убраны. Было: отмена, пришедшая раньше `RunJob`, хранится на воркерах ограниченное время (TTL, §13). Если `RunJob` простоит в очереди дольше TTL (кластер долго перегружен), воркер **запустит** отменённую команду — её убьёт повторный `CancelJob` на `JobStarted` (§5.5), но побочные эффекты начала команды успеют случиться. Та же развилка, что в вопросе 10: проверка «не отменён ли job» перед стартом или флаг в `RunJob`. (MVP: нет, известное ограничение; TTL выбран с запасом.)
12. Уборка архива логов — `DELETE` порциями по `archived_at`. Если при большом потоке логов уборка станет дорогой (VACUUM, раздувание таблицы), перейти на секционирование `job_log_batches` по дню и удалять секции целиком (`DROP PARTITION`)? (MVP: `DELETE` порциями.)
13. Как раздавать UI в проде: gateway или Ingress (статика, `/api` → coordinator, HTTP/2, SSE без буферизации, локали `/ru/` и `/en/`, §8.7)? Решить не позже M13. В compose решено с v1.21: шлюз Caddy (§10.1), его правила — образец.
14. ~~Хранить ли позиции узлов DAG-а на сервере~~ **Решено в v1.37 (ADR-46):** нет, граф раскладывается при каждом открытии (elkjs в Web Worker); позиции появятся вместе с шаблонами и редактором (M9). Было: хранить ли позиции узлов DAG-а на сервере (вместе с run-ом или шаблоном) или раскладывать граф заново при каждом открытии (§15.7)?
15. ~~Нужно ли событию `job-updated` поле `runId`~~ **Решено в v1.37 (§15.7):** да, и отдельное событие `run-updated` для статуса run-а. Было: нужно ли событию `job-updated` поле `runId`, чтобы страница run-а узнавала свои job-ы без дополнительного запроса (§15.7, ADR-31)?
16. Бэкенд телеметрии в k3d: тот же `otel-lgtm` или раздельные Prometheus / Loki / Tempo / Grafana (Helm-чарты: Alertmanager, exemplars, service graph Tempo)? Решить не позже M13. ~~Где живут алерты §9~~ **Решено в v1.26 (ADR-38):** правила Prometheus в репозитории с `promtool test rules` в CI. Тот же YAML подходит для любого бэкенда: файл правил для Prometheus в `otel-lgtm` или `PrometheusRule` для kube-prometheus-stack. ~~Jaeger вместо Tempo~~ **Проверено в v1.29 (#167):** не берём. Jaeger 2.23 получал те же трейсы вторым exporter-ом коллектора (одноразовая ветка, сервисы не менялись). Его UI лучше для разбора одного трейса: Compare двух трейсов и critical path, который работает на наших асинхронных трейсах (в Grafana critical path на трейсе попытки пуст: consumer-спаны живут дольше родителя). Но в нём нет перехода трейс → логи, exemplars и метрик из трейсов, поиск по атрибуту — только внутри одного сервиса, а в k3d ему нужен Elasticsearch/OpenSearch или Cassandra; Tempo хватает PVC или MinIO. Цепочка дежурного «алерт → дашборд → exemplar → трейс → логи» остаётся в Grafana + Tempo. Открытым остаётся выбор между `otel-lgtm` и раздельными компонентами.
17. ~~Трейсы из браузера: OTel JS Web SDK (OTLP/HTTP на `/otlp`) или Grafana Faro?~~ **Решено в v1.28 (ADR-40):** OTel Web SDK, спан создаёт свой interceptor. RUM (web vitals, ошибки JS) — отдельный вопрос, когда понадобится. `EventSource` заголовки не передаёт, поэтому SSE-подключения в трейс UI не попадают.
18. ~~Почему `40001` между двумя координаторами не доходит до fault-а~~ **Решено в v1.35 (§5.1, #207):** `Handle<NpgsqlException>` в MassTransit смотрит и на `GetBaseException()`, поэтому ловит обёртку `NpgsqlExecutionStrategy`; тест повторы не считал, а fault-ы MassTransit придерживает до конца повторов. Было: почему `40001` между двумя координаторами не доходит до fault-а и не видна в `UseMessageRetry` (тест: сотни конфликтов в логах, ноль повторов и fault-ов), а до разбивки по job-у те же конфликты внутри одного координатора давали fault-ы (§5.1, ADR-39)? Пока это наблюдение, а не гарантия: тест на два координатора фиксирует его и упадёт, если поведение изменится. **Приёмка M5 (v1.29):** на живом стенде (2 координатора) `JobFinished` обычного `echo hi` столкнулся с `JobStarted` на другом координаторе. Исключение — `InvalidOperationException` EF («likely due to a transient failure») с `PostgresException 40001` внутри, на `SELECT … FOR UPDATE` строки `jobs`. `UseMessageRetry` его повторил (`R-RETRY` в логах координатора), и job дошёл до `succeeded`; fault-ов не было. Значит, повторы бывают, хотя фильтр повторов ловит `NpgsqlException` и `DbUpdateException`, а не эту обёртку. Вопрос сужается: как фильтр совпадает с обёрткой (смотрит ли MassTransit на `InnerException`) и почему в тесте повторов не видно.
19. Нужны ли одиночные job-ы, если run из одной задачи делает то же самое? (Предложил владелец 2026-12-30; **решаем в M12**, при редизайне UI.) За отказ: одно понятие вместо двух, один список, одна форма. Против: на одиночных job-ах держатся `POST /api/jobs`, список Jobs, New job, повтор, триггер вида job и приёмочные сценарии M1–M3 в CI; каждой простой задаче добавился бы экземпляр saga run-а и лишние сообщения. Бэкенд и так общий (задача run-а — тот же `JobState` и `JobStateMachine`), поэтому дешевле объединить только UI: один список «Запуски», где одиночный job показан как run из одной задачи, а API оставить.
20. ~~«Держать песочницу при ошибке»: статус job-а, `JobFinished`, таймаут, сторож, ретраи, DAG, остановка воркера?~~ **Решено в v1.57 (§19.6, ADR-58):** job заканчивается сразу, `JobFinished` не ждёт; хранится только последняя попытка, вне слотов воркера; остановка воркера и ручной повтор удаляют песочницу.

---

## 17. Ресурсы и расписания — M8

> С v1.41. Веха M8 (§12): ресурсы — файлы и каталоги, которые job получает на вход и оставляет на выходе, в том числе передача вывода от родителей к детям в run-е; cron-триггеры. Шаблоны run-ов и редактор — M9. Маленький вывод через `$TASKFLOW_OUTPUT` (≤ 64 KiB, §15.8 до v1.41) не делаем: его заменяют ресурсы.

### 17.1. Ресурс

**Ресурс** — неизменяемый набор файлов в объектном хранилище (S3 API, сервер — SeaweedFS; ADR-49), всегда один архив `tar` (v1.43): один файл, каталог или несколько файлов и каталогов вместе — для пользователя это одно и то же. Однажды записанный, он не меняется: повтор попытки, ручной повтор (ADR-47) и `downstream = all` читают ровно те же байты, а воркер кеширует архивы по `sha256` (v1.51, §17.2).

| Поле | Что |
|---|---|
| `id` | UUIDv7; ключ объекта в бакете — `resources/<id>` |
| `name` | ≤ 100 символов: задаёт пользователь при загрузке (по умолчанию — имя первого выбранного файла или каталога), у вывода job-а — имя выхода |
| `files` | пути файлов внутри архива (относительные, ≤ 255 символов, до 10 000), известны с создания (загрузка) или из `JobFinished` (выход); по ним проверяются конфликты входов (§17.2). Поля `kind` нет (v1.43) |
| `size`, `sha256` | размер и хеш объекта как он лежит в хранилище; известны, когда ресурс `ready` |
| `status` | `pending` (место выделено, байтов ещё нет) → `ready`; `failed` — загрузка не удалась |
| `createdBy` | кто создал: `{ kind: "user" }` — загрузка через API (с авторизацией появится id пользователя) или `{ kind: "job", jobId, attempt, output }` — выход попытки; `runId` и `taskKey` берутся через job |
| `createdAt`, `expiresAt` | срок хранения: `ttlDays` при создании (1–365, по умолчанию 7); у вывода job-а — 7 дней |

- **Таблица `resources`:** колонки выше; `created_by_kind` (`user` / `job`), `created_by_job_id`, `created_by_attempt`, `output_name` — у `job` все три заполнены, у `user` пусты (check constraint). Индексы: `(created_by_job_id, created_by_attempt)`, `(expires_at)`.
- **Уборка** (как архива логов, §5.1): `DELETE` порциями ресурсов с `expires_at < now`, на которые не ссылается ещё не запущенная задача (`job_inputs` ниже, job в `blocked` / `scheduled` / `queued` / `retrying`); затем удаление объекта из бакета. Объект удаляется после строки: сирота в бакете хуже не делает, а ссылка без объекта сломала бы запуск. Идемпотентна, её выполняют все координаторы.
- **Лимиты (§13):** ресурс ≤ 1 GiB и ≤ 10 000 файлов; до 16 входов и до 8 выходов на job.
- **Ресурсы до v1.43** (файлы без `tar` и каталоги без списка файлов) миграция помечает `expires_at = now`; их удалит уборка.

### 17.2. Вход и выход job-а

Тело `POST /api/jobs` и задачи `POST /api/runs` получает два поля:

```json
"inputs":  [{ "resourceId": "01a2…", "path": "data/raw.csv" }],
"outputs": [{ "name": "dist", "path": "dist" }, { "name": "report", "path": "reports/junit.xml" }]
```

- `path` — относительно рабочего каталога попытки (§6.3), без `..`, без абсолютных путей, ≤ 255 символов.
  - **У входа** `path` — каталог, в который распаковывается архив, по умолчанию `inputs` (v1.43): файл `a.txt` и каталог `site/` ресурса окажутся в `inputs/a.txt` и `inputs/site/…`. Несколько входов могут распаковываться в один каталог. **Конфликт** — два входа дают один и тот же файл или файл одного входа совпадает с каталогом другого (`inputs/x` и `inputs/x/y`) — проверяется при создании по `files` ресурсов: `422` с путём конфликта.
  - **У выхода** `path` — файл или каталог после команды; он не пересекается ни с одним каталогом входа (каталоги входов только на чтение). В архив выхода файл или каталог попадает **под своим именем** (`out/report.txt` → `report.txt`, `dist` → `dist/…`), поэтому имена последних частей путей выходов в job-е уникальны (v1.43).
- `inputs` ссылаются на ресурсы в статусе `ready`; иначе `422`. Ссылки job-а — в таблице **`job_inputs`** `(job_id, path)` PK, `resource_id`, `parent_key`, `output_name`; грузятся вместе с job-ом в saga (`AsSplitQuery`, ADR-48): по ней уборка видит, что ресурс ещё нужен, а UI — откуда вход.
- `outputs` — имена `[a-z0-9_-]{1,64}`, уникальные в job-е; объявления хранятся в `jobs.outputs` (`jsonb`, `not null default '[]'`). `inputs` и `outputs` — в отпечатке `Idempotency-Key` (версия формата `3`) и в ответе `GET /api/jobs/{id}` (у выхода — ресурс текущей попытки или `null`); в списке и ответе `POST` их нет, как `attempts` (v1.42.1).
- **Воркер до старта команды** скачивает входы по presigned URL (ниже), проверяет `sha256` и распаковывает каждый архив в каталог своего входа (без `..`, без ссылок наружу, существующий файл не перезаписывается). В песочнице каталоги входов — только на чтение (`--ro-bind`). Скачивание ограничено `Resources:DownloadTimeout` (§13), а не `timeoutSeconds`. Не скачалось или хеш не совпал — `AttemptLost`: дальше обычные `retryOn` (по умолчанию `lost` — ретрай). Файлы при распаковке столкнулись (возможно только со входом от родителя: его файлы известны лишь после родителя) — попытка `failed` с причиной, команда не запускается: повтор не поможет (v1.43).
- **Кеш на воркере (v1.51, ADR-55).** Воркер хранит скачанные архивы как `<sha256>.tar` в `Resources:CacheRoot` и распаковывает их для каждой попытки заново. Вход с известным `sha256` берётся из кеша без обращения к хранилищу.
  - Архив скачивается в `<sha256>.part` и получает своё имя (`rename`) только после проверки `sha256`: недокачанный или испорченный файл в кеш не попадает.
  - Одновременные попытки с одним входом скачивают его один раз: остальные ждут. Если скачивающую попытку отменили или она упала, следующая ожидающая качает сама по своему URL.
  - Место резервируется до скачивания по `Content-Length`, поэтому предел не превышается и во время загрузки. Не хватает места — удаляются давно не использованные архивы. Архив, который держит идущая распаковка, не удаляется: после распаковки попытке он не нужен.
  - Не освободить достаточно (архив больше предела, всё остальное занято) — вход скачивается мимо кеша, в рабочий каталог попытки, как до v1.51.
  - Рестарт контейнера кеш переживает. На старте воркер удаляет `.part`, поднимает список файлов (давность — по времени изменения файла) и ужимает кеш до предела; `sha256` каждого файла проверяется при первом использовании, испорченный скачивается заново.
- **`$TASKFLOW_INPUTS`** — путь к JSON-файлу (`<workdir>/.taskflow/inputs.json`, только на чтение) со списком входов: `path` (каталог распаковки), `resourceId`, `name`, `files`, `sha256`, а у входов от родителей — `parentKey`, `output`, `parentStatus`. Так ребёнок `all_done` видит, что родитель упал или вывода не оставил.
- **После команды** (`succeeded`, `failed`, `timed_out`, `out_of_memory`; не после отмены, остановки shutdown-ом, self-fencing-а и `StopAttempt`) воркер пакует каждый существующий выход в `tar` под его именем (символическая ссылка — выход `failed`; больше 10 000 файлов — `failed`) и загружает по presigned PUT; отсутствующий выход — не ошибка, ресурс остаётся `pending` и удаляется уборкой. Загрузка ограничена `Resources:UploadTimeout`; ошибка загрузки не меняет результат попытки, ресурс получает `failed`, у выхода в карточке — причина.
- **Чей вывод хранится:** последней попытки, при любом её результате (отчёт упавших тестов нужен `report` с `all_done`). Когда job получает следующую попытку (ретрай или ручной повтор), выходы прежней попытки получают `expires_at = now` — их удалит уборка, если на них не ссылается не запущенная задача.

### 17.3. Хранилище и доступ (ADR-49)

- **SeaweedFS** в compose (`storage`, том `storage_data`, `weed server -s3 -master.telemetry=false`), бакет `taskflow` создаёт Migrator. Ключи S3 — `S3_ACCESS_KEY` / `S3_SECRET_KEY` из `.env`; SeaweedFS берёт их из `AWS_ACCESS_KEY_ID` / `AWS_SECRET_ACCESS_KEY` и заводит по ним admin-идентичность, анонимный доступ закрыт (v1.41.2). Ключи есть только у координатора и Migrator-а (`Storage:Endpoint`, `Storage:AccessKey`, `Storage:SecretKey`, `Storage:Bucket`); клиент — AWSSDK.S3 в `TaskFlow.Persistence/Storage` (`IObjectStorage`).
- **Порты в compose:** S3 — `8333`; UI master-а (`9333`) и filer-а (`8888`, браузер файлов, бакеты в `/buckets/`) — только на `127.0.0.1`: у filer-а нет авторизации, через него объекты читаются и удаляются в обход ключей S3.
- **Readiness координатора** включает хранилище: без доступного бакета `/healthz/ready` → `503`. Migrator повторяет только транзиентные ошибки хранилища (сеть, `5xx`); неверные ключи — сразу ошибка.
- **Воркеру ключи не нужны.** Ответ saga на `AttemptStarting` (`Start`, ADR-44) несёт presigned URL: `GET` для каждого входа и `PUT` для каждого объявленного выхода. Строки ресурсов-выходов (`pending`) saga создаёт в той же транзакции, где разрешает старт. URL живут `timeoutSeconds + Resources:AttemptTransferWindow` (25 мин: скачивание 10 + загрузка 10 + 5 запаса, §13; v1.42.1). Повторный `AttemptStarting` того же воркера получает те же ресурсы-выходы: уникальный индекс `(created_by_job_id, created_by_attempt, output_name)` у ресурсов job-ов. Список файлов выхода до загрузки пуст, настоящий приходит в `JobFinished`. Отменённая или устаревшая попытка URL-ов не получает.
- **Fail-open (ADR-44) только для job-а без входов и выходов.** Если saga не ответила за `StartCheckTimeout`, job с `inputs` или `outputs` не стартует: URL-ов нет — `AttemptLost`.
- **`JobFinished`** несёт для каждого загруженного выхода `files`, `size` и `sha256`; saga сверяет их с объектом (`HeadObject`: размер, а если хранилище знает checksum — и его) и переводит ресурс в `ready` или `failed` в той же транзакции, что и результат попытки. Выход без строки в `JobFinished` получает `expires_at = now` (v1.42.1).
- **Браузер и `curl` — напрямую в хранилище** (v1.42), байты мимо координатора:
  - `POST /api/resources` с `name`, `files`, `size` и `sha256` (hex) архива → `201` с ресурсом (`pending`) и инструкцией загрузки `{ url, method: "PUT", headers: { "x-amz-checksum-sha256": … }, expiresAt }`; URL подписан на `Storage:PublicEndpoint` (в compose — `http://localhost:8080`, шлюз пропускает `/taskflow/*` в `storage:8333`, не меняя ни путь, ни `Host`);
  - клиент делает PUT с этим заголовком; хранилище проверяет `sha256` и отвергает другие байты (`400 BadDigest`), без заголовка подпись не сходится (`403`). Поэтому две одновременные загрузки одного ресурса пишут одни и те же байты, захват загрузки не нужен;
  - `POST /api/resources/{id}/complete` — координатор читает размер и checksum объекта (`HeadObject`) и переводит ресурс в `ready`; объекта нет — `409`; не совпало — `failed` и объект удаляется (`422`); повторный `complete` готового — `200`;
  - `GET …/content` — `302` на presigned GET (с `Content-Disposition`, всегда `<name>.tar`);
  - URL подписан на хост, который видит клиент: открытый по другому адресу шлюз (`127.0.0.1:8080` вместо `localhost:8080`) подпись не пройдёт.

### 17.4. Передача вывода в run-е

- **По умолчанию ребёнок получает выходы всех родителей:** архив каждого выхода распаковывается в `inputs/<parentKey>/` (v1.43): выход `report` с путём `out/report.txt` у родителя `test` — это `inputs/test/report.txt`, выход `dist` (каталог) — `inputs/build/dist/…`. Имена последних частей путей выходов в задаче уникальны (§17.2), поэтому выходы одного родителя не сталкиваются. Поле задачи `parentOutputs`: `"all"` (умолчание), `"none"` — ничего, или список `["build", "test.report"]` — весь родитель или один его выход.
- **Путь данных** — по командам ADR-45, без чтения чужих строк:
  - `JobCompleted(runId, jobId, status, Outputs)` — id `ready`-ресурсов последней попытки по именам;
  - saga run-а пишет их в `run_task_outputs (run_id, job_id, output_name, resource_id)`;
  - `UnblockJob(jobId, Inputs)` и `ResetJob(..., Inputs)` (`Start = true`) несут входы от родителей по правилу `parentOutputs`; `JobStateMachine` пишет их в `job_inputs` вместе с собственными `inputs` задачи;
  - объединённый список входов и объявленные выходы с URL воркер получает в `AttemptStartDecision` (§17.3); в `RunJob` — только флаг `UsesResources` (v1.42.2): если saga не ответила, воркер по нему понимает, что fail-open ADR-44 нельзя, и сообщает `AttemptLost`. Без флага (старые сообщения, job без ресурсов) — fail-open как раньше.
- **Неполный список — норма.** При `all_done` / `any_*` у части родителей вывода может не быть (упал до записи, `upstream_failed`, `canceled`): ребёнок получает то, что есть, и видит остальное в `$TASKFLOW_INPUTS` — запись с `path`, `parentKey`, `output`, `parentStatus` и `resourceId: null`, файла по пути нет (v1.42.3). Родители, которые к разблокировке ещё не завершились (возможно при `any_*`), во входы не попадают: у них нет ни вывода, ни итогового статуса.
- **Хранение (v1.42.3).** `run_task_outputs` создаются вместе с run-ом — строка на каждый объявленный выход задачи, `resource_id` пуст до `JobCompleted`; `JobCompleted.Outputs` — только `ready`-ресурсы текущей попытки. Правило ребёнка — `run_tasks.parent_outputs` (`null` — все, пустой массив — ничего). Повтор задачи (ADR-47) очищает выходы её и сброшенных задач. `GET /api/runs/{id}` отдаёт у задачи `outputs: [{ name, resourceId }]`.
- **Ручной повтор (ADR-47).** Новая попытка родителя даёт новые ресурсы; сброшенные дети (`ResetJob`) получают их при разблокировке. Не сброшенные дети остаются со входами, с которыми выполнились.
- **Валидация `POST /api/runs`:** `parentOutputs` ссылается только на родителей задачи и их объявленные `outputs`; файлы собственных `inputs` задачи не попадают в `inputs/<parentKey>/<имя выхода>` выбранных выходов, выходы задачи не пересекаются с `inputs/<parentKey>` (v1.43). Конфликт с файлами, которые родитель создаст, виден только воркеру (§17.2).

### 17.5. Расписания (cron, ADR-50)

**Триггер** хранит расписание и то, что запускать: тело `POST /api/jobs` или `POST /api/runs`, а с v1.44 — ссылку на шаблон (`kind = template`, §18.4).

| Поле | Что |
|---|---|
| `cron` | 5 полей (`мин час день месяц день_недели`), без секунд; разбор — Cronos |
| `timeZone` | IANA (`Europe/Moscow`), по умолчанию `UTC` |
| `overlap` | `skip` (умолчание) — не запускать, пока предыдущий запуск этого триггера не терминален; `allow` — запускать |
| `job` / `run` | тело создания, проверяется так же, как в `POST /api/jobs` / `POST /api/runs` |
| `paused` | пауза: срабатываний нет, `next_fire_at` не считается |

- **Таблицы:** `triggers` (поля выше, `next_fire_at`, `last_job_id` / `last_run_id`) и `trigger_fires` (`trigger_id`, `scheduled_at`, `fired_at`, `outcome`: `created` / `skipped_overlap` / `failed`, `job_id` / `run_id`, `missed` — сколько срабатываний пропущено до этого).
- **Ровно один запуск при нескольких координаторах** — как Dispatcher (§5.4): цикл `SELECT … WHERE next_fire_at <= now AND NOT paused … FOR UPDATE SKIP LOCKED LIMIT n`. В одной транзакции: создание job-а или run-а тем же кодом, что API, с `Idempotency-Key = trigger:<id>:<scheduled_at>` (§5.3), строка `trigger_fires`, новый `next_fire_at`. Транзакция повторяется на `40001` целиком.
- **Пропуски.** После простоя за все пропущенные срабатывания — **один** запуск сразу, затем обычное расписание; число пропущенных — в `trigger_fires.missed` и метрике.
- **Летнее время** (как в Cronos): срабатывание в несуществующий час переносится на первый момент после перехода; в двойной час — одно срабатывание, в первом вхождении.
- **Минимальный интервал** — 1 минута; до 100 триггеров (§13), сто первый — `422`.
- **Уточнения (v1.43.1):**
  - догоняющее срабатывание после простоя получает `scheduled_at` первого пропущенного — значение `next_fire_at` из заблокированной строки, поэтому повтор транзакции даёт тот же `Idempotency-Key`; `missed` — сколько срабатываний было после него и до текущего момента; следующее `next_fire_at` считается от текущего момента;
  - в теле `job` (и в задачах `run`) триггера `startAt` запрещён (`400`): время запуска задаёт расписание;
  - не удалось создать запуск (вход удалён или просрочен, тело больше не проходит проверку) — строка `trigger_fires` с `outcome = failed` и причиной в `error`, расписание идёт дальше; расписание, которое перестало разбираться, ставит триггер на паузу;
  - `overlap: skip` смотрит на последний запуск триггера (`last_job_id` / `last_run_id`): не терминальный — `skipped_overlap`;
  - `PUT` заменяет триггер целиком и пересчитывает `next_fire_at` от текущего момента; `resume` — тоже, пропуски на паузе не считаются;
  - удаление триггера удаляет его `trigger_fires`, а у созданных job-ов и run-ов обнуляет `trigger_id`;
  - цикл — `Triggers:TickInterval` (1 с) и до `Triggers:MaxFiresPerTick` (100) срабатываний за шаг, по одному срабатыванию в транзакции.

### 17.6. API, UI, метрики

| Метод | Путь | Описание |
|---|---|---|
| POST | `/api/resources` | Создать ресурс: `{ name, files, size, sha256, ttlDays }` → `201` с ресурсом (`pending`) и инструкцией загрузки (v1.42; `files` вместо `kind` — v1.43) |
| POST | `/api/resources/{id}/upload` | Новая инструкция загрузки, пока ресурс `pending`; иначе `409` (v1.42) |
| POST | `/api/resources/{id}/complete` | Проверить загруженное (`HeadObject`) → `200` `ready`; не загружено — `409`; не совпало — `422`, `failed` (v1.42) |
| GET | `/api/resources?createdBy=user\|job&jobId=&q=&status=&limit=&after=` | Список, новые сверху, keyset по UUIDv7; `q` — подстрока имени без учёта регистра, `status` — `pending\|ready\|failed` (v1.42.4) |
| GET | `/api/resources/{id}` | Ресурс; `GET …/content` — `302` на presigned GET (v1.42) |
| DELETE | `/api/resources/{id}` | `204`; `409`, если ресурс — вход не запущенной задачи |
| POST/GET/PUT/DELETE | `/api/triggers[/{id}]` | CRUD триггеров; `GET` — с ближайшими 5 срабатываниями |
| POST | `/api/triggers/{id}/pause`, `/resume` | Пауза и возобновление |
| POST | `/api/triggers/preview` | `{ cron, timeZone }` → `{ nextFires }` — ближайшие 5 срабатываний; неверные поля — `400` по `Cron` / `TimeZone`; ничего не сохраняет (v1.43.2) |
| GET | `/api/triggers/{id}/fires?limit=&after=` | История срабатываний |

- Job в ответах получает `inputs` (с `parentKey` / `output`) и `outputs` (объявления и ресурсы последней попытки со статусом).
- **UI:** страница «Ресурсы» (список, поиск по имени, «Добавить ресурс», скачивание, удаление; v1.43: в окне «Добавить ресурс» выбираются один или несколько файлов и каталогов, задаются имя и срок хранения, всё уходит одним `tar` — файлы в корне архива, каталоги под своими именами; тип ресурса в UI не показывается; v1.42.4: SHA-256 считается потоком в Web Worker библиотекой hash-wasm — память не растёт с размером файла; каталог упаковывается в tar в том же worker-е, файлы идут частями Blob без копирования; загрузки живут вне страницы и не обрываются при переходе; отмена или ошибка удаляют `pending`-ресурс); в Job details — входы и выходы со ссылками; в New job — выбор входов и объявление выходов; страница «Расписания» (список, форма, ближайшие срабатывания, история, пауза; v1.43.2: форма зовёт `POST /api/triggers/preview` через 300 мс после ввода cron или пояса и показывает 5 ближайших срабатываний в местном времени или ошибку поля — разбор тот же, что у цикла (Cronos), своего парсера cron в браузере нет; тело job-а — та же форма, что New job, без блока «Запуск»; тело run-а — JSON `POST /api/runs`; с v1.44.3 новый триггер вида run в UI не создаётся — набор задач по расписанию запускается шаблоном, а JSON остаётся только у уже сохранённых run-триггеров; API `run` не меняется); у job-а и run-а, созданных триггером, — ссылка на него.
- **Метрики:** гейджи из Postgres (v1.42, как §9) — `taskflow.resources{status, created_by}`, `taskflow.resources.size{status, created_by}` (байты; у `pending`-загрузки — объявленный размер), `taskflow.resources.cleanup_lag` (сколько ждёт уборки самый старый просроченный); `taskflow.resources.transfers{direction, outcome}` и `taskflow.resources.transfer.bytes` (воркер; v1.51 — только настоящие передачи, без попаданий в кеш), `taskflow.resources.cache.lookups{outcome}` (`hit` / `miss` / `bypass` — скачан мимо кеша) и `taskflow.resources.cache.size` (байты, вместе с идущими скачиваниями; v1.51), `taskflow.triggers.fires{outcome}`, `taskflow.triggers.missed` (координатор).


## 18. Шаблоны и редактор — M9

> С v1.44. Веха M9 (§12): шаблоны run-ов с версиями и параметрами (ADR-51), запуск из шаблона руками и по cron, редактор графа в UI. До v1.44 — набросок в §15.8.

### 18.1. Шаблон и версия

| Поле | Что |
|---|---|
| `id` | UUIDv7 шаблона |
| `name`, `description` | имя ≤ 100 символов, уникально без учёта регистра (`409`); описание ≤ 2000; меняются без новой версии (`PATCH`) |
| `latestVersion` | номер последней версии |
| версия: `version` | 1, 2, 3… внутри шаблона; неизменяема |
| версия: `definition` | тело `POST /api/runs` (§15.2) без `name`: задачи, `dependsOn`, `triggerRule`, `parentOutputs`, `inputs`, `outputs`, таймауты и ретраи; проверяется при сохранении тем же кодом, что `POST /api/runs` (`400` по полям `Definition.*`, `422` для недоступных ресурсов-входов) |
| версия: `params` | `[{ name, description, default, required }]`: `name` — `[a-z][a-z0-9_]{0,31}`, уникально; `default` — строка или `null`; `required` без `default` |
| версия: `layout` | позиции узлов `{ taskKey: { x, y } }` в единицах графа; ключи — задачи версии; узел без позиции раскладывает elkjs при открытии |
| версия: `createdAt`, `note` | когда и короткая заметка к сохранению (≤ 200, необязательна) |

- **Таблицы:** `templates (id, name, description, latest_version, created_at, updated_at)`, `template_versions (template_id, version, definition jsonb, params jsonb, layout jsonb, note, created_at)`, PK `(template_id, version)`; уникальный индекс `lower(name)`.
- **Новая версия:** `POST …/versions` с `baseVersion`; если `baseVersion ≠ latest_version` — `409` с номером последней. Сохранение без изменений тоже создаёт версию (сравнение определений не делаем).
- **Архив вместо удаления (v1.46):** `DELETE` не удаляет шаблон, а ставит `archived_at` (повторный `DELETE` — тоже `204`); `409`, пока на него ссылается триггер. Архивный шаблон и все его версии читаются как раньше — ссылки из run-ов («Шаблон vN») всегда открываются; запуск и новая версия — `409`, триггер на него — `400` по `Template.TemplateId`; копировать можно. Имя уникально только среди активных (частичный уникальный индекс `where archived_at is null`): имя архивного свободно для нового шаблона; `POST …/restore` возвращает шаблон, если его имя не занято (иначе `409` — сначала переименовать, `PATCH` архивного разрешён). Настоящего удаления нет: run-ы ссылаются на шаблон по id без внешнего ключа.

### 18.2. Параметры

- **Запуск** передаёт `params: { имя: значение }`: неизвестное имя — `400`; не передан обязательный без умолчания — `400`; остальные берут `default`. Значение — строка ≤ 1000 символов без `\0`.
- **В процесс** каждой задачи run-а — переменная `TASKFLOW_PARAM_<имя>` (имя как объявлено) рядом с `TASKFLOW_JOB_ID` и `TASKFLOW_ATTEMPT` (§6.3). Текст команды не меняется (ADR-51): `git checkout "$TASKFLOW_PARAM_branch"`.
- **Параметры job-а и задачи (v1.45):** тело `POST /api/jobs`, задача `POST /api/runs` и задача в определении шаблона принимают `params: { имя: значение }` — те же правила имени и значения, до 32; `400` по `Params.<имя>`. У одиночного job-а это и есть его параметры. У задачи run-а из шаблона итог — параметры шаблона (после умолчаний), поверх которых значения задачи: **одноимённое значение задачи главнее**, но только в этой задаче. Форма запуска шаблона пишет у такого параметра, в каких задачах он задан своим значением. `params` входят в отпечаток `Idempotency-Key` (у job-а — версия формата `4`, у run-а — поле задачи).
- **Хранение:** `runs.params` и `jobs.params` (`jsonb`, `{}` у job-ов без параметров; у задачи — итог после слияния); `RunJob` получает `Params` последним полем со значением по умолчанию `null` (старые читатели пропускают). Ручной повтор задачи (ADR-47) берёт те же значения.
- **Ответы API:** `params` у run-а и у job-а (`GET` по id), в списках — нет.

### 18.3. API

| Метод | Путь | Описание |
|---|---|---|
| GET | `/api/templates?q=&archived=&limit=50&after=<id>` | Список: `id`, `name`, `description`, `latestVersion`, `taskCount`, `updatedAt`, `archivedAt`; новые сверху, keyset; `q` — по имени; по умолчанию активные, `archived=true` — архивные (v1.46) |
| POST | `/api/templates` | `{ name, description?, definition, params?, layout?, note? }` → `201` с версией 1 |
| GET | `/api/templates/{id}` | Шаблон и его последняя версия целиком |
| PATCH | `/api/templates/{id}` | `{ name?, description? }`: не переданное поле не меняется, `description: ""` очищает описание (v1.44.1); имя занято — `409` |
| DELETE | `/api/templates/{id}` | В архив (v1.46): `204`; `409`, если есть триггер |
| POST | `/api/templates/{id}/restore` | Из архива: `200` с шаблоном; `409`, если имя занято активным шаблоном |
| GET | `/api/templates/{id}/versions` | Версии: `version`, `createdAt`, `note`, `taskCount`, новые сверху |
| GET | `/api/templates/{id}/versions/{version}` | Версия целиком |
| POST | `/api/templates/{id}/versions` | `{ baseVersion, definition, params?, layout?, note? }` → `201`; `409`, если база устарела |
| POST | `/api/templates/{id}/runs` | `{ version?, params?, name?, priority? }` + `Idempotency-Key` → как `POST /api/runs` (`201` / `200` / `400` / `422` / `503`); версия по умолчанию — последняя, имя run-а по умолчанию — имя шаблона |

- **Run из шаблона** создаётся тем же `RunService`, что `POST /api/runs`; у run-а — `templateId`, `templateVersion`, `params`. Отпечаток `Idempotency-Key` — шаблон, версия, параметры, имя и `priority`, если он пришёл (v1.59).
- **Страница run-а** раскладывает граф по `layout` версии, если позиции есть у всех задач; иначе — elkjs, как в §15.7.
- **Run-ы шаблона** (v1.44.2): `GET /api/runs?templateId=<id>` — тот же список, только run-ы из этого шаблона (индекс `(template_id, correlation_id)`); страница шаблона показывает последние 10.

### 18.4. Триггер шаблона

- **Третий вид триггера** (§17.5): `kind = template`, тело `{ templateId, version, params, priority }` (`priority` — с v1.59, необязательный); `version: null` — последняя на момент срабатывания.
- **Проверка при создании и `PUT`:** шаблон и версия есть, параметры подходят версии (для `null` — последней) — иначе `400` по полям `Template.*`. При срабатывании версия могла смениться: параметры не подходят — срабатывание `failed` с причиной, расписание идёт дальше (как §17.5, v1.43.1).
- **Ключ идемпотентности** тот же — `trigger:<id>:<scheduled_at>`; `overlap: skip` смотрит на последний run триггера.

### 18.5. UI

- **«Шаблоны»** (меню): список с поиском; страница шаблона — версия (выбор), граф версии только для просмотра по её позициям (во весь экран — как на странице run-а), параметры, «Запустить», «Изменить», «Копировать» (v1.44.3: редактор с этой версией под именем «<имя> (копия)», сохраняется новым шаблоном v1), «Расписание» (форма триггера с видом «шаблон»), run-ы из шаблона.
- **Запуск:** диалог с формой параметров (обязательные отмечены, умолчания подставлены), имя run-а; после создания — страница run-а.
- **Редактор** (`/templates/new`, `/templates/:id/edit`) — свой SVG поверх графа run-а (ADR-46, ADR-51):
  - узлы перетаскиваются (позиция — по сетке 8 единиц); «Добавить задачу» ставит узел в видимую область;
  - ребро тянется мышкой от «порта» справа у родителя к узлу-ребёнку; ребро, дающее цикл или дубль, не создаётся (подсказка у курсора); ребро и узел удаляются кнопкой в панели и клавишей `Delete`;
  - клик по узлу открывает панель: ключ задачи (уникален), правило запуска, `parentOutputs`, и форма New job без блока «Запуск» (`JobSpecForm`, как у триггера, §17.6);
  - параметры версии — отдельная панель (имя, описание, умолчание, обязательный);
  - «Разложить» — elkjs по текущим рёбрам; «Сохранить» — новая версия с заметкой; ошибки сервера (`Definition.Tasks[3].Command` и т. п.) — узел подсвечивается, задача выбирается, сообщения стоят в её панели списком (v1.44.2: у каждой задачи своя форма, а сервер возвращает ошибки всего определения одним ответом); ошибки, которые форма видит сама (ключ, пустая команда, таймаут), — у поля до отправки; уход с несохранёнными изменениями спрашивает подтверждение;
  - клавиатура: Tab по узлам, стрелки двигают выбранный узел, `Enter` открывает панель (§8.4 доступность); зависимости задачи можно отметить флажками «Зависит от» в её панели (v1.44.2);
  - несколько задач (v1.44.3): Shift/Ctrl/⌘ + клик добавляет или убирает задачу, Shift + рамка по пустому месту выбирает область, Ctrl/⌘ + A — все; перетаскивание и стрелки двигают выбранные вместе, `Delete` удаляет их с рёбрами, панель показывает их число;
  - копирование (v1.50): Ctrl/⌘ + C и Ctrl/⌘ + V копируют выбранные задачи со всеми данными. Ключ копии — `<ключ>-copy`, `-copy-2`, …; к имени job-а, если оно есть, добавляется «(копия)». Рёбра внутри группы повторяются между копиями, внешние родители остаются, дети оригинала на копию не переключаются. Буфер живёт в памяти вкладки: вставить можно и в другой шаблон, родители, которых там нет, отбрасываются;
  - рёбра (v1.44.3): кривые Безье; у каждого ребра своя точка выхода и входа на стороне узла по порядку другого конца, рёбра одного родителя не сливаются; рёбра задачи под курсором или выбранной подсвечены, остальные приглушены; редактор занимает высоту окна, прокручивается только панель.
- **Run** из шаблона показывает ссылку на шаблон и версию и значения параметров; **Job details** — параметры задачи.

- **Приоритет** (v1.60, ADR-60). Высокий и низкий показываются стрелкой и словами, а не только цветом; обычный не выделяется.
  - Редактор: приоритет run-а — над графом, у задачи — в её форме. Новая задача берёт приоритет run-а, и список так и пишет: «как у run-а (высокий)».
  - Страница шаблона: приоритет версии — в заголовке, у задачи — свой или «как у run-а».
  - Диалог запуска и форма расписания: по умолчанию «как в шаблоне», можно выбрать другой. Диалог перечисляет задачи со своим приоритетом: выбор на них не действует.
  - Страница run-а и страница расписания: приоритет в заголовке, если он не обычный.

### 18.6. Метрики

`taskflow.templates.runs{source = api | trigger}` — run-ы, созданные из шаблонов (только `201`).

## 19. Терминал попытки — M10

> С v1.47. Веха M10 (§12), после слотов: слоты меняют учёт попыток на воркере, а job, оставленный для отладки, перестаёт занимать воркер целиком. Решение — ADR-52. Детали уточняются при реализации.

### 19.1. Что это

- Кнопка «Терминал» у `running` job-а открывает bash **рядом с командой**, в той же песочнице: те же процессы, рабочий каталог, `/tmp`, `PATH`, `HOME` и `TASKFLOW_*`. Типичный приём — `sleep infinity` в нужном месте команды.
- К stdin и stdout самой команды терминал не подключается (ADR-52).
- Терминал не продлевает таймаут и не удерживает попытку: команда завершилась — сеанс закрыт. Shell живёт в cgroup попытки, поэтому делит с командой её лимиты памяти и CPU (M10).

### 19.2. Воркер

- **Вход.** Обёртка `sh`, как у команды (§6.3), пишет свой PID в `cgroup.procs` листа `terminal` в cgroup попытки (v1.58, §6.3) и делает `exec` в `nsenter`: user, mount и PID namespace песочницы, рабочий каталог попытки, `bash -i`. Цель `nsenter` — процесс **внутри** песочницы, а не внешний процесс `bwrap`: тот остаётся в namespace-ах воркера.
- **Два шага `nsenter` (v1.54).** bwrap создаёт два вложенных user namespace: внешнему принадлежат mount и PID namespace песочницы, во внутреннем, без прав на них, работает команда. Поэтому вход прямо в user namespace команды не даёт войти в остальные (`EPERM`). Воркер получает внешний через `ioctl(NS_GET_USERNS)` на PID namespace команды, первый `nsenter` входит в него и в mount и PID namespace, второй — в user namespace команды. Дальше `setpriv --no-new-privs` и `setsid --ctty`: у shell-а те же права, что у команды, — ноль capabilities и `NoNewPrivs`.
- **Проверено в контейнере** (v1.54): достаточно добавить `setns` в правило без условия в `worker-bwrap.json`, других прав не нужно. `sandbox_smoke.sh` проверяет в CI, что воркер входит в песочницу, а job — ни в один namespace воркера и соседней попытки, даже с готовыми дескрипторами: ядро требует `CAP_SYS_ADMIN` во владеющем user namespace.
- **PTY.** Воркер открывает пару master/slave через P/Invoke (`posix_openpt`, `grantpt`, `unlockpt`, `ptsname`), slave становится управляющим терминалом shell-а (иначе нет Ctrl+C и управления заданиями), размер задаёт `ioctl(TIOCSWINSZ)`.
- **Остановка.** При таймауте, cancel и shutdown воркер сначала закрывает сеансы (закрыть master → `SIGHUP`, затем `SIGKILL` shell-у) и только потом шлёт SIGTERM: интерактивный bash игнорирует SIGTERM, и остановка каждый раз ждала бы весь kill grace. Всё, что осталось от shell-а в фоне, получает SIGTERM вместе с командой, а в конце — `cgroup.kill`. Фоновый процесс, который игнорирует и SIGHUP, и SIGTERM, ждёт grace, как такой же процесс самой команды.
- **Гонка с концом попытки.** Открытие сеанса и уборка попытки взаимно исключены: когда уборка началась, новый shell не запускается. Иначе он попал бы в cgroup после `cgroup.kill`, и `rmdir` не прошёл бы. Открытие, которое ещё идёт, конец попытки отменяет, а не ждёт (v1.54).

### 19.3. Сеанс и транспорт

```
браузер ── WebSocket ── координатор ── очереди сеанса в RabbitMQ ── воркер ── PTY ── bash
```

1. Координатор проверяет запрос (§19.4), создаёт временную очередь вывода и публикует `OpenTerminal` всем воркерам (fanout, как `CancelJob`).
2. Воркер, у которого идёт эта попытка, запускает shell, создаёт очередь ввода, публикует `AttemptTerminalOpened` и отвечает `TerminalReady`. Отметка ставится только за открывшийся shell, но раньше первого введённого байта (v1.55). Остальные молчат. Нет ответа за 5 с (§13) — координатор закрывает WebSocket с причиной.
3. Байты идут через временные endpoint-ы MassTransit с `ConcurrentMessageLimit = 1`; отправитель ждёт завершения предыдущей отправки, поэтому порядок сохраняется. В `TerminalInput` и `TerminalOutput` есть смещение: повтор пропускается, пропуск закрывает сеанс с `Failed`. Порция — до 16 KiB. Программа не читает ввод и накопилось больше 1 MiB — сеанс закрывается с `Failed` (v1.55).
4. **Окно вывода.** Подтверждает клиент — то, что экран уже обработал; координатор пересылает это воркеру (`TerminalAck`). Записи в WebSocket мало (v1.56): браузер читает сокет быстрее, чем xterm.js разбирает вывод, и очередь копилась бы в нём (`yes`: 7 с от Ctrl+C до приглашения, а больше 50 МБ xterm.js отбрасывает). Неподтверждённого больше 256 KiB — воркер перестаёт читать PTY, и ждёт программа в терминале. Команда job-а от этого не зависит: её вывод идёт через LogPump.
5. **Конец сеанса:** `exit` в shell-е, конец попытки, закрытый WebSocket или 30 с без сообщений с другой стороны. Переподключения нет: новый терминал — новый shell. Остаток вывода после конца shell-а доставляется не дольше 5 с (v1.55).

**Временные endpoint-ы (v1.55)** — именованные `terminal-{sessionId}-input` / `-output`, non-durable, auto-delete, exclusive. `TemporaryEndpointDefinition` не подходит: его очередь живёт до закрытия соединения, а не до `StopAsync`. Отправка пропавшему получателю зависает на секунды, поэтому тишину считает отдельный таймер, а отправки сеанса отменяются вместе с ним. После аварии координатора keep-alive воркера может заново создать exchange его очереди: он пустой, non-durable и исчезает при рестарте RabbitMQ.

Ввод и вывод терминала не попадают ни в логи job-а, ни в логи сервисов. Открытие и закрытие сеанса — строки в логе воркера и координатора с `JobId` и попыткой.

### 19.4. API и безопасность

- `GET /api/jobs/{id}/terminal` — WebSocket к текущей попытке. Бинарные кадры — байты в обе стороны, текстовые от клиента — JSON `{ "type": "resize", "columns": 120, "rows": 40 }`. Туда же — подтверждение показанного вывода: `{ "type": "ack", "offset": 65536 }`, каждые 64 KiB; `offset` — байты с начала сеанса, только вперёд и не дальше отправленного, иначе `invalid-message`. Клиент без подтверждений получит не больше 256 KiB (v1.56). Начальный размер — `?columns=…&rows=…`, по умолчанию 80×24, границы 1–1000 (v1.55).
- **Порядок проверок (v1.55):** выключен → `404`, `Origin` → `403`, не WebSocket или неверный размер → `400`, job-а нет → `404`, не `running` и песочница не хранится (§19.6) → `409`.
- **Причина закрытия** — в close-кадре (v1.55):

  | Код | Причина | Когда |
  |---|---|---|
  | 1000 | `shell-exited` | shell завершился |
  | 1000 | `attempt-finished` | попытка закончилась |
  | 1000 | `client-closed` | закрыл браузер |
  | 1001 | `coordinator-stopping` | координатор останавливается |
  | 1007 | `invalid-message` | неверный текстовый кадр |
  | 1008 | `limit-reached` | у попытки уже 4 сеанса |
  | 1011 | `no-answer` | нет `TerminalReady` за 5 с |
  | 1011 | `worker-lost` | 30 с тишины от воркера |
  | 1011 | `failed` | остальные ошибки |

- **Включён по умолчанию (v1.56).** `Terminal:Enabled = false` выключает его у координатора (`404`) и у воркера (на `OpenTerminal` не отвечает). Координатору нужен список `Terminal:AllowedOrigins`: пока он пуст, `terminalEnabled` — `false`, а любой запрос получает `403`. В compose в списке `http://localhost` и `http://127.0.0.1` с портом шлюза.
- **`Origin` обязателен** и сверяется со списком `Terminal:AllowedOrigins`. На WebSocket не действует CORS: без проверки любой сайт, открытый в браузере, получил бы shell через `localhost:8080`. Сравнивать `Origin` с `Host` недостаточно: при DNS rebinding они совпадают.
- **Порты compose.** `gateway` и прямые порты координаторов опубликованы только на loopback (`127.0.0.1`, v1.55): UI и API с другой машины недоступны.
- **Лимит** — 4 сеанса на попытку (§13), лишний получает `TerminalClosed(LimitReached)`. Считает воркер: сеансы одной попытки могут держать разные координаторы.
- **Отметка попытки.** Saga записывает `job_attempts.terminal_opened_at` по `AttemptTerminalOpened`, статус не меняется (§5.2). Поле есть у попытки в `GET /api/jobs/{id}`.

### 19.5. UI

- Кнопка «Терминал» в карточке job-а (и в панели задачи run-а) видна, если job `running` или его песочница хранится (§19.6) и терминал включён: `GET /api/jobs/{id}` возвращает `terminalEnabled`.
- Плавающее окно с **xterm.js** поверх страниц (v1.56), загружается лениво (`@defer`). Байты пишутся прямо в xterm, мимо сигналов: вывод терминала не вызывает рендер Angular (§8.4). Шрифт и цвета — как у терминала логов (§8.6).
- После закрытия текст остаётся на экране, под ним причина и кнопка «Открыть заново», если job ещё идёт или его песочница хранится.
- **Клавиши (v1.56).** Ctrl+C копирует, если есть выделение, иначе прерывает программу; Ctrl+V вставляет. Tab принадлежит shell-у, поэтому фокус из терминала уводит Ctrl+Shift+↑.
- **Окно (v1.56).** Не модальное: логи и карточка рядом остаются доступны. Его двигают за заголовок, размер меняют за края и углы, сворачивают и разворачивают; с клавиатуры — стрелки на заголовке, с Shift — размер. Окон может быть несколько, но одно на job: кнопка в карточке поднимает уже открытое. Положение и размер последнего окна хранятся в `localStorage`. На экране уже 600 px окно занимает всю ширину внизу.
- Окна живут в корне приложения, а не в карточке: переход на другую страницу или к другой задаче run-а сеанс не закрывает. Закрывают его крестик, конец попытки и перезагрузка страницы.
- У попытки с `terminal_opened_at` — пометка «открывали терминал».
- Dev-прокси (`proxy.conf.mjs`) пропускает WebSocket для `/api`; origin-ы `ng serve` (`:4200`, `:4201`) есть в `Terminal:AllowedOrigins` в compose и в `appsettings.Development.json` (v1.56). Прокси не подменяет `Origin`: иначе проверка пропускала бы любой сайт через dev-сервер.

### 19.6. Песочница упавшей попытки (v1.57, ADR-58)

Чаще отлаживать нужно **упавший** job. Если у него задан `holdMinutes`, воркер хранит песочницу последней попытки, и в неё можно войти терминалом.

- **Когда.** `holdMinutes` (1–60) задаётся при создании job-а, задачи run-а или шаблона; по умолчанию не задан. Результат — `failed`, `timed_out` или `out_of_memory`, и ретрая после него не будет. Список результатов saga кладёт в `RunJob.Hold`. Сбой до запуска команды, `canceled`, `lost` и остановка воркера песочницу не оставляют.
- **Job уже закончен.** Статус терминальный, `JobFinished` отправлен, дети в DAG-е идут дальше, слот свободен. Срок отсчитывается от конца попытки.
- **Что остаётся.** Рабочий каталог и `/tmp`; для этого `/tmp` такого job-а — каталог на диске (§6.3). Процессов команды уже нет. Переменные окружения и входные ресурсы — те же, что у команды.
- **Как.** Воркер запускает в cgroup попытки новую песочницу с `sleep infinity` и ждёт, пока она откроется. Лимиты памяти и CPU прежние, но `memory.oom.group` снимается: превышение памяти в терминале убивает один процесс, а не всю песочницу.
- **Мест** на воркере — `SandboxHold:MaxHeld`, по умолчанию 2 (§13), вне слотов. Мест нет или песочница не открылась — она удаляется, а у попытки ставится `sandbox_hold_refused`.
- **Терминал.** Сеанс, открытый во время команды, закрывается вместе с ней (`attempt-finished`); в сохранённую песочницу открывают новый. Сеансы срок не продлевают.
- **Удаление** — по сроку, по `POST /api/jobs/{id}/release-sandbox`, при ручном повторе и сбросе job-а, при остановке воркера и при потере им RabbitMQ. Воркер публикует `AttemptSandboxReleased`, saga записывает `sandbox_released_at`.
- **UI.** В карточке — до какого времени хранится песочница, кнопки «Терминал» и «Удалить сейчас»; если сохранить не вышло — причина. В `GET /api/jobs/{id}` у job-а есть `holdMinutes`, у попытки — `sandboxHeldUntil`, `sandboxReleasedAt`, `sandboxHoldRefused`.

### 19.7. Пауза попытки (v1.58, ADR-59)

Команду можно остановить на ходу, осмотреть в терминале и продолжить с того же места. Пауза не зависит от `Terminal:Enabled`: она полезна и без терминала.

- **Как.** API публикует `PauseAttempt` всем воркерам; тот, у кого идёт попытка, пишет `1` в `cgroup.freeze` листа `command` (§6.3). Процессы команды не получают сигналов и ничего не пишут в логи. `ResumeAttempt` пишет `0`.
- **Статус** остаётся `running`. У попытки — `paused_at` и `paused_until`; воркер сообщает об изменениях событием `AttemptPauseChanged`. `202` значит «просьба отправлена»: команда могла ещё не запуститься или уже закончиться, тогда воркер просьбу пропускает.
- **Лимит** — 30 мин на попытку, в сумме по всем паузам (§13). Дальше команда продолжается сама. Закрытие терминала её не продолжает.
- **Таймаут** на паузе не идёт: после продолжения у команды столько же времени, сколько оставалось.
- **Остановка на паузе.** При cancel, таймауте и остановке воркера он посылает SIGTERM и размораживает команду: сигнал доходит до неё только после разморозки. Поэтому cancel на паузе такой же быстрый, как обычно, и `trap` в скрипте срабатывает.
- **Чего пауза не делает:**
  - не освобождает слот и память;
  - не останавливает часы: `sleep 60` после двух минут паузы закончится сразу, а таймауты внутри команды могут сработать;
  - не держит сеть: другая сторона может закрыть соединение;
  - не переживает перезапуск воркера и потерю RabbitMQ — попытка заканчивается как обычно (§3.3).
- **UI.** В карточке `running` job-а — кнопка «Пауза», на паузе — плашка с оставшимся временем и кнопкой «Продолжить». Воркер не ответил за 5 с — кнопка снова доступна. В `GET /api/jobs/{id}` у попытки есть `pausedAt` и `pausedUntil`.

### 19.8. Порядок работ

1. Воркер: PTY, `nsenter`, `setns` в seccomp-профиле, остановка.
2. Сообщения, очереди сеанса, WebSocket в координаторе, отметка попытки, порты compose.
3. UI.
4. Песочница упавшей попытки (§19.6).
5. Пауза попытки (§19.7).

---

## История изменений

| Версия | Дата | Изменения |
|---|---|---|
| **v1.60** | 2026-12-31 | Приоритет в UI (#334): форма, список и карточка job-а, редактор, шаблон, запуск, расписание, run (§8.6, §18.5) |
| v1.59 | 2026-12-31 | Приоритет job-а и run-а (#333): `priority` в API job-ов, run-ов, шаблонов и триггеров, `RunJob` с приоритетом, порядок Dispatcher-а, RabbitMQ не ниже 4.3 (§4.1, §5.1–§5.4, §7, §10.1, §12, §15.2, §15.3, §15.8, §18.3, §18.4, ADR-60); `max_parallel` — из M11 в backlog (#336) |
| v1.58 | 2026-12-31 | Пауза запущенной попытки (#325): `POST /api/jobs/{id}/pause` и `/resume`, `PauseAttempt`, `ResumeAttempt`, `AttemptPauseChanged`, листы `command` и `terminal` в cgroup попытки, до 30 мин на попытку, запас сторожа (§4.2, §5.1, §5.2, §5.6, §6.3, §7, §8.6, §9, §12, §13, §19.2, §19.7, ADR-59); «Порядок работ» — теперь §19.8 |
| v1.57 | 2026-12-31 | Песочница упавшей попытки хранится для отладки (#305): `holdMinutes`, `ReleaseSandbox`, `AttemptSandboxReleased`, `POST /api/jobs/{id}/release-sandbox`, до 2 песочниц на воркер вне слотов (§4.2, §5.1, §5.2, §6.3, §7, §8.6, §9, §13, §19.4–§19.6, ADR-58); §16 вопрос 20 закрыт |
| v1.56 | 2026-12-31 | UI терминала (#304): терминал включён по умолчанию, `TASKFLOW_TERMINAL` убран; окно вывода подтверждает клиент (`ack`), а не координатор; клавиши копирования, вставки и выхода, плавающие окна вместо панели в карточке, origin-ы `ng serve` (§4.2, §12, §19.3–§19.5, ADR-52) |
| v1.55 | 2026-12-31 | Транспорт терминала (#303): смещение в `TerminalInput`, `ClientClosed` и `TerminalClosed` в обе стороны, начальный размер в запросе, порядок проверок и `400`, причины закрытия; имена и свойства временных endpoint-ов, трасса без сообщений сеанса; отметка попытки после запуска shell-а; `TASKFLOW_TERMINAL`, порты compose на loopback (§4.1, §4.2, §7, §9, §19.3, §19.4) |
| v1.54 | 2026-12-30 | Терминал на воркере (#302): вход в песочницу проверен в контейнере — `setns` в профиле seccomp, два шага `nsenter` из-за вложенных user namespace, права shell-а как у команды; фоновые процессы терминала и grace (§6.3, §19.2, ADR-21) |
| v1.53 | 2026-12-30 | Логи старше 7 дней — в S3-хранилище, 30 дней от записи (#301): объект на попытку из gzip-блоков, таблица `job_log_segments`, история из двух источников, `503` при недоступном хранилище; метрика `logs.moved_attempts` (§5.1, §7, §9, §13, ADR-57) |
| v1.52 | 2026-12-30 | Инструменты разработчика, данных и скрейпинга в образе воркера; `apt install` из команды не поддерживается (§6.3, ADR-56) |
| v1.51 | 2026-12-30 | Кеш ресурсов на воркере (#300): архивы по `sha256` в своём томе, 5 GiB, вытеснение давно не использованных, переживает рестарт контейнера; job его не видит; метрики `cache.lookups` и `cache.size` (§6.3, §13, §17.1, §17.2, §17.6, ADR-55) |
| v1.50 | 2026-12-30 | Лимиты видны в UI (#299): `WorkerHeartbeat.Limits` и `limits` в `/api/workers`, лимиты попытки в `JobStarted`, `job_attempts` и `attempts`; умолчание, максимум и предупреждение в форме, лимиты в карточке и на странице Workers; копирование задач в редакторе шаблона (§4.2, §5.1, §7, §8.6, §18.5, ADR-54) |
| v1.49.1 | 2026-12-30 | Память попытки: умолчание 1 GiB вместо 512 MiB, потолок 8 GiB вместо 4 GiB (§13, ADR-54) |
| v1.49 | 2026-12-30 | Лимиты попытки (#299): `memoryMiB` и `cpuMillis` у job-а и задачи run-а, умолчание 512 MiB / 1 ядро и потолок 4 GiB / 4 ядра у воркера, больше потолка — `failed` на воркере; результат и статус `out_of_memory` без автоматического ретрая, с ручным повтором; контроллеры `memory` и `cpu` обязательны (§3.1, §3.3, §4.2, §5.1–§5.3, §6.3, §7, §8.6, §9, §13, §15, §17.2, ADR-54) |
| v1.48 | 2026-12-30 | Слоты воркера (#298): `Worker:Slots` = 4, реестр попыток по `(jobId, attempt)`, дубль `RunJob` у того же воркера не запускается, один дедлайн shutdown-а на все попытки; heartbeat, `workers` и `GET /api/workers` — `slots` и `runningJobIds` вместо `runningJobId` (§1.3, §3.3, §4.1, §4.2, §5.1, §6.1, §6.2, §7, §8.6, §13, ADR-53) |
| v1.47 | 2026-12-30 | Терминал попытки в M10: bash рядом с командой в её песочнице и cgroup (`nsenter`, PTY), WebSocket в координаторе, байты — через временные очереди RabbitMQ; по умолчанию выключен, `Origin` по списку, отметка `terminal_opened_at`; «держать песочницу при ошибке» — вторым шагом, вопрос 20 (§2.1, §3.3, §4, §5.1, §5.2, §6.1, §6.3, §7, §8.1, §8.6, §9, §12–§14, §16, §19, ADR-52). Версия в заголовке спеки приведена к актуальной |
| v1.46 | 2026-12-30 | Архив шаблонов: `DELETE` архивирует, `POST …/restore`, `?archived=true` в списке, имя уникально среди активных, архивный шаблон читается, но не запускается и не меняется; в UI — «В архив», пометка и «Восстановить», фильтр «Активные / Архив»; лимиты числа шаблонов и версий сняты, форма расписания ищет шаблон по имени; на странице шаблона клик по задаче показывает её определение (§13, §17.6, §18.1, §18.3, §18.5) |
| v1.45 | 2026-12-30 | Параметры job-а и задачи: `params` в `POST /api/jobs`, в задачах `POST /api/runs` и шаблонов; у задачи из шаблона её значение главнее одноимённого параметра шаблона; отпечаток `Idempotency-Key` job-а — версия `4`; в UI — блок «Параметры» формы job-а (New job, задача в редакторе, расписание) (§18.2) |
| v1.44.3 | 2026-12-30 | По доработкам #285: несколько выбранных задач в редакторе, копия шаблона, рёбра кривыми с разнесёнными точками и подсветкой, граф шаблона во весь экран; новый триггер вида run (JSON) в форме расписания не создаётся (§17.6, §18.5) |
| v1.44.2 | 2026-12-30 | UI шаблонов (#285): `GET /api/runs?templateId=` для run-ов шаблона; ошибки сервера в редакторе — у узла и в панели задачи (§15.7, §18.3, §18.5) |
| v1.44.1 | 2026-12-30 | По ревью #288: `PATCH /api/templates/{id}` с `description: ""` очищает описание; лимиты числа шаблонов и триггеров — мягкие, лимит версий — точный (§13, §18.3) |
| v1.44 | 2026-12-30 | M9: шаблоны run-ов — неизменяемые версии (`baseVersion`, `409` при устаревшей базе), параметры — переменные окружения `TASKFLOW_PARAM_<имя>` без подстановки в текст, позиции узлов в версии, запуск `POST /api/templates/{id}/runs`, триггер `kind = template`, редактор графа на своём SVG; лимиты (§12, §13, §15.8, §17.5, §18, ADR-51) |
| v1.43.2 | 2026-12-29 | UI расписаний (#257): `POST /api/triggers/preview` — ближайшие 5 срабатываний или ошибки полей без сохранения; форма триггера считает превью на сервере, а не своим парсером (§17.6) |
| v1.43.1 | 2026-12-29 | Cron-триггеры по итогам #256: `scheduled_at` догоняющего срабатывания — первое пропущенное, `missed` — остальные; `startAt` в теле триггера запрещён; неудачное создание — `failed` с причиной, расписание идёт дальше; `PUT` и `resume` считают `next_fire_at` от текущего момента; удаление обнуляет `trigger_id` у запусков; сто первый триггер — `422`; настройки цикла (§13, §17.5) |
| v1.43 | 2026-12-29 | Ресурс — всегда `tar` (по итогам ревью UI #255): поля `kind` нет, есть `files` — пути файлов в архиве (до 10 000); `POST /api/resources` принимает `name` и `files`, скачивание — всегда `<name>.tar`; вход распаковывается в каталог `path` (по умолчанию `inputs`), несколько входов в один каталог — можно, конфликты файлов — `422` при создании; выход пакуется под своим именем, имена последних частей путей выходов уникальны; выходы родителя — в `inputs/<parentKey>/`; столкновение файлов на воркере — попытка `failed`; ресурсы до v1.43 истекают (§17.1–§17.4, §17.6) |
| v1.42.4 | 2026-12-29 | UI ресурсов по итогам #255: `GET /api/resources` принимает `q` (подстрока имени без учёта регистра) и `status`; браузер считает SHA-256 потоком в Web Worker (hash-wasm), каталог упаковывает в tar там же (ustar, длинные пути — префикс или PAX); загрузка — XHR с прогрессом, поэтому `provideHttpClient(withXhr())`: с Angular 22 по умолчанию fetch, а он не сообщает прогресс отправки (§8.1, §17.6) |
| v1.42.3 | 2026-12-29 | Передача вывода в run-е по итогам #254: `run_task_outputs` создаются с run-ом (строка на объявленный выход, `resource_id` пуст до `JobCompleted`), правило — `run_tasks.parent_outputs` (`null` — все, пусто — ничего); `JobCompleted.Outputs` — только `ready`-ресурсы текущей попытки; выход родителя, которого нет, — вход без ресурса (`job_inputs.resource_id` пуст) и запись в `$TASKFLOW_INPUTS` с `resourceId: null`; незавершённые родители (`any_*`) не попадают во входы; повтор очищает выходы повторённой и сброшенных задач; `GET /api/runs/{id}` — `outputs` задачи; `parentOutputs` в OpenAPI — `oneOf` (§7, §17.4) |
| v1.42.2 | 2026-12-29 | Воркер и ресурсы по итогам #253: `RunJob.UsesResources` — без него воркер при молчании saga не знает, что fail-open нельзя (§6.2, §17.3); входы и выходы передаются параллельно (`Resources:TransferConcurrency`, 4); в `$TASKFLOW_INPUTS` ещё `sha256`; отменённая или остановленная shutdown-ом попытка выходы не загружает; выход-симлинк — `failed` (§13, §17.2) |
| v1.42.1 | 2026-12-28 | Уточнения по итогам #252: `UploadedOutput.Kind`; срок URL попытки — `timeoutSeconds + AttemptTransferWindow` (25 мин); повторный `AttemptStarting` получает те же ресурсы-выходы (уникальный индекс); saga сверяет выход с `HeadObject`; выход без строки в `JobFinished` сразу истекает; пути выходов не пересекаются с входами, совпадение путей по умолчанию — `422`; `job_inputs` с PK `(job_id, path)`, `jobs.outputs not null default '[]'`; `inputs`/`outputs` в отпечатке (версия 3) и только в `GET /api/jobs/{id}` (§4.2, §17.2, §17.3) |
| v1.42 | 2026-12-28 | Ресурсы по итогам #251: браузер и `curl` загружают и скачивают напрямую в хранилище по presigned URL на `Storage:PublicEndpoint` (в compose — путь бакета `/taskflow/*` через шлюз), а не через координатор; `POST /api/resources` принимает `size` и `sha256`, presigned PUT подписан с `x-amz-checksum-sha256` — другие байты хранилище отвергает; `POST …/upload`, `POST …/complete` (`HeadObject`), `GET …/content` — `302`; гейджи ресурсов и алерт `ResourceCleanupLagging` (§9, §13, §17.3, §17.6, ADR-49) |
| v1.41.2 | 2026-12-28 | Уточнения по итогам #250: ключи S3 у SeaweedFS — из `AWS_ACCESS_KEY_ID` / `AWS_SECRET_ACCESS_KEY`, а не JSON-конфигом; UI master-а и filer-а в compose — только на `127.0.0.1` (у filer-а нет авторизации); readiness координатора включает хранилище; Migrator не повторяет нетранзиентные ошибки хранилища; клиент S3 — в `TaskFlow.Persistence/Storage`; метрики SeaweedFS, алерты `StorageSpaceLow` (свободно < 20 %) и `StorageSpaceCritical` (занято ≥ 90 %), `StorageMetricsMissing`, `StorageDiskError`, ряд дашборда «Storage» (§9, §10.3, §17.3) |
| v1.41.1 | 2026-12-28 | S3-сервер для compose, тестов и k3d — SeaweedFS: community-версия MinIO с конца 2025 года выходит только исходниками, образов нет; код по-прежнему через S3 API (§12, §17.1, §17.3, ADR-49) |
| v1.41 | 2026-12-28 | M8 перепланирован: ресурсы — неизменяемые файлы и каталоги в MinIO с создателем (`user` / `job`) и TTL, входы и именованные выходы job-а, вывод последней попытки при любом результате, presigned URL воркеру от saga в ответе на `AttemptStarting` (fail-open только без входов и выходов), передача выходов родителей детям (`parentOutputs`, по умолчанию все), байты браузера — через API координатора; cron-триггеры (IANA-пояс, один запуск за пропуски, `overlap`, Cronos); шаблоны и редактор — M9, слоты воркера — M10, приоритеты — M11, редизайн — M12, k3d — M13; `$TASKFLOW_OUTPUT` не делаем (§4.2, §6.2, §6.3, §12, §13, §15.8, §17, ADR-49, ADR-50) |
| v1.40.1 | 2026-12-28 | UI страницы run-а: кнопки масштаба и «Показать целиком», предел масштаба в пикселях на единицу графа, читаемый старт большого графа, развёрнутый режим «Во весь экран» с панелью задачи, плавный масштаб кнопками; короткие названия правил запуска с именем из API; без view transition, когда меняются только query-параметры (§8.6, §15.7) |
| v1.40 | 2026-12-28 | Транзакции saga на `ReadCommitted`, связанные строки (попытки job-а, задачи и рёбра run-а) — отдельными запросами после блокировки строки saga; столкновения между координаторами — ожидание блокировки вместо `40001` и повторов; по итогам приёмки M7, где `JobCompleted` большого run-а исчерпал повторы и run завис (§3.3, §5.1, §15.4, ADR-39, ADR-48) |
| v1.39.1 | 2026-12-28 | Уточнение по итогам #238: два почти одновременных `POST /api/jobs/{id}/retry` оба получают `202`, повтор всё равно один — второй `RetryJob` / `RetryRunTask` saga игнорирует; `409` — только если saga уже обработала первый (§7) |
| v1.39 | 2026-12-28 | Ручной повтор (ADR-47): `POST /api/jobs/{id}/retry` с `attempt` и `downstream`; `failed` / `timed_out` / `lost` → `retrying` командой `RetryJob`, одна попытка (`attempt_limit`); задачу run-а повторяет `RunStateMachine` (`RetryRunTask`): сброс потомков `ResetJob` в `blocked` или сразу `scheduled`, run `failed` → `running`; `jobs.reopens` в `JobStatusChanged`, SSE и ответах, UI сравнивает прогресс по `(reopens, attempt, статус)`; метрика `taskflow.jobs.manual_retries{status}`; кнопка «Повторить» в Job details (§3.1, §4.2, §5.1, §5.2, §7, §8.4, §8.6, §9, §15.6, §15.7, ADR-47) |
| v1.38.1 | 2026-12-28 | Уточнения по итогам #225: worker раскладки графа — готовый `elk-worker.min.js` из пакета, копируется как asset; в ленивом чанке страницы run-а только `elk-api` (ADR-46, §15.7). Панель задачи run-а показывает условие запуска, родителей и детей и объясняет `blocked` и `upstream_failed`; правило не по умолчанию видно на узле (§15.7). В примере `POST /api/runs` у каждой задачи есть `timeoutSeconds` — поле обязательно, как в `POST /api/jobs` (§15.2) |
| v1.38 | 2026-12-25 | Правила запуска `any_success` и `any_done` — срабатывают по первому подходящему родителю, не дожидаясь остальных; правило — функция «запустить / пропустить / ждать» от известных статусов родителей (§15.2, §15.4, §15.5); имя run-а ≤ 100, как у job-а (§15.2) |
| v1.37 | 2026-12-25 | DAG — спецификация M7 (#219): §15 из наброска стал разделом вехи; задачи run-а разблокирует `JobStateMachine` по командам `UnblockJob`/`SkipJob` от `RunStateMachine`, у которой своя копия `run_tasks` (ADR-45); `JobCompleted` коррелируется по `RunId`; итог и отмена run-а; `POST/GET /api/runs`, `runId` в `job-updated`, событие `run-updated`; граф — elkjs в Web Worker, позиции не храним (ADR-46); лимиты 500 задач / 2 000 рёбер; создание run-а публикует одно событие; список Jobs по умолчанию без задач run-ов (§3.1, §4.1, §4.2, §7, §8.6, §9, §13, §15, §16 вопросы 14, 15) |
| v1.36 | 2026-12-25 | Итоги приёмки M6 (#208): `m6_acceptance.py` 6/6, замеры в DoD M6 (§12); сценарий алертов M5 с M6 не ждёт `JobsStuckRunning` — застрявшую попытку забирает сторож (§10.4); `JobsStuckRunning` — `for: 2m`: одна устаревшая выгрузка метрики не зажигает алерт (§9); `POST /api/jobs` на сервере не повторяется — стратегия Npgsql по умолчанию, транзиентная ошибка → `503`, повторяет клиент (§3.3, §5.3, ADR-27) |
| v1.35 | 2026-12-25 | Повторы `40001` между координаторами объяснены (#207): обёртку бросает `NpgsqlExecutionStrategy`, `Handle<T>` MassTransit сопоставляет и базовое исключение, fault-ы до конца повторов не уведомляются, тест считает `R-RETRY`; политика повторов saga — `SagaRetryPolicy` с unit-тестом (§5.1, ADR-39, §16 вопрос 18). Заголовок спеки снова показывает текущую версию |
| v1.34 | 2026-12-25 | Отмена до старта (#205): воркер перед стартом спрашивает saga (`AttemptStarting` → `AttemptStartDecision`: `Start` / `Canceled` / `Stale`), при молчании 30 с запускает без проверки; saga разрешает старт попытки одному воркеру; запомненные отмены на воркере убраны (§3.2, §3.3, §4.1, §4.2, §5.2, §5.5, §6.1, §6.2, §9, §12, §13, ADR-44, ADR-28, §16 вопросы 10, 11) |
| v1.33 | 2026-12-25 | Сторож просроченных попыток вместо lease: `AttemptOverdue` от координатора, решение saga, `StopAttempt` воркерам (§3.3, §4.2, §5.6, §9, §13, ADR-43, ADR-1); DoD M6 исправлен по замеру: замороженный воркер уже ловится heartbeat-ом брокера (§12); вопрос 2 закрыт (§16) |
| v1.32 | 2026-12-25 | MassTransit остаётся на v8: 8.5.13 зафиксирована, факты о v9 и альтернативах, условия возврата к вопросу (ADR-42, ADR-1, §16 вопрос 7) |
| v1.31 | 2026-12-25 | План после MVP: k3d переносится в конец (M12); до неё — M6 надёжность попыток, M7 DAG, M8 шаблоны/cron/данные, M9 воркер и хранилище (MinIO), M10 приоритеты, M11 редизайн UI; после k3d — Keycloak, CloudNativePG, #185 (§12) |
| v1.30.2 | 2026-12-25 | New job: имя, описание и теги над редактором команды; Job details: блок команды не выше 40 % окна, прокрутка внутри (§8.6) |
| v1.30.1 | 2026-12-25 | Описание и попытки job-а держит store карточки, а не общий кеш; клон берёт job из `GET /api/jobs/{id}` (§8.2) |
| v1.30 | 2026-12-25 | Имя, описание и теги job-а (ADR-41): поля `jobs`, GIN-индексы по `tags` и триграммные по `name`/`command` (§1.1 F12, §5.1); отпечаток `Idempotency-Key` версии 2 только с новыми полями (§5.3); поля и границы в `POST`, фильтры `GET /api/jobs` (`q`, повторяемые `status` и `tag`, `createdFrom`/`createdTo` с границами `id`), подсказки `GET /api/jobs/tags` (§7, §13); UI: фильтры и колонки списка, поля формы, имя/описание/теги в карточке, высота редактора, шаблон новой команды, вид терминала с цветами ANSI, копирование и скачивание логов (`.log`, `.zip`, `.tar.gz`), подсказка с часовым поясом, клики во время перехода между страницами (§8.2, §8.5, §8.6) |
| v1.29 | 2026-12-24 | Итоги приёмки M5 (#168): Jaeger проверен и не взят (#167), открытым остаётся выбор между `otel-lgtm` и раздельными компонентами (§9, §16 вопрос 16); на живом стенде `40001` между координаторами повторил `UseMessageRetry`, job завершился (§5.1, §16 вопрос 18); пустой блок Tempo после неаккуратной остановки ломает TraceQL-поиск старше 15 мин, метрики Tempo не собираются (§9); `schedule_lag` включает ожидание в `run-job` (§9); DoD M5 дополнен проверками приёмки: exemplar → трейс, трейс → логи, алерты (§12); приёмочные сценарии вех, `m5_acceptance.py` (§10.4) |
| v1.28 | 2026-12-24 | Трейсы из браузера (#166, ADR-40): OTel Web SDK ленивым чанком, версии линии 2.x (§8.1); `tracesEndpoint` и `traceSampleRatio` в `config.json` (§8.2); interceptor трейсинга — самый внешний, один спан на запрос с ретраями, имя по шаблону пути OpenAPI, `traceparent` только своему API, фоновые запросы не трейсятся, без перерисовок (§8.3); dev-прокси `/otlp` (§8.7); корни трейсов создания и cancel, фоновые опросы, сэмплирование решает браузер (§9); DoD M5 (§12); вопрос 17 решён (§16) |
| v1.27 | 2026-12-24 | Итоги M5 (#160–#165, PR #172–#186): saga обрабатывает сообщения одного job-а по очереди — разбивка по `CorrelationId` до outbox-а, outbox на `RepeatableRead`, почему не `ReadCommitted` (§3.3, §4.1, §5.1, ADR-39); `CorrelationId` = `JobId` у всех сообщений job-а, тест на забытый тип (§4.2); `service.instance.id` — имя хоста, exemplars, `created-timestamp-zero-ingestion` и обнулённое стартовое время для сторонних счётчиков, `absent_over_time` в алерте пропажи ряда, логи EF Core `Database.Command` от `Warning`, конвейер `metrics/scraped` (RabbitMQ по очередям и exchange-ам, receiver `postgresql`), дашборд дежурного из генератора, что отложено в #185 (§9); Dockerfile-ы со слоем restore и кешами BuildKit (§10.1); `ServiceDefaults` ссылается на `Contracts`, новая `ProjectReference` — строки в Dockerfile (§10.3); тесты конкурентности saga и симулятор нагрузки (§10.4); вопрос 18 (§16). Восстановлено из ветки `docs/spec-m4-ui-followups` (коммит после мерджа #148): тексты ошибок API всегда на английском, UI показывает свои сообщения, текст API — подробность (§7, §8.5) |
| v1.26 | 2026-12-23 | Пороги и `for` алертов: `queued` > 2 мин без `for`, остальные — `for: 1m`; пятый алерт — пропажа ряда `taskflow.workers.alive` на 3 мин (§9). Где живут алерты (ADR-38, #164): правила Prometheus в `deploy/prometheus/rules/` с тестами `promtool test rules`; их вычисляет Prometheus из `otel-lgtm` по своему `prometheus.yaml` поверх файла образа; Alertmanager-а и уведомлений в MVP нет — алерты видны в UI Prometheus и Grafana (§9); монтирование в compose (§10.1); правила в k8s — ConfigMap или `PrometheusRule` по выбору бэкенда (§10.2); каталог `deploy/prometheus/rules/` (§10.3); шаг CI `promtool check/test rules` (§10.5); M5 (§12); вопрос 16 — часть про алерты решена, бэкенд k3d остаётся открытым (§16) |
| v1.25 | 2026-12-23 | Итоги #163 (PR #177): метрики из Postgres для алертов — `taskflow.jobs.oldest_queued_age` (от `updated_at`, отмена сбрасывает возраст), `taskflow.jobs.stuck_running` (по текущей попытке, `StateGauges:StuckRunningGrace`), `taskflow.workers.alive` (окно `/api/workers`); считаются в фоне одним запросом, callback только читает снимок; устаревший снимок не отдаётся; `max()` по координаторам; задержка в Prometheus — окно + обновление + экспорт OTLP, срок «≤ 20 с» относится к `/api/workers` (§9); `StateGauges:RefreshInterval` 15 с и grace 30 с (§13) |
| v1.24 | 2026-12-23 | Итоги #162 (PR #175): что именно считает каждая метрика job-ов — `submitted` только `201`, `dispatched` после `COMMIT`, `finished` при входе в терминальное состояние, `schedule_lag` один раз по первой попытке с отрицательным → 0, `duration{result}` только для сообщённых попыток, `busy` с гарантированным −1, `log_lines_dropped` в строках и смысл `buffer`/`send`/`flush`; бакеты гистограмм в коде, без меток высокой кардинальности (§9); метрики saga пишутся до `COMMIT`, редкий двойной счёт при ретрае допустим (ADR-37) |
| v1.23.1 | 2026-12-23 | Уточнения по итогам #161 (PR #172, #173): настройка трейсинга Npgsql — фильтр команд и батчей, без трейсов открытия соединений, то же для соединения `JobsDueListener`, только в runtime, а не в design-time фабрике; почему корень `dispatch job` не уводит тик из `Activity.Current` (§5.4); `taskflow.job.id` — на HTTP-спанах, `dispatch job` и `receive` consumer-ов, а не на каждом спане; суффикс имени у sampler-а heartbeat-ов; остальные корни — по `OTEL_TRACES_SAMPLER`/`_ARG`; MassTransit без телеметрии использования (§9) |
| v1.23 | 2026-12-23 | Heartbeat-ы воркеров не трейсятся: sampler корня в `ServiceDefaults` (`ParentBasedSampler`) отбрасывает отправку `WorkerHeartbeat`, consume и upsert на координаторе отбрасываются по флагу в `traceparent`; что не трейсится — список (§5.1, §9, ADR-35 — дополнение); DoD M5 (§12) |
| v1.22 | 2026-12-23 | Трейсы через Dispatcher (ADR-35): `jobs.trace_parent` — W3C-контекст запроса `POST`, пишет только API (§5.1, §5.3); спан `dispatch job` — корень трейса попытки с links на `POST` и тик, пустой тик не трейсится, Npgsql без родителя не трейсится (§5.4); у job-а трейсы создания, каждой попытки и cancel, атрибут `taskflow.job.id` (§9); M5 — новый DoD по трейсам (§12); `ActivityContext`/`ActivityLink` (§14); `trace_parent` задач run-а (§15.3). Единый OTel Collector (ADR-36): единственная точка входа OTLP, вместо `rabbitmq-scraper` скрейпит RabbitMQ, бэкенд — `otel-lgtm` за ним, фиксированные версии образов, `/otlp` на шлюзе для браузера (§2.1, §9, §10.1); `otel-collector` в k8s, метрики RabbitMQ с каждого узла (§10.2); M5 (§12); вопросы 16 (бэкенд k3d, алерты, Jaeger в одноразовой ветке) и 17 (SDK трейсов браузера) (§16) |
| v1.21 | 2026-12-22 | Английская версия UI (#151, PR #152): обе локали в одной сборке по путям `/ru/` и `/en/`, перевод `messages.en.json`, сборка падает на непереведённой строке, `npm run i18n:check`, уникальные id сообщений, переключатель языка рядом с темой с выбором в cookie `tf-locale` (§8.5); `npm run start:en`, требования к раздаче локалей: `index.html` только для маршрутов, редирект без префикса по cookie / `Accept-Language` с `Vary`, кеш хешированных файлов (§8.7); в compose UI и API раздаёт шлюз `gateway`, образ собирает UI сам (§10.1); английская версия убрана из backlog (§1.2); M4 (§12); ADR-34 — уточнение; вопрос 13 — решён для compose (§16) |
| v1.20 | 2026-12-22 | Итоги M4 по UI (#115, #119, #132, #134, #136, #138–#140; PR #137, #141–#147): тема между вкладками, настройки редактора в `localStorage`, отступы и автодополнение bash, ленивые раскладки Vim/Emacs (§8.1); unit-тесты UI без переводимого текста (§8.5); Jobs — строки вне фильтра приглушаются, завершённые уходят перезапросом, остальные — по плашке «Обновить», плашки внизу экрана, перезапрос первой страницы после долгого отсутствия; New job — две колонки по ширине формы, сводка «время не задано»; Job details — заголовок вкладки по команде, вкладки попыток вместо разделителей, бюджет 9 000 + 1 000 строк без дублей, позиция при вытеснении (§8.6); §13 |
| v1.19.4 | 2026-12-22 | Итоги #128 (PR #129): в профиле `full` перед координаторами шлюз `gateway` (Caddy) на `TASKFLOW_API_PORT` (по умолчанию 8080) — один адрес для UI и людей, балансировка по репликам, ожидание реплики при рестарте, SSE без буферизации; прямые порты реплик — `8081–8085`, для отладки и e2e (§10.1); dev-прокси UI по умолчанию — на шлюз (§8.7) |
| v1.19.3 | 2026-12-22 | Итоги #109 (PR #123): имена SSE-событий — машиночитаемая часть контракта, расширение `x-sse-events` у `text/event-stream`, UI сверяет с ним свои потоки тестом (§7, §8.1); клиент — функции на операцию с Observable, генерация и перед `lint` (§8.1); `provideHttpClient` без `withFetch` (fetch — по умолчанию в Angular 22), ошибки HTTP вызывающему — `ApiError` (§8.3) |
| v1.19.2 | 2026-12-22 | Итоги #107 (PR #121): `openapi.json` — `src/TaskFlow.Coordinator/openapi.json`, почему не в `docs/` (§10.3); генератор стартует хост — заглушки настроек и без фоновых сервисов, регистрации сохраняются, сортировка, ошибки описания ломают сборку (ADR-33, исправлена «Цена»); в документе — enum-ы строковых кодов, обязательность полей как на проводе, ProblemDetails у `404`/`422`, без `servers` (§7); `apiBaseUrl` UI — origin координатора (§8.2) |
| v1.19.1 | 2026-12-22 | Итоги каркаса UI (#108, PR #118): dev-прокси — `proxy.conf.mjs`, адрес координатора из `TASKFLOW_API_URL` (по умолчанию `http://localhost:8080`; из Rider — `5282`), потому что порт зависит от способа запуска (§8.7); версия Node для UI — 26 LTS (§10.3) |
| v1.19 | 2026-12-21 | Решения M4 по UI (#106). §8 разбит на разделы: стек (zoneless, Material 3, тема «системная / светлая / тёмная», CodeMirror 6), слои `core`/`shared`/`entities`/`features` с проверкой границ, общий кеш job-ов на NgRx SignalStore и одно подключение к потоку событий (ADR-32), interceptors и `HttpContextToken`, правила производительности, i18n на `@angular/localize` (ADR-34), страницы по итогам наброска (пагинатор по keyset с курсором в URL, редактор команды, режим слежения в логах, колонка «Узел»), раздача в проде не выбрана. `openapi.json` создаётся при сборке и лежит в репозитории, TS-клиент не коммитится (§7, ADR-33). Тесты UI: Vitest в CI, Playwright только локально (§10.4, §10.5); джоб `ui` в CI пишет Claude — исключение из правила «workflow-ы пишет автор» (§10.5). UI-параметры в §13; M4 в §12; граф и редактор run-а (§15.7); §1.2, §2.1, §10.2, §10.3; открытые вопросы 13–15 (§16) |
| v1.18 | 2026-12-21 | Self-fencing: fence опрашивает раз в 1 с `CloseReason` канала доставки и соединения в дополнение к событию — событие иногда теряется после перезапуска воркера (e2e M2, проверка 4); в логе — каким сигналом замечено (§6, §6.2, §13, ADR-19) |
| v1.17 | 2026-12-21 | Heartbeat-ы воркеров (#80): upsert «последний обработанный побеждает» без условия на время, неудавшаяся запись выбрасывается (§5.1, ADR-25); `/api/workers` — порядок по `id` побайтово, смысл `id` и `host` (§7); ключи настроек и правило «окно ≥ 3 интервалов» без проверки на старте (§13) |
| v1.16 | 2026-12-21 | `/api/events/stream` (#79): ADR-31 — один поток событий на все job-ы; после разрыва с брокером координатор закрывает все свои SSE-подключения, когда временная очередь снова готова (§4.1, §7, ADR-26); переполнение возможно до первого события; общая схема `SsePingHttpResponse` (§7); настройки `EventStream:*`, буфер статусов подписки логов (§13) |
| v1.15 | 2026-12-21 | Итоги M3 по SSE логов (#78) и архиву (#93): keep-alive — событие `ping`, заголовки SSE отправляются сразу, события описаны в OpenAPI как `oneOf`, HTTP/2 на Ingress из-за лимита 6 подключений (§7, ADR-26); «хвост» архива по PK с `LIMIT 1`, offset `start_at` в будущем подключает consumer к хвосту, недоступный stream не закрывает поток (§7, ADR-30); архиватор пропускает сообщения без `lines` и пачки, отвергнутые Postgres, перезапускается при непредвиденной ошибке, `lines` со сжатием `lz4` (§5.1, §7, ADR-30); определение `archive_lag` (§9); имя `coordinator-ui-{instanceId}` уникально на процесс (§4.1); проект бенчмарков (§10.4) |
| v1.14 | 2026-12-19 | Архив логов job-ов (#78): таблица `job_log_batches` (строка на пачку, `stream_offset`, без FK), хранение 7 дней с уборкой; архиватор — single active consumer stream-а, идемпотентная вставка, offset на брокере после COMMIT; `GET /api/jobs/{id}/logs` — история страницами по ключу `(attempt, seq)`; SSE логов отдаёт только хвост после архива и live, терминальный job с заархивированным маркером закрывается сразу; UI — ленивая подгрузка истории, виртуальный список, до 10 000 строк в памяти; метрики архиватора; DoD M3 (§1.2, §2.1, §4.1, §5.1, §7, §8, §9, §12, §13, §16, ADR-11, ADR-30) |
| v1.13 | 2026-12-18 | Путь логов воркера по итогам замеров (#77): буфер LogPump — два списка под одной блокировкой вместо `Channel<LogLine>`, несколько пачек в полёте (`MaxBatchesInFlight` = 32), время строки от монотонного таймера, `LogLine` — `readonly record struct`, JSON пачки в массиве из пула; `FirstSeq` с 0; сообщение stream-а ≤ 512 KiB, бо́льшая пачка делится; любая ошибка отправки логов не влияет на job (§4.2, §6.1, §13, ADR-29) |
| v1.12 | 2026-12-18 | Отмена на воркере (#76): реестр отмен — одна блокировка на «текущий job» и «отменённые до старта», отмена текущего — вежливая остановка через grace, `RunJob` отменённого до старта → `JobFinished(canceled)` без `JobStarted`; запомненные отмены — TTL 24 ч, ёмкость 100 000; приоритет результата попытки: потеря соединения > выход процесса > `timed_out` > `canceled` > `worker_shutdown` (§6.1, §6.2, §13, ADR-28); `worker-control-*` — exclusive-очередь (`Temporary` в MassTransit), classic (§4.1); интеграционные тесты с реальными процессами в CI тоже без пропуска (§10.4); открытый вопрос 11 — `RunJob` в очереди дольше TTL (§16) |
| v1.11 | 2026-12-18 | Решения M3 (#72): cancel отменяет ретрай, попытка сохраняет настоящий результат, `canceled` — по правилам ADR-18 (§3.1, §3.3, §5.2, §5.5, §6.4, §7, ADR-23); конец потока логов — `LogBatch.IsLast` + `JobStatusChanged.Attempt`, SSE логов по всем попыткам, событие `end` (§3.2, §4.2, §6.2, §7, §8, ADR-24); логи best-effort и серверный фильтр stream-а по `JobId` (§1.3, §3.3, §6.1, §7, §9, ADR-11); heartbeat-ы по часам координатора, TTL = интервалу, уборка `workers` (§4.1, §5.1, §6.1, ADR-25); SSE: keep-alive, отключение медленного подписчика (§7, §8, ADR-26); `JobStatusChanged(scheduled)` от API через bus outbox, повтор лямбды execution strategy по своему `correlation_id` (§3.2, §5.3, §7, ADR-27); DoD M3: cancel `sleep 60` ≤ 2 с, с `trap` — grace, `/api/workers` (§12); адрес RabbitMQ Stream — `StreamAddressResolver` в compose и тестах (§10.1, §10.2, §10.4, ADR-22); новые таймауты и лимиты в §13; открытый вопрос 10 (§16) |
| v1.10 | 2026-12-17 | Итоги M2 по воркеру. Graceful shutdown: дедлайн `ShutdownJobWait` — свой токен воркера от `ApplicationStopping`; `ConsumerStopTimeout` не используется (после отмены токена consumer-а MassTransit не делает ack); `worker_shutdown` — только по этому дедлайну; `StopTimeout` 45 с < `HostOptions.ShutdownTimeout` 50 с < `stop_grace_period` 60 с, проверка на старте. Песочница: `--die-with-parent` убран (`PR_SET_PDEATHSIG` срабатывает на смерть потока); `WorkRoot` скрыт (`--tmpfs` + `--remount-ro`), свой workdir — `--bind`; скрытые пути — только существующие; проверка bwrap на старте; в образе `bubblewrap`, `procps`, `curl`. Окружение: права bwrap в compose (свой seccomp-профиль, `apparmor=unconfined`, `systempaths=unconfined`), read-only rootfs воркера, CI на `ubuntu-latest`; §16 вопрос 9 — открыт только k8s. Self-fencing: сигнал — закрытие канала доставки `RunJob` не по инициативе приложения (fence на доставку вместо отдельного наблюдателя), выход без исключения; время обнаружения обрыва — около трёх интервалов heartbeat (~29 с при 10 с), а не 10–15 с (§3.3, §6.1, §6.2, §6.3, §6.4, §10.4, §13, §16, ADR-14, ADR-19, ADR-20, ADR-21) |
| v1.9 | 2026-12-16 | Уточнения перед M2. Опоздавшие события попытки: `JobFinished(n)`/`AttemptLost(n)` меняют job только в `queued`/`running`, в `retrying` и терминальных игнорируются — результат попытки не переписывается; `JobStarted(n)` вне `queued` всегда только дописывает `started_at`/`worker_id` (в том числе в `retrying`). Self-fencing: сразу `cgroup.kill` без grace, `JobFinished` не публикуется, попытку закрывает `AttemptLost`. Graceful shutdown: цепочка таймаутов, `stop_grace_period` в compose. Границы `POST /api/jobs`: `timeoutSeconds` 1–86 400, `maxAttempts` 1–10, `backoffSeconds` 0–3 600 (backoff постоянный). DoD M2 проверяет graceful shutdown (§2.2, §3.1, §3.3, §5.1, §5.2, §6.1, §6.2, §6.3, §6.4, §7, §12, §13, ADR-18, ADR-19) |
| v1.8 | 2026-12-15 | Данные попытки — только в `job_attempts`, с M1: строка создаётся на `JobDue`, заполняется `JobStarted`/`JobFinished`/`AttemptLost`; `worker_id`, `exit_code`, `error` удалены из `jobs`; `jobs.finished_at` — время терминального статуса по часам saga, `started_at`/`finished_at` попытки — по часам воркера; saga грузит попытки через `Include`; опоздавший `JobStarted` дописывает `started_at` без смены статуса (закрыт §16 вопрос 8); API: `workerId`/`exitCode` убраны из job-а, `attempts` только в `GET /api/jobs/{id}`; DoD M1 — по полям попытки (§3.1, §3.2, §3.3, §5.1, §5.2, §7, §9, §12, §16, ADR-13, ADR-17) |
| v1.7.1 | 2026-12-15 | `GET /api/jobs`: ответ `{ items, nextAfter }`, `limit` 1–200 (по умолчанию 50, вне диапазона → `400`), неизвестный `status` → `400`, `nextAfter = null` на последней странице (`limit + 1`), порядок внутри миллисекунды; поля job-а в ответах (`currentAttempt`, `dueAt`, `startAt` не `null`); `GET /api/jobs/{id}` → `404`; числа в JSON только числами (`400` на строку); OpenAPI во всех окружениях, Scalar — только в Development; `integer`, enum `status` и `503` в OpenAPI (§7) |
| v1.7 | 2026-12-15 | `POST /api/jobs`: `startAt` необязателен, прошедший приводится к времени создания, CHECK `start_at >= created_at`; шаг 2 при конфликте читает строку целиком (текущее состояние); каноническая форма отпечатка (UTC, сортированный `retryOn`, версия формата); время усекается до микросекунд; `retry` в ответах `POST`; формат ключа — видимый ASCII, повторный заголовок → `400`; `503` + `Retry-After` для транзиентных ошибок Npgsql, в том числе обёрнутых EF Core; `Location` может быть абсолютным; сценарий «обрыв после COMMIT» (§3.3, §5.1, §5.3, §7, ADR-16) |
| v1.6 | 2026-12-04 | Очередь `run-job` (exchange → quorum-очередь с `x-consumer-timeout`) объявляет Migrator, saga шлёт с `bind=false`: иначе send-сторона MassTransit объявляет её classic и брокер закрывает канал (`PRECONDITION_FAILED`). `x-consumer-timeout` — в M1. Права воркера в compose: `cgroup: private` + `writable-cgroups=true`, non-root, без `privileged` и capabilities (§2.1, §4.1, §6.3, §10.1, §10.3, §12, §16, ADR-15) |
| v1.5 | 2026-12-02 | Процессы попытки — в своей cgroup v2: SIGTERM всем процессам cgroup → grace → `cgroup.kill`, конец — `populated 0`; без делегированной cgroup воркер падает на старте; `entireProcessTree` не находит сирот, переподвешенных к init. С M2 — песочница bwrap (файлы, процессы; сеть общая с подом). Права контейнера — открытый вопрос (§1.1 F3, §1.2, §2.2, §3.3, §6.1, §6.3, §10.1, §10.2, §10.4, §12, §13, §14, §16, ADR-14) |
| v1.4 | 2026-11-30 | События попытки могут прийти не по порядку: `JobFinished(n)` применяется в `queued` так же, как в `running`; `JobStarted(n)` — только в `queued`; DoD M1 проверяет итоговый `succeeded`, а не цепочку переходов (§3.1, §3.3, §5.2, §12, §16, ADR-13) |
| v1.3 | 2026-11-19 | Флаги `RetryOn`: `None`, `Lost`, `Failed`, `TimedOut` — каждая причина неудачи ретраится только по своему флагу; в API — `lost` / `failed` / `timed_out`, умолчание `["lost"]` (§1.1 F4, §3.1, §3.3, §5.1, §5.2, §7, ADR-12) |
| v1.2 | 2026-11-19 | Брокер — RabbitMQ + MassTransit v8 вместо NATS JetStream; состояние job-а — saga MassTransit на EF Core с inbox/outbox; попытка = сообщение, повторная доставка не выполняется; отложенный старт и backoff через `due_at`; логи job-ов — RabbitMQ Stream; доступ к данным — EF Core вместо Dapper + DbUp; DAG через `RunStateMachine` (§1–§7, §9–§15, ADR-1, ADR-3, ADR-4, ADR-5, ADR-6, ADR-10, ADR-11) |
| v1.1.1 | 2026-11-18 | Основная ветка — `master` (а не `main`): §10.2, §10.5, ADR-8, §12; тег образа dev-сборок — `:master` |
| v1.1 | 2026-11-18 | Процесс разработки: trunk-based git, CI (GitHub Actions), публикация образов в GHCR, GitOps-выкатка через Argo CD (§10.2, §10.3, §10.5, ADR-8, ADR-9, §12) |
| v1.0 | 2026-11-18 | Спека утверждена как базовая для MVP |
| v0.1.3 | 2026-11-18 | `Idempotency-Key` в MVP; явная семантика: создание — exactly-once, выполнение — at-most-once по умолчанию (§1.3, §5, §6.4, §7, ADR-7) |
| v0.1.2 | 2026-11-18 | Направление после MVP — DAG задач (§15) |
| v0.1.1 | 2026-11-17 | Транзакция Dispatcher-а и её таймауты (§5), `lock_timeout` для cancel, таблица таймаутов (§13) |
| v0.1 | 2026-11-17 | Первая версия по итогам архитектурного интервью |
