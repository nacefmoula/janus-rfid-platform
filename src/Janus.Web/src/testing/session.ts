import { TestBed } from '@angular/core/testing';
import { HttpTestingController } from '@angular/common/http/testing';
import { AccountRole, AccountSession, ConnectedDevice, Permission } from '../app/core/models/session.model';
import { SessionService } from '../app/core/services/session.service';

/** Droits de chaque rôle, tels que le serveur les donne (AccountPermissions). */
const PERMISSIONS: Readonly<Record<AccountRole, readonly Permission[]>> = {
  MANAGER: [
    'account:self', 'accounts:manage', 'cards:serve', 'cards:manage', 'audit:read', 'holders:manage', 'holders:erase', 'referential:read', 'referential:manage',
    'sales:read', 'anomalies:read', 'equipment:manage', 'dashboard:read', 'counter:operate', 'terminal:workshop', 'field:manage', 'accounting:read'
  ],
  COUNTER_CLERK: ['account:self', 'cards:serve', 'holders:manage', 'referential:read', 'counter:operate'],
  INSPECTOR: ['account:self', 'referential:read', 'field:operate'],
  ACCOUNTANT: ['account:self', 'referential:read', 'sales:read', 'accounting:read', 'accounting:manage'],
  TRAVELLER: ['account:self', 'traveller:self'],
  PLATFORM: ['account:self', 'organizations:manage', 'accounts:manage']
};

/** Le navigateur qui affiche la page, tel que le serveur le décrit. */
export const THIS_BROWSER: ConnectedDevice = { id: 1, client: 'WEB', deviceName: null, createdAt: '2026-12-22T08:00:00Z', lastSeenAt: '2026-12-22T18:00:00Z', current: true };

/** Session d'une personne de ce rôle, dans la société de démonstration. */
export function sessionOf(role: AccountRole, change: Partial<AccountSession> = {}): AccountSession {
  const platform = role === 'PLATFORM';
  return {
    login: 'nour.ayari', displayName: 'Nour Ayari', role, permissions: PERMISSIONS[role],
    organizationCode: platform ? null : 'DEMO-TRANSIT', organizationName: platform ? null : 'Transport du Grand Tunis',
    counterCode: role === 'COUNTER_CLERK' ? 'COUNTER-DEMO-01' : null, pendingStep: null, secondFactorEnabled: false,
    csrfToken: 'secret-de-page', expiresAt: '2026-12-22T20:00:00Z', ...change
  };
}

/** Ouvre la session par la vraie demande de connexion. */
export function signInAs(role: AccountRole = 'MANAGER', change: Partial<AccountSession> = {}): AccountSession {
  const session = sessionOf(role, change);
  TestBed.inject(SessionService).signIn(session.login, 'mot de passe', null).subscribe();
  TestBed.inject(HttpTestingController).expectOne('/api/session').flush(session);
  return session;
}
