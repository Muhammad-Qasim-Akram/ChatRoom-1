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

## File sharing

The React app defaults to the local ASP.NET API at `http://localhost:5086/api`
and WebSocket at `ws://localhost:5086`. Override these at build time with
`REACT_APP_API_URL` and `REACT_APP_WS_URL` when the frontend and API are deployed
on different hosts.

File bytes are uploaded directly from the browser to S3-compatible storage using
presigned multipart URLs. Start local MinIO with `docker compose up -d minio`, then
configure the API from `src/ChatRoom.Api`:

```powershell
dotnet user-secrets set "Storage:ServiceUrl" "http://localhost:9000"
dotnet user-secrets set "Storage:AccessKey" "minioadmin"
dotnet user-secrets set "Storage:SecretKey" "minioadmin"
dotnet user-secrets set "Storage:Bucket" "chatroom"
dotnet user-secrets set "Storage:Region" "us-east-1"
```

These are local-development credentials only. For production, use the provider's
endpoint, access key, secret key, bucket, and signing region via secret environment
variables (`Storage__ServiceUrl`, `Storage__AccessKey`, `Storage__SecretKey`,
`Storage__Bucket`, and `Storage__Region`).

Configure the bucket's CORS policy separately from API CORS. Allow the frontend
origin, `PUT`, `GET`, and `HEAD`; allow the headers required by the provider and
expose `ETag` so the browser can complete multipart uploads. For local MinIO, the
origin is `http://localhost:3000`. For the API, production must set
`Cors__Origins__0` (and additional indexed values for additional origins) to the
exact frontend origin. The API intentionally does not allow every origin.

If an upload fails, inspect the browser Network panel: `/api/files/init` and
`/complete` failures are API/storage errors; a failed presigned `PUT` is usually
bucket CORS, permissions, or an expired URL. Check the API logs for the underlying
exception rather than relying on the generic 500 response.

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