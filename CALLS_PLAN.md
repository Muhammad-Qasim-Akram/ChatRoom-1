# Calls and voice notes - Phase 0 plan v3

**Status:** Phase 2 is blocked before product UI. The approved packages are installed and the baseline checks pass, but TypeScript 4.9.5 cannot parse the pinned LiveKit client declarations when imported. Waiting for the user's package/TypeScript decision and PostgreSQL test result. The Phase 1 migration remains unapplied.
**Branch:** `calls`, based on current `origin/main` at `b3929fa`.
**Approval gate:** Stop at the end of Phase 1 for review. Do not start Phase 2 until separately approved.

## 1. Fixed requirements

- Keep the existing `IRoomAccessService` as the sole room-membership/access authority.
- Reuse the existing chat WebSocket for typed call and voice-note events, and the current multipart upload pipeline and `IFileStorage` implementation for R2.
- Add strict frontend types under `frontend/src/types/`; extend the client/server frame unions and use an exhaustive `switch` ending in `assertNever`. New frontend code is only `.ts`/`.tsx`; no `any`.
- Use a separate authenticated user-level WebSocket in addition to room sockets so calls can ring and notify users anywhere in the app. Track one connection per tab under its user id.
- Keep LiveKit API credentials on the server. I will not read, set, overwrite, or otherwise change user-secrets values.
- On storage infrastructure errors, preserve HTTP 503 with `Retry-After`; never reject a file because storage is unavailable.
- Do not use browser UI automation. Validate backend behavior with API scripts and tests, then provide a manual browser checklist.
- Stop processes started during work and verify with `Get-Process` that no `ChatRoom.Api` process remains.

## 2. Existing implementation relevant to this work

- `frontend/src/types/ws.ts` defines separate client/server WebSocket frame unions and `assertNever`; `ConversationView` currently handles inbound frames with an if/else chain, which this work will replace with an exhaustive switch.
- There is no separate per-user WebSocket today: the only socket endpoint is `/ws/chat/{slug}/`, and its connection manager groups connections by room. Phase 1 adds `/ws/user/` using the same access-token query authentication and a per-user connection manager. Call events will be delivered to every open tab for that user.
- Chat rooms include `direct`, `private`, and `public`. `IRoomAccessService` already centralizes room visibility.
- The backend is ASP.NET Core with EF Core/PostgreSQL. The existing message table can represent chat history; call log rows will be explicitly typed rather than masquerading as ordinary user text.
- File upload parts go directly from browser to the S3-compatible store through presigned URLs. `IFileStorage` includes inline presigning; the regular download endpoint intentionally forces attachment disposition.
- File completion validates object bytes and magic numbers. `FileVerificationService` retries storage-read failures and leaves files pending. Content is rejected only after a successful validation proves it is invalid.
- The exception middleware already maps AWS S3 service/client exceptions to HTTP 503 and `Retry-After: 60`.

## 3. Phase 1 backend call core

### Tables and migration

Add an EF Core migration for:

- `calls`: UUID `id` (also the LiveKit room name), `room_id`, `status`, `type` (`audio` or `video`), `started_by`, `started_at`, `answered_at`, `ended_at`, `end_reason`, and timestamps needed for reconciliation.
- `call_participants`: `call_id`, `user_id`, `status`, `invited_at`, `answered_at`, `ended_at`, `end_reason`, `is_host`, and connected-time fields used to meter participant-minutes. A unique `(call_id, user_id)` row is the durable participant record; a removed participant cannot be re-added to that call.
- `call_usage`: per-user UTC-month participant-minutes, uniquely keyed by `(user_id, month)`. Global usage is the UTC-month sum across all users. Track participant connection time, split it at UTC month boundaries, and aggregate it idempotently.
- Add a unique call-log association to chat messages (nullable `call_id` and a `call_log` message type) so a terminal call record produces no more than one log message.

Create and review the migration in Phase 1. Do not apply it to a real database until the project migration backup procedure is followed: stop and ask me to `pg_dump`, then test against a restored copy.

### State machine and server rules

Call status values: `ringing`, `active`, `ended`, `missed`, `declined`, `cancelled`, `busy`.

