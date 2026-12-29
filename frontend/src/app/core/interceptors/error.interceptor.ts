import { HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { inject } from '@angular/core';
import { catchError, throwError } from 'rxjs';
import { ErrorNotifier } from '../services/error-notifier.service';

/**
 * Reports every failed request to the global error banner, then re-throws - a component that
 * wants to react locally too (disable a button, show a field-level message) still gets the error
 * through its own subscribe()'s error handler. 401s are deliberately not reported here - the auth
 * interceptor already handles those (silent refresh or a redirect to /login), a banner on top
 * would just be noise.
 */
export const errorInterceptor: HttpInterceptorFn = (req, next) => {
  const notifier = inject(ErrorNotifier);

  return next(req).pipe(
    catchError((error: HttpErrorResponse) => {
      if (error.status !== 401) {
        const message =
          error.status === 0
            ? 'Could not reach the server. Check your connection and try again.'
            : (error.error?.detail ?? error.error?.message ?? error.error?.error ?? `Request failed (HTTP ${error.status}).`);
        notifier.notify(message);
      }

      return throwError(() => error);
    }),
  );
};
