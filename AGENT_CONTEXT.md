# AGENT_CONTEXT.md — ChatRoom project context for future agents

> **Generated:** 2026-12-08 (orientation task). No secrets, no credentials.
> **Do not commit.** This file is a reference for any agent starting on this project.

---

## 1. Architecture Overview

### Backend (ASP.NET Core 10, `backend-aspnet/src/ChatRoom.Api`)
- **Framework:** ASP.NET Core 10 (net10.0), EF Core 10, Npgsql (PostgreSQL)
- **Auth:** JWT bearer (access 60 min, refresh 7 days, rotation + family revocation). Django `pbkdf2_sha256` hashes verified and upgraded on login.
- **Realtime:** Raw WebSocket at `/ws/chat/{slug}/?token=` behind `IRoomConnectionManager` (swappable for SignalR). Frames: `message`, `reaction`, `user_join`, `user_leave`, plus call frames.
- **Per-user WebSocket:** `/ws/user/?token=&client_id=` behind `IUserConnectionManager` for call ringing/notifications across tabs.
- **Storage:** `IFileStorage` abstraction over S3-compatible (Cloudflare R2 bucket `chatroom-buc`). Presigned multipart uploads (8 MB parts, resumable). SHA-256 dedup with possession proof. Background hash verification, thumbnails (SkiaSharp), cleanup job with `zero_since`. Storage infra errors → HTTP 503 + `Retry-After`; never mark file rejected due to infra error.
- **Database:** `chatapp_db` (production), `chatroom_test` (tests; concurrency tests MUST use real PostgreSQL, never SQLite).
- **Rooms:** Types `public`, `private`, `direct`. All access via `IRoomAccessService` (single authority).
- **Calls:** LiveKit Cloud via `ICallProvider` (tokens, room/participant ops, webhook verification). `CallsService` implements state machine, host moderation, usage metering, reconciler.
- **Background services:** `UploadCleanupService`, `FileVerificationService`, `CallReconcilerService` (polls LiveKit every 30s, repairs webhook gaps, enforces max duration, marks timed-out ringing calls missed).

### Frontend (React 18 + TypeScript 4.9.5 strict, Create React App, `frontend/`)
- **Build:** `react-scripts` 5.0.1. `npm run typecheck` = `tsc --noEmit` (strict). `npm run build` = production build.
- **Types:** `frontend/src/types/` — auth, chat, files, uploads, calls, ws. Exhaustive `assertNever` switch for WebSocket frames.
- **Realtime:** Room socket (`/ws/chat/{slug}/`) + user socket (`/ws/user/`) via `UserRealtimeContext`.
- **Calls UI (dev only):** `/__call-smoke` route (`CallSmokePage.tsx`) for manual two-browser LiveKit test. Excluded from production.

---

## 2. Key Decisions & Reasons

| Decision | Reason |
|----------|--------|
| Raw WebSocket (Option A), same URL/frames as Django | Zero frontend changes; `IRoomConnectionManager` swap point for SignalR later |
| `IRoomAccessService` as sole access authority | Single source of truth for room visibility (public/private/direct) |
| JWT refresh rotation + family revocation | Django SimpleJWT was stateless; revocation adds security |
| Django PBKDF2 verify + rehash on login | No migration of existing password hashes needed |
| Snake_case JSON everywhere | Matches Django DRF output; frontend expects it |
| `IFileStorage` abstraction (R2/S3/MinIO) | Swappable; presigned URLs keep files off API |
| SHA-256 dedup + possession proof | Prevents storage waste; proves uploader has content |
| Storage errors → 503 + `Retry-After`, never `rejected` | Infra outages must not destroy user data |
| LiveKit Cloud as media provider behind `ICallProvider` | No self-hosted media server; fake provider for tests |
| Per-user WebSocket (`/ws/user/`) | Calls can ring/notify users anywhere in app, not just in room view |
| Global monthly participant-minute cap (5000) + 80% gate | LiveKit free plan is one account-wide pool; cap protects allowance |
| Per-user monthly cap (600) | Prevents single-user abuse |
| Public-room calls disabled by default (`Calls:EnablePublicRooms=false`) | Explicit approval required before enabling |
| Call log messages typed as `call_log` with `call_id` | Exactly one log per terminal call state; idempotent |
| 10-minute token TTL, identity=user ID, room=call UUID | Short-lived; no room-admin or privileged grants |
| Reconciler polls LiveKit every 30s | Repairs webhook gaps (esp. localhost), enforces limits |

