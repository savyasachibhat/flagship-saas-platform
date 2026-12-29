export interface Plan {
  id: number;
  name: string;
  description: string;
  priceInPaise: number;
  currency: string;
  billingPeriodLabel: string;
}

export interface CheckoutRequest {
  planId: number;
  billingEmail: string;
}

export interface CheckoutResponse {
  subscriptionId: number;
  checkoutUrl: string;
  stripeSessionId: string;
}

export interface SubscriptionStatus {
  subscriptionId: number;
  planName: string;
  status: 'Pending' | 'Active' | 'Failed' | 'Cancelled';
  amountInPaise: number;
  currency: string;
  createdAtUtc: string;
  activatedAtUtc: string | null;
}
