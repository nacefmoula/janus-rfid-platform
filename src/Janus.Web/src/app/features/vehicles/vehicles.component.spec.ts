import { BUSES } from '../../../testing/answers/online';
import { NETWORK } from '../../../testing/answers/network';
import { Screen } from '../../../testing/screen';

describe('Bus à autocollant', () => {
  const open = () => Screen.open('MANAGER', '/exploitation/bus', { ...NETWORK, 'GET vehicles': BUSES });

  it("devrait compter les montées et imprimer l'autocollant choisi", async () => {
    const s = await open();
    expect(s.text).toContain("12 montées aujourd'hui.");
    expect(s.has('.stickers')).toBeFalse();
    await s.press('#vehicleList input', 1);
    expect(s.texts('.stickers article span')).toEqual(['Bus DEMO-102']);
    const print = spyOn(window, 'print');
    await s.press('#printStickers');
    expect(print).toHaveBeenCalledTimes(1);
    await s.press('#vehicleList input', 1);
    expect(s.has('.stickers')).toBeFalse();
  });

  it('devrait ajouter un bus et changer sa ligne', async () => {
    const s = await open();
    s.server.use({ 'POST vehicles': { ...BUSES[1], code: 'B-7' }, 'PUT vehicles/DEMO-101/line': null });
    await s.press('#addVehicle');
    await s.answer({ code: 'b-7' });
    expect(s.server.bodies('POST vehicles')).toEqual([{ code: 'B-7', lineCode: null }]);
    await s.pressText('Changer la ligne');
    await s.answer({ line: 'TGM' });
    expect(s.server.bodies('PUT vehicles/DEMO-101/line')).toEqual([{ lineCode: 'TGM' }]);
  });
});
