import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { HttpErrorResponse } from '@angular/common/http';
import { Router, RouterLink } from '@angular/router';
import { AuthService } from '../../core/services/auth.service';

@Component({
  selector: 'app-signup',
  imports: [FormsModule, RouterLink],
  templateUrl: './signup.html',
  styleUrl: '../login/login.css',
})
export class Signup {
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);

  protected tenantName = '';
  protected tenantSlug = '';
  protected firstName = '';
  protected lastName = '';
  protected email = '';
  protected password = '';
  protected readonly submitting = signal(false);
  protected readonly errorMessage = signal<string | null>(null);

  protected slugify(): void {
    if (!this.tenantSlug) {
      this.tenantSlug = this.tenantName
        .toLowerCase()
        .trim()
        .replace(/[^a-z0-9]+/g, '-')
        .replace(/(^-|-$)/g, '');
    }
  }

  protected submit(): void {
    this.errorMessage.set(null);
    this.submitting.set(true);

    this.auth
      .registerTenant({
        tenantName: this.tenantName.trim(),
        tenantSlug: this.tenantSlug.trim(),
        email: this.email.trim(),
        password: this.password,
        firstName: this.firstName.trim(),
        lastName: this.lastName.trim(),
      })
      .subscribe({
        next: () => this.router.navigateByUrl('/tickets'),
        error: (error: HttpErrorResponse) => {
          this.submitting.set(false);
          this.errorMessage.set(
            error.status === 409
              ? `The slug "${this.tenantSlug}" is already taken - try another one.`
              : (error.error?.detail ?? error.error?.message ?? 'Could not create your tenant. Please check the form and try again.'),
          );
        },
      });
  }
}
