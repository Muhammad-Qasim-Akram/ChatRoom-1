import { AttachmentDto } from "./files";

// Chat boundary types. Match C# Dtos/ChatDtos.cs exactly (snake_case JSON).
// C# long -> JavaScript number. C# DateTime (REST) -> ISO-8601 string.

export type RoomType = "public" | "private" | "direct";

export interface RoomDto {
  id: number;
  name: string;
  slug: string;
  created_at: string; // REST: ISO-8601
  message_count: number;
  members_count: number;
  type: RoomType;
}

export interface RoomDetailDto extends RoomDto {
  recent_messages: MessageDto[]; // last 50, ascending
  members: UserSearchResultDto[]; // room members
  created_by: number | null; // room creator
}

export interface MessageDto {
  id: number;
  room: number;
  sender: number;
  sender_username: string;
  content: string;
  timestamp: string; // REST: ISO-8601
  message_type: "text" | "call_log";
  call_id: string | null;
  reactions: MessageReactionDto[];
  attachments: AttachmentDto[];
}

export interface MessageReactionDto {
  id: number;
  message: number;
  user: number;
  username: string;
  emoji: string;
  created_at: string; // REST: ISO-8601
}

export interface NotificationDto {
  id: number;
  sender_username: string;
  notif_type: string;
  preview: string;
  room_slug: string | null; // C# string? -> nullable
  is_read: boolean;
  created_at: string; // REST: ISO-8601
}

export interface UserProfileDto {
  username: string;
  email: string;
  bio: string;
  avatar_url: string;
  is_online: boolean;
  last_seen: string; // REST: ISO-8601
}

// ---- request DTOs ----

export interface CreateRoomRequest {
  name: string | null; // C# string? -> nullable
  type: string | null; // "public" | "private". Missing => public (old callers keep working)
  members: string[] | null; // C# List<string>? -> nullable
}

export interface AddMembersRequest {
  members: string[] | null;
}

export interface UserSearchResultDto {
  id: number;
  username: string;
  email: string;
}

export interface ReactRequest {
  emoji: string | null;
}

export interface UpdateProfileRequest {
  bio: string | null;
  avatar_url: string | null;
}
