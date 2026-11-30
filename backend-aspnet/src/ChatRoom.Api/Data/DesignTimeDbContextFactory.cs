using ChatRoom.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace ChatRoom.Api.Data;

// Design-time factory used ONLY by the `dotnet ef` CLI (migrations add/script).
// At runtime the DbContext is created by DI in Program.cs instead.
// It reads the connection string from user-secrets / env / appsettings so we
// never commit a real secret and never hardcode one.
public class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args)
    {
        var configuration = new ConfigurationBuilder()
            .SetBasePath(Directory.GetCurrentDirectory())
            .AddJsonFile("appsettings.json", optional: false)
            .AddUserSecrets<DesignTimeDbContextFactory>(optional: true)
            .AddEnvironmentVariables()
            .Build();

        var connectionString = configuration.GetConnectionString("Default");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                "ConnectionStrings:Default is not set. Set it with 'dotnet user-secrets set \"ConnectionStrings:Default\" \"<your conn>\"' " +
                "or the environment variable ConnectionStrings__Default.");
        }

        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(connectionString)
            .Options;

        return new AppDbContext(options);
    }
}