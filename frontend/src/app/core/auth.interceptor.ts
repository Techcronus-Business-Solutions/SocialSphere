import { HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { inject } from '@angular/core';
import { catchError, throwError } from 'rxjs';
import { API_BASE_URL } from './api-config';
import { AuthService } from './auth.service';

/** Endpoints that work without a login (and where a 401 means "wrong password", not "session ended"). */
const PUBLIC = ['/auth/login', '/auth/demo', '/auth/options', '/auth/register', '/plans', '/health'];

/** Adds the login token to API calls and signs the user out cleanly when the server rejects it. */
export const authInterceptor: HttpInterceptorFn = (req, next) => {
  const base = inject(API_BASE_URL);
  const auth = inject(AuthService);

  const isApi = req.url.startsWith(base);
  const isPublic = PUBLIC.some((p) => req.url.startsWith(base + p));
  const token = auth.token();

  const outgoing = isApi && !isPublic && token ? req.clone({ setHeaders: { Authorization: `Bearer ${token}` } }) : req;

  return next(outgoing).pipe(
    catchError((err: unknown) => {
      if (err instanceof HttpErrorResponse && err.status === 401 && isApi && !isPublic) {
        auth.handleRejectedToken(err.error?.code);
      }
      return throwError(() => err);
    }),
  );
};
