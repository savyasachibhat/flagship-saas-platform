import { DatePipe } from '@angular/common';
import { Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { CustomersService } from '../../../core/services/customers.service';
import { AuthService } from '../../../core/services/auth.service';
import { Customer, CustomerImportSummary } from '../../../core/models/customer.model';

@Component({
  selector: 'app-customer-list',
  imports: [FormsModule, DatePipe],
  templateUrl: './customer-list.html',
  styleUrl: './customer-list.css',
})
export class CustomerList implements OnInit {
  private readonly customersService = inject(CustomersService);
  protected readonly auth = inject(AuthService);

  protected readonly customers = signal<Customer[]>([]);
  protected readonly loading = signal(true);
  protected readonly showCreateForm = signal(false);
  protected readonly importSummary = signal<CustomerImportSummary | null>(null);

  protected newCustomer = { name: '', email: '' };

  ngOnInit(): void {
    this.load();
  }

  private load(): void {
    this.loading.set(true);
    this.customersService.getAll().subscribe((customers) => {
      this.customers.set(customers);
      this.loading.set(false);
    });
  }

  protected createCustomer(): void {
    this.customersService.create(this.newCustomer).subscribe((customer) => {
      this.customers.update((current) => [...current, customer]);
      this.newCustomer = { name: '', email: '' };
      this.showCreateForm.set(false);
    });
  }

  protected deleteCustomer(id: string): void {
    this.customersService.delete(id).subscribe(() => this.customers.update((current) => current.filter((c) => c.id !== id)));
  }

  protected onImportFileSelected(event: Event): void {
    const file = (event.target as HTMLInputElement).files?.[0];
    if (!file) return;

    this.customersService.importExcel(file).subscribe((summary) => {
      this.importSummary.set(summary);
      this.load();
    });
  }
}
