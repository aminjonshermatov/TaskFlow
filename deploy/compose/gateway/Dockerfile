FROM node:26.15-alpine AS ui
WORKDIR /taskflow/ui/taskflow-ui
COPY ui/taskflow-ui/package.json ui/taskflow-ui/package-lock.json ./
RUN --mount=type=cache,id=npm,target=/root/.npm,sharing=locked \
    npm ci --no-audit --no-fund
COPY src/TaskFlow.Coordinator/openapi.json /taskflow/src/TaskFlow.Coordinator/openapi.json
COPY ui/taskflow-ui/ ./
RUN --mount=type=cache,id=angular,target=/taskflow/ui/taskflow-ui/.angular/cache \
    NG_CLI_ANALYTICS=false npm run build

FROM caddy:2.11-alpine
COPY deploy/compose/gateway/Caddyfile /etc/caddy/Caddyfile
COPY --from=ui /taskflow/ui/taskflow-ui/dist/taskflow-ui/browser /srv/ui
