# ChatRoom API — ASP.NET Core (migration target)

ASP.NET Core Web API (**.NET 10 LTS**) that replaces the Django backend in `../backend`.
The Django project is **not modified** and stays runnable until this one is verified.

This is the **Phase 1** deliverable: solution, DbContext, entities, initial migration,
config wiring. Auth, endpoints, and realtime come in later phases (see `../MIGRATION_PLAN.md`).

## Layout
```
backend-aspnet/
├─ ChatRoom.sln
├─ dotnet-tools.json          # local dotnet-ef (10.0.0)
└─ src/ChatRoom.Api/
   ├─ Program.cs              # DI, middleware pipeline, Swagger, CORS
   ├─ appsettings.json        # non-secret config (connection string empty on purpose)
   ├─ Data/
   │  ├─ AppDbContext.cs      # EF Core context (= Django models + DB connection)
   │  ├─ Configurations.cs    # Fluent API: table/column names match Django exactly
   │  ├─ DesignTimeDbContextFactory.cs  # used only by `dotnet ef`
   │  └─ Entities/            # User, UserProfile, Room, Message, MessageReaction, Notification, RefreshToken
   └─ Migrations/             # InitialCreate (matches Django schema + new refresh_tokens)
```

## Prerequisites
- .NET 10 SDK (`dotnet --list-sdks` should show 10.x)
- PostgreSQL (any local/empty database is fine — there is no data to preserve)

## Configure the connection string (never hardcoded)
```powershell
dotnet user-secrets set "ConnectionStrings:Default" "Host=localhost;Port=5432;Database=chatapp;Username=postgres;Password=YOUR_PASSWORD"
```
Run that inside `src/ChatRoom.Api`. Alternatively set the environment variable
`ConnectionStrings__Default`.

## Run
```powershell
dotnet run --project src/ChatRoom.Api
# Swagger UI: https://localhost:<port>/swagger
```

## Migrations
```powershell
# from backend-aspnet/ (so the local tool is found)
dotnet dotnet-ef migrations add <Name> --project src/ChatRoom.Api --startup-project src/ChatRoom.Api
dotnet dotnet-ef database update   --project src/ChatRoom.Api --startup-project src/ChatRoom.Api
```
> The design-time factory needs `ConnectionStrings:Default` set (see above). `migrations add`
> does not connect to the DB; `database update` does.

## Tests
```powershell
cd backend-aspnet
dotnet test
```
xUnit unit tests (password hasher, slugify, token rotation, realtime) + integration tests
(SQLite in-memory) for every auth/chat endpoint. See `TEST_COMPARISON.md` for the
endpoint-by-endpoint Django vs ASP.NET comparison.

## Notes / differences from Django (so far)
- Table & column names are identical to Django (`auth_user`, `chat_*`), so the schema is familiar.
- New table `refresh_tokens` added for refresh-token rotation/revocation (Django had none).
- The EF-generated join table `chat_room_members` uses EF default columns (`MembersId`, `RoomsId`);
  harmless because the DB is empty and Django does not read it.
- `System.Security.Cryptography.Pkcs` / `SQLitePCLRaw` (transitive) show NuGet advisory warnings; not used by app code.