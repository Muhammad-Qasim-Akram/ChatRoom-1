# TS_MIGRATION_PLAN — ChatRoom frontend (JavaScript → TypeScript)

Status: Phase 0 deliverable. Audit only. No source code has been changed.
Branch: `ts-migration` (created from `main`). Backend (`backend-aspnet/`) is untouched.

This plan is written for approval before any conversion begins. Say "continue" to start Phase 1.

---

## 1. Stack audit

| Area | Finding |
|------|---------|
| Build tool | **Create React App** via `react-scripts` 5.0.1 (webpack + babel). `frontend/package.json` has no `test` script and no jest config. |
| React | `react` 18.2.0, `react-dom` 18.2.0 |
| Router | `react-router-dom` 6.20.0 (`BrowserRouter`, `Routes`, `Route`, `Navigate`, `useParams`, `useNavigate`) |
| State management | None (no Redux/Zustand/Context beyond `AuthContext` for auth). Component-local `useState`/`useReducer`-free. |
| HTTP client | `axios` 1.6.0, one configured instance with a Bearer-token request interceptor (`src/api/api.js`). |
| WebSocket | Raw browser `WebSocket` to `ws/chat/{slug}/?token=...`, used only in `pages/ChatPage.jsx`. Frames: `user_join`, `user_leave`, `message`, `reaction`, `message_deleted`, `attachment_removed`, `message_error`. |
| Styling | Plain CSS files imported per component (no CSS modules, no styled-components). |
| Tests | **None configured.** No `test` script, no jest config, no test files. CRA bundles jest transitively via react-scripts but it is not wired up. |
| Lint / format | **None.** No ESLint config, no Prettier config, no lint script. |
| Env vars | `process.env.REACT_APP_API_URL` (default `http://localhost:5086/api`) in `src/api/api.js`; `process.env.REACT_APP_WS_URL` (default `ws://localhost:5086`) in `src/pages/ChatPage.jsx`. Example file: `frontend/.env.production.example`. |
| TS support | CRA 5 transpiles `.ts`/`.tsx` with babel and type-checks with fork-ts-checker during `start`/`build`. Type errors do NOT fail the build by default; `tsc --noEmit` must be run separately. No `tsconfig.json` exists yet. |

### Type packages already available / needed

| Library | Ships own types? | Action |
|---------|------------------|--------|
| `react` 18.2.0 | No | add `@types/react` |
| `react-dom` 18.2.0 | No | add `@types/react-dom` |
| `react-router-dom` 6.20.0 | Yes (bundled) | none |
| `axios` 1.6.0 | Yes (bundled since 0.19) | none |
| `hash-wasm` 4.13.0 | Yes (`dist/lib/index.d.ts`) | none |
| `react-scripts` 5.0.1 | N/A (build tool) | none |
| `node`/`process.env` | — | add `@types/node` (CRA needs it for `process.env.REACT_APP_*`) |
| `typescript` | — | add `typescript` as devDependency |

No dependency upgrades are required for the migration itself. `typescript` and the `@types` packages are new devDependencies.

---

## 2. JavaScript source inventory (grouped by folder)

Active files (imported by `src/App.jsx`) are marked `[ACTIVE]`. Stale duplicates under `src/api/` are NOT imported by anything but are still `.jsx` source files, so Phase 4 requires them converted or removed (I will convert them, keeping behavior identical).

### `src/` root
| File | Approx. lines | Role |
|------|---------------|------|
| `src/index.jsx` [ACTIVE] | 7 | Entry point (`ReactDOM.createRoot`) |
| `src/App.jsx` [ACTIVE] | 46 | Router + protected routes |
| `src/index.css` | 129 | Global styles |

### `src/context/`
| File | Approx. lines | Role |
|------|---------------|------|
| `src/context/AuthContext.jsx` [ACTIVE] | 49 | Auth provider + `useAuth` hook |

