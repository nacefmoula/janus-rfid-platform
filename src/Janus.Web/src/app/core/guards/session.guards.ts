import { inject } from '@angular/core';
import { CanActivateFn, Router, UrlTree } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { AccountRole, AccountSession, PendingStep } from '../models/session.model';
import { HOME_PATHS } from '../navigation';
import { SessionService } from '../services/session.service';

const STEP_PATHS: Readonly<Record<PendingStep, string>> = {
  password_change_required: '/compte/mot-de-passe',
  second_factor_required: '/compte/double-verification'
};

/** Où mener une personne connectée : l'étape qui lui reste, sinon l'accueil de son rôle. */
export function landingPath(session: AccountSession): string {
  return session.pendingStep ? STEP_PATHS[session.pendingStep] : HOME_PATHS[session.role];
}

function signInTree(router: Router, url: string): UrlTree {
  return router.createUrlTree(['/connexion'], { queryParams: url === '/' ? {} : { retour: url } });
}

/** Réservé à ces rôles ; sans rôle donné, à toute personne connectée. Ces gardes guident, le serveur protège. */
export function requireRole(...roles: AccountRole[]): CanActivateFn {
  return async (_route, state) => {
    const router = inject(Router);
    const session = inject(SessionService);
    const account = session.account() ?? (await session.load());
    if (!account) return signInTree(router, state.url);
    if (account.pendingStep) return router.parseUrl(landingPath(account));
    return roles.length === 0 || roles.includes(account.role) || router.parseUrl(HOME_PATHS[account.role]);
  };
}

/** Pages du compte : ouvertes aussi à qui doit encore changer son mot de passe ou activer son code. */
export const requireSession: CanActivateFn = async (_route, state) => {
  const router = inject(Router);
  const session = inject(SessionService);
  return (session.account() ?? (await session.load())) ? true : signInTree(router, state.url);
};

/** Inscription : une personne déjà connectée rentre chez elle, au lieu d'ouvrir un second compte sous sa session. */
export const requireNobody: CanActivateFn = async () => {
  const router = inject(Router);
  const session = inject(SessionService);
  const account = session.account() ?? (await session.load());
  return !account || router.parseUrl(landingPath(account));
};

/** Adresse sans écran : mène chacun chez soi. */
export const goHome: CanActivateFn = async () => {
  const router = inject(Router);
  const session = inject(SessionService);
  const account = session.account() ?? (await session.load());
  return router.parseUrl(account ? landingPath(account) : '/connexion');
};

/**
 * Déconnexion. C'est une adresse : l'écran quitté peut d'abord retenir la personne, comme le guichet qui a des ventes à
 * envoyer. Si le serveur ne répond pas, la page se vide quand même ; la session, elle, expire toute seule.
 */
export const signOut: CanActivateFn = async () => {
  const session = inject(SessionService);
  const signIn = inject(Router).parseUrl('/connexion');
  // Adresse ouverte directement : sans la session relue, la demande partirait sans son secret et le serveur la refuserait.
  if (session.account() ?? (await session.load())) await firstValueFrom(session.signOut()).catch(() => session.forget());
  return signIn;
};
