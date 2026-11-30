# MIGRATION_PLAN — Django → ASP.NET Core

> Phase 0 deliverable. Audit only. No code has been written. The Django project under `backend/` is untouched and still runnable.
> Target for the new backend: `backend-aspnet/` (to be created in Phase 1).
>
> **Decisions locked by the user (see §14):** Option A raw WebSocket (no frontend change) behind a swappable interface; no admin site; refresh-token revocation with rotation + family reuse detection; reuse the existing PostgreSQL DB with a baseline EF migration (local restored copy only, pg_dump first); target **.NET 10 LTS** (SDK 10.0.115/10.0.203 confirmed installed, ASP.NET Core 10 runtime present).

---

## 1. Executive summary

| Item | Django today | Planned ASP.NET Core replacement |
|---|---|---|
| Web framework | Django 4.2.7 + DRF 3.14 | ASP.NET Core Web API (**.NET 10 LTS**) |
| Realtime | Django Channels 4 + Daphne (ASGI) | **Raw WebSocket endpoint** at the same URL, behind a swappable `IRoomConnectionManager` (SignalR-ready) |
| DB | PostgreSQL via psycopg2 | PostgreSQL via Npgsql + EF Core 8 |
| Auth | SimpleJWT 5.3 (access 60 min / refresh 7 days, rotation) | JWT bearer (Microsoft.AspNetCore.Authentication.JwtBearer) |
| Password hashing | Django PBKDF2 (`pbkdf2_sha256`) | Custom `IPasswordHasher` that verifies Django hashes + rehashes |
| Pub/Sub fan-out | Redis (channels_redis) | Redis backplane for SignalR + `IDistributedCache` |
| CORS | django-cors-headers (`CORS_ALLOW_ALL_ORIGINS`) | CORS policy in `Program.cs` |
| Static files | WhiteNoise | `UseStaticFiles` (configurable; not used by the SPA) |
| Admin | Django admin (`/admin/`) | **Not built** — decision needed (§14) |
| Background tasks | None (no Celery) | None required |
| Email | None configured | None required |
| Cache | Redis channel layer only (no Django cache framework) | `IDistributedCache` (optional) |

The app has **no Celery, no management commands, no custom managers, no file/media uploads, no email, no Django cache framework**. The only "services" are PostgreSQL and Redis (channel layer).

---

## 2. Apps, models, tables

### 2.1 Apps
- `config` — project config (settings, urls, asgi). No models.
- `users` — registration, JWT login/refresh, profile. Depends on `django.contrib.auth.User`.
- `chat` — rooms, messages, reactions, notifications, profiles, WebSocket consumer.
- Built-in Django apps in use: `admin`, `auth`, `contenttypes`, `sessions`, `messages`, `staticfiles`.

### 2.2 Auth user model
`AUTH_USER_MODEL = 'auth.User'` → the **stock Django `auth_user` table**. No custom user model. Fields used by this project: `id` (BigAutoField), `username` (unique), `email`, `password` (PBKDF2 hash), `date_joined`, plus `is_active`, `is_staff`, `is_superuser`, `first_name`, `last_name`, `last_login` (present but unused by app code).

### 2.3 Models (table names are Django defaults)

**`chat_userprofile`** (model `UserProfile`)
| Field | Type | Notes |
|---|---|---|
| `id` | BigAutoField PK | |
| `user_id` | OneToOne → `auth_user.id` | `on_delete=CASCADE`, `related_name='profile'`, unique |
| `bio` | varchar(200) | blank, default `''` |
| `avatar_url` | varchar(200) (URLField) | blank, default `''` |
| `is_online` | bool | default `False` |
| `last_seen` | datetime | `auto_now` (set on every save) |

**`chat_room`** (model `Room`)
| Field | Type | Notes |
|---|---|---|
| `id` | BigAutoField PK | |
| `name` | varchar(100) | **unique** |
| `slug` | varchar(50) (SlugField) | **unique** |
| `created_at` | datetime | `auto_now_add` |
| `members` | M2M → `auth_user` | `related_name='rooms'`, blank; join table `chat_room_members` |
| Meta | | `ordering = ['name']` |

