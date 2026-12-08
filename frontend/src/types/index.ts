// Central re-export of all boundary types.

export * from "./auth";
export * from "./calls";
export * from "./chat";
export * from "./files";
export * from "./uploads";
export * from "./ws";

// Saved interrupted-upload session shape (frontend-defined, persisted to
// localStorage under chatroom:uploads:{userId}:{roomId}). Not a backend DTO.
// (re-exported via ./uploads above)
//
// Pending attachment tracked before it is confirmed by the WebSocket message frame.
// (re-exported via ./uploads above)
//
// Upload row displayed in the composer.
// (re-exported via ./uploads above)
