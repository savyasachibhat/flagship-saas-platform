import { Injectable, signal } from '@angular/core';

@Injectable({ providedIn: 'root' })
export class ErrorNotifier {
  private readonly messageSignal = signal<string | null>(null);
  readonly message = this.messageSignal.asReadonly();

  notify(message: string): void {
    this.messageSignal.set(message);
    setTimeout(() => {
      if (this.messageSignal() === message) {
        this.messageSignal.set(null);
      }
    }, 5000);
  }

  dismiss(): void {
    this.messageSignal.set(null);
  }
}
