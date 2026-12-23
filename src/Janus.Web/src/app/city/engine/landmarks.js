/* Repères du Grand Tunis, modélisés à la main et posés à leur vraie place : ils rendent la ville reconnaissable. */
import * as T from 'three';
import { mergeGeometries } from 'three/examples/jsm/utils/BufferGeometryUtils.js';
export function monuments(M, V3, EXB) {
  const P = [],
    D = Math.PI / 180,
    { mat } = M.tools;
  let ox = 0,
    oy = 0,
    rot = 0,
    z0 = 0;
  const ici = (x, y, deg = 0) => {
    ox = x;
    oy = y;
    rot = deg * D;
    z0 = V3(x, y).y;
  };
  /* x, y : mètres dans le repère du monument (x le long de son axe), z : hauteur */
  const add = (g, x, y, z, c, k = 0) => {
    g = g.index ? g.toNonIndexed() : g;
    g.deleteAttribute('uv');
    const n = g.attributes.position.count,
      q = new T.Color(c),
      a = new Float32Array(n * 3),
      b = new Float32Array(n).fill(k);
    for (let i = 0; i < n; i++) q.toArray(a, i * 3);
    g.setAttribute('color', new T.BufferAttribute(a, 3));
    g.setAttribute('aK', new T.BufferAttribute(b, 1));
    g.translate(x, z, -y)
      .scale(1, EXB, 1)
      .rotateY(rot)
      .scale(0.01, 0.01, 0.01)
      .translate(ox * 0.01, z0, -oy * 0.01);
    P.push(g);
  };
  const box = (x, y, z, l, w, h, c, k) => add(new T.BoxGeometry(l, h, w), x, y, z + h / 2, c, k),
    cyl = (x, y, z, r, h, c, k, r2 = r, s = 18) => add(new T.CylinderGeometry(r2, r, h, s), x, y, z + h / 2, c, k),
    dome = (x, y, z, r, c, k, a = 1) => add(new T.SphereGeometry(r, 20, 10, 0, Math.PI * 2, 0, Math.PI / 2).scale(1, a, 1), x, y, z, c, k),
    toit = (x, y, z, l, w, h, c) => {
      const s = new T.Shape();
      s.moveTo(-w / 2, 0);
      s.lineTo(w / 2, 0);
      s.lineTo(0, h);
      add(new T.ExtrudeGeometry(s, { depth: l, bevelEnabled: false }).translate(0, 0, -l / 2).rotateY(Math.PI / 2), x, y, z, c);
    };
  const B = '#f3eee4',
    O = '#e2cfa9',
    V = '#2f6f5b',
    BL = '#1f5fae',
    PI = '#d9c39a';

  /* Horloge, place du 14 Janvier 2011 */
  ici(-1230, 40, 8);
  cyl(0, 0, 0, 22, 0.8, '#8fb7c9');
  cyl(0, 0, 0.8, 9, 0.8, '#e8e2d6');
  box(0, 0, 1.6, 3.4, 3.4, 27, '#a98a55', 1);
  box(0, 0, 22, 4.2, 4.2, 5, '#c9ab72', 1);
  box(0, 0, 28.6, 4.8, 4.8, 1, '#8c7040');
  add(new T.ConeGeometry(2.8, 9, 4).rotateY(Math.PI / 4), 0, 0, 34, '#a98a55', 1);
  /* Cathédrale Saint-Vincent-de-Paul */
  ici(-1879, 12, 97);
  box(0, 0, 0, 66, 24, 17, O, 1);
  toit(0, 0, 17, 66, 24, 5, '#b9a27a');
  box(-22, 0, 0, 14, 36, 17, O, 1);
  dome(-22, 0, 17, 8, '#cdb88f');
  [-9, 9].forEach(y => {
    box(36, y, 0, 9, 9, 28, PI, 1);
    dome(36, y, 28, 4.6, '#b9a27a', 0, 1.3);
  });
  box(37, 0, 0, 7, 10, 23, PI, 1);
  /* Bab el Bhar, la Porte de France */
  ici(-2173, -91, 83);
  [-6.5, 6.5].forEach(x => box(x, 0, 0, 5, 7, 12, PI, 1));
  box(0, 0, 9.5, 18, 7, 4, PI, 1);
  for (let i = -4; i < 5; i++) box(i * 2, 0, 13.5, 1, 7, 1.2, PI);
  /* Mosquée Zitouna : cour, salle, minaret carré */
  ici(-2557, -301, 35);
  box(0, 30, 0, 78, 12, 7, B);
  box(0, -30, 0, 78, 14, 7, B);
  box(33, 0, 0, 12, 50, 7, B);
  box(-24, 0, 0, 30, 50, 7.5, B);
  cyl(-6, 0, 0, 16, 0.4, '#e9e4da');
  dome(-34, 0, 7.5, 5, '#e8e0cf', 0, 1.2);
  dome(-12, 0, 7.5, 4.5, '#e8e0cf', 0, 1.2);
  box(33, 27, 0, 7.5, 7.5, 36, O, 1);
  box(33, 27, 36, 8.6, 8.6, 1, PI);
  box(33, 27, 37, 4.2, 4.2, 6, O, 1);
  dome(33, 27, 43, 2.2, V, 0, 1.6);
  /* Hôtel Africa */
  ici(-1499, -67, 97);
  box(0, 0, 0, 57, 34, 9, '#e9edf0', 2);
  box(0, 0, 9, 44, 15, 66, '#8db6cf', 2);
  box(0, 0, 75, 44.5, 15.5, 1.5, '#dfe6ea');
  box(8, 0, 76.5, 10, 9, 4, '#dfe6ea');
  /* Cité de la Culture : socle, verrière et tour à la sphère */
  ici(-1247, 1255, 98);
  box(0, 0, 0, 236, 74, 17, '#ece7dc', 2);
  box(-50, 0, 17, 70, 48, 10, '#e3ddd0', 2);
  box(54, 0, 17, 74, 50, 13, '#e3ddd0', 2);
  dome(54, 0, 30, 17, '#9fc3d3', 2, 0.6);
  box(108, 62, 0, 14, 14, 60, '#efeadf', 2);
  [-5, 5].forEach(a => [-5, 5].forEach(b => box(108 + a, 62 + b, 60, 1.5, 1.5, 16, '#efeadf')));
  add(new T.SphereGeometry(8.5, 24, 16), 108, 62, 70, '#c99a3a', 1);
  /* Pont Radès – La Goulette : tablier haubané au-dessus du canal */
  {
    const a = [6226, -595],
      b = [6571, -577],
      L = Math.hypot(b[0] - a[0], b[1] - a[1]);
    ici((a[0] + b[0]) / 2, (a[1] + b[1]) / 2, Math.atan2(b[1] - a[1], b[0] - a[0]) / D);
    const n = 22,
      tot = 1150,
      hz = x => 23 * Math.max(0, Math.cos((Math.min(1, Math.abs(x) / (tot / 2)) * Math.PI) / 2)) ** 1.15;
    for (let i = 0; i < n * 2; i++) {
      const x = ((i + 0.5 - n) * tot) / n / 2,
        l = tot / n / 2 + 1,
        s = (hz(x + 1) - hz(x - 1)) / 2,
        g = new T.BoxGeometry(l, 1.6, 23).rotateZ(Math.atan(s * EXB));
      add(g, x, 0, hz(x) + 1, '#e6e3db', 3);
      if (i % 3 === 1 && Math.abs(x) > 75) box(x, 0, 0, 4, 14, hz(x), '#d6d2c8');
    }
    [-60, 60].forEach(x => {
      box(x, 0, 0, 6, 16, 24, '#dedad0');
      [-7, 7].forEach(y => {
        box(x, y, 24, 3, 2, 22, '#f6f3ec', 1);
        for (let i = 1; i < 7; i++)
          [-1, 1].forEach(s => {
            const dx = s * (8 + i * 8),
              h = 20 - i * 0.6 + 2,
              l = Math.hypot(dx, h * EXB);
            const g = new T.CylinderGeometry(0.35, 0.35, l, 5).rotateZ(Math.atan2(dx, h * EXB));
            g.scale(1, 1 / EXB, 1);
            add(g, x + dx / 2, y, 24 + h / 2 + 1, '#fbfaf6', 1);
          });
      });
    });
  }
  /* Cathédrale Saint-Louis de Carthage */
  ici(10998, 5959, 150);
  box(0, 0, 0, 58, 26, 18, '#efe6d2', 1);
  toit(0, 0, 18, 58, 14, 4, '#c9bda2');
  box(-14, 0, 0, 12, 34, 18, '#efe6d2', 1);
  dome(-14, 0, 18, 8.5, '#5a7fa6', 0, 1.25);
  [-10, 10].forEach(y => {
    box(28, y, 0, 8, 8, 27, '#efe6d2', 1);
    [-3, 3].forEach(a => [-3, 3].forEach(b => cyl(28 + a, y + b, 27, 0.7, 4, '#efe6d2', 0, 0.2, 6)));
  });
  /* Mosquée Malik ibn Anas, Carthage */
  ici(11510, 6590, 157);
  box(0, 0, 0, 122, 72, 9, '#f5f1e6', 1);
  box(34, 0, 9, 40, 40, 6, '#f5f1e6', 1);
  dome(34, 0, 15, 14, '#efe9da', 1, 1.1);
  box(-26, 0, 9, 54, 54, 0.3, '#ddd6c6');
  box(-55, 28, 0, 9, 9, 55, '#f1e7cf', 1);
  box(-55, 28, 55, 5, 5, 8, '#f1e7cf', 1);
  add(new T.ConeGeometry(3.6, 7, 4).rotateY(Math.PI / 4), -55, 28, 66.5, V);
  /* Phare de Sidi Bou Saïd, sur la falaise */
  ici(13222, 7941, 94);
  box(0, 0, 0, 25, 15, 6, '#fbfbf9');
  box(8, 0, 6, 6, 6, 13, '#fbfbf9', 1);
  cyl(8, 0, 19, 2.2, 3, '#1b2a3a', 4);
  dome(8, 0, 22, 2.5, BL);
  /* Thermes d'Antonin */
  ici(...M.toMeters(10.3349, 36.8546), 60);
  for (let i = -4; i < 5; i++)
    for (const j of [-1, 0, 1]) {
      box(i * 11, j * 14, 0, 7, 9, 3 + ((i * j + 9) % 4), '#cfb68b');
    }
  [-20, -8, 4].forEach(x => cyl(x, 26, 0, 1.1, 14, '#e8dcc2', 1));
  /* Stades : couronne de gradins et pelouse */
  const stade = (x, y, d, a, b, h, c) => {
    ici(x, y, d);
    const s = new T.Shape(),
      i = new T.Path();
    s.absellipse(0, 0, a, b, 0, Math.PI * 2);
    i.absellipse(0, 0, a * 0.66, b * 0.6, 0, Math.PI * 2);
    s.holes.push(i);
    const g = new T.ExtrudeGeometry(s, { depth: h, bevelEnabled: false, curveSegments: 40 }).rotateX(-Math.PI / 2),
      p = g.attributes.position;
    for (let k = 0; k < p.count; k++) {
      const r = Math.hypot(p.getX(k) / a, p.getZ(k) / b);
      if (p.getY(k) > 1 && r < 0.8) p.setY(k, h * 0.18);
    }
    g.computeVertexNormals();
    add(g, 0, 0, 0, c, 1);
    const t = new T.CircleGeometry(1, 48).rotateX(-Math.PI / 2).scale(a * 0.66, 1, b * 0.6);
    add(t, 0, 0, 0.9, '#b4583a');
    box(0, 0, 0.5, a * 0.98, b * 0.72, 0.7, '#4f8f3d');
  };
  stade(6490, -5800, 105, 138, 102, 25, '#f1f0ec');
  stade(-1322, 4424, 33, 118, 104, 14, '#e6e0d2');
  /* Aéroport : tour de contrôle et avions au parking */
  ici(1981, 5261, 24);
  cyl(0, 0, 0, 3.2, 30, '#f2efe8');
  cyl(0, 0, 30, 4.5, 2, '#f2efe8', 0, 6.5);
  cyl(0, 0, 32, 6.5, 4, '#1b2a3a', 4, 7.2);
  cyl(0, 0, 36, 7.2, 1, '#f2efe8');
  const avion = (x, y, d, c) => {
    ici(x, y, d);
    add(new T.CapsuleGeometry(2, 30, 4, 10).rotateZ(Math.PI / 2), 0, 0, 3.6, '#fafafa');
    [-1, 1].forEach(s => {
      const g = new T.BoxGeometry(5, 0.5, 17).translate(0, 0, s * 8.5),
        p = g.attributes.position;
      for (let i = 0; i < p.count; i++) p.setX(i, p.getX(i) * (1 - Math.abs(p.getZ(i)) / 26) - Math.abs(p.getZ(i)) * 0.55);
      add(g, 1, 0, 3, '#dfe3e8');
    });
    box(-15, 0, 5, 4, 0.5, 7, c);
    box(-15.5, 0, 5, 3, 11, 0.4, '#dfe3e8');
  };
  const AP = [
    [2170, 5395, 78],
    [2205, 5450, 78],
    [2240, 5505, 78],
    [2275, 5560, 78],
  ];
  AP.forEach(([x, y, d], i) => avion(x, y, d, i % 2 ? '#c8102e' : '#1f5fae'));
  /* Port : deux ferries à quai à La Goulette */
  const ferry = (x, y, d, l) => {
    ici(x, y, d);
    z0 = 0;
    box(0, 0, 0, l, 24, 9, '#1c3f6e');
    box(l * 0.52, 0, 2, l * 0.08, 14, 7, '#1c3f6e');
    box(-l * 0.02, 0, 9, l * 0.92, 23, 7, '#fbfbfb', 2);
    box(-l * 0.04, 0, 16, l * 0.72, 20, 5, '#fbfbfb', 2);
    box(l * 0.18, 0, 21, l * 0.16, 18, 4, '#fbfbfb', 2);
    box(-l * 0.22, 0, 21, 12, 8, 8, '#c8102e');
  };
  ferry(8790, 1440, 24, 165);
  ferry(8330, 1235, 24, 140);

  const g = mergeGeometries(P),
    o = {
      cle: 'monument',
      vh: 'attribute float aK;varying float vK;varying vec3 vP;',
      v: 'vK=aK;vP=position*100.;',
      fh: 'varying float vK;varying vec3 vP;',
      c: 'vec2 ce=vec2((abs(normalize(cross(dFdx(vW),dFdy(vW))).x)>.7?vP.z:vP.x)/3.4,vP.y/4.4);vec2 fw=fwidth(ce);float nt=smoothstep(.7,.2,max(fw.x,fw.y));vec2 fc=fract(ce);float fe=step(.2,fc.x)*step(fc.x,.8)*step(.25,fc.y)*step(fc.y,.8)*step(1.5,vK)*step(vK,2.5)*step(abs(normalize(cross(dFdx(vW),dFdy(vW))).y),.5);diffuseColor.rgb=mix(diffuseColor.rgb,vec3(.16,.26,.34),fe*nt*.7);',
      e: 'float ec=step(.5,vK)*step(vK,1.5);totalEmissiveRadiance+=uN*(ec*vec3(1.,.72,.40)*.62*vColor.rgb+fe*(nt*step(.45,hash(floor(ce)))+(1.-nt)*.4)*vec3(1.,.80,.52)*1.2+step(3.5,vK)*vec3(1.,.9,.7)*2.+step(2.5,vK)*step(vK,3.5)*vec3(1.,.7,.4)*.25);',
    };
  const m = new T.Mesh(g, mat(o, { vertexColors: true }));
  m.castShadow = m.receiveShadow = true;
  m.frustumCulled = false;
  m.renderOrder = 2;
  return m;
}
