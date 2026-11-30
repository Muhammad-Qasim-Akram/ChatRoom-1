using ChatRoom.Api.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace ChatRoom.Tests;

// Small helper for unit tests that need a real (SQLite in-memory) AppDbContext.
public static class TestDb
{
    public static async Task<(AppDbContext db, SqliteConnection conn)> NewAsync()
    {
        var conn = new SqliteConnection("DataSource=:memory:");
        conn.Open();
        var opts = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(conn).Options;
        var db = new AppDbContext(opts);
        await db.Database.EnsureCreatedAsync();
        return (db, conn);
    }
}