---

## 3. Standing Rules (Never Break)

1. **Never** read, print, set, overwrite, or change user-secrets values or credentials. If a setting looks wrong, report and ask. Secret keys: `LiveKit:Url`, `LiveKit:ApiKey`, `LiveKit:ApiSecret`, plus `Storage:*` and database keys.
2. **Never** print secrets, tokens, signatures, or signed URLs in output, logs, or reports.
3. **Do not** drive browser with UI automation. Test backend with API scripts/tests; give manual browser checklist for frontend.
4. **Stop every process** you start. Verify with `Get-Process` no `ChatRoom.Api` remains. Check port 5086 before starting API.
5. **Before any DB migration:** stop and tell user to run `pg_dump`. Test migrations on restored copy first, never directly on `chatapp_db`.
6. **Never weaken** a security check (room access, magic-number checks, size limits, quota, possession proof) to make something pass.
7. **No public-room calls** without explicit user approval.
8. **Do not** add dependencies, upgrade packages, or change build tool without asking.
9. **Report honestly:** say what failed and what you did not verify. Do not claim something works unless you ran it.
10. **Work in phases**, stop after each, wait for user to say continue. Commit in small commits; check diff for secrets before every commit.
11. **Short comments** in code where the reason is not obvious. User is learning.

---

## 4. How to Run & Test

### Backend
```powershell
# Prereqs: .NET 10 SDK, PostgreSQL (chatapp_db), user-secrets set
cd backend-aspnet
dotnet user-secrets set "ConnectionStrings:Default" "Host=localhost;Port=5432;Database=chatapp_db;Username=postgres;Password=..."
dotnet user-secrets set "Jwt:SigningKey" "<32+ char secret>"
dotnet user-secrets set "LiveKit:Url" "wss://..."
dotnet user-secrets set "LiveKit:ApiKey" "..."
dotnet user-secrets set "LiveKit:ApiSecret" "..."
dotnet user-secrets set "Storage:ServiceUrl" "https://..."
dotnet user-secrets set "Storage:AccessKey" "..."
dotnet user-secrets set "Storage:SecretKey" "..."
dotnet user-secrets set "Storage:Bucket" "chatroom-buc"
dotnet run --project src/ChatRoom.Api --urls http://localhost:5086
```

### Frontend
```powershell
cd frontend
npm install
# .env: REACT_APP_API_URL=http://localhost:5086/api  REACT_APP_WS_URL=ws://localhost:5086
npm start  # runs on http://localhost:3000
```

### Tests
```powershell
# Backend unit/integration tests (SQLite in-memory, no Postgres needed)
cd backend-aspnet
dotnet test --filter "FullyQualifiedName!~PostgresConcurrencyTests"

# Backend concurrency/race tests (REQUIRE real PostgreSQL chatroom_test)
# Set TestPostgres__ConnectionString env var to a restored test DB first
$env:TestPostgres__ConnectionString = "Host=localhost;Port=5432;Database=chatroom_test;Username=postgres;Password=..."
dotnet test --filter "FullyQualifiedName~PostgresConcurrencyTests"

# Frontend typecheck
cd frontend
npm run typecheck

# Frontend production build
npm run build
```

---

## 5. Current State of Calls Work (Branch `calls`)

### Phase 1 — Backend Call Core: **DONE** (implementation complete, tests pass except PostgresConcurrencyTests which need a real `chatroom_test` DB)

