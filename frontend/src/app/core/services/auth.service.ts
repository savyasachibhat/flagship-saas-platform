import { HttpClient } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';
import { Observable, switchMap, tap } from 'rxjs';
import { environment } from '../../../environments/environment';
import { AuthResponse, CurrentUser, LoginRequest, RegisterTenantRequest } from '../models/auth.model';
import { decodeJwtPayload } from '../utils/jwt';

const ACCESS_TOKEN_KEY = 'sh_access_token';
const REFRESH_TOKEN_KEY = 'sh_refresh_token';
const TENANT_SLUG_KEY = 'sh_tenant_slug';

/**
 * Tenant slug is kept around in storage independently of the access token - /api/auth/refresh
 * and /api/auth/revoke both still resolve tenant from the X-Tenant-Slug header (there's no JWT
 * yet at the point a refresh is needed, see the backend's own TenantResolutionMiddleware), so a
 * silent token refresh after a page reload needs this even before the access token is decoded.
 */
@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = environment.apiBaseUrl;

  private readonly accessTokenSignal = signal<string | null>(localStorage.getItem(ACCESS_TOKEN_KEY));
  private readonly refreshTokenSignal = signal<string | null>(localStorage.getItem(REFRESH_TOKEN_KEY));
  private readonly tenantSlugSignal = signal<string | null>(localStorage.getItem(TENANT_SLUG_KEY));

  readonly accessToken = this.accessTokenSignal.asReadonly();
  readonly tenantSlug = this.tenantSlugSignal.asReadonly();
  readonly isAuthenticated = computed(() => this.accessTokenSignal() !== null);
  readonly currentUser = computed<CurrentUser | null>(() => {
    const token = this.accessTokenSignal();
    return token ? decodeJwtPayload(token) : null;
  });

  registerTenant(request: RegisterTenantRequest): Observable<AuthResponse> {
    return this.http.post(`${this.baseUrl}/api/tenants`, { name: request.tenantName, slug: request.tenantSlug }).pipe(
      tap(() => this.setTenantSlug(request.tenantSlug)),
      switchMap(() =>
        this.http.post(`${this.baseUrl}/api/auth/register`, {
          email: request.email,
          password: request.password,
          firstName: request.firstName,
          lastName: request.lastName,
        }),
      ),
      switchMap(() => this.login({ tenantSlug: request.tenantSlug, email: request.email, password: request.password })),
    );
  }

  login(request: LoginRequest): Observable<AuthResponse> {
    this.setTenantSlug(request.tenantSlug);
    return this.http
      .post<AuthResponse>(`${this.baseUrl}/api/auth/login`, { email: request.email, password: request.password })
      .pipe(tap((auth) => this.setTokens(auth)));
  }

  refresh(): Observable<AuthResponse> {
    const refreshToken = this.refreshTokenSignal();
    return this.http
      .post<AuthResponse>(`${this.baseUrl}/api/auth/refresh`, { refreshToken })
      .pipe(tap((auth) => this.setTokens(auth)));
  }

  logout(): void {
    const refreshToken = this.refreshTokenSignal();
    if (refreshToken) {
      // Best-effort - the user is logged out client-side regardless of whether this succeeds.
      this.http.post(`${this.baseUrl}/api/auth/revoke`, { refreshToken }).subscribe({ error: () => {} });
    }

    localStorage.removeItem(ACCESS_TOKEN_KEY);
    localStorage.removeItem(REFRESH_TOKEN_KEY);
    this.accessTokenSignal.set(null);
    this.refreshTokenSignal.set(null);
  }

  hasPermission(permission: string): boolean {
    return this.currentUser()?.permissions.includes(permission) ?? false;
  }

  getRefreshToken(): string | null {
    return this.refreshTokenSignal();
  }

  private setTenantSlug(slug: string): void {
    localStorage.setItem(TENANT_SLUG_KEY, slug);
    this.tenantSlugSignal.set(slug);
  }

  private setTokens(auth: AuthResponse): void {
    localStorage.setItem(ACCESS_TOKEN_KEY, auth.accessToken);
    localStorage.setItem(REFRESH_TOKEN_KEY, auth.refreshToken);
    this.accessTokenSignal.set(auth.accessToken);
    this.refreshTokenSignal.set(auth.refreshToken);
  }
}