- A new eligible call starts as `ringing`; the first accepted participant moves it to `active`.
- If nobody answers within 45 seconds, mark the call `missed`. In a multi-member room, unanswered participant invitations become `missed`; the call itself is missed if nobody joined.
- A caller can cancel a still-ringing call. A direct invitee can decline; a group call remains ringing for other invitees while one invitee declines.
- If a caller or invited user is already ringing in or participating in another call, reject the new attempt as `busy` (per-participant busy status in a group call). Count ringing invitations as occupying that user's one-call-at-a-time slot.
- Serialize call creation for a direct room. If both participants start calls simultaneously, merge the second request into the existing direct call instead of creating a second call.
- Ring all eligible tabs for a user. Once one tab answers, update the participant record and send `call_answered_elsewhere` to that user's other tabs so they do not join twice.
- For private-room calls, ring at most 20 online members by default (`Calls:MaxRingRecipients`). Send the call-in-progress notice to other online room members; they can join without having received a ring.
- Limit each call to 8 total participants by default. Limit an active call to 60 minutes by default, warn participants at 55 minutes, then end it. Use a configured invite rate limit of 10 invite actions per user per minute by default; keep the value configurable.
- Use a transaction/lock for concurrent starts, answers, capacity checks, participant status changes, and usage updates. A duplicate request or webhook must not double-count usage or create duplicate log messages.

Proposed non-secret configuration names/defaults: `Calls:MaxParticipants=8`, `Calls:MaxDurationMinutes=60`, `Calls:DurationWarningMinutes=55`, `Calls:RingTimeoutSeconds=45`, `Calls:MaxRingRecipients=20`, `Calls:InviteActionsPerUserPerMinute=10`, `Calls:MonthlyGlobalParticipantMinuteCap=5000`, `Calls:GlobalUsageGatePercent=80`, `Calls:MonthlyUserParticipantMinuteCap=600`, `Calls:EnablePublicRooms=false`, `VoiceNotes:MaxDurationSeconds=300`, and `VoiceNotes:MaxRecordingBitrateBps=128000`.

### Host, moderation, token, webhook, and reconciliation

- Host means the call starter plus the chat room owner (`CreatedBy`) when a room has one. Host-only mute, remove-participant, and end-for-all actions must check the call record before invoking the LiveKit Server API.
- Tokens expire after 10 minutes. Identity is the authenticated user ID string; display name is the username; the LiveKit room name is the call UUID, never the chat slug.
- Grant only room join plus publish, subscribe, and data publishing. Explicitly deny room admin and do not grant room creation/listing, recording, or other service privileges.
- Do not mint a token unless the user can access the underlying chat room, is an allowed call participant, the call accepts joins, capacity permits joining, and that participant has not been removed. Removed users cannot rejoin.
- Add a LiveKit webhook endpoint that verifies the signature against the raw request body before applying events. Make event handling idempotent.
- Add a hosted reconciler that polls LiveKit every 30 seconds. It repairs webhook gaps (including local development where LiveKit cannot reach localhost), ends calls with no participants, enforces the 60-minute maximum, and marks unanswered ringing calls missed after 45 seconds.
- Put all LiveKit network/token/webhook operations behind `ICallProvider`; use a fake provider in backend tests.

### Monthly usage gate

- Default `Calls:MonthlyGlobalParticipantMinuteCap` to 5000 participant-minutes per UTC month across the entire account. This is one global pool: a call with two connected participants for ten minutes consumes twenty participant-minutes.
- Refuse new calls or joins once global usage reaches 80% of the global cap (4000 minutes at the default), with a clear API/WebSocket error and user-facing message.
- Also default `Calls:MonthlyUserParticipantMinuteCap` to 600 participant-minutes per user per UTC month. Refuse that user's new calls/joins when their own cap is reached.
- Existing calls may finish and continue to be metered; reaching the threshold does not silently eject participants.
- Serialize usage-gated call creation so concurrent starts cannot all pass against the same stale global total.
- Report the app's global and per-user caps separately from the LiveKit Cloud plan allowance in the UI/README. Explain that the global cap protects the account-wide LiveKit allowance.

### Call log messages

Create one typed chat log message from the final call record, in the existing room's chat history. Examples: `Missed video call`, `Voice call, 12 min`, `Video call, 8 min`. Include final outcome/type/duration from the call row, attribute it to the starter for compatibility with the current message model, and keep the `call_id` association for rendering and idempotency.

### Public-room gate

Calls are allowed only in direct and private rooms. Add `Calls:EnablePublicRooms`, default it to `false`, and do not enable public-room calls without asking me first. No phase below silently turns it on.

### Phase 1 tests