| Plan Item | Status | Evidence |
|-----------|--------|----------|
| Tables & migration (`calls`, `call_participants`, `call_usage`, `chat_message.call_id` + `message_type`) | **Done** | `Migrations/20261208054159_AddCallsAndUsage.cs`, `AppDbContextModelSnapshot.cs` |
| State machine (ringing/active/ended/missed/declined/cancelled/busy) | **Done** | `CallsService.cs` lines 89-281, 453-550, 692-788 |
| 45s ring timeout, missed transition | **Done** | `CallsService.cs` lines 143-156, 612-616 |
| Busy check (one call per user, ringing counts) | **Done** | `CallsService.cs` lines 117-118, 161, 323-327, 885-892 |
| Direct-room simultaneous start merge | **Done** | `CallsService.cs` lines 103-115, 186-240, 317-390 (test) |
| Multi-tab ring + `call_answered_elsewhere` | **Done** | `CallsService.cs` lines 242-278, 442-450; `CallsTests.cs` lines 381-409 |
| Private room: ring ≤20 online, `call_in_progress` to others | **Done** | `CallsService.cs` lines 130-136, 257-273, 312-337, 366-379 |
| Participant cap (8), duration 60min + 55min warning | **Done** | `CallsService.cs` lines 416-421, 619-643; `CallsOptions.cs` |
| Invite rate limit (10/min) | **Done** | `CallsService.cs` lines 94-95, 289-290, 965-966; `InMemoryCallInviteRateLimiter` |
| Token rules (10 min, identity=user ID, room=call UUID, grants: join/publish/subscribe/data, no admin) | **Done** | `CallProvider.cs` lines 45-62; `CallProviderTests.cs` lines 11-41 |
| Host = starter + room `CreatedBy`; host-only mute/remove/end-for-all | **Done** | `CallsService.cs` lines 504-510, 524-533, 535-550, 947-951 |
| Webhook endpoint + signature verification + idempotent handling | **Done** | `CallWebhookController.cs`; `CallProvider.cs` lines 135-156; `CallsService.cs` lines 552-599 |
| Reconciler (30s poll, empty call cleanup, max duration, ring timeout) | **Done** | `CallReconcilerService.cs`; `CallsService.cs` lines 601-690 |
| Usage meter: global UTC-month sum, 80% gate (4000/5000), per-user 600 | **Done** | `CallsService.cs` lines 827-883; `CallsOptions.cs` lines 12-14 |
| Public-room gate (`EnablePublicRooms=false` default) | **Done** | `CallsService.cs` lines 100-101, 953-957; `CallsTests.cs` lines 207-222 |
| Call log messages (`call_log` type, `call_id`, exactly once) | **Done** | `CallsService.cs` lines 692-788 (FinishCallAsync) |
| Per-user realtime channel (`/ws/user/`, `IUserConnectionManager`) | **Done** | `ChatWebSocketMiddleware.cs` lines 42-47, 101-138; `IUserConnectionManager.cs`; `UserRealtimeContext.tsx` |
| Tests (migration, tokens, access, busy, merge, multi-tab, ring timeout, caps, duration, usage gates, webhook, reconciler, public-room, user socket, ring selection, global/per-user caps, concurrency on real PG) | **Mostly Done** | `CallsTests.cs` (15 tests), `CallProviderTests.cs` (2 tests), `PostgresConcurrencyTests.cs` (1 call test). 4 PostgresConcurrencyTests fail without `TestPostgres__ConnectionString`. |

**Migration status:** The migration `20261208054159_AddCallsAndUsage` exists in code but **has NOT been applied to any database**. Per standing rule #5, it must not be applied until user runs `pg_dump` and we test on a restored copy.

### Phase 2 — Frontend 1:1 Calls: **STARTED** (pre-UI setup only)

| Plan Item | Status | Evidence |
|-----------|--------|----------|
| Packages installed: `livekit-client@2.26.2`, `@livekit/components-react@2.9.26` | **Done** | `package.json` (not shown but confirmed by build) |
| TypeScript 5.9.3 pinned (4.9.5 cannot parse LiveKit declarations) | **Noted in plan** | `CALLS_PLAN.md` lines 106-108 |
| Dev-only `/__call-smoke` route with `CallSmokePage` | **Done** | `App.tsx` lines 12, 42-51; `CallSmokePage.tsx` |
| Strict call DTOs + WS frame types in `frontend/src/types/calls.ts` | **Done** | `calls.ts` (76 lines) |
| User-level WebSocket context (`UserRealtimeContext`) | **Done** | `UserRealtimeContext.tsx` |
| Manual two-browser LiveKit test checklist | **Pending** | `CALLS_PLAN.md` lines 109-122 |

**Blocker:** Phase 2 UI work cannot start until user sets LiveKit user-secrets and manually tests a real call between two browser sessions against the configured LiveKit project. The `/__call-smoke` page is ready for this.

### Phase 3 — Group Calls & Meeting Features: **NOT STARTED**

### Phase 4 — Voice Notes: **NOT STARTED**