**`chat_message`** (model `Message`)
| Field | Type | Notes |
|---|---|---|
| `id` | BigAutoField PK | |
| `room_id` | FK → `chat_room.id` | `CASCADE`, `related_name='messages'` |
| `sender_id` | FK → `auth_user.id` | `CASCADE`, `related_name='messages'` |
| `content` | text | |
| `timestamp` | datetime | `auto_now_add` |
| Meta | | `ordering = ['timestamp']` |

**`chat_messagereaction`** (model `MessageReaction`)
| Field | Type | Notes |
|---|---|---|
| `id` | BigAutoField PK | |
| `message_id` | FK → `chat_message.id` | `CASCADE`, `related_name='reactions'` |
| `user_id` | FK → `auth_user.id` | `CASCADE`, `related_name='reactions'` |
| `emoji` | varchar(10) | |
| `created_at` | datetime | `auto_now_add` |
| Meta | | `unique_together = (message, user, emoji)`; `ordering = ['created_at']` |

**`chat_notification`** (model `Notification`)
| Field | Type | Notes |
|---|---|---|
| `id` | BigAutoField PK | |
| `recipient_id` | FK → `auth_user.id` | `CASCADE`, `related_name='notifications'` |
| `sender_id` | FK → `auth_user.id` | `CASCADE`, `related_name='sent_notifications'` |
| `notif_type` | varchar(20) | choices `message`/`mention`/`reaction`, default `message` |
| `preview` | varchar(200) | |
| `room_id` | FK → `chat_room.id` | `CASCADE`, **null=True, blank=True**, `related_name='notifications'` |
| `is_read` | bool | default `False` |
| `created_at` | datetime | `auto_now_add` |
| Meta | | `ordering = ['-created_at']` |

### 2.4 Other tables present (from built-in apps)
`auth_user`, `auth_user_groups`, `auth_user_user_permissions`, `auth_group`, `auth_group_permissions`, `auth_permission`, `django_content_type`, `django_migrations`, `django_admin_log`, `django_session`.

> **Do not touch the `django_*` tables** (migration bookkeeping, content types, sessions, admin log). The new backend only reads/writes the app tables + `auth_user` and the new `refresh_tokens` table.

### 2.5 New table to add via EF migration — `refresh_tokens`
The Django app has **no** refresh-token table (SimpleJWT is stateless). Per decision, the new backend adds one for revocation:

| Field | Type | Notes |
|---|---|---|
| `id` | BigAutoField PK | |
| `user_id` | FK → `auth_user.id` | `CASCADE` |
| `token_hash` | varchar(64) | SHA-256 hex of the refresh token (never store raw) |
| `family_id` | uuid | groups all rotations of one login (for family reuse detection) |
| `expires_at` | datetime (UTC) | 7 days from issue |
| `revoked_at` | datetime null | set on revoke/rotation |
| `replaced_by_hash` | varchar(64) null | points to the rotated successor (audit) |
| `created_at` | datetime | `auto_now_add` equivalent |

This is the **only** new table created through EF migrations; everything else is baselined to the existing schema.

> **Migration strategy (Phase 2):** scaffold EF Core entities and map them to these exact table/column names (`ToTable`, `HasColumnName`) so the existing schema and data are reused with **no data loss**. EF migrations will be generated as a *baseline* against the existing DB, not applied blindly.

---

## 3. URLs, methods, views, serializers, permissions, responses

### 3.1 Auth (`/api/auth/`)
| Method | Path | View | Permission | Request | Response |
|---|---|---|---|---|---|
| POST | `/api/auth/register/` | `RegisterView` (CreateAPIView) | AllowAny | `{username, email, password, password2}` | `201` + `UserSerializer` `{id, username, email, date_joined}`. Validation errors → `400` `{field: [msg]}`. |
| POST | `/api/auth/login/` | SimpleJWT `TokenObtainPairView` | AllowAny | `{username, password}` | `200` `{access, refresh}`. Bad creds → `401 {detail: "No active account found with the given credentials"}`. |
| POST | `/api/auth/refresh/` | SimpleJWT `TokenRefreshView` | AllowAny | `{refresh}` | `200 {access}` (rotation on → may include new `refresh`). Invalid → `401 {detail: ...}`. |
| GET | `/api/auth/profile/` | `ProfileView` (RetrieveAPIView) | IsAuthenticated | — | `200` `UserSerializer` of `request.user`. |

