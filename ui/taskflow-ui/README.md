# TaskFlow UI

Angular-клиент TaskFlow (spec §8): zoneless, Angular Material 3, NgRx SignalStore. Код UI пишет Claude, владелец проекта ревьюит.

## Запуск

Нужно: Node из `.nvmrc` (сейчас 26 LTS; с [fnm](https://github.com/Schniz/fnm) версия переключается сама при `cd`).

```bash
npm ci
npm start                 # http://localhost:4200, /api проксируется на координатор
```

Координатор по умолчанию ожидается на `http://localhost:8080` (compose). Запущенный из Rider слушает `5282`:

```bash
TASKFLOW_API_URL=http://localhost:5282 npm start
```

Адрес API в собранном приложении — `public/config.json` (`apiBaseUrl`), читается при старте: один и тот же билд работает за любым gateway.

## Проверки

```bash
npm run lint              # eslint: строгий TS, границы слоёв, i18n в шаблонах
npm run format:check      # prettier
npm test                  # Vitest в watch-режиме; npm run test:ci — один прогон
npm run build             # production-сборка с бюджетами бандла
npx ng extract-i18n       # извлечь строки для перевода (spec §8.5)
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
