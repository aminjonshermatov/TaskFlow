FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /taskflow

COPY global.json Directory.Build.props Directory.Packages.props .editorconfig ./
COPY src/TaskFlow.Contracts/TaskFlow.Contracts.csproj src/TaskFlow.Contracts/packages.lock.json src/TaskFlow.Contracts/
COPY src/TaskFlow.ServiceDefaults/TaskFlow.ServiceDefaults.csproj src/TaskFlow.ServiceDefaults/packages.lock.json src/TaskFlow.ServiceDefaults/
COPY src/TaskFlow.Worker/TaskFlow.Worker.csproj src/TaskFlow.Worker/packages.lock.json src/TaskFlow.Worker/
RUN --mount=type=cache,id=nuget,target=/root/.nuget/packages,sharing=locked \
    dotnet restore src/TaskFlow.Worker/TaskFlow.Worker.csproj --locked-mode

COPY src/TaskFlow.Contracts/ src/TaskFlow.Contracts/
COPY src/TaskFlow.ServiceDefaults/ src/TaskFlow.ServiceDefaults/
COPY src/TaskFlow.Worker/ src/TaskFlow.Worker/
RUN --mount=type=cache,id=nuget,target=/root/.nuget/packages,sharing=locked \
    dotnet publish src/TaskFlow.Worker/TaskFlow.Worker.csproj \
    -c Release \
    -o /app/publish \
    /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0

RUN apt-get update \
    && apt-get install -y --no-install-recommends bubblewrap procps curl ca-certificates \
    && rm -rf /var/lib/apt/lists/*

RUN test -x /bin/bash && test -x /bin/sh && command -v bwrap ps curl

RUN mkdir -p /var/lib/taskflow/jobs \
    && chown "$APP_UID:$APP_UID" /var/lib/taskflow/jobs
ENV ProcessRunner__WorkRoot=/var/lib/taskflow/jobs

WORKDIR /app
COPY --from=build /app/publish .

USER $APP_UID
ENTRYPOINT ["dotnet", "TaskFlow.Worker.dll"]
