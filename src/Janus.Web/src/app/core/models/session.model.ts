/** Rôle d'un compte. Il choisit l'écran d'accueil et le menu ; les droits, eux, viennent du serveur. */
export type AccountRole = 'MANAGER' | 'COUNTER_CLERK' | 'INSPECTOR' | 'ACCOUNTANT' | 'TRAVELLER' | 'PLATFORM';

/** Droits portés par un compte (mêmes noms que le serveur, ADR-011). */
export type Permission =
  | 'account:self'
  | 'accounts:manage'
  | 'cards:serve'
  | 'cards:manage'
  | 'audit:read'
  | 'holders:manage'
  | 'holders:erase'
  | 'referential:read'
  | 'referential:manage'
  | 'sales:read'
  | 'anomalies:read'
  | 'equipment:manage'
  | 'dashboard:read'
  | 'counter:operate'
  | 'terminal:workshop'
  | 'field:operate'
  | 'field:manage'
  | 'accounting:read'
  | 'accounting:manage'
  | 'traveller:self'
  | 'organizations:manage';

/** Étape à terminer avant d'entrer. */
export type PendingStep = 'password_change_required' | 'second_factor_required';

/** Session en cours, telle que le serveur la décrit. Le jeton de session n'y est jamais : il reste dans le cookie. */
export interface AccountSession {
  readonly login: string;
  readonly displayName: string;
  readonly role: AccountRole;
  readonly permissions: readonly Permission[];
  readonly organizationCode: string | null;
  readonly organizationName: string | null;
  readonly counterCode: string | null;
  readonly pendingStep: PendingStep | null;
  readonly secondFactorEnabled: boolean;
  readonly csrfToken: string;
  readonly expiresAt: string;
}

export interface DemoAccount {
  readonly login: string;
  readonly displayName: string;
  readonly role: AccountRole;
  readonly password: string;
}

export interface SecondFactorEnrollment {
  readonly secret: string;
  readonly uri: string;
}

export const ROLE_NAMES: Readonly<Record<AccountRole, string>> = {
  MANAGER: 'Responsable',
  COUNTER_CLERK: 'Agent de guichet',
  INSPECTOR: 'Contrôleur',
  ACCOUNTANT: 'Comptable',
  TRAVELLER: 'Voyageur',
  PLATFORM: 'Plateforme'
};

/** Session ouverte du compte : un navigateur, ou une application mobile. */
export interface ConnectedDevice {
  readonly id: number;
  readonly client: 'WEB' | 'CONTROLE' | 'VOYAGEUR';
  readonly deviceName: string | null;
  readonly createdAt: string;
  readonly lastSeenAt: string;
  /** Cette session. */
  readonly current: boolean;
}
