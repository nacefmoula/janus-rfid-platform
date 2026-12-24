import { CARD, CARDS, CLIENTS } from '../../../testing/answers/back-office';
import { NETWORK, TODAY } from '../../../testing/answers/network';
import { Screen } from '../../../testing/screen';
import { journalAction, reasonText } from '../../core/utils/journal-texts';

describe('Journal', () => {
  const entry = (id: number, action: string, subject: string, reason: string | null = null) => ({ id, at: `${TODAY}T08:00:00Z`, action, subject, actor: 'nour.ayari', reason });
  const open = () => Screen.open('MANAGER', '/exploitation/journal', {
    ...NETWORK, ...CARDS, ...CLIENTS,
    'GET journal/cards': { items: [entry(5, 'CARD_LOSS_DECLARED', CARD, 'STOLEN')], nextAfterId: 5 },
    'GET journal/cards?afterId=5': { items: [entry(4, 'ADMIN_CARD_UPDATED', CARD, 'Carte retrouvée')], nextAfterId: null },
    'GET journal/holders': { items: [entry(1, 'RECTIFIED', '7', 'DATA_ENTRY_ERROR')], nextAfterId: null },
    'GET journal/equipment': { items: [], nextAfterId: null },
    'GET journal/accounts': { items: [entry(1, 'COUNTER_ASSIGNED', 'leila.hamdi')], nextAfterId: null },
    'GET journal/inspections': { items: [{ ...entry(9, 'CHECK_REFUSED', '8B7A 4 BARDO', 'CARD_OPPOSED'), receivedAt: `${TODAY}T10:30:00Z` }], nextAfterId: null }
  });

  it('devrait traduire les actions et les motifs, et remonter dans le temps', async () => {
    const s = await open();
    expect(s.texts('tbody td:nth-child(2)')).toEqual(['Déclarée perdue ou volée']);
    expect(s.texts('tbody td:last-child')).toEqual(['Volée']);
    await s.pressText('Voir plus ancien');
    expect(s.texts('tbody td:last-child')).toEqual(['Volée', 'Carte retrouvée']);
  });

  it('devrait mener au dossier ou à la carte en cause', async () => {
    const s = await open();
    await s.pressText('Clients', '.segmented button');
    await s.press('tbody a');
    expect(s.url).toBe('/exploitation/clients?client=7');
    await s.go('/exploitation/journal');
    await s.press('tbody button');
    expect(s.url).toBe('/exploitation/cartes');
  });

  it('devrait distinguer un registre vide d\'un registre illisible', async () => {
    const s = await open();
    await s.pressText('Équipements', '.segmented button');
    expect(s.text).toContain('Ce registre est vide.');
    s.server.refuse('GET journal/referential', 503, 'service_busy');
    await s.pressText('Lignes et tarifs', '.segmented button');
    expect(s.has('.panel [role=alert]')).toBeTrue();
    await s.pressText('Comptes', '.segmented button');
    expect(s.one('tbody').textContent).toContain('leila.hamdi');
  });

  it('devrait montrer chaque contrôle, et quand il a été reçu s\'il vient d\'un téléphone sans réseau', async () => {
    const s = await open();
    await s.pressText('Contrôles', '.segmented button');
    expect(s.texts('tbody td').slice(1)).toEqual(['Contrôle : pas en règle', '8B7A 4 BARDO', 'nour.ayari', 'Carte bloquée']);
    expect(s.one('tbody small').textContent).toContain('reçu le');
  });

  it('devrait garder telle quelle une action inconnue', () => {
    expect([journalAction('AUTRE'), journalAction('toString'), reasonText(null)]).toEqual(['AUTRE', 'toString', '']);
  });
});
