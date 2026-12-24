import { DOCUMENT } from '@angular/common';
import { HttpRequest } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { NavigationError } from '@angular/router';
import { RIDERSHIP } from '../../../testing/answers/ridership';
import { FINANCE } from '../../../testing/answers/finance';
import { NETWORK } from '../../../testing/answers/network';
import { FIELD, TRAVELLER } from '../../../testing/answers/pocket';
import { Screen } from '../../../testing/screen';
import { sessionOf } from '../../../testing/session';
import { AccountRole } from '../../core/models/session.model';
import { reloadStalePage } from '../../core/utils/stale-page';

const DEMO = [{ login: 'nour.ayari', displayName: 'Nour Ayari', role: 'MANAGER', password: 'phrase de démonstration' }];
const ANSWERS = { ...NETWORK, ...RIDERSHIP, ...FINANCE, ...FIELD, ...TRAVELLER, 'GET /api/session/demo-accounts': DEMO, 'POST /api/session/end': null };

describe('Connexion', () => {
  const open = (path = '/connexion') => Screen.open(null, path, ANSWERS);
  const enter = async (s: Screen, login = 'nour.ayari', password = 'une phrase assez longue') => {
    await s.write('[formControlName=login]', login);
    await s.write('[formControlName=password]', password);
    await s.press('form button[type=submit]');
  };
  const alert = (s: Screen) => s.one('form [role=alert]').textContent;

  it('devrait demander la connexion, puis ouvrir la page voulue', async () => {
    const s = await open('/exploitation/frequentation?ligne=4');
    expect(s.url).toBe('/connexion?retour=/exploitation/frequentation?ligne=4');
    s.server.use({ 'POST /api/session': sessionOf('MANAGER') });
    await enter(s, ' nour.ayari ');
    expect(s.server.bodies('POST /api/session')).toEqual([{ login: 'nour.ayari', password: 'une phrase assez longue', code: null }]);
    expect(s.url).toBe('/exploitation/frequentation?ligne=4');
  });

  it('ne devrait jamais suivre une adresse vers un autre site', async () => {
    for (const retour of ['//example.com/piege', '/\\example.com', '/.//example.com', 'https://example.com', 'javascript:alert(1)']) {
      const s = await open(`/connexion?retour=${encodeURIComponent(retour)}`);
      s.server.use({ 'POST /api/session': sessionOf('MANAGER') });
      await enter(s);
      expect(s.url).withContext(retour).toBe('/exploitation/direct');
      TestBed.resetTestingModule();
    }
  });

  it('devrait demander chaque champ, puis le code de l\'application', async () => {
    const s = await open();
    await s.press('form button[type=submit]');
    expect(alert(s)).toContain('Remplissez chaque champ');
    s.server.refuse('POST /api/session', 401, 'second_factor_code_required');
    await enter(s);
    expect(s.has('form [role=alert]')).toBeFalse();
    s.server.refuse('POST /api/session', 401, 'invalid_second_factor_code');
    await s.write('[formControlName=code]', '000000');
    await s.press('form button[type=submit]');
    expect(alert(s)).toContain('Ce code n’est pas valable');
    expect(s.one<HTMLInputElement>('[formControlName=code]').value).toBe('');
    s.server.use({ 'POST /api/session': sessionOf('ACCOUNTANT') });
    await s.write('[formControlName=code]', '123456');
    await s.press('form button[type=submit]');
    expect(s.server.bodies('POST /api/session').at(-1)!['code']).toBe('123456');
    expect(s.url).toBe('/finance/mois');
  });

  it('devrait expliquer chaque refus sans dire si le compte existe', async () => {
    const s = await open();
    for (const [status, error, text] of [
      [401, 'invalid_credentials', 'Identifiant ou mot de passe incorrect'], [403, 'organization_suspended', 'Votre société est suspendue'], [429, 'rate_limited', 'Trop de tentatives'],
      [503, 'service_busy', 'Le serveur ne répond pas'], [400, 'autre', 'Identifiant ou mot de passe incorrect']
    ] as const) {
      s.server.refuse('POST /api/session', status, error);
      await enter(s);
      expect(alert(s)).withContext(error).toContain(text);
    }
  });

  it('devrait mener chaque rôle à son interface, et pas ailleurs', async () => {
    const homes: Partial<Record<AccountRole, string>> = {
      MANAGER: '/exploitation/direct', ACCOUNTANT: '/finance/mois', INSPECTOR: '/controle/cartes', TRAVELLER: '/voyageur/carte'
    };
    for (const [role, home] of Object.entries(homes) as [AccountRole, string][]) {
      const s = await Screen.open(role, '/connexion', ANSWERS);
      expect(s.url).withContext(role).toBe(home);
      for (const other of ['/plateforme', '/nulle/part', role === 'INSPECTOR' ? '/voyageur' : '/controle/cartes']) {
        await s.go(other);
        expect(s.url).withContext(`${role} ${other}`).toBe(home);
      }
      TestBed.resetTestingModule();
    }
  });

  it('devrait se déconnecter vraiment, même quand la page a été rechargée avec une session', async () => {
    const s = await Screen.open('MANAGER', '/exploitation/direct', ANSWERS);
    await s.press('app-account-menu .exit');
    expect(s.url).toBe('/connexion');
    expect(s.server.asked('POST /api/session/end').length).toBe(1);
    await s.go('/exploitation/clients');
    expect(s.url).toBe('/connexion?retour=/exploitation/clients');
    expect(s.server.asked('GET /api/session').filter(key => key === 'GET /api/session').length).toBe(1);
  });

  it('devrait aussi déconnecter une page ouverte directement à cette adresse, avec le secret de la session', async () => {
    let secret: string | null = null;
    const end = (request: HttpRequest<unknown>) => { secret = request.headers.get('X-Janus-Csrf'); return null; };
    const s = await Screen.open('MANAGER', '/deconnexion', { ...ANSWERS, 'POST /api/session/end': end });
    expect(s.url).toBe('/connexion');
    expect(secret as string | null).toBe('secret-de-page');
    TestBed.resetTestingModule();
    // Personne n'est connecté : il n'y a rien à fermer.
    const nobody = await open('/deconnexion');
    expect(nobody.url).toBe('/connexion');
    expect(nobody.server.asked('POST /api/session/end')).toEqual([]);
  });

  it('devrait vider la page même si le serveur ne répond pas à la déconnexion', async () => {
    const s = await Screen.open('MANAGER', '/exploitation/direct', ANSWERS);
    s.server.refuse('POST /api/session/end', 503, 'service_busy');
    await s.press('app-account-menu .exit');
    expect(s.url).toBe('/connexion');
    expect(s.one('form [role=status]').textContent).toContain('Le serveur ne répond pas');
  });

  it('devrait revenir à la connexion quand la session est finie, puis à la page quittée', async () => {
    const s = await Screen.open('MANAGER', '/exploitation/direct', ANSWERS);
    await s.go('/exploitation/frequentation');
    s.server.refuse('GET passages/statistics', 401, 'session_required');
    await s.write('select[aria-label="Période"]', 'month');
    expect(s.url).toBe('/connexion?retour=/exploitation/frequentation');
    expect(s.one('form [role=status]').textContent).toContain('Votre session est terminée');
    s.server.use({ ...RIDERSHIP, 'POST /api/session': sessionOf('MANAGER') });
    await enter(s);
    expect(s.url).toBe('/exploitation/frequentation');
    expect(s.loaded).withContext('la page repart de zéro : rien de la session d\'avant ne reste en mémoire').toEqual([`${location.origin}/exploitation/frequentation`]);
  });

  it('devrait prévenir la personne dont l\'accès vient d\'être refait', async () => {
    const s = await Screen.open('MANAGER', '/exploitation/direct', ANSWERS);
    await s.go('/exploitation/frequentation');
    s.server.refuse('GET passages/statistics', 401, 'access_reset');
    await s.write('select[aria-label="Période"]', 'month');
    expect(s.one('form [role=status]').textContent).toContain('Vous n\'avez rien demandé ?');
  });

  it('devrait entrer d\'un geste avec un compte de démonstration', async () => {
    const s = await open();
    s.server.use({ 'POST /api/session': sessionOf('MANAGER') });
    await s.press('.demo button');
    expect(s.server.bodies('POST /api/session')).toEqual([{ login: 'nour.ayari', password: 'phrase de démonstration', code: null }]);
  });
});

describe('une page restée ouverte après une mise à jour', () => {
  const fail = (message: string, url = '/exploitation/lignes') => {
    const assign = TestBed.inject(DOCUMENT).defaultView!.location.assign as jasmine.Spy;
    TestBed.runInInjectionContext(() => reloadStalePage(new NavigationError(1, url, new Error(message))));
    return assign.calls.count();
  };

  it('devrait se recharger une seule fois, et seulement pour un morceau introuvable', () => {
    const kept = new Map<string, string>();
    const sessionStorage = { getItem: (key: string) => kept.get(key) ?? null, setItem: (key: string, value: string) => kept.set(key, value) };
    const view = { sessionStorage, location: { assign: jasmine.createSpy('assign') } };
    TestBed.configureTestingModule({ providers: [{ provide: DOCUMENT, useValue: { defaultView: view, querySelectorAll: () => [], head: { childNodes: [] } } }] });
    expect(fail('autre chose')).toBe(0);
    expect(fail('Failed to fetch dynamically imported module')).toBe(1);
    expect(fail('Failed to fetch dynamically imported module')).toBe(1);
    expect(fail('Importing a module script failed.', '/finance/mois')).toBe(2);
  });
});
