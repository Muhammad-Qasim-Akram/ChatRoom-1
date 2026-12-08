using System.Data.Common;
using ChatRoom.Api.Data;
using ChatRoom.Api.Storage;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ChatRoom.Tests;

// Boots the real API with a throwaway SQLite in-memory database and test JWT config,
// so integration tests exercise the actual controllers/middleware/JSON pipeline.
//
// Config is supplied via environment variables (read by WebApplication.CreateBuilder
// at startup) because the factory's ConfigureAppConfiguration runs too late for the
// app's own configuration reads. Test parallelization is disabled (see AssemblyInfo)
// so these process-wide env vars don't race between classes.
public class CustomWebApplicationFactory : WebApplicationFactory<Program>
{
    private readonly DbConnection _connection;
    private readonly FakeFileStorage _storage = new();
    private readonly FakeCallProvider _callProvider = new();

    // Test access to the fake storage (e.g. to push uploaded part bytes).
    public FakeFileStorage Storage => _storage;
    public FakeCallProvider CallProvider => _callProvider;

    public CustomWebApplicationFactory()
    {
        Environment.SetEnvironmentVariable("Jwt__Issuer", "TestIssuer");
        Environment.SetEnvironmentVariable("Jwt__Audience", "TestAudience");
        Environment.SetEnvironmentVariable("Jwt__SigningKey", "test_signing_key_1234567890_abcdefghijklmnop");
        Environment.SetEnvironmentVariable("ConnectionStrings__Default", "Host=localhost;Database=test;Username=test;Password=test");

        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");

        builder.ConfigureServices(services =>
        {
            // Remove the app's Npgsql DbContext + options, swap in SQLite on a shared connection.
            var toRemove = services.Where(d =>
                d.ServiceType == typeof(AppDbContext) ||
                d.ServiceType.FullName?.Contains("DbContextOptions") == true ||
                d.ServiceType.FullName?.Contains("IDbContextOptionsConfiguration") == true).ToList();
            foreach (var d in toRemove) services.Remove(d);

            services.AddDbContext<AppDbContext>(o => o.UseSqlite(_connection));

            // Swap the real S3 storage for the in-memory fake.
            var storage = services.Where(d => d.ServiceType == typeof(IFileStorage)).ToList();
            foreach (var d in storage) services.Remove(d);
            services.AddSingleton<IFileStorage>(_storage);

            var callProvider = services.Where(d => d.ServiceType == typeof(ChatRoom.Api.Services.ICallProvider)).ToList();
            foreach (var descriptor in callProvider) services.Remove(descriptor);
            services.AddSingleton<ChatRoom.Api.Services.ICallProvider>(_callProvider);
        });
    }

    public AppDbContext CreateContext()
    {
        var scope = Services.CreateScope();
        return scope.ServiceProvider.GetRequiredService<AppDbContext>();
    }

    public void EnsureDb()
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.Database.EnsureCreated();
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            _connection.Dispose();
            Environment.SetEnvironmentVariable("Jwt__Issuer", null);
            Environment.SetEnvironmentVariable("Jwt__Audience", null);
            Environment.SetEnvironmentVariable("Jwt__SigningKey", null);
            Environment.SetEnvironmentVariable("ConnectionStrings__Default", null);
        }
    }
}