### `src/api/`
| File | Approx. lines | Role |
|------|---------------|------|
| `src/api/api.js` [ACTIVE] | 15 | Axios instance + auth interceptor |
| `src/api/auth.js` [ACTIVE] | 18 | `registerUser`, `loginUser`, `getProfile` |
| `src/api/chat.js` [ACTIVE] | 42 | Rooms/messages/notifications/search API |
| `src/api/files.js` [ACTIVE] | 238 | File init/parts/resume/complete/abort/download/thumbnail + `compressImage`, `uploadFile`, hashing worker |
| `src/api/RoomsPage.jsx` | 161 | **STALE duplicate** of RoomsPage (older, simpler version; not imported) |
| `src/api/ChatPage.jsx` | 238 | **STALE duplicate** of ChatPage (older, simpler version; not imported) |

### `src/pages/`
| File | Approx. lines | Role |
|------|---------------|------|
| `src/pages/LoginPage.jsx` [ACTIVE] | 118 | Login / register form |
| `src/pages/RoomsPage.jsx` [ACTIVE] | 294 | Room list, create room (public/private/direct), member search, notifications |
| `src/pages/ChatPage.jsx` [ACTIVE] | 692 | Chat room UI, WebSocket, reactions, file uploads/resume, attachments |

### `src/workers/`
| File | Approx. lines | Role |
|------|---------------|------|
| `src/workers/hash.worker.js` [ACTIVE] | 20 | Web Worker streaming SHA-256 via hash-wasm |

### `public/`
| File | Role |
|------|------|
| `public/index.html` | SPA shell |
| `public/images/logo.png` | Favicon/logo |

Total: **14 `.js`/`.jsx` source files** (11 active + 2 stale duplicates + index.js/entry counted above). Roughly 1,500 lines of source.

---

## 3. Data shapes

All REST JSON is **snake_case** (global ASP.NET policy, matching the original Django). WebSocket frames are also snake_case via `System.Text.Json` `SnakeCaseLower`.

### 3.1 Auth (`src/api/auth.js` ↔ `AuthDtos.cs` / `AuthController`)

Register request → 201 `UserResponse`:
```ts
{ username: string, email: string, password: string }   // client sends password2 = password
// response: { id: number, username: string, email: string, date_joined: string }
```
Login request → `{ access: string, refresh: string }`
Refresh request → `{ access: string, refresh: string }`
Profile (`GET /auth/profile/`) → `UserResponse` shape above.

### 3.2 Chat (`src/api/chat.js` ↔ `ChatDtos.cs`)

Room:
```ts
{ id: number, name: string, slug: string, created_at: string,
  message_count: number, members_count: number, type: "public" \| "private" \| "direct" }
```
Room detail = Room + `{ recent_messages: MessageDto[] }`.

Message (REST + WS frame):
```ts
{ id: number, room: number, sender: number, sender_username: string, content: string,
  timestamp: string, reactions: MessageReactionDto[], attachments: AttachmentDto[] }
```
Reaction:
```ts
{ id: number, message: number, user: number, username: string, emoji: string, created_at: string }
```
Attachment (embedded in messages / WS):
```ts
{ id: number, name: string, size: number, mime: string, kind: "file" \| "image" }
```
Notification:
```ts
{ id: number, sender_username: string, notif_type: string, preview: string,
  room_slug: string \| null, is_read: boolean, created_at: string }
```
User search result: `{ id: number, username: string }`

Create room request: `{ name?: string, type?: "public"\|"private", members?: string[] }`
Add members: `{ members?: string[] }`
React request: `{ emoji?: string }`

### 3.3 Files (`src/api/files.js` ↔ `FilesDtos.cs`)

Init request → response:
```ts
// request: { name, size, mime, room_id, sha256? }
// response: { upload_id, part_size, parts: [{part_number, url}],
//   dedup: boolean, file_id?: number, ranges: [{offset, length}] }
```
Resume response: `{ file_name, size, part_size, uploaded_parts: [{part_number, etag}], missing_parts: [{part_number, url}] }`
Complete request: `{ parts: [{part_number, etag}] }` → response `{ file_id, status, mime }`
Download: `{ url, expires_in }`
Thumbnail: `{ url }`

