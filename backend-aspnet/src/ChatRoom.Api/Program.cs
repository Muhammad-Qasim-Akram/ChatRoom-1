using System.Text;
using System.Text.Json;
using ChatRoom.Api.Data;
using ChatRoom.Api.Data.Entities;
using ChatRoom.Api.Middleware;
using ChatRoom.Api.Realtime;
using ChatRoom.Api.Security;
using ChatRoom.Api.Services;
using ChatRoom.Api.Storage;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);

// ---------------------------------------------------------------------------
// SERVICES (dependency injection container).
// In Django you "import" things and they are globally available; in ASP.NET you
// register services here and they are injected via constructor parameters.
// ---------------------------------------------------------------------------

// snake_case JSON so the API matches what Django/DRF returned (e.g. date_joined).
// This single policy replaces the need for per-field naming in every DTO.
builder.Services.AddControllers()
    .AddJsonOptions(o =>
        o.JsonSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower);

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

// Register the DbContext. The connection string comes from configuration
// (appsettings / user-secrets / environment) — never hardcoded here.
var connectionString = builder.Configuration.GetConnectionString("Default");
builder.Services.AddDbContext<AppDbContext>(options => options.UseNpgsql(connectionString));

// JWT settings (Jwt section). SigningKey is a secret -> user-secrets / env.
var jwt = builder.Configuration.GetSection("Jwt").Get<JwtOptions>() ?? new JwtOptions();
if (string.IsNullOrWhiteSpace(jwt.SigningKey))
{
    throw new InvalidOperationException(
        "Jwt:SigningKey is not configured. Set it via 'dotnet user-secrets set \"Jwt:SigningKey\" \"<32+ char secret>\"' " +
        "or the environment variable Jwt__SigningKey.");
}
builder.Services.Configure<JwtOptions>(builder.Configuration.GetSection("Jwt"));

// Authentication: JWT bearer (replaces SimpleJWT). [Authorize] then protects endpoints.
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = jwt.Issuer,
            ValidateAudience = true,
            ValidAudience = jwt.Audience,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.SigningKey)),
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromSeconds(30),
        };
    });
builder.Services.AddAuthorization();

// App services.
builder.Services.AddSingleton<IPasswordHasher<User>, DjangoPasswordHasher>(); // Django-compatible hashing
builder.Services.AddScoped<ITokenService, TokenService>();
builder.Services.AddScoped<IAuthService, AuthService>();

// Chat services (rooms, messages, reactions, notifications, profile).
builder.Services.AddScoped<IRoomAccessService, RoomAccessService>(); // single visibility check
builder.Services.AddScoped<IRoomsService, RoomsService>();
builder.Services.AddScoped<IMessagesService, MessagesService>();
builder.Services.AddScoped<IReactionsService, ReactionsService>();
builder.Services.AddScoped<INotificationsService, NotificationsService>();
builder.Services.AddScoped<IProfileService, ProfileService>();
builder.Services.Configure<CallsOptions>(builder.Configuration.GetSection("Calls"));
builder.Services.Configure<LiveKitOptions>(builder.Configuration.GetSection("LiveKit"));
builder.Services.AddSingleton<ICallProvider, LiveKitCallProvider>();
builder.Services.AddSingleton<ICallInviteRateLimiter, InMemoryCallInviteRateLimiter>();
builder.Services.AddScoped<ICallsService, CallsService>();

// Realtime: swappable connection manager (raw WebSocket now, SignalR later) + per-request service.
builder.Services.AddSingleton<IRoomConnectionManager, WebSocketRoomConnectionManager>();
builder.Services.AddSingleton<IUserConnectionManager, WebSocketUserConnectionManager>();
builder.Services.AddScoped<IRealtimeService, RealtimeService>();

// File storage (S3-compatible: R2 / S3 / MinIO). Secrets come from user-secrets / env.
// In Testing we swap IFileStorage for a fake (see CustomWebApplicationFactory), so we do
// not require real storage config there.
builder.Services.Configure<StorageOptions>(builder.Configuration.GetSection("Storage"));
if (!builder.Environment.IsEnvironment("Testing"))
{
    var storage = builder.Configuration.GetSection("Storage").Get<StorageOptions>() ?? new StorageOptions();
    var endpoint = string.IsNullOrWhiteSpace(storage.ServiceUrl) ? storage.Endpoint : storage.ServiceUrl;
    if (string.IsNullOrWhiteSpace(endpoint) ||
        string.IsNullOrWhiteSpace(storage.AccessKey) ||
        string.IsNullOrWhiteSpace(storage.SecretKey))
    {
        throw new InvalidOperationException(
            "Storage is not configured. Set Storage:ServiceUrl (or Storage:Endpoint), Storage:AccessKey, " +
            "Storage:SecretKey (user-secrets or env Storage__ServiceUrl etc.). See docker-compose.yml for local MinIO.");
    }
}
builder.Services.AddSingleton<IFileStorage, S3FileStorage>();
builder.Services.AddScoped<IFileService, FilesService>();
builder.Services.AddScoped<ChatRoom.Api.Files.IThumbnailService, ChatRoom.Api.Files.ThumbnailService>();

// Background: remove abandoned uploads / never-sent files after 24h.
builder.Services.AddHostedService<ChatRoom.Api.BackgroundServices.UploadCleanupService>();
// Background: verify claimed hashes after upload (dedup integrity).
builder.Services.AddHostedService<ChatRoom.Api.BackgroundServices.FileVerificationService>();
builder.Services.AddHostedService<ChatRoom.Api.BackgroundServices.CallReconcilerService>();

// The API origin is separate from the object-store CORS policy used by presigned URLs.
var corsOrigins = builder.Configuration.GetSection("Cors:Origins").Get<string[]>() ?? Array.Empty<string>();
if (builder.Environment.IsDevelopment() && corsOrigins.Length == 0)
    corsOrigins = new[] { "http://localhost:3000" };
if (!builder.Environment.IsDevelopment() &&
    !builder.Environment.IsEnvironment("Testing") &&
    corsOrigins.Length == 0)
{
    throw new InvalidOperationException("Configure Cors:Origins with the frontend origin(s).");
}

builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowFrontend", policy =>
        policy.WithOrigins(corsOrigins).AllowAnyHeader().AllowAnyMethod());
});

var app = builder.Build();

// ---------------------------------------------------------------------------
// HTTP PIPELINE (middleware order matters — the ASP.NET equivalent of Django's
// MIDDLEWARE list; order here is the order requests flow through).
// ---------------------------------------------------------------------------

// 500 handler (innermost safety net). Writes DRF-style { detail } JSON.
app.UseExceptionHandler(errorApp =>
{
    errorApp.Run(async context =>
    {
        context.Response.StatusCode = StatusCodes.Status500InternalServerError;
        context.Response.ContentType = "application/json";
        await context.Response.WriteAsJsonAsync(new { detail = "Internal server error" });
    });
});

// Maps our ValidationException -> 400 {field:[msg]} and UnauthorizedException -> 401 {detail}.
app.UseMiddleware<ExceptionHandlingMiddleware>();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseCors("AllowFrontend");

app.UseWebSockets();                       // enable raw WebSocket support (Django Channels equivalent)
app.UseMiddleware<ChatWebSocketMiddleware>(); // handles ws/chat/{slug}/?token=...

app.UseAuthentication(); // must come before UseAuthorization
app.UseAuthorization();

app.MapControllers();

app.Run();

// Exposed so integration tests (WebApplicationFactory<Program>) can boot the app.
public partial class Program { }