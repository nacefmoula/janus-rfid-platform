/* La borne, le lecteur du guichet et la carte, en trois dimensions.
   Un seul moteur pour toute l'application : chaque écran lui donne un cadre et choisit la scène à montrer. */
import * as T from 'three';
import { GLTFLoader } from 'three/examples/jsm/loaders/GLTFLoader.js';

const FONT = '"Hanken Grotesk", "Plex Arabic", system-ui, sans-serif';
const BODY = { civil: '#15171c', uni: '#f1f2f4', sco: '#bfd0e2', grat: '#d8cbb4' };
const INK = { civil: '#fff', uni: '#15171c', sco: '#15171c', grat: '#15171c' };
const SIGNAL = { idle: '#fff', reading: '#8fc7ff', ok: '#2be383', bad: '#ff5a52' };

const still = matchMedia('(prefers-reduced-motion: reduce)');
const vector = (x, y, z) => new T.Vector3(x, y, z);
const clamp = (value, low, high) => Math.min(high, Math.max(low, value));
const slowDown = t => 1 - (1 - t) ** 3;
const inAndOut = t => (t < 0.5 ? 4 * t * t * t : 1 - (-2 * t + 2) ** 3 / 2);

/** Un seul moteur par page. Sans WebGL, `supported` est faux et l'écran garde ses textes. */
export function createObjects() {
  let gl;
  try {
    gl = new T.WebGLRenderer({ antialias: true, alpha: true, powerPreference: 'high-performance' });
  } catch {
    return { supported: false };
  }
  gl.toneMapping = T.NeutralToneMapping;
  gl.shadowMap.enabled = true;
  gl.shadowMap.type = T.PCFShadowMap;
  gl.setClearAlpha(0);

  const loader = new GLTFLoader();
  const models = {};
  const model = name => (models[name] ??= loader.loadAsync(`/objects/${name}.glb`).then(file => file.scene));
  const metal = () => new T.MeshPhysicalMaterial({ color: '#c6cad0', metalness: 1, roughness: 0.27 });
  const glass = () => new T.MeshPhysicalMaterial({ color: '#050607', roughness: 0.06, clearcoat: 1, clearcoatRoughness: 0.02 });

  /* Studio de prise de vue : des panneaux lumineux, transformés en reflets. */
  const studio = (() => {
    const room = new T.Scene();
    room.background = new T.Color('#8d949e');
    const panels = [
      [14, 14, -9, 11, 9, 7],
      [3, 20, 12, 2, 5, 6],
      [2.2, 20, -13, 0, 1, 7],
      [24, 6, 0, 14, -4, 3],
      [30, 30, 0, -14, 0, 0.7],
    ];
    for (const [width, height, x, y, z, strength] of panels) {
      const panel = new T.Mesh(
        new T.PlaneGeometry(width, height),
        new T.MeshBasicMaterial({ color: new T.Color('#fff').multiplyScalar(strength), side: T.DoubleSide }),
      );
      panel.position.set(x, y, z);
      panel.lookAt(0, 0, 0);
      room.add(panel);
    }
    const generator = new T.PMREMGenerator(gl);
    const reflections = generator.fromScene(room, 0.025).texture;
    generator.dispose();
    return reflections;
  })();

  const lamp = (scene, x, y, z, strength, size = 14) => {
    const light = new T.DirectionalLight('#fff', strength);
    light.position.set(x, y, z);
    light.castShadow = true;
    light.shadow.mapSize.set(2048, 2048);
    light.shadow.radius = 9;
    light.shadow.bias = -0.0006;
    light.shadow.normalBias = 0.04;
    Object.assign(light.shadow.camera, { left: -size, right: size, top: size, bottom: -size, near: 1, far: 90 });
    scene.add(light);
  };

  const orbit = (camera, target, distance, yaw, pitch) => {
    camera.position.set(
      target.x + Math.sin(yaw) * Math.cos(pitch) * distance,
      target.y + Math.sin(pitch) * distance,
      target.z + Math.cos(yaw) * Math.cos(pitch) * distance,
    );
    camera.lookAt(target);
  };

  const drawing = (width, height) => {
    const canvas = document.createElement('canvas');
    canvas.width = width;
    canvas.height = height;
    const texture = new T.CanvasTexture(canvas);
    texture.flipY = false;
    texture.colorSpace = T.SRGBColorSpace;
    texture.anisotropy = 8;
    return [canvas.getContext('2d'), texture];
  };

  /* La carte : le dessin de son tarif, le nom et la fin de son numéro, imprimés sur sa face. */
  function createCard() {
    const group = new T.Group();
    const [pen, texture] = drawing(1200, 757);
    const face = new T.MeshPhysicalMaterial({ map: texture, roughness: 0.36, clearcoat: 0.4, clearcoatRoughness: 0.12 });
    const body = new T.MeshPhysicalMaterial({ color: BODY.civil, roughness: 0.4 });
    const pictures = {};
    let shown;
    const draw = () => {
      if (!shown) return;
      const picture = (pictures[shown.kind] ??= Object.assign(new Image(), { onload: draw, src: `/objects/card-${shown.kind}.webp` }));
      if (!picture.complete || !picture.width) return;
      pen.drawImage(picture, 0, 0, 1200, 757);
      pen.fillStyle = INK[shown.kind];
      pen.font = `600 46px ${FONT}`;
      pen.fillText(shown.title, 64, 662);
      pen.globalAlpha = 0.72;
      pen.font = `500 31px ${FONT}`;
      pen.fillText(shown.detail, 64, 708);
      pen.globalAlpha = 1;
      body.color.set(BODY[shown.kind]);
      texture.needsUpdate = true;
      wake();
    };
    model('card').then(scene => {
      const copy = scene.clone();
      copy.traverse(part => {
        if (!part.isMesh) return;
        part.material = part.name.includes('face') ? face : body;
        part.castShadow = true;
      });
      group.add(copy);
      wake();
    });
    return {
      group,
      draw,
      show(card) {
        shown = card;
        draw();
      },
    };
  }

  /* La borne d'un bus ou d'une rame : son écran, son anneau de lumière, et la carte qui s'approche. */
  function createTerminal() {
    const scene = new T.Scene();
    scene.environment = studio;
    lamp(scene, -13, 17, 26, 1.1);
    const [pen, texture] = drawing(900, 1240);
    const screen = new T.MeshBasicMaterial({ map: texture, toneMapped: false, polygonOffset: true, polygonOffsetFactor: -2, polygonOffsetUnits: -8 });
    const ring = new T.MeshBasicMaterial({ color: '#fff', toneMapped: false });
    const symbol = new T.MeshBasicMaterial({ color: '#fff', toneMapped: false });
    const halo = new T.Mesh(
      new T.RingGeometry(0.96, 1, 96),
      new T.MeshBasicMaterial({ transparent: true, opacity: 0, toneMapped: false, depthWrite: false }),
    );
    halo.position.set(0, -6.6, 1.47);
    scene.add(halo);
    const card = createCard();
    scene.add(card.group);
    const camera = new T.PerspectiveCamera(20, 1, 30, 220);

    let state = 'idle';
    let text = '';
    let line = { code: '', color: '#64708a' };
    let show = null;
    let near = 0;
    let glow = 0;

    const paragraph = (words, y) => {
      const lines = [''];
      for (const word of words.split(' ')) {
        const longer = `${lines.at(-1)} ${word}`.trim();
        if (pen.measureText(longer).width > 740) lines.push(word);
        else lines[lines.length - 1] = longer;
      }
      lines.slice(0, 3).forEach((part, rank) => pen.fillText(part, 450, y + rank * 68));
    };
    const draw = () => {
      const answered = state === 'ok' || state === 'bad';
      pen.fillStyle = { ok: '#0b9a4a', bad: '#d92b2b' }[state] ?? '#000';
      pen.fillRect(0, 0, 900, 1240);
      pen.textAlign = 'left';
      pen.font = `650 50px ${FONT}`;
      if (line.code) {
        const width = pen.measureText(line.code).width;
        pen.fillStyle = answered ? 'rgba(255,255,255,.22)' : line.color;
        pen.beginPath();
        pen.roundRect(64, 60, width + 48, 76, 18);
        pen.fill();
        pen.fillStyle = '#fff';
        pen.fillText(line.code, 88, 116);
      }
      pen.fillStyle = '#fff';
      pen.textAlign = 'right';
      pen.fillText(new Date().toLocaleTimeString('fr-FR', { hour: '2-digit', minute: '2-digit', timeZone: 'Africa/Tunis' }), 836, 116);
      pen.textAlign = 'center';
      if (answered) {
        pen.strokeStyle = '#fff';
        pen.lineWidth = 34;
        pen.lineCap = pen.lineJoin = 'round';
        pen.beginPath();
        const strokes =
          state === 'ok'
            ? [
                [318, 470, 412, 564],
                [412, 564, 598, 372],
              ]
            : [
                [348, 368, 552, 572],
                [552, 368, 348, 572],
              ];
        for (const [x1, y1, x2, y2] of strokes) {
          pen.moveTo(x1, y1);
          pen.lineTo(x2, y2);
        }
        pen.stroke();
        pen.font = `650 124px ${FONT}`;
        pen.fillText(state === 'ok' ? 'Bon voyage' : 'Refusé', 450, 790);
        pen.font = `500 54px ${FONT}`;
        paragraph(text, 890);
      } else if (state === 'reading') {
        pen.font = `600 116px ${FONT}`;
        pen.fillText('Lecture', 450, 650);
      } else {
        pen.font = `600 116px ${FONT}`;
        pen.fillText('Présentez', 450, 590);
        pen.fillText('votre carte', 450, 710);
        pen.fillStyle = '#a5abb8';
        pen.font = `500 70px ${FONT}`;
        pen.fillText('قدّم بطاقتك', 450, 840);
      }
      texture.needsUpdate = true;
      ring.color.set(SIGNAL[state]);
      symbol.color.set(SIGNAL[state]);
      halo.material.color.set(SIGNAL[state]);
      wake();
    };
    const become = next => {
      state = next;
      draw();
    };
    model('terminal').then(file => {
      const copy = file.clone();
      copy.traverse(part => {
        if (!part.isMesh) return;
        part.receiveShadow = true;
        if (part.name.includes('scr')) part.material = screen;
        else if (part.name.includes('ring')) part.material = ring;
        else if (/_n\d/.test(part.name)) part.material = symbol;
        else part.material = part.name.includes('glass') ? glass() : metal();
      });
      scene.add(copy);
      draw();
    });

    const away = { position: vector(8.6, -9.4, 9), turn: new T.Quaternion().setFromEuler(new T.Euler(-0.22, -0.34, 0.2)) };
    const close = { position: vector(0.7, -6.7, 2.5), turn: new T.Quaternion().setFromEuler(new T.Euler(-0.05, 0.02, 0.05)) };
    return {
      scene,
      camera,
      reach: 0.5,
      redraw() {
        draw();
        card.draw();
      },
      setLine(next) {
        line = next;
        if (!show) state = 'idle';
        draw();
      },
      showCard(face) {
        card.show(face);
        if (!show && state !== 'idle') become('idle');
      },
      /** La carte s'approche, puis la borne donne sa réponse. La promesse se tient quand la réponse s'affiche. */
      present(face, answer) {
        card.show(face);
        become('idle');
        return new Promise(resolve => {
          show = { time: 0, answer, resolve, told: false };
          wake();
        });
      },
      tick(dt, now) {
        if (show) {
          show.time += dt;
          const at = show.time;
          if (at < 0.62) near = inAndOut(at / 0.62);
          else near = at < 1.55 ? 1 : 1 - inAndOut(clamp((at - 1.55) / 0.8, 0, 1));
          if (at > 0.55 && state === 'idle') become('reading');
          if (at > 0.86 && !show.told) {
            show.told = true;
            text = show.answer.text;
            become(show.answer.accepted ? 'ok' : 'bad');
            glow = 1;
            show.resolve();
          }
          if (at > 2.4) show = null;
        }
        glow = Math.max(0, glow - dt * 1.25);
        halo.scale.setScalar(2.8 + (1 - glow) * 2.4);
        halo.material.opacity = state === 'ok' ? glow * 0.8 : 0;
        const { position, quaternion } = card.group;
        const room = clamp((camera.aspect - 0.45) / 0.55, 0, 1);
        away.position.x = 4.2 + 4.4 * room;
        position.lerpVectors(away.position, close.position, near);
        position.z += Math.sin(near * Math.PI) * 2.6;
        position.y += still.matches ? 0 : Math.sin(now * 0.9) * 0.16 * (1 - near);
        quaternion.slerpQuaternions(away.turn, close.turn, near);
        if (state === 'bad' && glow > 0.55) position.x += Math.sin(glow * 70) * 0.22 * (glow - 0.55) * 2;
        orbit(
          camera,
          vector(1 + 0.7 * room, -0.4, 0),
          80 * Math.max(1, (0.72 + 0.3 * room) / camera.aspect),
          -0.34 + pointer.x * 0.16 + turn.yaw,
          0.07 - pointer.y * 0.08 + turn.pitch,
        );
        return !!show || glow > 0 || !still.matches;
      },
    };
  }

  /* Le lecteur du guichet, avec la carte du client posée dessus. */
  function createReader() {
    const scene = new T.Scene();
    scene.environment = studio;
    scene.environmentIntensity = 1.05;
    lamp(scene, -14, 30, 10, 1.5, 18);
    const desk = new T.Mesh(new T.PlaneGeometry(300, 300), new T.ShadowMaterial({ opacity: 0.2 }));
    desk.rotation.x = -Math.PI / 2;
    desk.receiveShadow = true;
    scene.add(desk);
    const ring = new T.MeshBasicMaterial({ color: '#fff', toneMapped: false });
    const reader = new T.Group();
    reader.rotation.x = -Math.PI / 2 + 0.12;
    reader.position.y = 2;
    scene.add(reader);
    model('reader').then(file => {
      const copy = file.clone();
      copy.traverse(part => {
        if (!part.isMesh) return;
        part.castShadow = part.receiveShadow = true;
        if (part.name.includes('l3')) part.material = ring;
        else part.material = part.name.includes('l2') ? glass() : metal();
      });
      reader.add(copy);
      wake();
    });
    const card = createCard();
    scene.add(card.group);
    const camera = new T.PerspectiveCamera(22, 1, 20, 200);
    let shown = '';
    let near = 0;
    let color = SIGNAL.idle;
    return {
      scene,
      camera,
      reach: 0.4,
      redraw: card.draw,
      showCard(face, refused = false) {
        if (face && face.uid !== shown) {
          near = Math.min(near, 0.25);
          card.show(face);
        }
        shown = face?.uid ?? '';
        color = refused ? SIGNAL.bad : face ? SIGNAL.ok : SIGNAL.idle;
        wake();
      },
      tick(dt, now) {
        near += ((shown ? 1 : 0) - near) * (still.matches ? 1 : Math.min(1, dt * 5));
        const p = slowDown(near);
        ring.color.set(color);
        card.group.visible = near > 0.01;
        card.group.position.set((1 - p) * 9, 3.9 + (1 - p) * 11 + (still.matches ? 0 : Math.sin(now * 1.2) * 0.07), 1 + (1 - p) * 6);
        card.group.rotation.set(-Math.PI / 2 + 0.12 + (1 - p) * 0.9, 0, (1 - p) * -0.6 + 0.03);
        orbit(
          camera,
          vector(0, 1.8, 0.4),
          66 * Math.max(1, 0.95 / camera.aspect),
          -0.42 + pointer.x * 0.14 + turn.yaw,
          0.72 - pointer.y * 0.08 + turn.pitch,
        );
        return !still.matches || Math.abs((shown ? 1 : 0) - near) > 0.002;
      },
    };
  }

  const makers = { terminal: createTerminal, reader: createReader };
  const scenes = {};
  const pointer = { x: 0, y: 0, toX: 0, toY: 0, drag: null };
  const turn = { yaw: 0, pitch: 0 };
  let host = null;
  let current = null;
  let request = 0;
  let last = 0;
  let visible = true;

  const resize = () => {
    if (!host) return;
    const { width, height } = host.getBoundingClientRect();
    gl.setPixelRatio(Math.min(devicePixelRatio || 1, 2));
    gl.setSize(Math.max(2, width), Math.max(2, height), false);
    current.camera.aspect = Math.max(2, width) / Math.max(2, height);
    current.camera.updateProjectionMatrix();
    wake();
  };
  const sizes = new ResizeObserver(resize);
  const sight = new IntersectionObserver(([entry]) => {
    visible = entry.isIntersecting;
    wake();
  });
  function frame(time) {
    request = 0;
    if (!current) return;
    const dt = Math.min(0.05, (time - last) / 1000 || 0.016);
    last = time;
    const follow = Math.min(1, dt * 4);
    pointer.x += (pointer.toX - pointer.x) * follow;
    pointer.y += (pointer.toY - pointer.y) * follow;
    if (!pointer.drag) {
      turn.yaw *= 1 - Math.min(1, dt * 1.6);
      turn.pitch *= 1 - Math.min(1, dt * 1.6);
    }
    const alive = current.tick(dt, time / 1000);
    gl.render(current.scene, current.camera);
    if ((alive || pointer.drag) && visible && !document.hidden) request = requestAnimationFrame(frame);
  }
  function wake() {
    if (request || !current) return;
    last = performance.now();
    request = requestAnimationFrame(frame);
  }

  const canvas = gl.domElement;
  document.addEventListener('visibilitychange', wake);
  void document.fonts?.ready.then(() => Object.values(scenes).forEach(scene => scene.redraw()));
  canvas.addEventListener('pointerdown', event => {
    pointer.drag = { x: event.clientX, y: event.clientY, ...turn };
    canvas.setPointerCapture(event.pointerId);
    wake();
  });
  canvas.addEventListener('pointermove', event => {
    if (!current) return;
    if (pointer.drag) {
      turn.yaw = clamp(pointer.drag.yaw - (event.clientX - pointer.drag.x) * 0.005, -current.reach, current.reach);
      turn.pitch = clamp(pointer.drag.pitch + (event.clientY - pointer.drag.y) * 0.004, -0.45, 0.45);
    } else if (event.pointerType === 'mouse' && !still.matches) {
      const box = canvas.getBoundingClientRect();
      pointer.toX = ((event.clientX - box.left) / box.width) * 2 - 1;
      pointer.toY = ((event.clientY - box.top) / box.height) * 2 - 1;
    }
    wake();
  });
  for (const end of ['pointerup', 'pointercancel']) {
    canvas.addEventListener(end, () => {
      pointer.drag = null;
      wake();
    });
  }

  return {
    supported: true,
    canvas,
    mount(element, kind) {
      host = element;
      current = scenes[kind] ??= makers[kind]();
      host.prepend(canvas);
      sizes.disconnect();
      sight.disconnect();
      sizes.observe(host);
      sight.observe(host);
      visible = true;
      resize();
      return current;
    },
    release(element) {
      if (host !== element) return;
      sizes.disconnect();
      sight.disconnect();
      canvas.remove();
      host = current = null;
    },
  };
}
