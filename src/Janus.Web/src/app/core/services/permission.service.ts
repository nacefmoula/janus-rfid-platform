import { Injectable, inject } from '@angular/core';
import { SessionService, UserRole } from './session.service';

/** Actions que l'écran propose ou cache selon le rôle. */
export type Permission = 'counter.sell' | 'counter.declareLoss' | 'counter.demoTools' | 'cards.openFile' | 'cards.edit' | 'cards.declareLoss';

/**
 * Seul endroit où l'écran associe un rôle à ses actions : ajouter un rôle ne change que cette table. Elle évite de montrer
 * une action inutile, elle ne protège rien : chaque route de l'API vérifie elle-même les droits.
 */
const RIGHTS: Readonly<Record<UserRole, readonly Permission[]>> = {
  ANONYMOUS: [],
  TERMINAL: [],
  ADMIN: ['counter.sell', 'counter.declareLoss', 'counter.demoTools', 'cards.openFile', 'cards.edit', 'cards.declareLoss']
};

@Injectable({
  providedIn: 'root'
})
export class PermissionService {
  private readonly session = inject(SessionService);

  can(permission: Permission): boolean {
    return RIGHTS[this.session.activeRole()].includes(permission);
  }
}
