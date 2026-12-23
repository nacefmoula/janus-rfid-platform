import { Screen } from '../../../testing/screen';
import { PlatformOverview } from '../../core/services/platform-api.service';

const COMPANY = {
  code: 'DEMO-TRANSIT', name: 'Transport du Grand Tunis', status: 'Active' as const, createdAt: '2026-01-05T08:00:00Z', cards: 1600, terminals: 39, counters: 7, accounts: 5, passagesToday: 956, salesToday: 0, lastChange: null
};
const OVERVIEW: PlatformOverview = {
  checkedAt: '2026-12-22T09:00:00Z', serviceDay: '2026-12-22',
  organizations: [COMPANY, { ...COMPANY, code: 'SAHEL', name: 'Transport du Sahel', status: 'Suspended', passagesToday: 0, lastChange: { at: '2026-12-20T09:00:00Z', by: 'plateforme', reason: 'Contrat fini' } }],
  keys: [{ version: 1, cards: 1600, passages: 12, firstUsedAt: '2026-01-06T06:00:00Z', lastUsedAt: null }, { version: 2, cards: 0, passages: 0, firstUsedAt: null, lastUsedAt: null }],
  software: [{ equipmentType: 'TERMINAL', version: null, equipment: 2, lastSeenAt: null }, { equipmentType: 'COUNTER', version: '1.4', equipment: 7, lastSeenAt: '2026-12-22T08:00:00Z' }]
};

describe('Plateforme', () => {
  const open = () => Screen.open('PLATFORM', '/plateforme', { 'GET /api/platform/overview': OVERVIEW });

  it('devrait dire si le service répond, qui s\'en sert, et avec quoi', async () => {
    const s = await open();
    expect(s.one('h1').textContent).toBe('Le service répond.');
    expect(s.texts('.lamps li').map(text => text.replace(/\s/g, ' '))).toEqual(['Serveur et base de donnéesEn marche', 'Passages reçus aujourd\'hui956', 'Ventes reçues aujourd\'hui0']);
    expect(s.all('.lamps .on').length).toBe(2);
    expect(s.one('.suspended').textContent).toContain('Contrat fini');
    expect(s.text).toContain('Version pas encore annoncée');
    expect(s.server.sent.filter(({ key }) => key.includes('organizations')).length).withContext('aucune donnée de société lue').toBe(0);
  });

  it('devrait créer une société avec un code en majuscules', async () => {
    const s = await open();
    s.server.use({ 'POST /api/organizations': null });
    await s.press('#newOrganization');
    await s.answer({ name: 'Transport de Sfax', code: 'sfax' });
    expect(s.server.bodies('POST /api/organizations')).toEqual([{ code: 'SFAX', name: 'Transport de Sfax' }]);
    expect(s.toasts).toEqual(['Société créée : Transport de Sfax']);
  });

  it('devrait suspendre et remettre en service avec un motif', async () => {
    const s = await open();
    s.server.use({ 'POST status': null, 'POST /api/organizations/SAHEL/status': null });
    await s.press('.organizations button', 0);
    await s.answer({ reason: 'Impayé' });
    await s.press('.organizations button', 1);
    await s.answer({ reason: 'Contrat signé' });
    expect(s.server.sent.filter(({ key }) => key.endsWith('status')).map(({ body }) => body)).toEqual([{ status: 'Suspended', reason: 'Impayé' }, { status: 'Active', reason: 'Contrat signé' }]);
  });

  it('devrait dire que le service ne répond pas, puis revérifier', async () => {
    const s = await open();
    s.server.refuse('GET /api/platform/overview', 503, 'service_busy');
    await s.press('#refresh');
    expect(s.has('[role=alert]')).toBeTrue();
    s.server.use({ 'GET /api/platform/overview': { ...OVERVIEW, organizations: [], keys: [], software: [] } });
    await s.pressText('Réessayer');
    expect(s.text).toContain('Aucune carte écrite pour le moment.');
    expect(s.text).toContain('Aucun équipement en service.');
  });
});
