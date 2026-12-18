import { HttpClient } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';
import { Observable, tap } from 'rxjs';
import { AppUser, LoginResponse, UserRole } from '../models';

export interface AuthUser {
  username: string;
  displayName: string;
  role: UserRole;
}

interface StoredSession {
  token: string;
  expiresAt: string;
  user: AuthUser;
}

const STORAGE_KEY = 'srm_anpr_session_v2';

/**
 * Real sign-in against the .NET API (JWT). The token is kept in localStorage so a page refresh keeps the
 * session until it expires (default one 10-hour shift). The server re-checks the role on every request;
 * the role stored here only decides which menu items / pages the UI shows.
 */
@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly http = inject(HttpClient);

  private readonly session = signal<StoredSession | null>(this.load());

  readonly currentUser = computed<AuthUser | null>(() => this.session()?.user ?? null);
  readonly isAuthenticated = computed(() => {
    const s = this.session();
    return !!s && new Date(s.expiresAt).getTime() > Date.now();
  });
  readonly isAdmin = computed(() => this.isAuthenticated() && this.session()?.user.role === 'admin');
  readonly isSecurity = computed(() => this.isAuthenticated() && this.session()?.user.role === 'security');
  readonly roleLabel = computed<'ADMIN' | 'SECURITY' | ''>(() => {
    if (!this.isAuthenticated()) return '';
    return this.session()?.user.role === 'admin' ? 'ADMIN' : 'SECURITY';
  });
  readonly defaultRoute = computed(() => (this.isSecurity() ? '/live-monitoring' : '/overview'));

  /** The raw JWT for the HTTP interceptor and the SignalR connection. */
  token(): string | null {
    return this.isAuthenticated() ? (this.session()?.token ?? null) : null;
  }

  /** POST /auth/login. Errors (401 etc.) are thrown as HttpErrorResponse for the caller to show. */
  login(username: string, password: string): Observable<LoginResponse> {
    return this.http.post<LoginResponse>('/api/v1/auth/login', { username: username.trim(), password }).pipe(
      tap((res) => {
        const s: StoredSession = {
          token: res.accessToken,
          expiresAt: res.expiresAt,
          user: this.toAuthUser(res.user),
        };
        this.session.set(s);
        this.save(s);
      })
    );
  }

  logout(): void {
    this.session.set(null);
    try {
      localStorage.removeItem(STORAGE_KEY);
    } catch {
      /* storage not available */
    }
  }

  private toAuthUser(u: AppUser): AuthUser {
    return { username: u.username, displayName: u.displayName, role: u.role };
  }

  private load(): StoredSession | null {
    try {
      const raw = localStorage.getItem(STORAGE_KEY);
      if (!raw) return null;
      const s = JSON.parse(raw) as StoredSession;
      if (!s?.token || !s.user || new Date(s.expiresAt).getTime() <= Date.now()) return null;
      return s;
    } catch {
      return null;
    }
  }

  private save(s: StoredSession): void {
    try {
      localStorage.setItem(STORAGE_KEY, JSON.stringify(s));
    } catch {
      /* ignore quota / private mode */
    }
  }
}