Saved interrupted-upload session (localStorage, `chatroom:uploads:{userId}:{roomId}`):
```ts
{ uploadId: number, fileName: string, size: number, lastModified: number,
  partSize: number, roomId: number, uploadName: string, uploadSize: number,
  compressed: boolean }
```

### 3.4 WebSocket frames (discriminated union on `type`)

| `type` | Fields | Handled in frontend |
|--------|--------|---------------------|
| `user_join` | `{ username }` | **not handled** (ignored) |
| `user_leave` | `{ username }` | **not handled** (ignored) |
| `message` | `{ message_id, message, username, timestamp, client_message_id?, attachments[] }` | appended to message list |
| `reaction` | `{ message_id, emoji, username, action: "added"\|"removed"\|"error" }` | toggle reaction on matching message |
| `message_deleted` | `{ message_id }` | remove message from list |
| `attachment_removed` | `{ attachment_id }` | remove that attachment from messages |
| `message_error` | `{ code, client_message_id? }` | restore failed attachments, set send error |

### 3.5 Error responses

| Source | Status | Shape | Frontend handling |
|--------|--------|-------|-------------------|
| ValidationException | 400 | `{ field: ["msg", ...] }` | `err.response.data`, `Object.values(data)[0]`, array or string |
| UnauthorizedException | 401 | `{ detail: "..." }` | not specifically handled |
| ApiErrorException | varies | `{ "error": "..." }` | `data?.name?.[0]`, `data?.error`, `data?.detail` |
| 500 (exception handler) | 500 | `{ detail: "Internal server error" } | generic fallback |

A helper `errorToMessage(err)` should normalize any of these into a readable string.

### 3.6 Props shared between components

There are no extracted shared component props — all state lives inside pages. `AttachmentView` (inside `ChatPage.jsx`) receives `{ att: AttachmentDto }`. `renderRoom` (inside `RoomsPage.jsx`) receives `{ room: RoomDto }`. These are inline functions, not separate files.

---

## 4. Risks

1. **Dynamic / untyped refs keyed by arbitrary values** — `ChatPage.jsx` uses `useRef({})` dictionaries indexed by upload `key` (number) and `uploadId`, plus `sentAttachmentsRef.current` indexed by `clientMessageId` (string). Typing these requires `Record<number, ...>` / `Record<string, ...>`.
2. **`JSON.parse` of localStorage** — `user` object and interrupted-upload sessions are parsed without runtime validation. A malformed `localStorage` value throws today; keep that behavior, type the parsed shape as `unknown` and narrow.
3. **`Object.values(data)[0]` in `LoginPage.jsx` error handling** — assumes at least one field in the error body; keep as-is.
4. **`new Worker(new URL('../workers/hash.worker.js', import.meta.url))`** — worker URL import; needs `lib: ["dom", "webworker.iterable"]` or a declared worker type. CRA handles `new URL(..., import.meta.url)` for workers out of the box.
5. **Stale duplicates in `src/api/`** — `RoomsPage.jsx` and `ChatPage.jsx` there diverge from the active `src/pages/` versions (hardcoded `ws://localhost:8000`, no member search/direct chat, no file uploads). They are dead code but are `.jsx` files, so Phase 4's "no .js/.jsx source files remain" forces a decision: convert them as-is or delete them. I plan to convert them as-is (behavior preserved), unless you prefer deletion.
6. **No existing types anywhere** — every API call, WS frame, and prop is untyped today; `any` will be tempting. The plan forbids `any` (use `unknown` + narrowing); exceptions must be commented and reported.
7. **CRA build does not fail on type errors** — `tsc --noEmit` must be run explicitly after each folder and before committing.

