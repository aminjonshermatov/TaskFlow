# TaskFlow UI

Angular-клиент TaskFlow (spec §8): zoneless, Angular Material 3, NgRx SignalStore. Код UI пишет Claude, владелец проекта ревьюит.

## Запуск

Нужно: Node из `.nvmrc` (сейчас 26 LTS; с [fnm](https://github.com/Schniz/fnm) версия переключается сама при `cd`).

```bash
npm ci
npm start                 # http://localhost:4200, /api проксируется на координатор
```

По умолчанию API ожидается на `http://localhost:8080` — шлюз перед координаторами в `docker compose --profile full`, его адрес не меняется при рестартах. Координатор, запущенный из Rider, слушает `5282`:

```bash
TASKFLOW_API_URL=http://localhost:5282 npm start
```

Адрес API в собранном приложении — `public/config.json`, читается при старте: один и тот же билд работает за любым gateway.

- `apiBaseUrl` — origin координатора; пути из OpenAPI уже начинаются с `/api/...`. Пусто — тот же origin (dev-прокси, gateway на том же домене), иначе `http(s)://host[:port]` без `/` в конце.
- `httpRetryDelaysMs` — паузы перед повторами транзиентных ошибок (spec §13), по умолчанию `[500, 1000, 2000]`.

## Клиент API

TS-клиент генерирует `ng-openapi-gen` (`ng-openapi-gen.json`) из `src/TaskFlow.Coordinator/openapi.json` в `src/app/core/api/generated/`. Каталог не коммитится и создаётся заново перед `start`, `build`, `test`, `lint` (`npm run gen:api` — вручную). Используются функции на операцию через `Api.invoke(fn, params)`, Observable, без толстых сервисов.

Поведение запроса настраивается через `requestContext({ noRetry, silent, noGlobalError })` (`core/http/request-options.ts`):

| Опция           | Что делает                                                          |
| --------------- | ------------------------------------------------------------------- |
| `noRetry`       | не повторять даже транзиентные ошибки                               |
| `silent`        | не показывать полосу загрузки (фоновый опрос)                       |
| `noGlobalError` | не показывать snackbar: ошибку (`ApiError`) обрабатывает вызывающий |

Повторяются только безопасные запросы: `GET`, `POST` с `Idempotency-Key` (повтор с тем же ключом не создаёт второй job, spec §5.3) и `POST …/cancel` (повтор даёт `202` или `409`). Транзиентные ошибки — сеть, `502`, `503`, `504`; пауза — `Retry-After` или backoff с джиттером. Ошибки валидации (`400` с полями) snackbar не показывают — их показывает форма.

Все ошибки HTTP приходят вызывающему как `ApiError` (`core/http/api-error.ts`: `kind` — `network` / `validation` / `problem`, `status`, `fieldErrors`), а не `HttpErrorResponse`: сужайте тип через `instanceof ApiError`.

SSE — `SseClient.connect(EVENT_STREAM)` / `connect(jobLogStream(id))` (`core/sse`, `core/api/sse-streams.ts`): типы данных событий — из сгенерированных моделей, имена событий сверяются тестом с `x-sse-events` в `openapi.json`, `open` приходит на каждое подключение и переподключение, отписка закрывает `EventSource`.

## Проверки

```bash
npm run lint              # eslint: строгий TS, границы слоёв, i18n в шаблонах
npm run format:check      # prettier
npm test                  # Vitest в watch-режиме; npm run test:ci — один прогон
npm run build             # production-сборка с бюджетами бандла
npm run i18n:check        # строки без перевода в src/locale/messages.en.json (spec §8.5)
npm run e2e               # Playwright, приёмка M4; нужен стек compose — см. README в корне
```

## Слои (spec §8.2)

```
src/app/
  core/        HTTP, SSE, конфиг, тема, иконки, обработка ошибок, маршрутизация
  shared/      UI-компоненты без доменной логики
  entities/    доменные модели, общие store-ы и компоненты (job, позже run)
  features/    страницы, каждая — ленивый маршрут
```

Импорт только «вниз»: `features` → `entities` → `shared`, всё → `core`. Фича не импортирует другую фичу. Нарушение — ошибка `npm run lint`.

## Иконки

Material Symbols подключаются как SVG по одной (`src/app/core/icons/icons.ts`), а не шрифтом: в бандл попадают только используемые иконки. Новая иконка — импорт файла из `@material-symbols/svg-400/outlined/` и строка в `ICONS`.