`UserSerializer` fields: `id, username, email, date_joined` (read-only id/date_joined).

Register validation messages (exact strings, asserted by frontend error display):
- password mismatch → `"passwords dont match bro"`
- username taken → `"this username is already taken"`
- password min length 6 (DRF `min_length`).

### 3.2 Chat (`/api/chat/`)
| Method | Path | View | Permission | Behavior / Response |
|---|---|---|---|---|
| GET | `/api/chat/rooms/` | `RoomListView` | IsAuthenticated | `200` array of `RoomSerializer` ordered by `name`. |
| POST | `/api/chat/rooms/` | `RoomListView` | IsAuthenticated | Body `{name}` → slug = `slugify(name)`; creator added to members. `201` `RoomSerializer`. Duplicate name → `400 {name:["room with this name already exists."]}` (DRF unique validator). |
| GET | `/api/chat/rooms/<slug>/` | `RoomDetailView` | IsAuthenticated | `200` `RoomDetailSerializer` (RoomSerializer + `recent_messages` = last 50 ascending). Missing → `404 {detail:"Not found."}`. |
| POST | `/api/chat/rooms/<slug>/join/` | `JoinRoomView` | IsAuthenticated | Adds user to members. `200 {message:"joined <name>"}`. Missing room → `404 {error:"room not found"}`. |
| GET | `/api/chat/rooms/<slug>/messages/?before=<id>` | `MessageListView` | IsAuthenticated | `200` array (≤30) of `MessageSerializer`, **ascending** (oldest→newest of the last 30 before `before`). |
| POST | `/api/chat/messages/<id>/react/` | `MessageReactionView` | IsAuthenticated | Body `{emoji}`. Toggle. New → `201` `MessageReactionSerializer`. Removed → `200 {message:"reaction removed"}`. No emoji → `400 {error:"emoji is required"}`. Missing message → `404 {error:"message not found"}`. |
| GET | `/api/chat/notifications/` | `NotificationListView` | IsAuthenticated | `200` array of unread `NotificationSerializer` for user, newest first. |
| POST | `/api/chat/notifications/read/` | `MarkNotificationsReadView` | IsAuthenticated | Marks all unread read. `200 {message:"all marked as read"}`. |
| GET | `/api/chat/notifications/unread-count/` | `UnreadNotificationCountView` | IsAuthenticated | `200 {count: <int>}`. |
| GET/PUT/PATCH | `/api/chat/profile/<username>/` | `UserProfileView` | IsAuthenticated | GET `200` `UserProfileSerializer`. PUT/PATCH only own profile else `403 {error:"not your profile"}`. Missing → `404`. |

### 3.3 Serializer field maps (JSON shape — must match)
- **RoomSerializer**: `id, name, slug, created_at, message_count, members_count`.
- **RoomDetailSerializer**: above + `recent_messages` (array of MessageSerializer, ascending, last 50).
- **MessageSerializer**: `id, room, sender, sender_username, content, timestamp, reactions[]`.
- **MessageReactionSerializer**: `id, message, user, username, emoji, created_at`.
- **NotificationSerializer**: `id, sender_username, notif_type, preview, room_slug, is_read, created_at`.
- **UserProfileSerializer**: `username, email, bio, avatar_url, is_online, last_seen` (is_online/last_seen read-only).

All JSON is **snake_case**, datetimes are ISO-8601 (Django `USE_TZ=True`, UTC). → configure `JsonNamingPolicy.SnakeCaseLower` and ISO-8601 output.

### 3.4 WebSocket (`ws/chat/<room_slug>/?token=<access>`)
Consumer `ChatConsumer` (AsyncWebsocketConsumer), group `chat_<slug>`. Auth via `?token=` query param resolved by `JwtAuthMiddleware`.

