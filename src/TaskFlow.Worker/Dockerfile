FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /taskflow
COPY . .
RUN dotnet publish src/TaskFlow.Worker/TaskFlow.Worker.csproj \
    -c Release \
    -o /app/publish \
    /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0

RUN test -x /bin/bash && test -x /bin/sh

RUN mkdir -p /var/lib/taskflow/jobs \
    && chown "$APP_UID:$APP_UID" /var/lib/taskflow/jobs
ENV ProcessRunner__WorkRoot=/var/lib/taskflow/jobs

WORKDIR /app
COPY --from=build /app/publish .

USER $APP_UID
ENTRYPOINT ["dotnet", "TaskFlow.Worker.dll"]
