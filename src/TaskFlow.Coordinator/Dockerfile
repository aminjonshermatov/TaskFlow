FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /taskflow

COPY global.json Directory.Build.props Directory.Packages.props .editorconfig ./
COPY src/TaskFlow.Contracts/TaskFlow.Contracts.csproj src/TaskFlow.Contracts/packages.lock.json src/TaskFlow.Contracts/
COPY src/TaskFlow.ServiceDefaults/TaskFlow.ServiceDefaults.csproj src/TaskFlow.ServiceDefaults/packages.lock.json src/TaskFlow.ServiceDefaults/
COPY src/TaskFlow.Persistence/TaskFlow.Persistence.csproj src/TaskFlow.Persistence/packages.lock.json src/TaskFlow.Persistence/
COPY src/TaskFlow.Coordinator/TaskFlow.Coordinator.csproj src/TaskFlow.Coordinator/packages.lock.json src/TaskFlow.Coordinator/
RUN --mount=type=cache,id=nuget,target=/root/.nuget/packages,sharing=locked \
    dotnet restore src/TaskFlow.Coordinator/TaskFlow.Coordinator.csproj --locked-mode

COPY src/TaskFlow.Contracts/ src/TaskFlow.Contracts/
COPY src/TaskFlow.ServiceDefaults/ src/TaskFlow.ServiceDefaults/
COPY src/TaskFlow.Persistence/ src/TaskFlow.Persistence/
COPY src/TaskFlow.Coordinator/ src/TaskFlow.Coordinator/
RUN --mount=type=cache,id=nuget,target=/root/.nuget/packages,sharing=locked \
    dotnet publish src/TaskFlow.Coordinator/TaskFlow.Coordinator.csproj \
    -c Release \
    -o /app/publish \
    /p:UseAppHost=false \
    /p:OpenApiGenerateDocuments=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "TaskFlow.Coordinator.dll"]
