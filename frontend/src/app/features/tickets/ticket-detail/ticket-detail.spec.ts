import { provideHttpClient } from '@angular/common/http';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute } from '@angular/router';
import { of } from 'rxjs';
import { vi } from 'vitest';
import { TicketDetail } from './ticket-detail';
import { TicketsService } from '../../../core/services/tickets.service';
import { Ticket, TicketStatus } from '../../../core/models/ticket.model';

function fixtureTicket(status: TicketStatus): Ticket {
  return {
    id: 'ticket-1',
    customerId: 'customer-1',
    subject: 'Cannot login',
    description: 'User reports a 500 error on login.',
    status,
    priority: 'High',
    createdAtUtc: '2026-01-01T00:00:00Z',
    lastActivityAtUtc: '2026-01-01T00:00:00Z',
    closedAtUtc: null,
    comments: [],
    attachments: [],
  };
}

/**
 * This exercises the exact regression found during live verification: the backend's Ticket
 * domain entity only allows Reopen() from Closed (not Resolved), and allows Close() from
 * Resolved too - so a Resolved ticket must offer "Close", not "Reopen", or the request 409s.
 */
describe('TicketDetail action buttons', () => {
  let ticketsServiceSpy: Pick<TicketsService, 'getById' | 'resolve' | 'close' | 'reopen'>;

  async function createFixtureForStatus(status: TicketStatus): Promise<ComponentFixture<TicketDetail>> {
    ticketsServiceSpy = {
      getById: vi.fn().mockReturnValue(of(fixtureTicket(status))),
      resolve: vi.fn(),
      close: vi.fn(),
      reopen: vi.fn(),
    };

    await TestBed.configureTestingModule({
      imports: [TicketDetail],
      providers: [
        provideHttpClient(),
        { provide: TicketsService, useValue: ticketsServiceSpy },
        { provide: ActivatedRoute, useValue: { snapshot: { paramMap: { get: () => 'ticket-1' } } } },
      ],
    }).compileComponents();

    const fixture = TestBed.createComponent(TicketDetail);
    fixture.detectChanges();
    return fixture;
  }

  function buttonTexts(fixture: ComponentFixture<TicketDetail>): string[] {
    return Array.from(fixture.nativeElement.querySelectorAll('.actions button')).map((el: any) =>
      el.textContent.trim(),
    );
  }

  it('offers Resolve and Close for an Open ticket, never Reopen', async () => {
    const fixture = await createFixtureForStatus('Open');
    const texts = buttonTexts(fixture);
    expect(texts).toContain('Resolve');
    expect(texts).toContain('Close');
    expect(texts).not.toContain('Reopen');
  });

  it('offers Close (not Reopen) for a Resolved ticket, since Reopen() only accepts Closed tickets', async () => {
    const fixture = await createFixtureForStatus('Resolved');
    const texts = buttonTexts(fixture);
    expect(texts).toContain('Close');
    expect(texts).not.toContain('Resolve');
    expect(texts).not.toContain('Reopen');
  });

  it('offers only Reopen for a Closed ticket', async () => {
    const fixture = await createFixtureForStatus('Closed');
    const texts = buttonTexts(fixture);
    expect(texts).toContain('Reopen');
    expect(texts).not.toContain('Resolve');
    expect(texts).not.toContain('Close');
  });
});
