import { TestBed } from '@angular/core/testing';
import { PermissionService } from './permission.service';
import { SessionService } from './session.service';

describe('PermissionService', () => {
  it('devrait réserver le guichet, ses outils et les cartes à l\'administrateur, et suivre le rôle', () => {
    const permissions = TestBed.inject(PermissionService);
    const session = TestBed.inject(SessionService);
    const rights = () => (['counter.sell', 'counter.declareLoss', 'counter.demoTools', 'cards.openFile', 'cards.edit', 'cards.declareLoss'] as const)
      .map(right => permissions.can(right));
    expect(rights()).toEqual(Array(6).fill(false));
    session.setTerminalToken('jeton-borne');
    expect(rights()).toEqual(Array(6).fill(false));
    session.setAdminToken('jeton-admin');
    expect(rights()).toEqual(Array(6).fill(true));
    session.clearTokens();
    expect(rights()).toEqual(Array(6).fill(false));
  });
});