- Migration schema, constraints, and rollback against the test database.
- Token identity/name/room/10-minute expiry and exact grants; verify no room-admin or other privileged grants.
- A non-member cannot obtain a token or join; removed participants cannot get a new token or rejoin.
- One active call per user, busy outcomes, simultaneous direct-call merge under concurrency, multi-tab answer/`call_answered_elsewhere`, 45-second missed transition, and invite rate limiting.
- Host and room-owner moderation succeeds; non-host moderation is denied before any provider call.
- Participant cap (8), duration warning at 55 minutes, forced end at 60 minutes, and usage refusal at the 80% threshold.
- Call log text/type/duration and exactly-once creation for each terminal call state.
- Reject invalid webhook signatures; accept valid signatures; duplicate delivery is idempotent.
- Reconciler ends empty calls, enforces maximum duration, and marks timed-out ringing calls missed.
- Public room call attempts are disabled by default.
- User-level WebSocket authentication, multiple tabs for one user, global call notices outside a room view, and user-connection cleanup on close.
- Private-room ring selection is capped at 20 online members; other online members receive call-in-progress notices and can join.
- Global monthly participant-minute sum across users, the 80% global gate, and the separate 600-minute default per-user cap.
- All concurrency/race tests run against real PostgreSQL database `chatroom_test`; do not run them against SQLite.
- For any R2-backed voice-note path: storage failure returns 503 plus `Retry-After`, and leaves the file pending/not rejected.

## 4. Phase 2 - frontend 1:1 calls

Scope: direct rooms only; backend primitives from Phase 1 remain available for private rooms, but group UI waits for Phase 3.

- Pre-UI setup completed 2026-12-08: installed `livekit-client@2.26.2` and `@livekit/components-react@2.9.26`.
- LiveKit declarations require TypeScript syntax newer than TypeScript 4.9.5. The approved upgrade is pinned to `typescript@5.9.3`; `tsc --noEmit` and the CRA production build pass.
- A development-only `/__call-smoke` route is available after starting the frontend. It is excluded from the production route set and does not store LiveKit tokens. It is solely for the approved real two-browser-session LiveKit test.
- Before building Phase 2 UI, the user will set the LiveKit user-secrets and manually test one real call between two browser sessions against the configured project. Provide the exact steps; do not read, set, or change user-secrets, and do not automate browser UI.
- Add strict call DTOs and client/server WebSocket frame types in `frontend/src/types/`; handle every server frame exhaustively in `ConversationView`.
- Add an in-chat call-in-progress banner and direct-call entry points.
- Build a pre-join screen with camera/microphone preview, device pickers, and a join-muted option.
- Add mute, camera toggle, audio-only start, switch from audio to video, connection-quality display, permission-denied messaging, and reconnect handling.
- Build the base active-call UI and in-call chat panel using the existing room chat rather than a second message system.
- No browser UI automation. Provide the manual checklist after tests.

### Phase 2 tests

- Typecheck, lint, and production build in strict TypeScript mode.
- Focused frontend tests for call state transitions, join/leave, mute/camera controls, audio-to-video transition, permission denial, reconnection, and the in-call banner/chat integration; ask before adding a frontend test dependency.
- API/integration regression tests for direct-room token authorization, no duplicate call on repeated request, and call log rendering/DTO shape.
- Manual browser checklist: HTTPS/localhost permissions, direct call start/answer/decline/cancel, multi-tab answer, refresh/reconnect, device selection, and call-log result.

## 5. Phase 3 - group calls and meeting features

Scope: calls in private rooms, bounded by the 8-participant default. Public rooms remain disabled unless I explicitly approve enabling them.

- Add group invitation and participant list with ringing/joined/left/busy states; retain multi-tab answer behavior and the call-in-progress banner.
- Add grid and speaker layouts, active-speaker indication, pinning, and raise hand.
- Add host controls for mute, remove, and end-for-all; apply the same server-side host check as Phase 1.
- Add desktop screen sharing only; detect support and hide the control where unsupported.
- Enable adaptive streaming and simulcast in the LiveKit client for group video.
- In private rooms, ring at most 20 online members; other members see the active-call banner and may join, subject to the 8-participant limit.
- Keep the in-call chat panel wired to the existing room chat.

### Phase 3 tests

