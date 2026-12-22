import { TestBed } from '@angular/core/testing';
import { PermissionService } from './permission.service';
import { SessionService } from './session.service';

describe('PermissionService', () => {
  it('devrait réserver le guichet et ses outils à l\'administrateur, et suivre le rôle', () => {
    const permissions = TestBed.inject(PermissionService);
    const session = TestBed.inject(SessionService);
    const rights = () => [permissions.can('counter.sell'), permissions.can('counter.declareLoss'), permissions.can('counter.demoTools')];
    expect(rights()).toEqual([false, false, false]);
    session.setTerminalToken('jeton-borne');
    expect(rights()).toEqual([false, false, false]);
    session.setAdminToken('jeton-admin');
    expect(rights()).toEqual([true, true, true]);
    session.clearTokens();
    expect(rights()).toEqual([false, false, false]);
  });
});
