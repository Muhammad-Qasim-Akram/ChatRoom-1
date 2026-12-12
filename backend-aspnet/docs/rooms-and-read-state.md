# Rooms and read state (Step 3)

Backend reference for room fields, explicit membership, unread counts, the
preview room list, discover/join, member management and realtime frames.

## Schema

Migration `20261212040110_AddRoomFieldsAndReadState`.

### `chat_room` (new columns)

| Column | Notes |
|---|---|
| `description` | Plain text, max 200 chars, nullable (empty clears it). |
| `tags` | Comma-separated lowercase tags, max 5, each 2–20 chars `[a-z0-9_-]`. Stored normalized (trimmed, lowercased, deduped). |
| `last_message_id` | Pointer to the newest message (any kind, incl. `call_log`), nullable. |
| `last_message_at` | Timestamp of that message, indexed for list ordering. |

Backfill: newest message per room by `timestamp DESC, id DESC`.

### `chat_room_members` (explicit join entity `RoomMember`)

Replaces the implicit M2M. Composite PK `(room_id, user_id)`, cascade deletes.

| Column | Notes |
|---|---|
| `role` | `owner` \| `member`. Exactly one owner per room (backfilled from `Room.CreatedBy`; creator of new rooms). |
| `joined_at` | When the user joined. |
| `last_read_message_id` | Caller's read pointer (see Read state). Backfilled to the room's last message at migration time, so pre-existing history is not unread. |

Message indexes: `(room_id, id)` and `(room_id, timestamp)` for pagination/unread counts.

## Endpoints

All under `/api/chat/rooms`, authenticated. Private/direct rooms the caller is
not a member of return **404** (never 403) so existence is not leaked.

### Legacy list — unchanged

`GET /api/chat/rooms/` → `RoomDto[]` (`id, name, slug, created_at, message_count, members_count, type, description, tags`),
public-or-member visibility, ordered by name. Kept for existing clients/tests.
For direct rooms `name` is the other user's username.

### Create — `POST /api/chat/rooms/`

Existing semantics (exactly one other member ⇒ direct room; privacy checks
`CanCreateDirectRoomAsync`/`CanAddToGroupAsync`) plus:

- Optional `description` (≤200) and `tags` (≤5 × 2–20 chars) — validated with
  field errors `{"description":[...]}` / `{"tags":[...]}` (400). Ignored for direct rooms.
- Validation: `name` required (normal rooms), ≤100 chars, unique; the slugified
  slug must also be unique/non-empty (400 `{"name":[...]}`).
- Creator gets `role=owner`; added members `role=member`, `joined_at=now`,
  `last_read_message_id=null` (no messages yet).

### Update room — `PATCH /api/chat/rooms/{slug}/` (Part A)

- **Owner only** (403 `{"error":"only the owner can update this room"}`; legacy
  `CreatedBy` fallback if no owner row exists).
- Direct rooms: 400 `cannot update a direct room`.
- Body fields are optional/partial: `name`, `description`, `tags`.
  `description: ""` and `tags: []` clear the values. Same validation as create.
- **Slug does not change on rename** (stable URLs and WS group names).
- Unknown slug → 404. Returns the updated `RoomDto`.
- Broadcasts `room_updated` (below) to the room group.

### Preview list — `GET /api/chat/rooms/preview/?cursor=&limit=` (Part C)

Sidebar list: only rooms the caller is a **member** of (discover covers the rest).

Query: `limit` default 20, clamped 1–50. `cursor` is an opaque Base64
`<ticks>:<id>` keyset cursor from a previous `next_cursor`; invalid cursor → 400
`{"cursor":[...]}`.

Order: most recent activity first — `(last_message_at ?? created_at) DESC, id DESC`.

Response `{ items: RoomListItem[], next_cursor }`:

```jsonc
{
  "id": 1, "name": "general", "slug": "general", "type": "public",
  "description": null, "tags": [],
  "created_at": "…", "member_count": 3, "role": "owner",
  "last_message": {           // null when the room has no messages
    "id": 42, "kind": "text", // text | voice | file | call_log
    "preview": "…",           // plain text, ≤120 chars (call_log: message content;
                              // attachment-only: first attachment name)
    "sender_username": "bob", "sender_display_name": "Bob",
    "created_at": "…"
  },
  "last_message_at": "…",
  "unread_count": 2,
  "peer": null,               // direct rooms: { username, display_name, avatar_url, is_online }
  "member_previews": [ { "username": "…", "display_name": "…", "avatar_url": "…" } ] // non-direct, ≤3 others first
}
```

- Direct rooms: `name` = peer's username; `peer.is_online` is `null` unless the
  peer's `show_online` setting allows it.
- `member_previews` excludes the caller unless the caller is the only member.

