export type UserRole = 'admin' | 'security';

export interface AppUser {
  id: number;
  username: string;
  displayName: string;
  role: UserRole;
  isActive: boolean;
  lastLoginAt: string | null;
}

export interface LoginResponse {
  accessToken: string;
  expiresAt: string;
  user: AppUser;
}