- Group invitation, join/leave, busy participant, answered-elsewhere, and max 8 participants; the ninth participant is denied.
- Group call host/room-owner moderation, non-host denial, removed-user rejoin denial, raise-hand event handling, and call-log outcomes.
- Client tests for grid/speaker switching, active speaker, pin, participant list, unsupported screen-share control visibility, and adaptive/simulcast options.
- API/reconciler tests for multiple concurrent participants, no-participant cleanup, max duration, and participant-minute accounting.
- Manual browser checklist across supported desktop browsers: group video/audio, screen sharing where supported, layouts, hand-raise, host moderation, reconnect, and in-call chat.

## 6. Phase 4 - voice notes

### Recording, formats, and storage

- Add press-and-hold and tap-to-toggle recording, with slide-to-cancel and a lock-to-record control.
- Enforce a configurable 5-minute default maximum in the UI and on the server. The server validates the actual media-container duration, not just client-supplied `duration_ms`. Also enforce a file-size ceiling derived from `MaxDurationSeconds * MaxRecordingBitrateBps / 8` plus bounded container overhead; use a configurable target/maximum bitrate.
- Before implementation, manually test real recordings from Chrome, Firefox, and Safari and report whether each container exposes duration reliably. If not, use the size cap plus a plausibility check of claimed duration against file size and bitrate. Do not add ffmpeg or another heavy dependency without asking first.
- Accept only these audio-only formats:
  - WebM with Opus: require the EBML header and WebM DocType, then confirm an audio track and no video track.
  - Ogg with Opus: require the `OggS` capture pattern and an `OpusHead` packet; do not accept arbitrary Ogg/video.
  - MPEG-4 audio/M4A with AAC: require an ISO-BMFF `ftyp` box and an audio `soun` track; reject video tracks and unsupported brands.
- Choose a recorder MIME using `MediaRecorder.isTypeSupported`, preferring `audio/webm;codecs=opus`, then `audio/ogg;codecs=opus`, then `audio/mp4;codecs=mp4a.40.2`. Normalize supported aliases to canonical server MIME values; show a clear unsupported-browser error if none is supported.
- Keep the existing multipart upload and R2 `IFileStorage` path; no separate voice-note object store. The authenticated playback URL uses `PresignInlineAsync` only after room access and validated audio MIME checks.

### Attachment and player behavior

- Extend the existing attachment DTO/model with `duration_ms`, exactly 60 bounded waveform peak values (stored on the attachment), and a direct-room `played_at` value. Derive and validate duration server-side; validate waveform shape/range before storing. Add the schema migration in this phase.
- Use custom audio-player controls rather than native browser controls in the first version. Include a seekable waveform, 1x/1.5x/2x speeds, no autoplay, and a single global playback slot (starting a note pauses the previous one).
- Add a "played" indication for the sender in direct rooms only. The receiver's playback event is authenticated, only marks the other participant's message attachment, and is delivered to the sender over the existing WebSocket.
- A storage outage while completing or playing a voice note must return 503 with `Retry-After`; it must never classify the audio as invalid or mark its stored file rejected.

### Phase 4 tests

- Browser recorder MIME selection/fallback and unsupported-browser handling; 5-minute UI stop; tap/hold, slide cancel, lock, and no accidental send.
- Magic-number/container tests for valid WebM/Opus, Ogg/Opus, and M4A/AAC, plus truncated, forged MIME, invalid signature, video-track, and unsupported-brand cases.
- Server duration parsing and boundary tests at/under/over configured maximum; computed file-size cap; invalid client duration/waveform rejected without trusting client metadata.
- Upload still uses the existing multipart pipeline; signed playback URL is available only to room members; storage failures return the required 503/`Retry-After` and never cause `rejected`.
- Persisted `duration_ms`/waveform, one-at-a-time playback, 1x/1.5x/2x rate selection, no autoplay, and direct-room sender played indicator (including non-member/other-room denial).
- Frontend typecheck, lint, production build; manual browser checklist for microphone permissions, each accepted codec, five-minute stop, cancel/lock gestures, upload retry, playback and speed, one-at-a-time behavior, and played indicator.

## 7. SDKs and verified versions

Checked against package registries and SDK documentation on 2026-12-08. Pin the exact versions below (no floating ranges) and verify the installed package's transitive license notices before shipping. The following are the requested registry checks and publish dates:

| Purpose | Package | Version | License and notes |
|---|---|---:|---|
| .NET token generation, room/server API, webhook verification | `Livekit.Server.Sdk.Dotnet` | `1.2.8` | Apache-2.0. Community-maintained by `pabloFuente`, not published under the LiveKit GitHub organization. Current repository docs cover tokens, RoomService APIs, and webhook receiving. |
| Browser WebRTC client | `livekit-client` | `2.26.2` | Apache-2.0; LiveKit JavaScript/TypeScript client. |
| React hooks/components | `@livekit/components-react` | `2.9.26` | Apache-2.0; React `>=18` and `livekit-client ^2.20.1` peer requirements, compatible with the selected client and this app's React 18. Use its hooks/components with ChatRoom styling. |

