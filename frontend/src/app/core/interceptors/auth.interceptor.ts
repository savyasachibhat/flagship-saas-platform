import { HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { inject } from '@angular/core';
import { Router } from '@angular/router';
import { catchError, switchMap, throwError } from 'rxjs';
import { AuthService } from '../services/auth.service';

const TENANT_SLUG_HEADER = 'X-Tenant-Slug';
const AUTH_HEADER_PATHS = ['/api/auth/', '/api/tenants'];

/**
 * Mirrors the backend's own TenantResolutionMiddleware split exactly: /api/auth/* and
 * /api/tenants still need the X-Tenant-Slug header (there's no JWT yet at that point), every
 * other request is authenticated with the Bearer token instead - never both, and never neither.
 */
export const authInterceptor: HttpInterceptorFn = (req, next) => {
  const auth = inject(AuthService);
  const router = inject(Router);

  const needsTenantHeader = AUTH_HEADER_PATHS.some((path) => req.url.includes(path));

  if (needsTenantHeader) {
    const slug = auth.tenantSlug();
    const authedReq = slug ? req.clone({ setHeaders: { [TENANT_SLUG_HEADER]: slug } }) : req;
    return next(authedReq);
  }

  const token = auth.accessToken();
  const authedReq = token ? req.clone({ setHeaders: { Authorization: `Bearer ${token}` } }) : req;

  return next(authedReq).pipe(
    catchError((error: HttpErrorResponse) => {
      if (error.status !== 401 || !auth.getRefreshToken()) {
        return throwError(() => error);
      }

      // One silent retry via refresh - if the refresh call itself fails (expired/revoked refresh
      // token), fall through to a real logout + redirect instead of looping.
      return auth.refresh().pipe(
        switchMap((newAuth) => next(req.clone({ setHeaders: { Authorization: `Bearer ${newAuth.accessToken}` } }))),
        catchError((refreshError) => {
          auth.logout();
          router.navigateByUrl('/login');
          return throwError(() => refreshError);
        }),
      );
    }),
  );
};
