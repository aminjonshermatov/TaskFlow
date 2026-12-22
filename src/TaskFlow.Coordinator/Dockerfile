FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /taskflow
COPY . .
RUN dotnet publish src/TaskFlow.Coordinator/TaskFlow.Coordinator.csproj \
    -c Release \
    -o /app/publish \
    /p:UseAppHost=false \
    /p:OpenApiGenerateDocuments=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "TaskFlow.Coordinator.dll"]