---

## 6. Uncommitted Changes

**None.** Working tree is clean (`git status` shows nothing to commit).

---

## 7. Open Issues & Risks

1. **Migration unapplied:** The `AddCallsAndUsage` migration must be tested on a restored `pg_dump` copy before applying to `chatapp_db`.
2. **PostgresConcurrencyTests require `TestPostgres__ConnectionString`:** 4 tests fail without a real `chatroom_test` database. This is by design (concurrency tests must run on real PostgreSQL).
3. **TypeScript 4.9.5 vs LiveKit types:** The plan notes TS 5.9.3 is required. Current frontend uses 4.9.5. This must be resolved before Phase 2 UI work.
4. **LiveKit user-secrets not set:** Phase 2 manual test cannot proceed until user configures `LiveKit:Url`, `LiveKit:ApiKey`, `LiveKit:ApiSecret`.
5. **No frontend test setup:** Phase 2 plan mentions "ask before adding a frontend test dependency." Current repo has no jest/testing-library config.
6. **SkiaSharp obsolete warnings:** `ThumbnailService.cs` uses obsolete `SKFilterQuality` API. Non-blocking but should be updated.
7. **ChatServices.cs EF1003 warning:** `ExecuteSqlRawAsync` with concatenated strings. Should use `ExecuteSqlAsync` or sanitize.
8. **CallSmokePage unused variable warning:** `setDismissedCallId` assigned but never used (line 25).

---

## 8. Recommended Next Step

**Phase 1 review gate (per CALLS_PLAN.md):**
1. User runs `pg_dump` on `chatapp_db`.
2. Agent tests the `AddCallsAndUsage` migration on a restored copy.
3. If migration applies cleanly, user approves applying to `chatapp_db` (or a staging DB).
4. User sets LiveKit user-secrets (`LiveKit:Url`, `LiveKit:ApiKey`, `LiveKit:ApiSecret`).
5. User manually tests a real 1:1 call between two browser sessions using `/__call-smoke` (see `CALLS_PLAN.md` lines 109-122 for exact steps).
6. Only after successful manual test: proceed to Phase 2 UI implementation.

**Questions for user:**
1. Do you want to run `pg_dump` now and test the migration on a restored copy?
2. Have you created a LiveKit Cloud project and can you provide the credentials (I will not read/set them; you must set them via `dotnet user-secrets`)?
3. Do you approve upgrading the frontend TypeScript from 4.9.5 to 5.9.3 (as noted in `CALLS_PLAN.md` line 107)?
4. Do you want to add a frontend test framework (jest + @testing-library/react) as part of Phase 2, or keep testing manual-only?
5. Any preference on the SkiaSharp obsolete API warning — fix now or later?

---

## 9. Key File References

| Area | Files |
|------|-------|
| Calls state machine & logic | `backend-aspnet/src/ChatRoom.Api/Services/CallsService.cs` |
| LiveKit provider (tokens, webhooks, moderation) | `backend-aspnet/src/ChatRoom.Api/Services/CallProvider.cs` |
| Call entities & migration | `backend-aspnet/src/ChatRoom.Api/Data/Entities/Call.cs`, `Migrations/20261208054159_AddCallsAndUsage.cs` |
| Call options (config) | `backend-aspnet/src/ChatRoom.Api/Services/CallsOptions.cs` |
| User WebSocket middleware | `backend-aspnet/src/ChatRoom.Api/Middleware/ChatWebSocketMiddleware.cs` (lines 42-47, 101-138) |
| User connection manager | `backend-aspnet/src/ChatRoom.Api/Realtime/IUserConnectionManager.cs` |
| Reconciler background service | `backend-aspnet/src/ChatRoom.Api/BackgroundServices/CallReconcilerService.cs` |
| Call tests | `backend-aspnet/tests/ChatRoom.Tests/CallsTests.cs`, `CallProviderTests.cs`, `PostgresConcurrencyTests.cs` |
| Frontend call types | `frontend/src/types/calls.ts`, `frontend/src/types/ws.ts` |
| Frontend user realtime context | `frontend/src/context/UserRealtimeContext.tsx` |
| Dev call smoke page | `frontend/src/pages/CallSmokePage.tsx` |
| Plan document | `CALLS_PLAN.md` |

---

*End of AGENT_CONTEXT.md*