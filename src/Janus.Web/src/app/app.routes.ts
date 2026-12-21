import { Routes } from '@angular/router';
import type { CounterComponent } from './features/counter/counter.component';

export const routes: Routes = [
  {
    path: '',
    pathMatch: 'full',
    redirectTo: 'dashboard'
  },
  {
    path: 'dashboard',
    loadComponent: () => import('./features/dashboard/dashboard.component').then(m => m.DashboardComponent)
  },
  {
    path: 'cards',
    loadComponent: () => import('./features/cards/cards.component').then(m => m.CardsComponent)
  },
  {
    path: 'simulator',
    loadComponent: () => import('./features/simulator/simulator.component').then(m => m.SimulatorComponent)
  },
  {
    path: 'counter',
    canDeactivate: [(counter: CounterComponent) => counter.canLeave()],
    loadComponent: () => import('./features/counter/counter.component').then(m => m.CounterComponent)
  },
  {
    path: 'referential',
    loadComponent: () => import('./features/referential/referential.component').then(m => m.ReferentialComponent)
  },
  {
    path: 'audit',
    loadComponent: () => import('./features/audit/audit.component').then(m => m.AuditComponent)
  },
  {
    path: '**',
    redirectTo: 'dashboard'
  }
];
