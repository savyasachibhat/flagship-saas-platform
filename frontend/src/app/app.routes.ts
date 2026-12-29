import { Routes } from '@angular/router';
import { authGuard } from './core/guards/auth.guard';

export const routes: Routes = [
  { path: 'login', loadComponent: () => import('./features/login/login').then((m) => m.Login) },
  { path: 'signup', loadComponent: () => import('./features/signup/signup').then((m) => m.Signup) },
  {
    path: '',
    loadComponent: () => import('./layout/app-shell/app-shell').then((m) => m.AppShell),
    canActivate: [authGuard],
    children: [
      { path: '', redirectTo: 'tickets', pathMatch: 'full' },
      { path: 'tickets', loadComponent: () => import('./features/tickets/ticket-list/ticket-list').then((m) => m.TicketList) },
      {
        path: 'tickets/:id',
        loadComponent: () => import('./features/tickets/ticket-detail/ticket-detail').then((m) => m.TicketDetail),
      },
      {
        path: 'customers',
        loadComponent: () => import('./features/customers/customer-list/customer-list').then((m) => m.CustomerList),
      },
      { path: 'billing', loadComponent: () => import('./features/billing/billing').then((m) => m.Billing) },
    ],
  },
  { path: '**', redirectTo: 'login' },
];
