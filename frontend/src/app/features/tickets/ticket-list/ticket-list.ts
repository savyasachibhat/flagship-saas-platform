import { DatePipe } from '@angular/common';
import { Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { CustomersService } from '../../../core/services/customers.service';
import { TicketsService } from '../../../core/services/tickets.service';
import { Customer } from '../../../core/models/customer.model';
import { CreateTicketRequest, Ticket, TicketPriority } from '../../../core/models/ticket.model';
import { triggerBlobDownload } from '../../../core/utils/download';

@Component({
  selector: 'app-ticket-list',
  imports: [FormsModule, RouterLink, DatePipe],
  templateUrl: './ticket-list.html',
  styleUrl: './ticket-list.css',
})
export class TicketList implements OnInit {
  private readonly ticketsService = inject(TicketsService);
  private readonly customersService = inject(CustomersService);

  protected readonly tickets = signal<Ticket[]>([]);
  protected readonly customers = signal<Customer[]>([]);
  protected readonly loading = signal(true);
  protected readonly searchQuery = signal('');
  protected readonly showCreateForm = signal(false);
  protected readonly priorities: TicketPriority[] = ['Low', 'Medium', 'High', 'Urgent'];

  protected newTicket: CreateTicketRequest = { customerId: '', subject: '', description: '', priority: 'Medium' };

  ngOnInit(): void {
    this.loadTickets();
    this.customersService.getAll().subscribe((customers) => this.customers.set(customers));
  }

  protected loadTickets(): void {
    this.loading.set(true);
    this.ticketsService.getAll().subscribe((tickets) => {
      this.tickets.set(tickets);
      this.loading.set(false);
    });
  }

  protected search(): void {
    const query = this.searchQuery().trim();
    this.loading.set(true);

    const request$ = query ? this.ticketsService.search(query) : this.ticketsService.getAll();
    request$.subscribe((tickets) => {
      this.tickets.set(tickets);
      this.loading.set(false);
    });
  }

  protected createTicket(): void {
    this.ticketsService.create(this.newTicket).subscribe((ticket) => {
      this.tickets.update((current) => [ticket, ...current]);
      this.newTicket = { customerId: '', subject: '', description: '', priority: 'Medium' };
      this.showCreateForm.set(false);
    });
  }

  protected exportCsv(): void {
    this.ticketsService.exportCsv().subscribe((blob) => triggerBlobDownload(blob, `tickets-${new Date().toISOString().slice(0, 10)}.csv`));
  }

  protected customerName(customerId: string): string {
    return this.customers().find((c) => c.id === customerId)?.name ?? 'Unknown customer';
  }

  protected statusBadgeClass(status: string): string {
    return `badge badge-${status.toLowerCase()}`;
  }

  protected priorityBadgeClass(priority: string): string {
    return `badge badge-priority-${priority.toLowerCase()}`;
  }
}