### Read state — `POST /api/chat/rooms/{slug}/read/` (alias `.../mark-read/`) (Part B)

Body `{ "up_to_message_id": 42 }` → `{ "unread_count": n }`.

- Advances the caller's `last_read_message_id` **monotonically** (never regresses).
- `up_to_message_id` must be positive and belong to this room → otherwise 400
  `{"up_to_message_id":[...]}`.
- Non-member → 404. Sender's own messages never count as unread.
- Broadcasts `messages_read` (below) to the room group.

Unread count definition (preview list, mark-read):

```
count(messages where room_id = room AND id > (last_read_message_id ?? 0) AND sender_id != caller)
```

New joiners (join/add/create backfill) start with `last_read_message_id` set to
the room's current last message, so pre-join history is not unread.

**Last-message maintenance** (same transaction as the write):

- `RealtimeService.SaveMessageAsync`: sets `last_message_id/at`, and the
  sender's read pointer to the new message.
- Call-log messages (`CallsService`): same pointer updates.
- `MessagesService.DeleteAsync`: recomputes the pointer to the newest remaining
  message (or `null`), then broadcasts the existing `message_deleted` frame.

### Discover — `GET /api/chat/rooms/discover/?q=&cursor=&limit=` (Part D)

Public rooms the caller has **not** joined. `q` (optional) is a case-insensitive
substring match over name/description/tags. Order: `created_at DESC, id DESC`
with the same keyset cursor format as the preview list.

Response `{ items: [{ name, slug, description, tags, member_count, member_previews, created_at }], next_cursor }`.

### Join — `POST /api/chat/rooms/{slug}/join/` (Part D)

- Public rooms: joins (idempotently — no duplicate member row) and returns
  `{ "message": "joined <Name>", "room": <RoomListItem> }`.
- Already-member private/direct rooms keep the legacy `{ "message": … }` response.
- Non-member private/direct or unknown slug → 404 `{"error":"room not found"}`.
- Broadcasts `member_joined` when a new member actually joins.

### Members — `GET /api/chat/rooms/{slug}/members/?cursor=&limit=` (Part E)

Accessible rooms only (public, or member for private/direct); otherwise 404.

Order: owner first, then `joined_at`, then username. `cursor` is the last
returned **username** (usernames are unique); invalid cursor → 400.

```jsonc
{ "items": [ { "username": "…", "display_name": "…", "avatar_url": "…",
               "role": "owner", "joined_at": "…", "is_online": true } ],
  "next_cursor": null }
```

`is_online` is `null` when that user's `show_online` is false (caller's own
entry always shows their real status).

### Add / remove / leave / delete (existing routes, migrated to roles)

- `POST /{slug}/members/` — owner only; direct rooms rejected. Added users get
  `role=member`, `joined_at=now`, read pointer at current last message.
  Privacy (`add_to_groups`) silently skips ineligible users, as before.
- `DELETE /{slug}/members/{username}` — owner only; cannot remove self (use
  leave); direct rooms rejected.
- `POST /{slug}/leave/` — direct room: deletes the room. **Owner leaving
  transfers ownership** to the earliest-joined remaining member (and updates
  `created_by`); an owner leaving an empty room deletes it.
- `DELETE /{slug}/` — owner only.

## Realtime frames (Part F)

Room group `chat_{slug}` (existing `message`, `reaction`, `message_deleted`
frames unchanged). New frames are additive JSON:

| `type` | Fields | Sent when |
|---|---|---|
| `room_updated` | `room_slug`, `room{id,name,slug,type,description,tags}` | PATCH succeeds |
| `messages_read` | `room_slug`, `username`, `up_to_message_id`, `unread_count` | mark-read called |
| `member_joined` | `room_slug`, `username` | join actually adds a member |
| `member_added` | `room_slug`, `username`, `added_by` | owner adds members |
| `member_removed` | `room_slug`, `username` | owner removes a member |
| `member_left` | `room_slug`, `username`, `new_owner_username` (nullable) | a member leaves |

## Security notes

- Every new read path goes through membership/`RoomAccessService`; private and
  direct rooms return 404 to non-members (no existence leak), including
  members-list, mark-read and join.
- Updates/deletes/add/remove are owner-checked server-side.
- `is_online` in member/peer previews respects `show_online`.
- Cursors are opaque but not signed; they only affect pagination position
  within results the caller is already authorized to see.

## Tests

`tests/ChatRoom.Tests/RoomsReadStateTests.cs` (create/PATCH validation,
preview+unread+pagination, mark-read monotonicity, discover/join idempotency,
members pagination, owner-leave transfer, delete-message recompute, direct-room
peer) plus `RealtimeServiceTests.SaveMessage_AdvancesLastMessagePointer_AndSenderReadPointer`.
