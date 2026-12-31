using TaskFlow.Contracts.Workers;
using TaskFlow.ServiceDefaults;
using TaskFlow.ServiceDefaults.Tracing;
using TaskFlow.Worker.Cancellation;
using TaskFlow.Worker.Consumers;
using TaskFlow.Worker.Diagnostics;
using TaskFlow.Worker.Execution;
using TaskFlow.Worker.Heartbeats;
using TaskFlow.Worker.Hosting;
using TaskFlow.Worker.Logs;
using TaskFlow.Worker.Messaging;
using TaskFlow.Worker.Protocol;
using TaskFlow.Worker.Terminals;

var builder = WebApplication.CreateSlimBuilder(args);
builder.AddServiceDefaults();
builder.Services.AddUntracedPublish<WorkerHeartbeat>();
builder.AddMessaging(c => c.AddWorkerConsumers());

builder.Services.AddProcessExecution();
builder.Services.AddTerminals();
builder.Services.AddWorkerSlots();
builder.Services.AddWorkerShutdown();
builder.Services.AddJobCancellation();
builder.Services.AddJobLogs();
builder.Services.AddSingleton(new WorkerIdentity(Id: Environment.MachineName));
builder.Services.AddSingleton<WorkerMetrics>();
builder.Services.AddSingleton<IConnectionWatcher, ConnectionWatcher>();
builder.Services.AddWorkerHeartbeat();

var app = builder.Build();
app.MapDefaultEndpoints();

await app.RunAsync();
