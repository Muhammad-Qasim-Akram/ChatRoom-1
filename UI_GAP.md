# UI_GAP.md — Target spec vs current UI

Status: Reference only. The attached "ChatRoom — Desktop Application UI/UX Specification" is a **target design (b)**, not a screenshot of the current UI. Per the migration rules, none of it is applied during the JS→TS migration. The migration preserves the current UI exactly. This document lists every gap so you can decide separately what to build.

Current UI (source of truth): `frontend/src/` — LoginPage, RoomsPage, ChatPage, AuthContext, api layer, raw WebSocket. No calls, no people/media/profile/settings pages, no toasts, no dark/light theme system, no cloud storage.

---

## 1. Features in the spec that do NOT exist in the current UI

| Spec section | Missing capability |
|---|---|
| §1 Product Overview | Voice and video calls |
| §1 | Contact management / People page |
| §1 | Media and document management library |
| §1 | Cloud storage integration (Google Drive, OneDrive) |
| §1 | Privacy & security settings, 2FA, blocked users |
| §1 | Desktop notifications (OS native) |
| §3 Main layout | Three-column layout (sidebar / conversation list / chat). Current UI is two views: rooms list then chat page. |
| §3 | Navigation sidebar (Chats, Calls, People, Media, Settings) |
| §3 | Conversation sidebar with search, tabs (All/Unread/Groups), muted indicator |
| §3 | User avatar + online status + profile dropdown in sidebar |
| §4 Authentication | Two-panel login with tagline, Google/GitHub buttons, Remember me, Forgot password |
| §4 | Registration with full name, password strength indicator, terms/privacy |
| §4 | Email verification / resend code |
| §4 | Forgot password / reset link |
| §5 Chats | Voice call / video call buttons in conversation header |
| §5 | Search within conversation |
| §5 | Reply, forward, copy, edit own message actions |
| §5 | Sent/delivered/read message states |
| §5 | Audio messages / voice notes |
| §5 | Shared links with URL preview |
| §5 | System messages |
| §5 | Media viewer (fullscreen image/video) |
| §6 New Conversation | Dedicated new-conversation page/panel, group creation with avatar |
| §7 Calls page | Entire calls page (All/Missed/Incoming/Outgoing tabs, call history, call back) |
| §7 | Active call screen (voice + video) with mute/speaker/camera/screen-share controls |
| §8 People page | Entire contacts page, online/recently-contacted/pending sections, add-contact flow |
| §9 Media page | Entire shared media library (photos/videos/files/links tabs, grid, preview modal) |
| §10 Profile page | Entire profile page (bio, avatar editor, change password, linked accounts) |
| §11 Settings page | Entire settings (General, Account, Privacy, Notifications, Appearance, Storage, About) |
| §11 | Appearance: Light / Dark / System theme toggle (current UI is dark-only hardcoded CSS) |
| §11 | Storage & Data: storage usage bar, clear cache, automatic media download, max file size |
| §11 | Cloud Storage Integration section |
| §12 Notifications | In-app toast notifications (success/error/info/warning, stack, auto-dismiss, pause on hover) |
| §12 | Desktop notifications with permission, DND, reply/mark-as-read actions |
| §12 | In-app incoming-message notification for unopened conversations |
| §13 Modals/Dropdowns | New group, add contact, profile details, image preview, file preview, delete confirmation, clear cache, block user, logout confirmation, group information |
| §13 | Dropdowns: user profile, conversation options, message options, attachment menu, theme selector |
| §14 Empty/Loading/Error | Skeleton loaders, empty states ("Your conversations will appear here.", etc.), error states with retry |
| §15 Animation | Hover/dropdown/modal transitions, reduced-motion preference |
| §16 Responsive | Tablet/mobile navigation patterns |
| §17 Components | Reusable component library (Button, Input, Avatar, Badge, Modal, Dropdown, Tooltip, Skeleton, EmptyState, ConfirmDialog) |

---

## 2. Features in the current UI that the spec does not cover

| Current capability | Spec status |
|---|---|
| Raw WebSocket chat at `ws/chat/{slug}/?token=` | Covered conceptually (§5 message history) but no call/signaling frames specified |
| File upload with resume, dedup, SHA-256 possession proof, 8MB parts | Not covered (no file-sharing/resume UI in spec beyond "upload/download progress") |
| Image compression (standard/original quality) | Not covered |
| Interrupted-upload resume from localStorage | Not covered |
| Direct message (1:1) rooms via `@` prefix | Partially covered (§1 one-to-one, §6 group creation) |
| Public/private group rooms via `#` prefix | Partially covered |
| Member search (min 2 chars, capped 10) when creating a room | Not covered |
| Notification dropdown with mark-as-read | Partially covered (§12 in-app) |
| GitHub link button in rooms header | Not covered |

---

## 3. Visual differences (current UI vs spec)

| Area | Current UI | Spec |
|---|---|---|
| Theme | Dark-only (`#0a0a0a` bg), IBM Plex Mono/Sans fonts | Light + Dark + System, Inter font |
| Layout | Two views (rooms list / chat page), no fixed sidebar | Three-column fixed sidebar layout, 1440×900 target |
| Sidebar | None (top header contains logo, user, logout, bell) | Fixed nav sidebar (Chats/Calls/People/Media/Settings) + user profile at bottom |
| Colors | Dark grays, `#8fd` accent, `#f88` errors | Light: `#2563EB` primary, `#F8FAFC` bg; Dark: `#0B1120` bg, `#3B82F6` primary |
| Spacing | Inline styles, no spacing system | 8px spacing increments |
| Icons | Emoji buttons (😊, 📎, 🔔), inline SVG GitHub logo | Lucide icons throughout |
| Border radius | Mostly square, some 6px–12px inline | 8–12px consistent |
| Inputs | 10px padding, inline styles | 40–44px height standard |
| Buttons | Inline styles, opacity hover | 36–44px, subtle hover/active states |
| Loader states | None (no skeletons) | Skeleton loaders |
| Empty states | "no rooms yet.", "no messages yet." | Specific empty-state copy per section |
| Toasts | None | Bottom-right toast system |
| Theme switcher | None | Light/Dark/System selector |

---

## 4. Recommendation

Do **not** merge any of this spec into the TS migration commits. The migration must keep behavior and appearance identical to the current UI. If you want to rebuild the UI per this spec, that is a separate redesign task to be scheduled after the migration completes, and it should live in its own branch/commits.
