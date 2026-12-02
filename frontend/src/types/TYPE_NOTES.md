# TYPE_NOTES.md

Disagreements between the C# DTOs / WebSocket frames and the way the frontend
currently consumes the data. These are documented only — not fixed in this phase.

## 1. Nullable `room_slug` on NotificationDto (RoomsPage.jsx)

`NotificationDto.room_slug` is `string | null` (C# `string?`), i.e. the backend
can send `null` for notifications that are not tied to a room.

`RoomsPage.jsx:167` navigates without a null guard:

```js
navigate(`/rooms/${n.room_slug}`);
```

If `room_slug` is `null`, this produces the route `/rooms/null`. The frontend
does not guard against `null` here.

## Notes on matching (no disagreement)

- REST DateTime fields serialize as ISO-8601 (System.Text.Json default).
- WebSocket `timestamp` uses Django's `str(datetime)` text format
  `"YYYY-MM-DD HH:MM:SS+00:00"` (RealtimeService.FormatTimestamp). Both are
  typed as `string` in the types, with comments marking the format.
- C# `long` ids map to JavaScript `number`.
- C# `string?` reference types map to `string | null` (not optional `?`).
- Attachment `kind`, room `type`, and file statuses use exact string literal
  values matching the C# enums/constants.
- The client-sent WebSocket `message` frame differs in shape from the
  server-sent `message` frame (client omits message_id/username/timestamp and
  includes `client_message_id`/`attachments` to attach). They are typed as
  `ClientMessage` and `ServerMessage` separately to avoid an ambiguous union.

## Room DTO — direct chat participant name (gap, not a disagreement)

`RoomDto` has `id, name, slug, created_at, message_count, members_count, type`.
There is no separate "other person's name" or participants field. The UI renders
`room.name` for direct chats too (RoomsPage.jsx:136), so the `name` field doubles
as the direct-chat peer name. The backend does not send a separate peer-name field,
so nothing to type here — documented as a gap in case a peer-name field is added later.
