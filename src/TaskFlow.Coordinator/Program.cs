using System.Text.Json.Serialization;

using Scalar.AspNetCore;

using TaskFlow.Coordinator.Bootstrap;
using TaskFlow.Coordinator.Events;
using TaskFlow.Coordinator.Events.Http;
using TaskFlow.Coordinator.Jobs;
using TaskFlow.Coordinator.Jobs.Http;
using TaskFlow.Coordinator.Logs;
using TaskFlow.Coordinator.Monitoring;
using TaskFlow.Coordinator.Resources;
using TaskFlow.Coordinator.Resources.Http;
using TaskFlow.Coordinator.Runs;
using TaskFlow.Coordinator.Runs.Http;
using TaskFlow.Coordinator.Templates;
using TaskFlow.Coordinator.Templates.Http;
using TaskFlow.Coordinator.Terminals;
using TaskFlow.Coordinator.Terminals.Http;
using TaskFlow.Coordinator.Triggers;
using TaskFlow.Coordinator.Triggers.Http;
using TaskFlow.Coordinator.Workers;
using TaskFlow.Persistence;
using TaskFlow.Persistence.Storage;
using TaskFlow.ServiceDefaults;

var builder = WebApplication.CreateBuilder(args);
if (BuildTimeOpenApi.IsGenerating)
{
  builder.Configuration.AddInMemoryCollection(BuildTimeOpenApi.PlaceholderSettings);
}

builder.Services.AddDbContextHealthCheck();
builder.Services.AddStorageHealthCheck();
builder.AddServiceDefaults();
builder.AddPostgres();
builder.AddObjectStorage();
builder.AddMessaging(c =>
{
  c.AddSagas();
  c.AddJobStatusEvents();
  c.AddWorkerHeartbeats();
});

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<JobService>();
builder.Services.AddScoped<RunService>();
builder.Services.AddJobMetrics();
builder.Services.AddRunMetrics();

builder.Services.AddJobDispatcher();
builder.Services.AddLogArchive();
builder.Services.AddJobLogStreaming();
builder.Services.AddJobStatusHub();
builder.Services.AddWorkerRegistry();
builder.Services.AddStateGauges();
builder.Services.AddAttemptWatchdog();
builder.Services.AddResources();
builder.Services.AddTriggers();
builder.Services.AddTemplates();
builder.Services.AddTerminals();

builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<DatabaseUnavailableExceptionHandler>();
builder.Services.Configure<ExceptionHandlerOptions>(options =>
  options.StatusCodeSelector = exception => exception is BadHttpRequestException badRequest
    ? badRequest.StatusCode
    : StatusCodes.Status500InternalServerError);

builder.Services.ConfigureHttpJsonOptions(options =>
  options.SerializerOptions.NumberHandling = JsonNumberHandling.Strict);
builder.Services.AddTaskFlowOpenApi();

if (BuildTimeOpenApi.IsGenerating)
{
  BuildTimeOpenApi.RemoveBackgroundServices(builder.Services);
}

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseWebSockets();

app.MapDefaultEndpoints();
app.MapJobEndpoints();
app.MapRunEndpoints();
app.MapResourceEndpoints();
app.MapTriggerEndpoints();
app.MapTemplateEndpoints();
app.MapEventEndpoints();
app.MapWorkerEndpoints();
app.MapTerminalEndpoint();

app.MapOpenApi();
if (app.Environment.IsDevelopment())
{
  app.MapScalarApiReference();
}

app.Run();