---

## 5. Proposed `tsconfig.json`

```json
{
  "compilerOptions": {
    "target": "es5",
    "lib": ["dom", "dom.iterable", "esnext"],
    "allowJs": true,
    "checkJs": false,
    "skipLibCheck": true,
    "esModuleInterop": true,
    "allowSyntheticDefaultImports": true,
    "strict": true,
    "forceConsistentCasingInFileNames": true,
    "module": "esnext",
    "moduleResolution": "node",
    "resolveJsonModule": true,
    "isolatedModules": true,
    "noEmit": true,
    "jsx": "react-jsx"
  },
  "include": ["src"],
  "exclude": ["node_modules", "build"]
}
```

Notes:
- `strict: true` enables `noImplicitAny`, `strictNullChecks`, etc. (Phase 1 requirement).
- `allowJs: true` lets `.js` and `.jsx` coexist with `.ts`/`.tsx` during the incremental conversion.
- `checkJs: false` keeps existing JS files from erroring until converted.
- `jsx: "react-jsx"` matches CRA's automatic runtime (no `import React` needed).
- `noEmit: true` because CRA/babel does the actual emitting.

### Package changes (devDependencies, pinned)

| Package | Version | Reason |
|---------|---------|--------|
| `typescript` | `^5.4.5` | Compiler; compatible with CRA 5 and React 18 |
| `@types/react` | `^18.2.0` | Matches `react` 18.2.0 |
| `@types/react-dom` | `^18.2.0` | Matches `react-dom` 18.2.0 |
| `@types/node` | `^18.0.0` | `process.env` types |

Scripts to add to `frontend/package.json`:
- `"typecheck": "tsc --noEmit"`

---

## 6. OpenAPI / Swagger

The backend exposes Swagger (`AddSwaggerGen`, `UseSwagger`, `UseSwaggerUI` in `Program.cs`, development only). Generating REST types from `swagger.json` is an option for Phase 2, but the frontend is small (~15 API functions) and the DTOs are already reviewed by hand above. I recommend **writing the types by hand** to exactly match the snake_case DTOs, and asking you whether you want OpenAPI generation as a separate task. Frames and `snake_case` details would still need hand-checking either way.

---

## 7. Phase order (for after approval)

1. **Phase 1 — Tooling:** add `typescript` + `@types/*`, create `tsconfig.json`, add `typecheck` script, optional ESLint-TS setup, verify `npm run build` passes with zero converted files.
2. **Phase 2 — Types first:** `src/types/` with all boundary types (entities, auth, file sharing, errors, WS discriminated union + exhaustive switch helper).
3. **Phase 3 — Convert leaves first:** `git mv` renames in order: utils/constants → API + WS client → hooks/context → small components → larger components → pages → entry → tests. `tsc --noEmit` + build after each folder, then commit.
4. **Phase 4 — Finish:** remove `allowJs`, convert/remove all remaining `.js`/`.jsx`, clean `tsc --noEmit` (strict), build + tests + lint pass, report `any`/`unknown`/`as`/`@ts-expect-error` counts, manual smoke checklist.

---

## 7. Questions / things I'm unsure about (awaiting your reply)

1. The two stale duplicates in `src/api/` (`RoomsPage.jsx`, `ChatPage.jsx`): convert them as-is, or delete them since they're dead code?
2. Should I set up ESLint with TypeScript in Phase 1 (none exists today), or keep the repo lint-free as-is?
3. OpenAPI generation for REST types (Phase 2), or hand-written types as proposed?
4. No test framework exists today. Phase 4 mentions "existing tests (converted to TypeScript)" — there are none. Should I add a test setup (jest + @testing-library/react) as part of this migration, or leave testing as-is (none)?
5. Pin exact versions of `typescript`, `@types/react`, `@types/react-dom`, `@types/node`, or use caret ranges as shown?

Please review the plan and say "continue" (with any answers to the above) before I start Phase 1.
