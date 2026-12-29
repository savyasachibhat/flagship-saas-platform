import { DatePipe } from '@angular/common';
import { Component, OnInit, inject, signal } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { FormsModule } from '@angular/forms';
import { AuthService } from '../../core/services/auth.service';
import { BillingService } from '../../core/services/billing.service';
import { Plan, SubscriptionStatus } from '../../core/models/billing.model';

@Component({
  selector: 'app-billing',
  imports: [FormsModule, DatePipe],
  templateUrl: './billing.html',
  styleUrl: './billing.css',
})
export class Billing implements OnInit {
  private readonly billingService = inject(BillingService);
  private readonly auth = inject(AuthService);

  protected readonly plans = signal<Plan[]>([]);
  protected readonly subscription = signal<SubscriptionStatus | null>(null);
  protected readonly loading = signal(true);
  protected readonly checkingOutPlanId = signal<number | null>(null);
  protected readonly checkoutError = signal<string | null>(null);
  protected readonly checkoutResult = signal<{ checkoutUrl: string; stripeSessionId: string } | null>(null);

  protected billingEmail = this.auth.currentUser()?.email ?? '';

  ngOnInit(): void {
    this.loading.set(true);
    this.billingService.getPlans().subscribe((plans) => this.plans.set(plans));
    this.billingService.getCurrentSubscription().subscribe((subscription) => {
      this.subscription.set(subscription);
      this.loading.set(false);
    });
  }

  protected checkout(planId: number): void {
    this.checkoutError.set(null);
    this.checkoutResult.set(null);
    this.checkingOutPlanId.set(planId);

    this.billingService.checkout({ planId, billingEmail: this.billingEmail }).subscribe({
      next: (result) => {
        this.checkoutResult.set({ checkoutUrl: result.checkoutUrl, stripeSessionId: result.stripeSessionId });
        this.checkingOutPlanId.set(null);
      },
      error: (error: HttpErrorResponse) => {
        this.checkoutError.set(
          error.status === 500
            ? 'Checkout could not reach Stripe. This environment has no live Stripe account configured, so a real checkout session cannot be created here.'
            : `Checkout failed: ${error.error?.title ?? error.message}`,
        );
        this.checkingOutPlanId.set(null);
      },
    });
  }

  protected formatPrice(priceInPaise: number, currency: string): string {
    return `${currency} ${(priceInPaise / 100).toFixed(2)}`;
  }
}
