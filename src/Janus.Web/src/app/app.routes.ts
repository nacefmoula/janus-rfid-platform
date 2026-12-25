import { Routes } from '@angular/router';
import { goHome, requireNobody, requireRole, requireSession, signOut } from './core/guards/session.guards';
import type { CounterComponent } from './features/counter/counter.component';

/** Une adresse par écran, rangée par métier. Les gardes guident ; le serveur vérifie chaque droit (ADR-011). */
export const routes: Routes = [
  { path: 'connexion', title: 'Connexion', loadComponent: () => import('./features/sign-in/sign-in.component').then(m => m.SignInComponent) },
  { path: 'deconnexion', canActivate: [signOut], children: [] },
  { path: 'inscription', title: "S'inscrire", canActivate: [requireNobody], loadComponent: () => import('./features/online/sign-up.component').then(m => m.SignUpComponent) },
  { path: 'paiement-essai/:id', title: "Paiement d'essai", canActivate: [requireRole('TRAVELLER')], loadComponent: () => import('./features/online/trial-payment.component').then(m => m.TrialPaymentComponent) },
  {
    path: 'compte',
    canActivate: [requireSession],
    children: [
      { path: '', title: 'Mon compte', loadComponent: () => import('./features/account/account.component').then(m => m.AccountComponent) },
      { path: 'mot-de-passe', title: 'Mot de passe', loadComponent: () => import('./features/account/password-change.component').then(m => m.PasswordChangeComponent) },
      { path: 'double-verification', title: 'Double vérification', loadComponent: () => import('./features/account/second-factor.component').then(m => m.SecondFactorComponent) }
    ]
  },
  {
    path: 'exploitation',
    canActivate: [requireRole('MANAGER')],
    loadComponent: () => import('./shell/office-shell.component').then(m => m.OfficeShellComponent),
    children: [
      { path: 'direct', title: 'En direct', loadComponent: () => import('./features/live/live.component').then(m => m.LiveComponent) },
      { path: 'frequentation', title: 'Fréquentation', loadComponent: () => import('./features/ridership/ridership.component').then(m => m.RidershipComponent) },
      { path: 'lignes', title: 'Lignes', loadComponent: () => import('./features/lines/lines.component').then(m => m.LinesComponent) },
      { path: 'cartes', title: 'Cartes', loadComponent: () => import('./features/cards/cards.component').then(m => m.CardsComponent) },
      { path: 'clients', title: 'Clients', loadComponent: () => import('./features/clients/clients.component').then(m => m.ClientsComponent) },
      { path: 'demandes', title: 'Demandes en ligne', loadComponent: () => import('./features/applications/applications.component').then(m => m.ApplicationsComponent) },
      { path: 'bus', title: 'Autocollants des bus', loadComponent: () => import('./features/vehicles/vehicles.component').then(m => m.VehiclesComponent) },
      { path: 'tarifs', title: 'Tarifs et calendrier', loadComponent: () => import('./features/referential/referential.component').then(m => m.ReferentialComponent) },
      { path: 'recette', title: 'Recette', loadComponent: () => import('./features/revenue/revenue.component').then(m => m.RevenueComponent) },
      { path: 'anomalies', title: 'Anomalies', loadComponent: () => import('./features/anomalies/anomalies.component').then(m => m.AnomaliesComponent) },
      { path: 'equipements', title: 'Équipements', loadComponent: () => import('./features/equipment/equipment.component').then(m => m.EquipmentComponent) },
      { path: 'borne', title: 'Borne', loadComponent: () => import('./features/workshop/workshop.component').then(m => m.WorkshopComponent) },
      { path: 'equipe', title: 'Équipe et terrain', loadComponent: () => import('./features/team/team.component').then(m => m.TeamComponent) },
      { path: 'journal', title: 'Journal', loadComponent: () => import('./features/journal/journal.component').then(m => m.JournalComponent) },
      { path: '**', redirectTo: 'direct' }
    ]
  },
  {
    path: 'finance',
    canActivate: [requireRole('ACCOUNTANT', 'MANAGER')],
    loadComponent: () => import('./shell/office-shell.component').then(m => m.OfficeShellComponent),
    children: [
      { path: 'mois', title: 'Le mois', loadComponent: () => import('./features/finance/month.component').then(m => m.FinanceMonthComponent) },
      { path: 'caisses', title: 'Caisses', loadComponent: () => import('./features/finance/tills.component').then(m => m.FinanceTillsComponent) },
      { path: 'banque', title: 'Banque', loadComponent: () => import('./features/finance/bank.component').then(m => m.FinanceBankComponent) },
      { path: 'compensation', title: 'Compensation', loadComponent: () => import('./features/finance/compensation.component').then(m => m.FinanceCompensationComponent) },
      { path: 'etalement', title: 'Étalement', loadComponent: () => import('./features/finance/spread.component').then(m => m.FinanceSpreadComponent) },
      { path: 'repartition', title: 'Part des lignes', loadComponent: () => import('./features/finance/shares.component').then(m => m.FinanceSharesComponent) },
      { path: 'ecritures', title: 'Écritures', loadComponent: () => import('./features/finance/entries.component').then(m => m.FinanceEntriesComponent) },
      { path: 'chaine', title: 'Preuve des ventes', loadComponent: () => import('./features/finance/chain.component').then(m => m.FinanceChainComponent) },
      { path: '**', redirectTo: 'mois' }
    ]
  },
  {
    path: 'guichet/cartes',
    title: 'Guichet des cartes',
    canActivate: [requireRole('COUNTER_CLERK', 'MANAGER')],
    canDeactivate: [(counter: CounterComponent) => counter.canLeave()],
    loadComponent: () => import('./features/counter/counter.component').then(m => m.CounterComponent)
  },
  {
    path: 'guichet',
    canActivate: [requireRole('COUNTER_CLERK', 'MANAGER')],
    loadComponent: () => import('./shell/office-shell.component').then(m => m.OfficeShellComponent),
    children: [
      { path: '', pathMatch: 'full', title: 'Vendre un titre', loadComponent: () => import('./features/desk/pass-desk.component').then(m => m.PassDeskComponent) },
      { path: 'caisse', title: 'Caisse', loadComponent: () => import('./features/desk/desk-till.component').then(m => m.DeskTillComponent) },
      { path: '**', redirectTo: '' }
    ]
  },
  {
    path: 'demandes',
    canActivate: [requireRole('COUNTER_CLERK')],
    loadComponent: () => import('./shell/office-shell.component').then(m => m.OfficeShellComponent),
    children: [{ path: '', title: 'Demandes en ligne', loadComponent: () => import('./features/applications/applications.component').then(m => m.ApplicationsComponent) }]
  },
  {
    path: 'controle',
    canActivate: [requireRole('INSPECTOR')],
    loadComponent: () => import('./shell/pocket-shell.component').then(m => m.PocketShellComponent),
    children: [
      { path: 'cartes', title: 'Contrôler', loadComponent: () => import('./features/field/check.component').then(m => m.FieldCheckComponent) },
      { path: 'journee', title: 'Ma journée', loadComponent: () => import('./features/field/field-day.component').then(m => m.FieldDayComponent) },
      { path: 'signaler', title: 'Signaler', loadComponent: () => import('./features/field/incident.component').then(m => m.FieldIncidentComponent) },
      { path: 'messages', title: 'Messages', loadComponent: () => import('./features/field/field-messages.component').then(m => m.FieldMessagesComponent) },
      { path: '**', redirectTo: 'cartes' }
    ]
  },
  {
    path: 'voyageur',
    canActivate: [requireRole('TRAVELLER')],
    loadComponent: () => import('./shell/pocket-shell.component').then(m => m.PocketShellComponent),
    loadChildren: () => import('./features/traveller/traveller.routes').then(m => m.TRAVELLER_ROUTES)
  },
  {
    path: 'plateforme',
    title: 'Plateforme',
    canActivate: [requireRole('PLATFORM')],
    loadComponent: () => import('./features/platform/platform.component').then(m => m.PlatformComponent)
  },
  { path: '**', canActivate: [goHome], children: [] }
];
