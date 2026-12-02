// Central re-export of all boundary types.

export * from "./auth";
export * from "./chat";
export * from "./files";
export * from "./ws";

// Saved interrupted-upload session shape (frontend-defined, persisted to
// localStorage under chatroom:uploads:{userId}:{roomId}). Not a backend DTO.
export interface InterruptedUploadSession {
  uploadId: number;
  fileName: string;
  size: number;
  lastModified: number;
  partSize: number;
  roomId: number;
  uploadName: string;
  uploadSize: number;
  compressed: boolean;
}

// Pending attachment tracked before it is confirmed by the WebSocket message frame.
export interface PendingAttachment {
  upload_id: number;
  name: string;
  isImage: boolean;
}

// Upload row displayed in the composer.
export interface UploadRow {
  key: number;
  name: string;
  progress: number;
  status: "checking" | "processing" | "uploading" | "done" | "error";
  isImage: boolean;
  uploadId?: number;
  dedup?: boolean;
  skippedParts?: number;
  compressed?: boolean;
  origSize?: number;
  finalSize?: number;
  error?: string;
}
