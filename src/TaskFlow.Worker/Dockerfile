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
RUN --mount=type=cache,id=nuget,target=/root/.nuget/packages \
    dotnet publish src/TaskFlow.Worker/TaskFlow.Worker.csproj \
    -c Release \
    -o /app/publish \
    /p:UseAppHost=false

FROM ghcr.io/astral-sh/uv:0.14.0 AS uv

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS python-packages
RUN apt-get update \
    && apt-get install -y --no-install-recommends python3 \
    && rm -rf /var/lib/apt/lists/*
COPY --from=uv /uv /uvx /usr/local/bin/
COPY src/TaskFlow.Worker/job-tools/requirements.txt /tmp/requirements.txt
RUN uv pip install --system --break-system-packages --no-cache --compile-bytecode \
        --require-hashes --only-binary :all: -r /tmp/requirements.txt

FROM mcr.microsoft.com/dotnet/aspnet:10.0

RUN apt-get update \
    && apt-get install -y --no-install-recommends \
        bubblewrap procps curl ca-certificates \
        bc file gettext-base git less openssh-client rsync tree wget \
        bzip2 p7zip-full pigz unzip xz-utils zip zstd \
        fd-find gawk jq libxml2-utils miller ripgrep xmlstarlet \
        dnsutils iputils-ping netcat-openbsd socat \
        lsof strace time \
        nano vim-tiny \
        python3 python3-pip python3-venv \
        postgresql-client redis-tools sqlite3 \
        rclone \
        build-essential ccache clang cmake gdb ninja-build pkg-config \
    && ln -s /usr/bin/fdfind /usr/local/bin/fd \
    && rm -rf /var/lib/apt/lists/*

COPY --from=python-packages /usr/local/ /usr/local/

RUN test -x /bin/bash && test -x /bin/sh && command -v bwrap ps curl

RUN mkdir -p /var/lib/taskflow/jobs /var/lib/taskflow/cache \
    && chown "$APP_UID:$APP_UID" /var/lib/taskflow/jobs /var/lib/taskflow/cache
ENV ProcessRunner__WorkRoot=/var/lib/taskflow/jobs
ENV Resources__CacheRoot=/var/lib/taskflow/cache

WORKDIR /app
COPY --from=build /app/publish .

USER $APP_UID
ENTRYPOINT ["dotnet", "TaskFlow.Worker.dll"]
