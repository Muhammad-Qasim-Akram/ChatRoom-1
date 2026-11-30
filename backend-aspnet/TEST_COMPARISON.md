# TEST_COMPARISON — Django vs ASP.NET Core

Phase 5 result. Test project: `tests/ChatRoom.Tests` (xUnit). DB for tests: SQLite in-memory
(the production DB stays PostgreSQL; only the provider differs in tests).

**Result: 31 passed, 0 failed** (17 unit + 14 integration).

## What is covered
- **Unit:** `PasswordHasherTests` (Django PBKDF2 verify + rehash flag), `SlugifyTests`
  (Django slugify cases), `TokenServiceTests` (issue/rotate/reuse-family-revoke/logout),
  `RealtimeServiceTests` (save message + notify other member only, reaction add/remove, online).
- **Integration (real controllers + JSON + middleware):** `AuthTests`, `ChatTests`.

## Endpoint-by-endpoint comparison

| Endpoint | Django (DRF) | ASP.NET Core | Match? | Notes / differences |
|---|---|---|---|---|
| `POST /api/auth/register/` | 201 + `{id,username,email,date_joined}`; 400 field errors | same | ✅ | `date_joined` snake_case; password never returned. Dup username → `{username:["this username is already taken"]}`; mismatch → `{non_field_errors:["passwords dont match bro"]}`. |
| `POST /api/auth/login/` | 200 `{access,refresh}`; 401 `{detail}` | same | ✅ | Same 401 message `No active account found with the given credentials`. |
| `POST /api/auth/refresh/` | 200 `{access}` (+refresh, rotation) | 200 `{access,refresh}` | ✅ (superset) | ASP.NET adds **revocation + family reuse detection** (new behavior, agreed). Response shape still includes `access`. |
| `POST /api/auth/logout/` | — (did not exist) | 200 `{message:"logged out"}` | ➕ new | Additive; revokes the refresh token. Frontend does not call it yet. |
| `GET /api/auth/profile/` | 200 `UserSerializer`; 401 anon | same | ✅ | `[Authorize]`. |
| `GET /api/chat/rooms/` | 200 array ordered by name + counts | same | ✅ | `message_count`/`members_count` snake_case. |
| `POST /api/chat/rooms/` | 201, slug=slugify(name), creator joined; 400 dup name | same | ✅ | Slugify matches Django (accents, punctuation, spacing). |
| `GET /api/chat/rooms/<slug>/` | 200 + `recent_messages` (last 50 asc); 404 `{detail:"Not found."}` | same | ✅ | |
| `POST /api/chat/rooms/<slug>/join/` | 200 `{message:"joined <name>"}`; 404 `{error:"room not found"}` | same | ✅ | Idempotent join. |
| `GET /api/chat/rooms/<slug>/messages/?before=` | 200 ≤30 ascending; `id < before` | same | ✅ | `before` treated as message id (Django `id__lt`). |
| `POST /api/chat/messages/<id>/react/` | 201 reaction / 200 `{message:"reaction removed"}`; 400 `{error:"emoji is required"}`; 404 `{error:"message not found"}` | same | ✅ | Toggle semantics identical. |
| `GET /api/chat/notifications/` | 200 unread, newest first | same | ✅ | |
| `POST /api/chat/notifications/read/` | 200 `{message:"all marked as read"}` | same | ✅ | Single `ExecuteUpdate`. |
| `GET /api/chat/notifications/unread-count/` | 200 `{count}` | same | ✅ | |
| `GET/PUT/PATCH /api/chat/profile/<username>/` | 200 profile; 403 `{error:"not your profile"}`; 404 | same | ✅ | PATCH/PUT apply provided fields; `last_seen` touched. |
| `WS /ws/chat/<slug>/?token=` | Channels consumer frames | raw WS, same frames | ✅ | See differences below. |

## Known behavior differences (to carry into the final report)
1. **Refresh tokens are revocable** in ASP.NET (rotation + family revoke on reuse + logout). Django/SimpleJWT was stateless and never revoked. Response shape unchanged.
2. **WS `timestamp` format:** ASP.NET emits Django's `str(datetime)` layout (`YYYY-MM-DD HH:MM:SS+00:00`); REST DTOs use ISO-8601 (`...T...`). Both parse with JS `new Date()`.
3. **WS reaction on missing message** broadcasts `action:"error"` (Django did the same; the SPA treats non-`added` as a removal).
4. **WS fan-out is in-memory** (single instance). Multi-instance needs the Redis-backed `IRoomConnectionManager` (swap point exists; not built).
5. **Tests use SQLite**, production uses PostgreSQL. EF model is provider-agnostic; the Npgsql migration is unchanged.
6. **`System.Security.Cryptography.Pkcs` / `SQLitePCLRaw` advisories** are transitive NuGet warnings only; not used by app code.

## How to run
```powershell
cd backend-aspnet
dotnet test
```