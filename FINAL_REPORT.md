# FINAL REPORT — Django → ASP.NET Core migration

The Django backend (`backend/`) is **untouched and still runnable**. The new backend lives in
`backend-aspnet/` and targets **.NET 10 (LTS)**. All phases are complete; `dotnet test` = **31 passed**.

---

## 1. What was migrated and where it lives now

| Django | ASP.NET Core (in `backend-aspnet/src/ChatRoom.Api`) |
|---|---|
| `config/settings.py`, `urls.py`, `asgi.py` | `Program.cs` (DI, middleware, auth, CORS, Swagger) |
| `users/` (register/login/refresh/profile) | `Controllers/AuthController.cs`, `Services/AuthService.cs`, `Services/TokenService.cs`, `Security/DjangoPasswordHasher.cs`, `Dtos/AuthDtos.cs` |
| `chat/` models | `Data/Entities/*`, `Data/AppDbContext.cs`, `Data/Configurations.cs` (same table/column names) |
| `chat/` views/serializers | `Controllers/{Rooms,Reactions,Notifications,Profile}Controller.cs`, `Services/ChatServices.cs`, `Dtos/ChatDtos.cs` |
| `chat/consumers.py`, `middleware.py`, `routing.py` | `Middleware/ChatWebSocketMiddleware.cs`, `Realtime/RealtimeService.cs`, `Realtime/IRoomConnectionManager.cs` |
| Migrations | `Migrations/20261130125827_InitialCreate` (Django schema + new `refresh_tokens`) |
| `requirements.txt` packages | EF Core 10 + Npgsql, JwtBearer, Swashbuckle, StackExchange.Redis-ready manager |
| — (no tests) | `tests/ChatRoom.Tests` (xUnit unit + integration) |

Supporting services: **PostgreSQL** (reused) and **Redis** (channel layer). Redis is not required for
the raw-WebSocket build (in-memory fan-out); the `IRoomConnectionManager` interface is the swap point
for a Redis/SignalR backplane when you scale out.

## 2. What was NOT migrated (and why)
- **Django admin site** — skipped per your decision. It exposed: `UserProfile`, `Room`, `Message`,
  `MessageReaction`, `Notification`. (Build one later only if you ask.)
- **Celery / background tasks / email / media uploads / Django cache framework** — none existed.
- **Django `django_*` tables** — left alone; the new backend never touches them.
- **WhiteNoise static serving** — not needed (the SPA is separate; no user uploads).

## 3. Behavior differences (Django vs ASP.NET)
1. **Refresh tokens are revocable** now: rotation on every refresh, revoke on logout
   (`POST /api/auth/logout/`, new), and whole-family revoke if a rotated token is reused.
   Django/SimpleJWT was stateless and never revoked. Response shape `{access,refresh}` unchanged.
2. **Password hashes:** new passwords use ASP.NET Identity format; existing Django `pbkdf2_sha256`
   hashes still verify and are rehashed on next login. (No data existed, so none to convert.)
3. **WS `timestamp`** uses Django's `str(datetime)` layout (`YYYY-MM-DD HH:MM:SS+00:00`); REST DTOs
   use ISO-8601. Both parse in JS `new Date()`.
4. **WS reaction on missing message** broadcasts `action:"error"` (same as Django).
5. **WS fan-out is in-memory** (single instance). Multi-instance needs the Redis-backed manager.
6. **Tests use SQLite**; production uses PostgreSQL (EF model is provider-agnostic).
7. **JSON is snake_case** everywhere (global policy) — matches Django.
8. NuGet advisory warnings on transitive `System.Security.Cryptography.Pkcs` / `SQLitePCLRaw` — unused.

## 4. Run both side by side and switch over safely
Prereqs: .NET 10 SDK, PostgreSQL, Node (for the SPA).

```powershell
# 1) Django (unchanged), port 8000
cd backend; .venv\Scripts\python manage.py runserver 0.0.0.0:8000

# 2) ASP.NET on a different port (8001) so both can run together
cd backend-aspnet
dotnet user-secrets set "ConnectionStrings:Default" "Host=localhost;Port=5432;Database=chatapp;Username=postgres;Password=YOUR_PW"
dotnet user-secrets set "Jwt:SigningKey" "<a 32+ char random secret>"
dotnet run --project src/ChatRoom.Api --urls http://localhost:8001

# 3) Frontend against the new backend (no code change; just env)
cd frontend
$env:REACT_APP_API_URL="http://localhost:8001/api"; $env:REACT_APP_WS_URL="ws://localhost:8001"; npm start
```

**Switch-over:** point `REACT_APP_API_URL`/`REACT_APP_WS_URL` at the ASP.NET host, run
`dotnet ef database update` once (see §5), then stop Django. Rollback = point the env back at 8000.
The DB is shared, so both can read/write the same tables during the trial (migrations only ADD
`refresh_tokens`; they don't alter Django tables).

## 5. Manual steps (secrets, DB, deployment)
- **Secrets (never committed):**
  - `ConnectionStrings:Default` (PostgreSQL DSN)
  - `Jwt:SigningKey` (≥32 chars)
  - Optional: `Jwt:Issuer`, `Jwt:Audience`, `Jwt:AccessMinutes`, `Jwt:RefreshDays`.
- **Database:** take a `pg_dump` before applying migrations anywhere; work on a local restored copy.
  Apply with `dotnet ef database update --project src/ChatRoom.Api --startup-project src/ChatRoom.Api`.
  (No data existed, so this just creates the schema + `refresh_tokens`.)
- **Deployment:** `backend-aspnet/Dockerfile` (ASP.NET listens on `:8080`) or run as a service.
  Django used nixpacks/`Procfile`; the new backend can use the Dockerfile or `dotnet publish`.

## 6. Final checklist
- [x] Django project untouched and runnable.
- [x] Solution builds (`dotnet build`, 0 errors) and tests pass (31/31).
- [x] Same URLs/methods/status codes/JSON (snake_case) and error shapes (`{detail}`, `{error}`, `{field:[]}`).
- [x] Django PBKDF2 verification + rehash; JWT access/refresh with rotation + family revocation.
- [x] Raw WebSocket at the same path/frames behind a swappable `IRoomConnectionManager`.
- [x] Secrets externalized (user-secrets/env); no secrets in source.
- [x] Swagger/OpenAPI, global exception handling, layered architecture (Controllers/Services/Data/DTOs).
- [x] `MIGRATION_PLAN.md`, `TEST_COMPARISON.md`, this report, README with run/migrate/test steps.
- [ ] You: set the two secrets, take a `pg_dump`, run `database update` on a local copy, then switch the frontend env.

## 7. Frontend changes required
**None.** The SPA already works against the new backend by setting `REACT_APP_API_URL` and
`REACT_APP_WS_URL`. (Django's `python-decouple`/`dj-database-url`/WhiteNoise/CORS are replaced by
ASP.NET config + CORS policy; no SPA code touched.)