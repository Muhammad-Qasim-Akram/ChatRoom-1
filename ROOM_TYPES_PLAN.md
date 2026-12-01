# ROOM_TYPES_PLAN — public / private / direct

> Investigation + plan only. No code changed yet. Django folder untouched.

## 1. How membership works TODAY (findings)

**Members table: YES.** There is a many-to-many join table `chat_room_members`
(columns `MembersId`, `RoomsId`) created by EF from `Room.Members` (see
`Data/Configurations.cs` → `RoomConfiguration`, `UsingEntity(... ToTable("chat_room_members"))`).
The creator is added on create; others are added via the join endpoint.

**Can anyone join any room by slug? YES — there is no visibility/type check anywhere:**
- `RoomsService.ListAsync` returns **every** room to **every** logged-in user (no filter).
- `RoomsService.GetBySlugAsync` / `MessagesService.ListAsync` only check the room **exists**
  (by slug); they do **not** check membership.
- `JoinAsync` adds the caller to **any** room by slug (idempotent). No restriction.
- `ChatWebSocketMiddleware` checks the token + that the room exists, then accepts the socket —
  **no membership check**.
- `ReactionsService.ToggleAsync` checks the message exists, **not** that the caller is in the room.
- `NotificationsService` returns all the caller's unread notifications (fine today because
  notifications are only created for room members).

**How notifications find "other members":** `RealtimeService.SaveMessageAsync` loads
`room.Members`, filters `Id != sender`, and bulk-creates a `Notification` per remaining member.

**Other gaps:** no room `type` column, no direct-room/pair concept, no unique pair constraint,
no user-search endpoint, no per-viewer room title.

## 2. Data model changes (Phase 1)

`Room` entity + `chat_room` table:
- `room_type` (varchar, **DB default `'public'`**, backfill existing rows to `public`).
  Values: `public` | `private` | `direct`.
- `pair_key` (varchar, nullable). For direct rooms only: `"<smallerUserId>:<largerUserId>"`.
- **Unique index on `pair_key` filtered to direct rooms** (Postgres partial index
  `WHERE room_type = 'direct'`) so only one direct room per pair exists at the DB level.
- Members table already exists (`chat_room_members`) — **no new members table needed.**
- Backfill: existing rooms keep their current members unchanged; `room_type` defaults to `public`;
  `pair_key` stays null. (DB is currently empty, so this is a formality.)

EF migration will be added; **I will tell you to `pg_dump` before you apply it anywhere**, and it
should be tested on a restored copy. `django_*` tables are not touched.

## 3. Authorization — ONE method, called everywhere (Phase 2)

New `IRoomAccessService` with the single source of truth:
- `Task<Room?> GetAccessibleRoomBySlugAsync(long userId, string slug, ct)` → returns the room only
  if it exists AND (`room_type == public` OR the user is a member). Otherwise `null` → **404**
  (private/direct hide existence, never 403).
- `Task<bool> CanAccessAsync(long userId, long roomId, ct)` → same rule by id.

Wired into **all** of: room list (filter to public + own), room detail, message history,
WebSocket connect (replace the exists-only check), send message (defense in depth), reactions
(check the message's room), notifications (only rooms the user can access), user search (login only).

Tests will prove a non-member of a private/direct room cannot read or write (404), and WS is rejected.

## 4. Endpoints & DTOs (Phase 3)

- `POST /api/chat/rooms/` body: `{ name, type?, members?[] }` (type missing → `public`).
  - `members` has exactly **1** other user → **direct** room (forces private, 2 members, pair_key set,
    unique per pair; if it exists, return it).
  - `members` has **0** others → normal room with chosen `type` (public/private).
  - `members` has **2+** others → normal room with chosen `type`; those users added.
- `POST /api/chat/rooms/{slug}/members/` body `{ members: [username...] }` — **creator only**;
  rejected for direct rooms. (New endpoint.)
- `GET /api/chat/users/search/?q=` — login required, `q` ≥ 2 chars, ≤ 10 results, `{id, username}`,
  excludes the caller. (New endpoint.)
- `RoomDto` gains `type`; for **direct** rooms `name` = the **other** user's username (computed per
  viewer) and `slug` stays the stable direct slug. Old callers that omit `type` keep working.

## 5. Frontend (Phase 4, minimum)
- Create-room form: public/private toggle + member picker using the search endpoint.
- If exactly one other user is picked → show "This will be a private chat with <name>" and create direct.
- Room list: direct chats show the other person's name and are tagged/grouped apart from rooms.
- Missing `type` from old calls still works (defaults public).

## 6. Tests (Phase 5)
xUnit: type defaults to public; direct created once per pair (incl. concurrent both-sides);
repeat returns existing; private hidden from non-member; WS rejected for non-member; cannot add
members to direct; cannot make direct public.

## 7. Proposed phases (stop after each)
1. DB/entities/migration (type, pair_key, unique index). 
2. Single access service + wire authorization everywhere.
3. Create/direct/add-members/user-search endpoints + DTOs.
4. Frontend.
5. Tests.

## 8. Assumptions / things I want to confirm
- "Other members" for a normal create = the `members` list you pass (usernames). OK?
- Direct room `slug` format `direct-<min>-<max>` (stable, not user-facing). OK?
- Only the **creator** can add members (not any member). OK?
- No type-change endpoint (so "cannot make direct public" is enforced by simply not allowing type edits). OK?