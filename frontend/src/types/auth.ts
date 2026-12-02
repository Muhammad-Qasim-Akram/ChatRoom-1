// Auth boundary types. Match C# Dtos/AuthDtos.cs exactly (snake_case JSON).
// C# long -> JavaScript number. C# DateTime (REST) -> ISO-8601 string.

export interface RegisterRequest {
  username: string;
  email: string;
  password: string;
  password2: string;
}

export interface LoginRequest {
  username: string;
  password: string;
}

export interface RefreshRequest {
  refresh: string;
}

export interface LogoutRequest {
  refresh: string | null;
}

// Response body for /login and /refresh: { "access": "...", "refresh": "..." }
export interface TokenResponse {
  access: string;
  refresh: string;
}

// Response body for /register and /profile.
// REST date_joined is ISO-8601 (System.Text.Json default for DateTime).
export interface UserResponse {
  id: number;
  username: string;
  email: string;
  date_joined: string;
}
