import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, catchError, of, throwError } from 'rxjs';
import { environment } from '../../../environments/environment';
import { CheckoutRequest, CheckoutResponse, Plan, SubscriptionStatus } from '../models/billing.model';

@Injectable({ providedIn: 'root' })
export class BillingService {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = `${environment.apiBaseUrl}/api/billing`;

  getPlans(): Observable<Plan[]> {
    return this.http.get<Plan[]>(`${this.baseUrl}/plans`);
  }

  // A 404 here means "no subscription attempt yet - still on the free Starter plan", a normal,
  // expected case per the backend's own documented behavior, not a true error - mapped to null
  // here so every caller doesn't need to duplicate that interpretation.
  getCurrentSubscription(): Observable<SubscriptionStatus | null> {
    return this.http
      .get<SubscriptionStatus>(`${this.baseUrl}/subscription`)
      .pipe(catchError((error: HttpErrorResponse) => (error.status === 404 ? of(null) : throwError(() => error))));
  }

  checkout(request: CheckoutRequest): Observable<CheckoutResponse> {
    return this.http.post<CheckoutResponse>(`${this.baseUrl}/checkout`, request, {
      headers: { 'Idempotency-Key': crypto.randomUUID() },
    });
  }
}
