# REDESIGN_PLAN.md — ChatRoom desktop UI (target spec per UI_GAP.md case b)

Status: Phase 0 deliverable for the redesign. Audit only. No source code changed.
Branch: `redesign-ui` (created from `main` where the TS migration now lives).
Backend: untouched; the frontend will keep consuming the existing `src/api` + `src/types` (snake_case, same endpoints/WebSocket).

This plan mirrors how Phase 0 was handled for the TS migration: audit first, approve, then implement in phases. Say "continue" to start implementation.

---

## 1. Scope — what from the spec to build

Per `UI_GAP.md`, the attached spec is a **target design (case b)**. It describes a much larger product than the current UI. The redesign will implement these spec sections (in priority order):

| Priority | Spec section | Capability |
|----------|--------------|------------|
| P1 | §4 Authentication | Login (two-panel), Register, Forgot Password, Email Verification |
| P1 | §3 Main layout | Three-column layout: nav sidebar / conversation list / chat area |
| P1 | §5 Chats page | Conversation header, message history, message composer, reactions, attachments |
| P2 | §8 People page | Contact list, search, online status, add contact |
| P2 | §9 Media page | Shared media library (photos/videos/files/links tabs, grid) |
| P3 | §7 Calls page | Call history + active call UI (voice/video) |
| P3 | §10 Profile page | Profile editor, bio, avatar, change password |
| P3 | §11 Settings page | General / Account / Privacy / Notifications / Appearance / Storage / About |
| P4 | §12 Notifications | In-app toasts + desktop notifications + DND |
| P4 | §13 Modals/Dropdowns | New group, delete confirmation, logout confirmation, etc. |
| P4 | §16 Responsive | Tablet/mobile navigation patterns |
| Out of scope | §1 Voice/video calling (real WebRTC) | Not implemented; UI shell only, mock data |
| Out of scope | §1 Cloud storage integration (Google Drive/OneDrive) | Not implemented; UI shell only |

**Key rule from §18:** "If the existing project already has a backend, authentication, messaging APIs, WebSockets or database integration, inspect and preserve the existing architecture. Do not replace working functionality just to implement the new UI." The existing API layer, WebSocket client, and `src/types/` are preserved and reused as-is. Mock data is used only where a backend endpoint doesn't exist (marked clearly).

---

## 2. Component inventory

### Reused from current UI (already on `main`, TS-converted)
- `src/pages/LoginPage.tsx` — login/register → will be restyled per spec §4 (two-panel)
- `src/pages/RoomsPage.tsx` — room list → becomes conversation sidebar (§5 column 2)
- `src/pages/ChatPage.tsx` — chat UI → becomes main content area (§5 column 3)
- `src/context/AuthContext.tsx` — auth provider → reused
- `src/api/*` — axios instance + all endpoints → reused unchanged
- `src/types/*` — all boundary types → reused unchanged
- `src/index.css` — replaced with spec color system + Inter typography

### New components to build (§17 architecture)

