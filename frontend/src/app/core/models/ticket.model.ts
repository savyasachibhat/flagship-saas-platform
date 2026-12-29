export type TicketPriority = 'Low' | 'Medium' | 'High' | 'Urgent';
export type TicketStatus = 'Open' | 'InProgress' | 'Resolved' | 'Closed';

export interface TicketComment {
  author: string;
  body: string;
  createdAtUtc: string;
}

export interface TicketAttachment {
  id: string;
  fileName: string;
  contentType: string;
  sizeInBytes: number;
  uploadedAtUtc: string;
}

export interface Ticket {
  id: string;
  customerId: string;
  subject: string;
  description: string;
  status: TicketStatus;
  priority: TicketPriority;
  createdAtUtc: string;
  lastActivityAtUtc: string;
  closedAtUtc: string | null;
  comments: TicketComment[];
  attachments: TicketAttachment[];
}

export interface CreateTicketRequest {
  customerId: string;
  subject: string;
  description: string;
  priority: TicketPriority;
}

export interface AddCommentRequest {
  author: string;
  body: string;
}
