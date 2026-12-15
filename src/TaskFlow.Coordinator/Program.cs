using TaskFlow.Coordinator.Bootstrap;
using TaskFlow.Coordinator.Jobs;
using TaskFlow.Coordinator.Jobs.Http;
using TaskFlow.Persistence;
using TaskFlow.ServiceDefaults;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddDbContextHealthCheck();
builder.AddServiceDefaults();
builder.AddPostgres();
builder.AddMessaging(c => c.AddJobSaga());

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<JobService>();

builder.Services.AddJobDispatcher();

builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<DatabaseUnavailableExceptionHandler>();
builder.Services.Configure<ExceptionHandlerOptions>(options =>
  options.StatusCodeSelector = exception => exception is BadHttpRequestException badRequest
    ? badRequest.StatusCode
    : StatusCodes.Status500InternalServerError);

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();

app.MapGet("/ping", () => "pong");

app.MapDefaultEndpoints();
app.MapJobEndpoints();

app.Run();
