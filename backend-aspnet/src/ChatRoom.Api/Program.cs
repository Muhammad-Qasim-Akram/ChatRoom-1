using ChatRoom.Api.Data;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

// ---------------------------------------------------------------------------
// SERVICES (dependency injection container).
// In Django you "import" things and they are globally available; in ASP.NET you
// register services here and they are injected via constructor parameters.
// ---------------------------------------------------------------------------

builder.Services.AddControllers();

// Swagger / OpenAPI so you can click-test every endpoint (Django had no equivalent).
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

// Register the DbContext. The connection string comes from configuration
// (appsettings / user-secrets / environment) — never hardcoded here.
var connectionString = builder.Configuration.GetConnectionString("Default");
builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseNpgsql(connectionString)); // Npgsql = the PostgreSQL EF Core provider

// CORS: Django used CORS_ALLOW_ALL_ORIGINS = True. We mirror that here.
// (The SPA calls the API from a different origin, so this is required.)
builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowFrontend", policy =>
        policy.AllowAnyOrigin().AllowAnyHeader().AllowAnyMethod());
});

var app = builder.Build();

// ---------------------------------------------------------------------------
// HTTP PIPELINE (middleware order matters — this is the ASP.NET equivalent of
// Django's MIDDLEWARE list; order here is the order requests flow through).
// ---------------------------------------------------------------------------

// Global exception handler: turns any unhandled exception into a consistent
// JSON error instead of a stack trace / HTML page.
app.UseExceptionHandler(errorApp =>
{
    errorApp.Run(async context =>
    {
        context.Response.StatusCode = StatusCodes.Status500InternalServerError;
        context.Response.ContentType = "application/json";
        // DRF-style error shape so the frontend's error handling keeps working.
        await context.Response.WriteAsJsonAsync(new { detail = "Internal server error" });
    });
});

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();   // serves the OpenAPI document at /swagger/v1/swagger.json
    app.UseSwaggerUI(); // serves the interactive UI at /swagger
}

app.UseCors("AllowFrontend");

app.UseAuthentication(); // added in Phase 2 (JWT bearer); harmless until then
app.UseAuthorization();

app.MapControllers();

app.Run();