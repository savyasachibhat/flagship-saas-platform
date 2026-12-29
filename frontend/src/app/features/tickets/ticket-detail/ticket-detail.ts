import { DatePipe } from '@angular/common';
import { Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { AuthService } from '../../../core/services/auth.service';
import { TicketsService } from '../../../core/services/tickets.service';
import { Ticket } from '../../../core/models/ticket.model';
import { triggerBlobDownload } from '../../../core/utils/download';

@Component({
  selector: 'app-ticket-detail',
  imports: [FormsModule, RouterLink, DatePipe],
  templateUrl: './ticket-detail.html',
  styleUrl: './ticket-detail.css',
})
export class TicketDetail implements OnInit {
  private readonly route = inject(ActivatedRoute);
  private readonly ticketsService = inject(TicketsService);
  protected readonly auth = inject(AuthService);

  protected readonly ticket = signal<Ticket | null>(null);
  protected readonly loading = signal(true);
  protected commentBody = '';

  private get ticketId(): string {
    return this.route.snapshot.paramMap.get('id')!;
  }

  ngOnInit(): void {
    this.load();
  }

  private load(): void {
    this.loading.set(true);
    this.ticketsService.getById(this.ticketId).subscribe((ticket) => {
      this.ticket.set(ticket);
      this.loading.set(false);
    });
  }

  protected addComment(): void {
    const author = this.auth.currentUser()?.email ?? 'unknown';
    this.ticketsService.addComment(this.ticketId, { author, body: this.commentBody }).subscribe((ticket) => {
      this.ticket.set(ticket);
      this.commentBody = '';
    });
  }

  protected resolve(): void {
    this.ticketsService.resolve(this.ticketId).subscribe((ticket) => this.ticket.set(ticket));
  }

  protected close(): void {
    this.ticketsService.close(this.ticketId).subscribe((ticket) => this.ticket.set(ticket));
  }

  protected reopen(): void {
    this.ticketsService.reopen(this.ticketId).subscribe((ticket) => this.ticket.set(ticket));
  }

  protected onFileSelected(event: Event): void {
    const file = (event.target as HTMLInputElement).files?.[0];
    if (!file) return;

    this.ticketsService.uploadAttachment(this.ticketId, file).subscribe((ticket) => this.ticket.set(ticket));
  }

  protected downloadAttachment(attachmentId: string, fileName: string): void {
    this.ticketsService.downloadAttachment(this.ticketId, attachmentId).subscribe((blob) => triggerBlobDownload(blob, fileName));
  }

  protected downloadReport(): void {
    this.ticketsService.downloadReportPdf(this.ticketId).subscribe((blob) => triggerBlobDownload(blob, `ticket-${this.ticketId}-report.pdf`));
  }

  protected statusBadgeClass(status: string): string {
    return `badge badge-${status.toLowerCase()}`;
  }

  protected priorityBadgeClass(priority: string): string {
    return `badge badge-priority-${priority.toLowerCase()}`;
  }
}