Registry output:

```text
> npm view livekit-client@2.26.2 version license --json
{"version":"2.26.2","license":"Apache-2.0"}
> npm view livekit-client time --json (published date for 2.26.2)
2026-12-02T08:29:22.284Z

> npm view @livekit/components-react@2.9.26 version license --json
{"version":"2.9.26","license":"Apache-2.0"}
> npm view @livekit/components-react time --json (published date for 2.9.26)
2026-11-20T14:43:54.432Z

> NuGet registration/catalog check: Livekit.Server.Sdk.Dotnet 1.2.8
Id: Livekit.Server.Sdk.Dotnet
Version: 1.2.8
Published: 2026-12-04T23:16:01.38Z
License: Apache-2.0
Project: https://github.com/pabloFuente/livekit-server-sdk-dotnet
```

Sources:

- [.NET SDK repository and README](https://github.com/pabloFuente/livekit-server-sdk-dotnet)
- [NuGet package version 1.2.8](https://www.nuget.org/packages/Livekit.Server.Sdk.Dotnet/1.2.8)
- [LiveKit token and grants documentation](https://docs.livekit.io/frontends/reference/tokens-grants/)
- [LiveKit webhook documentation](https://docs.livekit.io/intro/basics/rooms-participants-tracks/webhooks-events/)
- [livekit-client 2.26.2 on npm](https://www.npmjs.com/package/livekit-client/v/2.26.2)
- [@livekit/components-react 2.9.26 on npm](https://www.npmjs.com/package/@livekit/components-react/v/2.9.26)
- [LiveKit Cloud pricing](https://livekit.com/pricing) and [quotas and limits](https://docs.livekit.io/deploy/admin/quotas-and-limits/)

`ICallProvider` will wrap server SDK token creation, room/participant listing, moderation actions, room ending, and webhook validation. Its fake will cover tests without network calls or LiveKit credentials.

## 8. Configuration and user-secrets

The API will need these exact user-secrets keys; I will not inspect or set them:

- `LiveKit:Url`
- `LiveKit:ApiKey`
- `LiveKit:ApiSecret`

The API returns only the LiveKit URL and the scoped, short-lived participant token. API key and API secret never go to the frontend. Call limits and public-room enablement are non-secret configuration; public-room calls remain false unless I first approve enabling them.

## 9. README limits to document

- Calls ring only while the site is open and the user's chat WebSocket is connected; there are no push notifications in this scope.
- Calls are not end-to-end encrypted in this implementation.
- LiveKit Cloud Build currently includes 5,000 WebRTC participant-minutes per month and 100 concurrent connections; the free-plan allowances are hard limits shared across free projects. These are LiveKit service limits and are separate from ChatRoom's 5,000 configured participant-minute cap, which blocks new calls at 80% (4,000 by default). Recheck the pricing page before publishing the README because provider quotas can change.
- ChatRoom's global monthly participant-minute gate protects the account-wide LiveKit allowance; a separate per-user monthly cap also applies.
- Microphone and camera access require HTTPS or localhost. Screen sharing is desktop-only and shown only when supported.
- Private/direct only by default; public-room calls require an explicit user decision before enablement.

## 10. Review gates

1. Phase 0 plan v3 is approved for Phase 1 only.
2. Implement Phase 1 only, then stop for review. Before applying any migration, stop and ask me to run `pg_dump`; test only against a restored copy.
3. Implement Phase 2 only after Phase 1 review approval, including the manual two-browser-session LiveKit check before UI work.
4. Implement Phase 3 only after Phase 2 review approval. Do not enable public-room calls.
5. Before Phase 4 implementation, report the manual Chrome/Firefox/Safari recording-duration findings. Implement Phase 4 only after Phase 3 review approval and ask before any heavy media dependency.

All concurrency/race tests must use real PostgreSQL `chatroom_test`; never run those tests on SQLite. The PostgreSQL test harness must require an explicit environment-provided test connection string and must not fall back to reading user-secrets.

No phase will use browser UI automation or change user-secrets values. At task completion, stop processes started during the work and confirm no `ChatRoom.Api` process remains.
