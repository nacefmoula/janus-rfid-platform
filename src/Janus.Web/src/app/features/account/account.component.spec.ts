import { FINANCE } from '../../../testing/answers/finance';
import { Screen } from '../../../testing/screen';
import { THIS_BROWSER, sessionOf } from '../../../testing/session';

describe('Mon compte', () => {
  const PHRASE = 'quatre mots faciles à retenir';
  const open = (path: string, change: object = {}) => Screen.open('ACCOUNTANT', path, FINANCE, change);
  const alert = (s: Screen) => s.one('form [role=alert]').textContent!;
  const choose = async (s: Screen, current: string, next: string, again = next) => {
    for (const [name, value] of Object.entries({ current, next, again })) await s.write(`[formControlName=${name}]`, value);
    await s.press('form button');
  };

  it('devrait dire qui est connecté et proposer les deux réglages', async () => {
    const s = await open('/compte');
    expect(s.texts('dd')).toEqual(['Nour Ayari', 'nour.ayari', 'Comptable', 'Transport du Grand Tunis']);
    expect(s.text).toContain('Activer la double vérification');
    await s.pressText('Retour');
    expect(s.url).toBe('/finance/mois');
  });

  it('devrait vérifier le nouveau mot de passe avant de l\'envoyer', async () => {
    const s = await open('/compte/mot-de-passe');
    for (const [current, next, again, text] of [
      ['', PHRASE, PHRASE, 'mot de passe actuel'], ['ancien', 'trop court', 'trop court', 'au moins 15'], ['ancien', PHRASE, `${PHRASE}.`, 'différentes']
    ]) {
      await choose(s, current, next, again);
      expect(alert(s)).toContain(text);
    }
    expect(s.server.asked('POST')).toEqual([]);
  });

  it('devrait changer le mot de passe, ou expliquer le refus du serveur', async () => {
    const s = await open('/compte/mot-de-passe');
    for (const [code, text] of [['password_too_common', 'trop courant'], ['inconnu', 'n’a pas pu être enregistré']]) {
      s.server.refuse('POST /api/session/password', 400, code);
      await choose(s, 'ancien', PHRASE);
      expect(alert(s)).toContain(text);
    }
    s.server.use({ 'POST /api/session/password': sessionOf('ACCOUNTANT') });
    await choose(s, 'ancien', PHRASE);
    expect(s.server.bodies('POST /api/session/password').at(-1)).toEqual({ currentPassword: 'ancien', newPassword: PHRASE });
    expect(s.url).toBe('/compte');
  });

  it('devrait retenir une personne au mot de passe provisoire, puis à la double vérification', async () => {
    const s = await open('/finance/mois', { pendingStep: 'password_change_required' });
    expect(s.url).toBe('/compte/mot-de-passe');
    expect(s.text).toContain('Votre mot de passe est provisoire.');
    s.server.use({ 'POST /api/session/password': sessionOf('ACCOUNTANT', { pendingStep: 'second_factor_required' }) });
    await choose(s, 'ancien', PHRASE);
    expect(s.url).toBe('/compte/double-verification');
    await s.go('/finance/caisses');
    expect(s.url).toBe('/compte/double-verification');
  });

  it('devrait activer la double vérification avec le code du téléphone', async () => {
    const s = await open('/compte/double-verification');
    await s.press('form button');
    expect(alert(s)).toContain('Saisissez votre mot de passe.');
    s.server.refuse('POST /api/session/second-factor', 400, 'invalid_current_password');
    await s.write('[formControlName=password]', 'faux');
    await s.press('form button');
    expect(alert(s)).toContain('incorrect');
    s.server.use({ 'POST /api/session/second-factor': { secret: 'ABCDEFGH', uri: 'otpauth://totp/Janus?secret=ABCDEFGH' } });
    await s.write('[formControlName=password]', 'bon');
    await s.press('form button');
    expect(s.one('form code').textContent).toBe('ABCD EFGH');
    expect(s.one('form svg path').getAttribute('d')).toMatch(/^M\d+ \d+h1/);

    await s.write('[formControlName=code]', '12');
    await s.press('form button');
    expect(alert(s)).toContain('6 chiffres');
    s.server.refuse('POST /api/session/second-factor/activation', 400, 'invalid_second_factor_code');
    await s.write('[formControlName=code]', '123 456');
    await s.press('form button');
    expect(alert(s)).toContain('Ce code n’est pas valable');
    s.server.use({ 'POST /api/session/second-factor/activation': sessionOf('ACCOUNTANT', { secondFactorEnabled: true }) });
    await s.press('form button');
    expect(s.server.bodies('POST /api/session/second-factor/activation').at(-1)).toEqual({ code: '123456' });
    expect(s.text).toContain('Double vérification active');
  });

  it('devrait lister les appareils connectés et en déconnecter un', async () => {
    const lost = { ...THIS_BROWSER, id: 7, client: 'VOYAGEUR' as const, deviceName: 'Galaxy de Nour', current: false };
    const s = await Screen.open('ACCOUNTANT', '/compte', { ...FINANCE, 'GET /api/account/devices': [THIS_BROWSER, lost] });
    expect(s.texts('app-devices li')).toEqual(['Navigateur webCet appareil', jasmine.stringMatching(/^Galaxy de NourApplication Janus Voyageur, vu le .*Déconnecter$/)] as unknown as string[]);
    expect(s.one('app-devices button').getAttribute('aria-label')).toBe('Déconnecter Galaxy de Nour');
    s.server.use({ 'POST /api/account/devices/7/end': null, 'GET /api/account/devices': [THIS_BROWSER] });
    await s.press('app-devices button');
    expect(s.server.asked('POST')).toEqual(['POST /api/account/devices/7/end']);
    expect(s.texts('app-devices li').length).toBe(1);
    expect(s.one('app-devices .said').textContent).toBe('Galaxy de Nour est déconnecté.');
  });

  it('devrait dire pourquoi un appareil ne se déconnecte pas, et relire la liste', async () => {
    const s = await Screen.open('ACCOUNTANT', '/compte', { ...FINANCE, 'GET /api/account/devices': [THIS_BROWSER, { ...THIS_BROWSER, id: 7, current: false }] });
    s.server.refuse('POST /api/account/devices/7/end', 404, 'device_not_found').refuse('GET /api/account/devices', 503, 'service_busy');
    await s.press('app-devices button');
    expect(s.one('app-devices .said').textContent).toContain('déjà plus connecté');
    s.server.use({ 'GET /api/account/devices': [THIS_BROWSER] });
    await s.press('app-devices [role=alert] button');
    expect(s.texts('app-devices li').length).toBe(1);
  });
});
