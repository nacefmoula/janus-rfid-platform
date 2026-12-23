import { FINANCE } from '../../../testing/answers/finance';
import { Screen } from '../../../testing/screen';
import { signedJournal } from '../../../testing/signed-sales';
import { JournalVerification } from '../../core/models/accounting.model';

describe('Preuve des ventes', () => {
  const open = async (change: Partial<JournalVerification> = {}) => {
    const s = await Screen.open('ACCOUNTANT', '/finance/chaine', {
      ...FINANCE, 'GET accounting/journals/GUICHET-BARCELONE': { ...(await signedJournal('GUICHET-BARCELONE', 9)), ...change }, 'GET accounting/journals/GUICHET-REPUBLIQUE': await signedJournal('GUICHET-REPUBLIQUE', 0)
    });
    await s.settle(10);
    return s;
  };
  const verdict = (s: Screen) => s.one('.verdict').textContent!;
  const press = async (s: Screen, selector: string) => {
    await s.press(selector);
    await s.settle(10);
  };

  it('devrait refaire les empreintes et les signatures dans le navigateur', async () => {
    const s = await open();
    expect(verdict(s)).toContain('La chaîne est intacte.');
    expect(s.texts('.chain small')).toEqual([3, 4, 5, 6, 7, 8, 9].map(number => `Vente ${number}`));
    expect(s.all('.chain .cut, .chain .fake').length).toBe(0);
  });

  it('devrait voir une vente falsifiée, même quand le fraudeur refait les empreintes', async () => {
    const s = await open();
    await s.press('.chain button', 1);
    await s.write('#forgedAmount', '1,500');
    await press(s, '#forge');
    expect(verdict(s)).toContain('La vente 4 a été modifiée.');
    expect([s.all('.chain .cut').length, s.all('.chain .fake').length]).toEqual([1, 1]);
    await press(s, '#rehash');
    expect(verdict(s)).toContain('les signatures sont fausses');
    expect([s.all('.chain .cut').length, s.all('.chain .fake').length]).toEqual([0, 6]);
    await press(s, '#restoreSale');
    expect(verdict(s)).toContain('La chaîne est intacte.');
    expect(s.server.sent.filter(({ key }) => !key.startsWith('GET')).length).toBe(0);
  });

  it('devrait refuser une somme illisible', async () => {
    const s = await open();
    for (const text of ['abc', '-5', '']) {
      await s.write('#forgedAmount', text);
      await press(s, '#forge');
      expect(s.one('.two [role=alert]').textContent).withContext(text).toContain('Écrivez une somme');
    }
    expect(verdict(s)).toContain('intacte');
  });

  it('devrait montrer ce que le serveur a vérifié quand le guichet n\'a pas de clé', async () => {
    const s = await open({ publicKey: null, valid: false, firstInvalidNumber: 5 });
    expect(verdict(s)).toContain('La vente 5 ne correspond pas à sa signature.');
    expect(s.has('#forge')).toBeFalse();
  });

  it('devrait signaler des numéros manquants et un guichet sans vente', async () => {
    const s = await open({ missingNumbers: 2 });
    expect(verdict(s)).toContain('2 numéros de vente manquent.');
    await s.write('select[aria-label="Guichet"]', 'GUICHET-REPUBLIQUE');
    expect(s.text).toContain('Ce guichet n\'a pas encore vendu.');
  });

  it('devrait dire qu\'un journal n\'a pas pu être lu', async () => {
    const s = await open();
    s.server.refuse('GET accounting/journals/GUICHET-REPUBLIQUE', 503, 'service_busy');
    await s.write('select[aria-label="Guichet"]', 'GUICHET-REPUBLIQUE');
    expect(s.has('.page > .notice')).toBeTrue();
  });
});
