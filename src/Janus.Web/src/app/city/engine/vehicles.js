/* Rames de métro, TGM et bus : posés sur leur vrai tracé, articulés dans les courbes, grossis quand on s'éloigne. */
import * as T from 'three';
import { mergeGeometries } from 'three/examples/jsm/utils/BufferGeometryUtils.js';
const BLANC = '#f6f7f8',
  VITRE = '#121a24',
  GRIS = '#3b414b',
  clamp = (v, a, b) => Math.min(b, Math.max(a, v));
/* aK : 0 livrée, 1 couleur de la ligne, 2 vitre, 3 phare */
const teinte = (g, c, k = 0) => {
  g = g.index ? g.toNonIndexed() : g;
  const n = g.attributes.position.count,
    q = new T.Color(c),
    a = new Float32Array(n * 3),
    b = new Float32Array(n).fill(k);
  for (let i = 0; i < n; i++) q.toArray(a, i * 3);
  g.setAttribute('color', new T.BufferAttribute(a, 3));
  g.setAttribute('aK', new T.BufferAttribute(b, 1));
  g.deleteAttribute('uv');
  return g;
};
const boite = (l, h, w, x, y, z, c, k) => teinte(new T.BoxGeometry(l, h, w).translate(x, y, z), c, k);
/* Caisse à angles doux, extrudée dans le sens de la marche */
const caisse = (l, w, h, y, nez = 0) => {
  const a = w / 2,
    r = 0.35,
    q = new T.Shape();
  q.moveTo(-a, 0);
  q.lineTo(a, 0);
  q.lineTo(a, h - r * 1.6);
  q.quadraticCurveTo(a, h, a - r * 1.5, h);
  q.lineTo(-a + r * 1.5, h);
  q.quadraticCurveTo(-a, h, -a, h - r * 1.6);
  const g = new T.ExtrudeGeometry(q, { depth: l, bevelEnabled: false, curveSegments: 3, steps: 1 }).translate(0, y, -l / 2).rotateY(Math.PI / 2),
    p = g.attributes.position;
  if (nez) for (let i = 0; i < p.count; i++) if (p.getX(i) * nez > l / 2 - 0.01) p.setX(i, p.getX(i) - nez * Math.max(0, p.getY(i) - y - 0.9) * 0.42);
  g.computeVertexNormals();
  return teinte(g, BLANC);
};
const GEO = {
  /* un élément de rame : sens = +1 cabine avant, -1 cabine arrière, 0 intermédiaire */
  rame(sens, l, w, h) {
    const P = [
      caisse(l, w, h, 0.35, sens),
      boite(l * (sens ? 0.74 : 0.96), 1.0, w + 0.05, sens * -l * 0.08, 2.25, 0, VITRE, 2),
      boite(l * (sens ? 0.92 : 1), 0.42, w + 0.06, sens * -l * 0.03, 1.0, 0, '#fff', 1),
      boite(l * 0.6, 0.35, w * 0.7, 0, h + 0.5, 0, GRIS),
      boite(l * 0.8, 0.35, w * 0.8, 0, 0.3, 0, '#1c2026'),
    ];
    if (!sens) P.push(boite(0.12, 1.5, 0.12, -0.6, h + 1.1, 0, GRIS), boite(0.9, 0.1, 1.7, -0.6, h + 1.85, 0, GRIS));
    if (sens) {
      const f = new T.PlaneGeometry(w * 0.84, 1.55).rotateY((Math.PI / 2) * sens);
      f.rotateZ(sens * 0.4);
      f.translate(sens * (l / 2 - 0.38), 2.35, 0);
      P.push(teinte(f, VITRE, 2));
      [-1, 1].forEach(z => P.push(boite(0.1, 0.28, 0.42, sens * (l / 2 + 0.02), 0.95, z * w * 0.34, '#fff4dc', sens > 0 ? 3 : 4)));
    }
    return mergeGeometries(P);
  },
  bus() {
    const l = 12,
      w = 2.55,
      h = 2.9,
      P = [
        caisse(l, w, h, 0.45),
        boite(l * 0.9, 1.05, w + 0.05, -0.2, 2.2, 0, VITRE, 2),
        boite(l + 0.04, 1.35, w * 0.86, 0, 2.2, 0, VITRE, 2),
        boite(l + 0.05, 0.5, w + 0.06, 0, 1.05, 0, '#fff', 1),
        boite(3.2, 0.45, 1.7, -2.4, h + 0.6, 0, '#d8dce2'),
      ];
    [-3.7, 3.2].forEach(x =>
      [-1, 1].forEach(z => P.push(teinte(new T.CylinderGeometry(0.5, 0.5, 0.3, 12).rotateX(Math.PI / 2).translate(x, 0.5, z * w * 0.47), '#16191e'))),
    );
    [-1, 1].forEach(z =>
      P.push(boite(0.1, 0.28, 0.45, l / 2 + 0.04, 0.95, z * 0.85, '#fff4dc', 3), boite(0.1, 0.28, 0.4, -l / 2 - 0.04, 0.95, z * 0.9, '#ff3b30', 4)),
    );
    return mergeGeometries(P);
  },
};
/* Composition : [géométrie, distance au centre de la rame] en mètres */
const TYPE = {
  metro: {
    l: 32,
    p: [
      ['ma', 11.2],
      ['mm', 0],
      ['mr', -11.2],
    ],
  },
  tgm: {
    l: 46,
    p: [
      ['ta', 15.6],
      ['tm', 0],
      ['tr', -15.6],
    ],
  },
  bus: { l: 12, p: [['bus', 0]] },
};
export function vehicules(M, L, V3) {
  const { mat } = M.tools,
    g = new T.Group(),
    MAX = 80,
    D = {},
    m4 = new T.Matrix4(),
    q = new T.Quaternion(),
    Y = new T.Vector3(0, 1, 0),
    S3 = new T.Vector3(),
    P3 = new T.Vector3(),
    col = new T.Color(),
    liste = [];
  const matiere = mat(
    {
      cle: 'vehicule',
      vh: 'attribute float aK;varying float vK;varying vec3 vI;',
      v: 'vK=aK;vI=instanceColor;',
      fh: 'varying float vK;varying vec3 vI;',
      c: 'float lig=step(.5,vK)*step(vK,1.5),vi=step(1.5,vK)*step(vK,2.5),ph=step(2.5,vK)*step(vK,3.5),fe=step(3.5,vK);diffuseColor.rgb=mix(vColor.rgb,vI,lig);',
      e: 'totalEmissiveRadiance+=uN*(vi*vec3(1.,.82,.55)*1.1+lig*vI*.8+ph*vec3(1.,.93,.78)*3.+fe*vec3(1.,.1,.06)*1.6)+ph*.35;',
    },
    { vertexColors: true },
  );
  /* la couleur d'instance sert seulement au filet : on neutralise la multiplication automatique */
  const base = matiere.onBeforeCompile;
  matiere.onBeforeCompile = (p, r) => {
    base(p, r);
    p.vertexShader = p.vertexShader.replace('#include <color_vertex>', 'vColor=vec4(color,1.);');
    p.vertexShader = p.vertexShader.replace(
      'vW=(modelMatrix*vec4(transformed,1.)).xyz;',
      'vW=(modelMatrix*instanceMatrix*vec4(transformed,1.)).xyz;',
    );
  };
  const geo = {
    ma: GEO.rame(1, 11, 2.5, 3.1),
    mm: GEO.rame(0, 10.6, 2.5, 3.1),
    mr: GEO.rame(-1, 11, 2.5, 3.1),
    ta: GEO.rame(1, 15.4, 2.8, 3.5),
    tm: GEO.rame(0, 15, 2.8, 3.5),
    tr: GEO.rame(-1, 15.4, 2.8, 3.5),
    bus: GEO.bus(),
  };
  for (const k in geo) {
    const m = (D[k] = new T.InstancedMesh(geo[k], matiere, MAX));
    m.instanceColor = new T.InstancedBufferAttribute(new Float32Array(MAX * 3), 3);
    m.frustumCulled = false;
    m.castShadow = true;
    m.renderOrder = 45;
    m.count = 0;
    g.add(m);
  }
  /* Halo des phares, la nuit */
  const hc = document.createElement('canvas');
  hc.width = hc.height = 64;
  {
    const x = hc.getContext('2d'),
      r = x.createRadialGradient(32, 32, 0, 32, 32, 32);
    r.addColorStop(0, 'rgba(255,255,255,1)');
    r.addColorStop(0.25, 'rgba(255,255,255,.4)');
    r.addColorStop(1, 'rgba(255,255,255,0)');
    x.fillStyle = r;
    x.fillRect(0, 0, 64, 64);
  }
  const hp = new Float32Array(MAX * 3 * 3),
    hg = new T.BufferGeometry();
  hg.setAttribute('position', new T.BufferAttribute(hp, 3));
  const halo = new T.Points(
    hg,
    new T.PointsMaterial({
      map: new T.CanvasTexture(hc),
      color: '#ffe2b0',
      size: 26,
      sizeAttenuation: false,
      transparent: true,
      opacity: 0,
      depthWrite: false,
      blending: T.AdditiveBlending,
    }),
  );
  halo.frustumCulled = false;
  halo.renderOrder = 46;
  g.add(halo);
  /* La flotte vient du serveur : [{ id, line, at, back }], `at` en mètres depuis le départ. Un véhicule glisse jusqu'à sa nouvelle place. */
  const byId = new Map();
  const set = fleet => {
    const seen = new Set();
    for (const f of fleet) {
      const l = L[f.line];
      if (!l) continue;
      seen.add(f.id);
      let v = byId.get(f.id);
      if (!v || v.line !== f.line) {
        if (v) liste.splice(liste.indexOf(v), 1);
        v = { id: f.id, line: f.line, t: l.mode, m: clamp(f.at, 0, l.len), x: 0, y: 0, az: 0, on: false };
        byId.set(f.id, v);
        liste.push(v);
      }
      v.goal = clamp(f.at, 0, l.len);
      v.back = !!f.back;
    }
    for (const [id, v] of byId)
      if (!seen.has(id)) {
        byId.delete(id);
        liste.splice(liste.indexOf(v), 1);
      }
  };
  const calme = matchMedia('(prefers-reduced-motion: reduce)');
  const avance = (v, dt) => {
    v.m = calme.matches || Math.abs(v.goal - v.m) < 1 ? v.goal : v.m + (v.goal - v.m) * Math.min(1, dt * 1.4);
  };
  const o = {};
  const R = {
    g,
    liste,
    set,
    tick(dt, e) {
      const S = 1.7,
        cnt = {};
      for (const k in D) cnt[k] = 0;
      let nh = 0;
      const mpp = e.mpp;
      for (const v of liste) {
        const l = L[v.line],
          me = e.follow === v.id,
          y = TYPE[v.t];
        avance(v, dt);
        v.on = me || (l.k.value > 0.4 && !e.curtain && e.network !== false && e.vehicles !== false);
        if (!v.on) continue;
        const px = v.t === 'bus' ? 19 : v.t === 'tgm' ? 40 : 34,
          ech = Math.max(S, (px * mpp) / y.l) * (me ? 1.05 : 1),
          sens = v.back ? -1 : 1;
        l.at(v.m, o);
        v.x = o.x;
        v.y = o.y;
        const la = Math.max(l.bus ? 9 : 12, l.w * mpp);
        for (const [k, d] of y.p) {
          const m = D[k],
            j = cnt[k]++;
          if (j >= MAX) continue;
          const a = clamp(v.m + sens * d * ech, 0, l.len);
          l.at(a, o);
          const lat = o.o * la * 1.12,
            x = o.x + o.nx * lat,
            yy = o.y + o.ny * lat,
            dx = o.ny * sens,
            dy = -o.nx * sens;
          /* direction = normale tournée */ const cap = Math.atan2(dy, dx);
          if (!d) {
            v.az = Math.atan2(-dx, dy);
            v.cx = x;
            v.cy = yy;
          }
          P3.copy(V3(x, yy, 3.4 + mpp * 0.3));
          q.setFromAxisAngle(Y, cap);
          S3.setScalar(ech * 0.01);
          m4.compose(P3, q, S3);
          m.setMatrixAt(j, m4);
          m.setColorAt(j, col.copy(l.c.value));
          if (d === y.p[0][1]) {
            const f = (y.l / 2) * ech;
            hp[nh * 3] = P3.x + dx * (f - d * ech) * 0.01;
            hp[nh * 3 + 1] = P3.y + ech * 0.012;
            hp[nh * 3 + 2] = P3.z - dy * (f - d * ech) * 0.01;
            nh++;
          }
        }
      }
      for (const k in D) {
        D[k].count = Math.min(MAX, cnt[k]);
        D[k].instanceMatrix.needsUpdate = true;
        D[k].instanceColor.needsUpdate = true;
        D[k].castShadow = mpp < 8;
      }
      hg.setDrawRange(0, nh);
      hg.attributes.position.needsUpdate = true;
      halo.material.opacity = e.night * 0.85;
      halo.visible = e.night > 0.05;
    },
    locate(id) {
      const v = byId.get(id);
      return v && { line: v.line, x: v.cx ?? v.x, y: v.cy ?? v.y, az: v.az };
    },
    hit(px, py, proj) {
      let b = null,
        bd = 24;
      for (const v of liste) {
        if (!v.on) continue;
        const [x, y, ok] = proj(v.cx ?? v.x, v.cy ?? v.y, 4),
          d = Math.hypot(x - px, y - py);
        if (ok && d < bd) {
          bd = d;
          b = v;
        }
      }
      return b && b.id;
    },
  };
  return R;
}
