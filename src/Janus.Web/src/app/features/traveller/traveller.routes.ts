import { Routes } from '@angular/router';
import { TravellerStore } from './traveller.store';

/** Les écrans du voyageur : ce qu'ils lisent est partagé. */
export const TRAVELLER_ROUTES: Routes = [
  {
    path: '',
    providers: [TravellerStore],
    children: [
      { path: 'carte', title: 'Ma carte', loadComponent: () => import('./my-card.component').then(m => m.TravellerCardComponent) },
      { path: 'abonnement', title: 'Abonnement', loadComponent: () => import('./subscription.component').then(m => m.TravellerSubscriptionComponent) },
      { path: 'trajets', title: 'Mes trajets', loadComponent: () => import('./trips.component').then(m => m.TravellerTripsComponent) },
      { path: 'lignes', title: 'Les lignes', loadComponent: () => import('./network.component').then(m => m.TravellerNetworkComponent) },
      { path: 'rappels', title: 'Rappels', loadComponent: () => import('./reminders.component').then(m => m.TravellerRemindersComponent) },
      { path: '**', redirectTo: 'carte' }
    ]
  }
];
