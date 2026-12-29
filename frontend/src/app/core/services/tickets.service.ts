import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';
import { AddCommentRequest, CreateTicketRequest, Ticket } from '../models/ticket.model';

@Injectable({ providedIn: 'root' })
export class TicketsService {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = `${environment.apiBaseUrl}/api/tickets`;

  getAll(): Observable<Ticket[]> {
    return this.http.get<Ticket[]>(this.baseUrl);
  }

  search(query: string): Observable<Ticket[]> {
    return this.http.get<Ticket[]>(`${this.baseUrl}/search`, { params: { q: query } });
  }

  getById(id: string): Observable<Ticket> {
    return this.http.get<Ticket>(`${this.baseUrl}/${id}`);
  }

  create(request: CreateTicketRequest): Observable<Ticket> {
    return this.http.post<Ticket>(this.baseUrl, request);
  }

  addComment(id: string, request: AddCommentRequest): Observable<Ticket> {
    return this.http.post<Ticket>(`${this.baseUrl}/${id}/comments`, request);
  }

  resolve(id: string): Observable<Ticket> {
    return this.http.post<Ticket>(`${this.baseUrl}/${id}/resolve`, null);
  }

  close(id: string): Observable<Ticket> {
    return this.http.post<Ticket>(`${this.baseUrl}/${id}/close`, null);
  }

  reopen(id: string): Observable<Ticket> {
    return this.http.post<Ticket>(`${this.baseUrl}/${id}/reopen`, null);
  }

  delete(id: string): Observable<void> {
    return this.http.delete<void>(`${this.baseUrl}/${id}`);
  }

  uploadAttachment(id: string, file: File): Observable<Ticket> {
    const formData = new FormData();
    formData.append('file', file);
    return this.http.post<Ticket>(`${this.baseUrl}/${id}/attachments`, formData);
  }

  // Blob-returning, not a raw URL for a plain <a href> - a bearer token can only be attached by
  // going through HttpClient (and this interceptor), which a plain anchor navigation bypasses
  // entirely; the browser would just send an unauthenticated request and get a 401.
  downloadAttachment(ticketId: string, attachmentId: string): Observable<Blob> {
    return this.http.get(`${this.baseUrl}/${ticketId}/attachments/${attachmentId}`, { responseType: 'blob' });
  }

  downloadReportPdf(ticketId: string): Observable<Blob> {
    return this.http.get(`${this.baseUrl}/${ticketId}/report.pdf`, { responseType: 'blob' });
  }

  exportCsv(): Observable<Blob> {
    return this.http.get(`${this.baseUrl}/export`, { responseType: 'blob' });
  }
}