**layout/** — `AppShell`, `NavigationSidebar`, `ConversationSidebar`, `MainContent`
**chat/** — `ConversationHeader`, `ConversationList`, `ConversationItem`, `MessageList`, `MessageBubble`, `MessageComposer`, `AttachmentPreview`, `TypingIndicator`
**notifications/** — `ToastProvider`, `Toast`, `DesktopNotificationHandler`
**contacts/** — `ContactList`, `ContactItem`, `AddContactModal`
**calls/** — `CallHistory`, `CallControls`, `ActiveCallScreen`
**media/** — `MediaGrid`, `MediaViewer`, `FileList`
**profile/** — `ProfileCard`, `ProfileEditor`
**settings/** — `SettingsLayout`, `SettingsSidebar`, `GeneralSettings`, `AccountSettings`, `PrivacySettings`, `NotificationSettings`, `AppearanceSettings`, `StorageSettings`, `AboutSettings`
**pages/** — `Login`, `Register`, `ForgotPassword`, `VerifyEmail`, `Chats`, `Calls`, `People`, `Media`, `Profile`, `Settings`
**common/** — `Button`, `Input`, `Avatar`, `Badge`, `Modal`, `Dropdown`, `Tooltip`, `Skeleton`, `EmptyState`, `ConfirmDialog`

No existing component files beyond the 3 pages will be deleted; new components live alongside and the old pages are either restyled in place or replaced. The router in `App.tsx` will be extended with the new routes.

---

## 3. Design system (spec §2)

- **Fonts:** Inter (via Google Fonts or local), replacing IBM Plex
- **Light theme:** Primary `#2563EB`, bg `#F8FAFC`, sidebar `#F1F5F9`, surface `#FFFFFF`, text `#0F172A`, border `#E2E8F0`
- **Dark theme:** bg `#0B1120`, sidebar `#111827`, surface `#172033`, text `#F8FAFC`, primary `#3B82F6` — independent design, not inverted
- **Icons:** Lucide (`lucide-react`) replacing emoji/SVG inline icons
- **Spacing:** 8px increments; inputs 40–44px; buttons 36–44px; border-radius 8–12px
- **Themes:** Light / Dark / System toggle (§11 Appearance)

---

## 4. New dependencies

| Package | Purpose |
|---------|---------|
| `lucide-react` | Icons (spec §2, §17) |
| `clsx` + `tailwind-merge` (optional) | Conditional class composition — decided during impl |
| `@types/...` | None needed beyond above (lucide ships types) |

No dependency upgrades. `react-scripts` 5 stays as build tool (per migration rule #5).

---

## 5. Data shapes (reuse + extensions)

Reuse `src/types/` exactly:
- `auth.ts` — RegisterRequest/LoginRequest/TokenResponse/UserResponse (auth screens)
- `chat.ts` — RoomDto/MessageDto/NotificationDto/UserProfileDto (chats, people)
- `files.ts` — AttachmentDto/InitFileResponse/etc. (media, uploads)
- `ws.ts` — ServerFrame/ClientFrame (realtime messages, reactions)

**New types needed (not in backend DTOs):**
- Call history entry, call state (mock — no backend yet)
- Contact item (mock — no dedicated backend endpoint yet)
- Media library item (derived from existing attachments)
- Theme preference (light/dark/system)
- Settings values (per section)

These will be frontend-only, typed with `unknown` + narrowing, no `any`.

---

## 6. Phase order (stop after each, approve before next)

**R0 — Design system + layout shell** (approve first)
- Replace `src/index.css` with spec color system + Inter
- Build `AppShell` + `NavigationSidebar` + `MainContent`
- Wire existing router into new shell

**R1 — Authentication screens** (Login/Register/Forgot/Verify per §4)
- Restyle `LoginPage` as two-panel; add Register/Forgot/Verify pages

**R2 — Chats page (three-column)** (§5)
- `ConversationSidebar` (search, list, unread badges) + `MainContent` (header, messages, composer)
- Keep existing WebSocket + message flow, restyled

**R3 — People + Media pages** (§8, §9) — mock data where no backend

**R4 — Calls + Profile + Settings** (§7, §10, §11) — UI shell + mock data

**R5 — Notifications + modals + responsive** (§12, §13, §16)

**R6 — Finish** — build + lint + typecheck clean, manual smoke checklist

---

## 7. Rules carried over from migration

- No `any`; `unknown` + narrowing
- No `@ts-ignore`; `@ts-expect-error` only with reason + counted
- No backend changes
- Mock data clearly separated and labeled (§18 #7)
- `tsc --noEmit`, `npm run build`, `npm run lint` must pass after each phase
- Small commits; no behavior changes to existing API/WebSocket layer

---

## 8. Approval needed

Say "continue" and I'll write `REDESIGN_PLAN.md` to disk and start **R0** (design system + layout shell). Or tell me to adjust scope/phases first.