Client→server frames:
- `{type:"message", message:"..."}` (default type = message)
- `{type:"reaction", message_id:<int>, emoji:"..."}`

Server→client frames:
- `{type:"message", message_id, message, username, timestamp}`
- `{type:"reaction", message_id, emoji, username, action:"added"|"removed"}`
- `{type:"user_join", username}`
- `{type:"user_leave", username}`

On message: save to DB, create `Notification` rows for all room members except sender (`bulk_create`), broadcast.
On connect: set profile online, join group, broadcast `user_join`. On disconnect: set offline, broadcast `user_leave`.

---

## 4. Auth setup
- **Scheme:** SimpleJWT (stateless JWT), `Authorization: Bearer <access>`.
- **Access TTL:** 60 minutes. **Refresh TTL:** 7 days. Django uses `ROTATE_REFRESH_TOKENS = True` (stateless, **no** blacklist/revocation).
- **Token claims:** `token_type`, `exp`, `iat`, `jti`, `user_id`.
- **Password hasher:** Django default `PBKDF2PasswordHasher` → `pbkdf2_sha256$<iterations>$<salt>$<b64hash>`.
- **WS auth:** token passed as query param (browsers can't set headers on WebSocket), verified by `AccessToken(token)`.
- **Frontend token storage:** `localStorage` (`access_token`, `refresh_token`, `user`). Refresh flow is **not** wired in the SPA (no interceptor for 401/refresh); tokens are simply stored.

### 4.1 Refresh-token revocation (ASP.NET only — new behavior per decision)
SimpleJWT is stateless and does not revoke. The new backend **adds revocation** while keeping the exact same response shape (`{access, refresh}`):
- A `refresh_tokens` table (§2.5) stores **hashed** refresh tokens (SHA-256), never raw.
- **Rotate on every refresh:** each `/api/auth/refresh/` call revokes the presented token and issues a new access+refresh pair in the same `family_id`.
- **Revoke on logout:** a new `POST /api/auth/logout/` (not in Django; additive, frontend does not call it yet) revokes the caller's refresh token(s). The existing endpoints/paths are unchanged.
- **Family reuse detection:** if a token that was already rotated/revoked is presented again, the **whole family** is revoked (all tokens sharing `family_id`) — stolen-token containment.
- Access tokens stay short-lived (60 min) and are not tracked server-side.
- This is a **behavior difference** vs Django (Django never revokes) and will be listed in the final report. It does not change any existing request/response the SPA relies on.

---

## 5. Middleware, signals, managers, commands
- **Middleware (Django):** Security, WhiteNoise, Session, CORS, Common, CSRF, Auth, Messages, XFrameOptions. In ASP.NET: `UseHttpsRedirection`, `UseStaticFiles`, `UseCors`, `UseAuthentication`, `UseAuthorization`, custom exception-handling middleware. (CSRF not applicable to stateless JWT API.)
- **Signals:** `users.signals.create_user_profile` — `post_save` on `User` creates a `UserProfile`. → In ASP.NET: create the profile explicitly in the registration service (domain-event style). Note: SimpleJWT login does not create users, so this only fires on register (and createsuperuser/admin).
- **Custom managers:** none.
- **Management commands:** none custom.
- **Admin:** `chat/admin.py` registers all 5 models with list displays/filters. See §14.

---

## 6. Channels / routing
- `config/asgi.py`: `ProtocolTypeRouter` → `http` = Django ASGI, `websocket` = `JwtAuthMiddleware(URLRouter(chat.routing.websocket_urlpatterns))`.
- `chat/routing.py`: `re_path(r'ws/chat/(?P<room_slug>[\w-]+)/$', ChatConsumer)`.
- Group name pattern `chat_<slug>`; channel layer = Redis (`capacity 1500`, `expiry 10`).

---

## 7. Celery / background tasks / schedules
**None.** No Celery, no beat, no cron, no custom management commands. Nothing to migrate here.

---

## 8. File/media, email, caching, Redis
- **Media/static:** WhiteNoise serves `staticfiles/` (admin assets only). No user uploads; `avatar_url` is just a URL string. → `UseStaticFiles` optional; no media pipeline needed.
- **Email:** not configured (no SMTP). Password reset not implemented.
- **Cache:** Django cache framework **not** configured/used. Redis is used **only** as the Channels layer.
- **Redis:** channel layer fan-out. → SignalR with Redis backplane (scale-out) and/or `IDistributedCache`.

---

## 9. Third-party packages
| Package | Purpose | ASP.NET equivalent |
|---|---|---|
| Django 4.2.7 | Web framework | ASP.NET Core 8 |
| djangorestframework 3.14 | REST | Controllers + DTOs |
| simplejwt 5.3 | JWT | JwtBearer + token service |
| channels 4.0 | WebSockets | SignalR |
| channels-redis 4.1 | Redis channel layer | SignalR Redis backplane |
| daphne 4.0 | ASGI server | Kestrel |
| psycopg2-binary | PG driver | Npgsql |
| django-cors-headers 4.3 | CORS | built-in CORS |
| python-decouple 3.8 | .env loading | .NET configuration + env vars |
| redis 4.6 | Redis client | StackExchange.Redis / Microsoft SignalR.StackExchangeRedis |
| gunicorn | WSGI server (unused with daphne) | Kestrel |
| whitenoise | static serving | UseStaticFiles |
| dj-database-url | parse DATABASE_URL | connection string parsing |

---

## 10. Tests that exist
**None.** No `tests.py`, no `pytest.ini`, no CI test config anywhere in `backend/`. Phase 6 will introduce xUnit unit + integration tests and compare responses against the Django app.

---

## 11. Environment variables & settings that matter
From `.env` / settings (secrets → move to `appsettings.json` + user-secrets/env, never hardcode):

| Variable | Used for | Required |
|---|---|---|
| `SECRET_KEY` | Django signing (not needed by ASP.NET JWT, but keep for reference) | Django only |
| `DEBUG` | debug flag | optional |
| `DATABASE_URL` | full PG DSN (wins over DB_*) | one of DATABASE_URL or DB_* |
| `DB_NAME`, `DB_USER`, `DB_PASSWORD`, `DB_HOST`, `DB_PORT` | PG connection | yes (if no DATABASE_URL) |
| `REDIS_URL` | Redis DSN (wins over REDIS_HOST/PORT) | one of REDIS_URL or REDIS_HOST/PORT |
| `REDIS_HOST`, `REDIS_PORT` | Redis location | yes (if no REDIS_URL) |

New ASP.NET-side settings to introduce (Phase 1): `Jwt:Issuer`, `Jwt:Audience`, `Jwt:SigningKey` (secret), `ConnectionStrings:Default`, `Redis:Connection`, `Cors:Origins`. A full variable list will be delivered in Phase 1/2.

Other notable settings: `ALLOWED_HOSTS=['*']`, `CORS_ALLOW_ALL_ORIGINS=True`, `TIME_ZONE=UTC`, `USE_TZ=True`, `DEFAULT_AUTO_FIELD=BigAutoField`, `SECURE_PROXY_SSL_HEADER`, `USE_X_FORWARDED_HOST=True`.

---

## 12. Realtime migration decision (LOCKED: Option A)
The frontend uses a **raw browser `WebSocket`** (`ChatPage.jsx:41`), not the SignalR JS client:
```
new WebSocket(`${wsUrl}/ws/chat/${slug}/?token=${accessToken}`)
```
**Decision: Option A — raw WebSocket, zero frontend changes.**
- Expose a raw WebSocket endpoint at the **exact same URL** `ws/chat/{room_slug}/?token=<access>` and the **exact same JSON frames** as the Django consumer (§3.4): `message`, `reaction`, `user_join`, `user_leave`.
- Put all socket handling behind a swappable interface (e.g. `IRoomConnectionManager` / `IRoomGroupBroadcaster`) with a raw-WebSocket implementation now, so a SignalR (or Redis-backplane) implementation can replace it later **without touching controllers or the frontend**.
- Group semantics mirror Django's `chat_<slug>` (one group per room). Scale-out via Redis pub/sub can be added behind the same interface.
- **No files in `frontend/` need to change** for realtime.

---

## 13. Django → ASP.NET Core mapping (planned)
| Django piece | ASP.NET Core replacement |
|---|---|
| Models | EF Core entities + `DbContext`, Fluent API (`ToTable`/`HasColumnName` to keep names) |
| Migrations | EF Core migrations baselined to existing schema (no data loss) |
| DRF serializers | DTOs (records) + FluentValidation/DataAnnotations |
| Views/ViewSets | **Controllers** (chosen; consistent attribute routing) |
| URL routing | Attribute routing, identical paths |
| Permissions | `[Authorize]` + policies/roles |
| SimpleJWT | JwtBearer + `JwtTokenService` (access+refresh, rotation) |
| Django PBKDF2 hashes | Custom `IPasswordHasher<DjangoUser>` verifying `pbkdf2_sha256`, rehash on login |
| Middleware | ASP.NET middleware (exception handler, CORS, auth) |
| Signals (post_save profile) | Explicit service call in registration |
| Channels consumer | Raw WebSocket endpoint + `IRoomConnectionManager` (swappable, SignalR-ready) |
| channels_redis | Redis pub/sub behind the connection manager (backplane-ready) |
| cors-headers | CORS policy in `Program.cs` |
| WhiteNoise static | `UseStaticFiles` (optional) |
| Admin site | **Not built** (decision §14.2) |
| SimpleJWT refresh (stateless) | JWT + `refresh_tokens` table with rotation + family revocation (§4.1) |
| python-decouple | .NET config + env vars + user secrets |

---

## 14. Locked decisions (from the user)
1. **Realtime — Option A (raw WebSocket), locked.** Same URL, same frames, behind a swappable `IRoomConnectionManager` interface so SignalR can replace it later with no frontend change.
2. **Admin — skip.** Do **not** build an admin site. For the final report, the Django admin exposed these models (list them if you ever want one): `UserProfile`, `Room`, `Message`, `MessageReaction`, `Notification`.
3. **Refresh tokens — add revocation, locked.** New `refresh_tokens` table (§2.5) storing **hashed** tokens; rotate on every refresh; revoke on logout (additive `POST /api/auth/logout/`); revoke the **whole token family** if a used/rotated token is presented again. Access tokens stay short-lived. Token response shape unchanged (`{access, refresh}`).
4. **Database — reuse existing PostgreSQL, locked.** Keep all data; keep existing table & column names; **never touch `django_*` tables**; use a **baseline EF Core migration** matching the current schema; only **new** tables (e.g. `refresh_tokens`) are added via migrations. Work only against a **local restored copy, never production**. **Before any migration is applied anywhere, I will tell you to take a `pg_dump` backup first.**
5. **Target framework — .NET 10 LTS, locked.** Verified: SDK `10.0.115` and `10.0.203` installed; ASP.NET Core `10.0.7`/`10.0.15` runtimes present. `net10.0` is available.

---

## 15. Phase plan (high level)
1. **Phase 0 (this doc)** — audit + plan + locked decisions. ✅ awaiting your "continue".
2. Phase 1 — solution setup (`net10.0`), `DbContext`, entities mapped to existing names, connection string, **baseline EF migration** matching current schema. **I will stop and tell you to take a `pg_dump` backup before any migration is applied anywhere.**
3. Phase 2 — auth & users incl. Django PBKDF2 compatibility, JWT access+refresh, `refresh_tokens` rotation/revocation/family reuse.
4. Phase 3 — core endpoints app-by-app with DTOs + validation.
5. Phase 4 — realtime raw WebSocket behind `IRoomConnectionManager` (same URL/frames). Background (none), email (none), storage (none), caching (optional).
6. Phase 5 — xUnit unit + integration tests, response-by-response comparison vs Django.
7. Phase 6 — minimal frontend adjustments (expected: none), env/config, Dockerfile (Django had none — uses nixpacks/Procfile), final checklist incl. list of models the Django admin exposed.

Each phase ends with a summary + commit and waits for your "continue".