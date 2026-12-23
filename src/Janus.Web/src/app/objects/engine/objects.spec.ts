import { CardFace, Objects, createObjects } from './objects.js';

const FACE: CardFace = { uid: '04AABBCCDDEEFF', kind: 'civil', title: 'Civil', detail: 'Carte EEFF' };
const frame = () => new Promise(resolve => requestAnimationFrame(resolve));

/** Le vrai moteur des objets, dessiné par le processeur. */
describe('Moteur des objets', () => {
  let objects: Objects;
  let host: HTMLElement;

  beforeAll(() => {
    objects = createObjects() as Objects;
    host = document.createElement('div');
    host.style.cssText = 'position:fixed;left:0;top:0;width:200px;height:200px';
    document.body.append(host);
  });
  afterAll(() => host.remove());

  it('devrait approcher la carte de la borne, puis donner sa réponse', async () => {
    expect(objects.supported).toBeTrue();
    const terminal = objects.mount(host, 'terminal');
    expect(host.firstChild).toBe(objects.canvas);
    terminal.setLine({ code: '4', color: '#0f7b3c' });
    terminal.showCard(FACE);
    await terminal.present(FACE, { accepted: true, text: 'Réseau 30 jours' });
    await terminal.present({ ...FACE, kind: 'sco' }, { accepted: false, text: 'Carte bloquée' });
    expect(objects.mount(host, 'terminal')).toBe(terminal);
  }, 60_000);

  it('devrait poser la carte sur le lecteur, la retirer, et suivre le geste', async () => {
    const reader = objects.mount(host, 'reader');
    reader.showCard({ ...FACE, kind: 'uni' });
    await frame();
    reader.showCard({ ...FACE, uid: '04112233445566', kind: 'grat' }, true);
    objects.canvas.setPointerCapture = () => undefined;
    for (const [type, x] of [
      ['pointermove', 20],
      ['pointerdown', 40],
      ['pointermove', 90],
      ['pointerup', 90],
    ] as const) {
      objects.canvas.dispatchEvent(new PointerEvent(type, { clientX: x, clientY: x, pointerId: 1, pointerType: 'mouse' }));
      await frame();
    }
    reader.showCard(null);
    await frame();
    expect(objects.canvas.width).toBeGreaterThan(100);
  }, 60_000);

  it('ne devrait lâcher son cadre que si on le lui demande', () => {
    objects.mount(host, 'reader');
    objects.release(document.createElement('div'));
    expect(objects.canvas.isConnected).toBeTrue();
    objects.release(host);
    expect(objects.canvas.isConnected).toBeFalse();
  });
});
