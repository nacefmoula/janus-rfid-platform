/* Le Grand Tunis en trois dimensions, à partir de données réelles.
   Une seule scène pour toute la plateforme : chaque écran lui donne un cadre et une vue, la caméra voyage de l'un à l'autre.
   Repère des données : mètres, origine 10,20° E 36,80° N, x vers l'est, y vers le nord. Repère 3D : 1 unité = 100 m, z = -y. */
import * as T from 'three';
import { mergeGeometries } from 'three/examples/jsm/utils/BufferGeometryUtils.js';
import { ciel, soleil } from './sky.js';
import { monuments } from './landmarks.js';
import { vehicules } from './vehicles.js';

const still = matchMedia('(prefers-reduced-motion: reduce)'),
  clamp = (v, a, b) => Math.min(b, Math.max(a, v)),
  mix = (a, b, t) => a + (b - a) * t,
  doux = t => t * t * t * (t * (t * 6 - 15) + 10);
const KX = 111319.49 * Math.cos((36.8 * Math.PI) / 180),
  KY = 111000;
export const toMeters = (lon, lat) => [(lon - 10.2) * KX, (lat - 36.8) * KY];
const EXA = 1.7,
  EXB = 1.3,
  FOV = 32;

const DOWNLOAD_BYTES = 9350000;

/** Une seule ville par page. Sans WebGL, `supported` est faux et chaque méthode est sans effet. */
export function createCity() {
  const nothing = () => {};
  const M = {
    supported: false,
    ready: false,
    progress: 0,
    paused: false,
    dpr: 0,
    q: 1,
    toMeters,
    mount: nothing,
    fly: nothing,
    update: nothing,
    step: nothing,
    setFleet: nothing,
    flyTo: nothing,
    rotate: nothing,
    zoom: nothing,
    hit: () => null,
    load: () => Promise.resolve(false),
  };
  let gl;
  try {
    gl = new T.WebGLRenderer({ antialias: true, alpha: false, powerPreference: 'high-performance' });
  } catch {}
  if (gl) {
    M.supported = true;
    gl.toneMapping = T.NeutralToneMapping;
    gl.toneMappingExposure = 1.0;
    gl.shadowMap.enabled = true;
    gl.shadowMap.type = T.PCFShadowMap;
    gl.shadowMap.autoUpdate = false;
    gl.autoClear = false;
    const cv = (M.canvas = gl.domElement);
    cv.id = 'city';
    cv.setAttribute('aria-hidden', 'true');
    const s = new T.Scene(),
      cam = new T.PerspectiveCamera(FOV, 1, 0.1, 2000),
      sun = new T.DirectionalLight('#fff', 3),
      hemi = new T.HemisphereLight('#fff', '#888', 1);
    s.add(sun, sun.target, hemi);
    sun.shadow.mapSize.set(2048, 2048);
    sun.shadow.bias = -0.0006;
    sun.shadow.normalBias = 0.02;
    /* Uniformes communs à toutes les matières */
    const U = {
      uHt: { value: null },
      uN: { value: 0 },
      uT: { value: 0 },
      uPx: { value: 1 },
      uSun: { value: new T.Vector3(0, 1, 0) },
      uSunC: { value: new T.Color() },
      uHor: { value: new T.Color() },
      uZen: { value: new T.Color() },
      uGlow: { value: new T.Color() },
      uBr: { value: 0.002 },
      uLit: { value: 0.5 },
      uSol: { value: null },
      uMsk: { value: null },
      uGris: { value: 0 },
    };
    const TETE = `uniform sampler2D uHt;uniform float uPx,uT,uN;varying vec3 vW;
    float alt(vec2 p){return texture2D(uHt,((p+22000.)/44000.*440.+.5)/441.).r*${EXA};}
    float dist(vec3 w){return distance(w,cameraPosition);}`;
    const AIR = `uniform float uN,uT,uBr,uLit,uGris;uniform vec3 uSun,uSunC,uHor,uZen,uGlow;varying vec3 vW;
    float hash(vec2 p){p=fract(p*vec2(123.34,456.21));p+=dot(p,p+45.32);return fract(p.x*p.y);}
    float bruit(vec2 p){vec2 i=floor(p),f=fract(p);f=f*f*(3.-2.*f);return mix(mix(hash(i),hash(i+vec2(1,0)),f.x),mix(hash(i+vec2(0,1)),hash(i+vec2(1,1)),f.x),f.y);}
    vec3 brume(vec3 c){vec3 v=vW-cameraPosition;float d=length(v);v/=d;float f=1.-exp(-pow(d*uBr,1.6));vec2 q=vW.xz*vW.xz;f=max(f,smoothstep(168.,217.,pow(q.x*q.x+q.y*q.y,.25)));float g=pow(max(dot(normalize(v*vec3(1,.35,1)),normalize(uSun*vec3(1,.2,1))),0.),7.);return mix(c,mix(uHor,uGlow,g*.75),f);}`;
    /* Ajoute nos calculs à une matière éclairée de three.js : lumière, ombres et couleurs restent gérées par la bibliothèque. */
    function mat(o, base = {}) {
      const m = new T.MeshLambertMaterial({ ...base });
      m.onBeforeCompile = p => {
        Object.assign(p.uniforms, U, o.uniforms || {});
        p.vertexShader = p.vertexShader
          .replace('#include <common>', '#include <common>\n' + TETE + (o.vh || ''))
          .replace('#include <beginnormal_vertex>', '#include <beginnormal_vertex>\n' + (o.vn || ''))
          .replace('#include <begin_vertex>', '#include <begin_vertex>\n' + (o.v || ''))
          .replace('#include <project_vertex>', '#include <project_vertex>\nvW=(modelMatrix*vec4(transformed,1.)).xyz;\n' + (o.vp || ''));
        p.fragmentShader = p.fragmentShader
          .replace('#include <common>', '#include <common>\n' + AIR + (o.fh || ''))
          .replace('#include <color_fragment>', '#include <color_fragment>\n' + (o.c || ''))
          .replace('#include <normal_fragment_maps>', '#include <normal_fragment_maps>\n' + (o.n || ''))
          .replace('#include <emissivemap_fragment>', '#include <emissivemap_fragment>\n' + (o.e || ''))
          .replace('#include <opaque_fragment>', (o.f || '') + '\noutgoingLight=brume(outgoingLight);\n#include <opaque_fragment>');
      };
      m.customProgramCacheKey = () => o.cle;
      return m;
    }
    const profondeur = o => {
      const m = new T.MeshDepthMaterial({ depthPacking: T.RGBADepthPacking });
      m.onBeforeCompile = p => {
        Object.assign(p.uniforms, U, o.uniforms || {});
        p.vertexShader = p.vertexShader
          .replace('#include <common>', '#include <common>\n' + TETE + (o.vh || ''))
          .replace('#include <begin_vertex>', '#include <begin_vertex>\n' + (o.vn0 || '') + (o.v || ''));
      };
      m.customProgramCacheKey = () => o.cle + 'p';
      return m;
    };
    M.tools = { T, mergeGeometries, mat, U };

    /* ---- Chargement : la ville (géométrie), le sol (image satellite), le masque (eau, bâti, lumières) et les lignes ---- */
    const FILES = {
        ground: '/city/ground.jpg',
        mask: '/city/mask.webp',
        shapes: '/city/shapes.bin',
        index: '/city/index.json',
        lines: '/city/lines.json',
      },
      received = {};
    const read = async ([name, url]) => {
      const response = await fetch(url);
      if (!response.ok) throw new Error(url + ' ' + response.status);
      const reader = response.body.getReader(),
        parts = [];
      received[name] = 0;
      for (;;) {
        const { done, value } = await reader.read();
        if (done) break;
        parts.push(value);
        received[name] += value.length;
        M.progress = Math.min(0.94, Object.values(received).reduce((x, y) => x + y, 0) / DOWNLOAD_BYTES);
        M.onProgress?.(M.progress);
      }
      return [name, new Blob(parts)];
    };
    const image = async b => {
      const i = await createImageBitmap(b, { imageOrientation: 'flipY', premultiplyAlpha: 'none', colorSpaceConversion: 'none' }),
        t = new T.Texture(i);
      t.flipY = false;
      t.anisotropy = 8;
      t.generateMipmaps = true;
      t.minFilter = T.LinearMipmapLinearFilter;
      t.needsUpdate = true;
      return t;
    };
    /* Les coordonnées sont des entiers rangés à la suite dans un seul fichier compressé ; l'index dit où commence chaque liste. */
    const unpack = async (index, blob) => {
      const raw = await new Response(blob.stream().pipeThrough(new DecompressionStream('gzip'))).arrayBuffer(),
        types = { int16: Int16Array, uint8: Uint8Array, uint16: Uint16Array },
        D = { rc: index.rc, Q: index.Q };
      for (const [name, entry] of Object.entries(index))
        if (Array.isArray(entry) && types[entry[0]]) D[name] = new types[entry[0]](raw, entry[2], entry[1]);
      return D;
    };
    let loading;
    M.load = () =>
      (loading ||= (async () => {
        const f = Object.fromEntries(await Promise.all(Object.entries(FILES).map(read)));
        const D = await unpack(JSON.parse(await f.index.text()), f.shapes),
          [ts, tm] = await Promise.all([image(f.ground), image(f.mask)]);
        ts.colorSpace = T.SRGBColorSpace;
        ts.wrapS = ts.wrapT = T.ClampToEdgeWrapping;
        U.uSol.value = ts;
        U.uMsk.value = tm;
        construire(D, JSON.parse(await f.lines.text()));
        M.ready = true;
        M.progress = 1;
        M.onProgress?.(1);
        return true;
      })().catch(e => {
        console.warn('Carte 3D indisponible :', e.message);
        M.supported = false;
        M.onFailure?.();
        return false;
      }));

    let alt = (_x, _y) => 0;
    const tuiles = { boites: [], blocs: [], rues: [], arbres: [] },
      L = (M.lines = {});
    let veh, haut;
    const V3 = (x, y, h = 0) => new T.Vector3(x * 0.01, (alt(x, y) * EXA + h) * 0.01, -y * 0.01);
    M.point = V3;

    function construire(D, LG) {
      /* Relief */
      const n = 441,
        H = 22000,
        hd = new Uint16Array(n * n);
      for (let i = 0; i < n * n; i++) hd[i] = T.DataUtils.toHalfFloat(D.sol[i] / 10);
      const ht = new T.DataTexture(hd, n, n, T.RedFormat, T.HalfFloatType);
      ht.minFilter = ht.magFilter = T.LinearFilter;
      ht.needsUpdate = true;
      U.uHt.value = ht;
      alt = M.alt = (x, y) => {
        const u = clamp((x + H) / 100, 0, n - 1.001),
          v = clamp((y + H) / 100, 0, n - 1.001),
          i = Math.trunc(u),
          j = Math.trunc(v),
          a = u - i,
          b = v - j,
          g = (p, q) => D.sol[q * n + p] / 10;
        return g(i, j) * (1 - a) * (1 - b) + g(i + 1, j) * a * (1 - b) + g(i, j + 1) * (1 - a) * b + g(i + 1, j + 1) * a * b;
      };
      const g = new T.BufferGeometry(),
        P = new Float32Array(n * n * 3),
        UV = new Float32Array(n * n * 2),
        I = new Uint32Array((n - 1) * (n - 1) * 6);
      let k = 0;
      for (let j = 0; j < n; j++)
        for (let i = 0; i < n; i++) {
          const o = j * n + i;
          P[o * 3] = (i * 100 - H) * 0.01;
          P[o * 3 + 1] = (D.sol[o] / 10) * EXA * 0.01;
          P[o * 3 + 2] = -(j * 100 - H) * 0.01;
          UV[o * 2] = i / (n - 1);
          UV[o * 2 + 1] = j / (n - 1);
          if (i < n - 1 && j < n - 1) {
            I[k++] = o;
            I[k++] = o + 1;
            I[k++] = o + n;
            I[k++] = o + 1;
            I[k++] = o + n + 1;
            I[k++] = o + n;
          }
        }
      g.setAttribute('position', new T.BufferAttribute(P, 3));
      g.setAttribute('uv', new T.BufferAttribute(UV, 2));
      g.setIndex(new T.BufferAttribute(I, 1));
      g.computeVertexNormals();
      const eauF = `
      vec3 onde(vec2 p,float t){float e=.35;float a=bruit(p+t*.35)+.5*bruit(p*2.3-t*.5)+.25*bruit(p*5.1+t*.8);float b=bruit(p+vec2(e,0.)+t*.35)+.5*bruit((p+vec2(e,0.))*2.3-t*.5)+.25*bruit((p+vec2(e,0.))*5.1+t*.8);float c=bruit(p+vec2(0.,e)+t*.35)+.5*bruit((p+vec2(0.,e))*2.3-t*.5)+.25*bruit((p+vec2(0.,e))*5.1+t*.8);return normalize(vec3(a-b,1.6,a-c));}
      vec3 cielVu(vec3 d){float h=clamp(d.y,0.,1.);vec3 c=mix(uHor,uZen,pow(h,.5));float g=max(dot(d,uSun),0.);return c+uGlow*(pow(g,6.)*.35);}`;
      const terre = new T.Mesh(
        g,
        mat({
          cle: 'terre',
          vh: 'varying vec2 vU;',
          v: 'vU=uv;',
          fh: 'uniform sampler2D uSol,uMsk;varying vec2 vU;' + eauF,
          c: `vec3 sol=texture2D(uSol,vU).rgb;vec3 mk=texture2D(uMsk,vU).rgb;float eau=smoothstep(.45,.62,mk.r);vec2 pm=vW.xz*100.;float pied=length(fwidth(pm));float gr=(bruit(pm*.09)*.6+bruit(pm*.45)*.4-.5)*smoothstep(9.,1.,pied);sol*=1.+gr*.22*(1.-eau);float pres=smoothstep(2.2,.25,pied)*(1.-eau);if(pres>.01){float he=smoothstep(.0,.05,sol.g-max(sol.r,sol.b)*.98);float n1=bruit(pm*.16),n2=bruit(pm*.9),n3=bruit(pm*3.1);vec3 so=mix(sol*1.12,mix(vec3(.60,.53,.42),vec3(.48,.44,.36),n1),.42);vec3 hb=mix(vec3(.20,.29,.10),vec3(.34,.40,.17),n2);float tou=smoothstep(.42,.58,n1*.55+n2*.45);vec3 pr=mix(so,hb,clamp(he*.9+tou*.30*(1.-mk.g),0.,1.));pr*=.86+.18*n3+.10*n2;sol=mix(sol,pr,pres*.85);}sol=mix(sol,vec3(dot(sol,vec3(.3,.59,.11)))*.35+vec3(.60),uGris*(1.-eau)*.82);diffuseColor.rgb=sol*mix(1.,.92,eau);`,
          e: `totalEmissiveRadiance+=vec3(1.,.60,.26)*pow(mk.b,1.55)*uN*mix(.16,.62,smoothstep(.4,9.,length(fwidth(vW.xz*100.))))*(1.-eau);diffuseColor.rgb*=mix(1.,.62,uN*(1.-eau));`,
          f: `if(eau>.01){vec3 vd=normalize(cameraPosition-vW);float dd=distance(cameraPosition,vW);vec2 pe=mat2(.8,.6,-.6,.8)*vW.xz;vec3 n=onde(pe*5.5,uT*.6);n=normalize(mix(n,onde(pe*1.3+vW.zx*.2,uT*.25),smoothstep(8.,70.,dd)*.8));float lis=smoothstep(6.,150.,dd);n=normalize(mix(n,vec3(0.,1.,0.),.45+lis*.50));float fr=pow(1.-max(dot(vd,n),0.),4.)*.75+.03;vec3 r=reflect(-vd,n);r.y=abs(r.y);vec3 rf=cielVu(r);float sp=pow(max(dot(r,uSun),0.),mix(500.,220.,lis));vec3 lum=outgoingLight*mix(1.,.55,uN)+uSunC*sp*mix(1.5,2.6,smoothstep(.35,.02,uSun.y))*step(0.,uSun.y);lum=mix(lum,rf,fr*.8);float cote=smoothstep(.45,.75,mk.r)*(1.-smoothstep(.75,.98,mk.r));lum+=cote*vec3(.10)*(1.-uN)*(.6+.4*sin(uT*.8+bruit(vW.xz*6.)*9.));outgoingLight=mix(outgoingLight,lum,eau);}`,
        }),
      );
      terre.receiveShadow = true;
      terre.renderOrder = 0;
      s.add(terre);
      /* Au-delà des données : la mer et la plaine se perdent dans la brume. */
      const loin = new T.Mesh(
        new T.RingGeometry(150, 1600, 96, 1).rotateX(-Math.PI / 2),
        mat({
          cle: 'loin',
          c: 'float mer=smoothstep(-60.,60.,vW.x+vW.z*-.2);if(max(abs(vW.x),abs(vW.z))<219.5)discard;diffuseColor.rgb=mix(vec3(.23,.27,.13),vec3(.02,.09,.19),mer);',
        }),
      );
      loin.position.y = -0.12;
      s.add(loin);
      dome();
      /* Bâtiments simples : une boîte par bâtiment, posée et tournée dans le nuanceur. Rangées par tuile de 2 km, les plus grandes d'abord. */
      const boite = new T.BoxGeometry(1, 1, 1).translate(0, 0.5, 0),
        idx = [];
      for (let f = 0; f < 6; f++) if (f !== 3) for (let q = 0; q < 6; q++) idx.push(boite.index.array[f * 6 + q]);
      const VB = 'attribute vec2 aP;attribute vec4 aS;varying vec4 vF;varying float vS;varying float vB;',
        centre = toMeters(10.3425, 36.8705),
        vb = `vec2 mp=aP*${D.Q};float an=aS.z*.01227185;vec2 cs=vec2(cos(an),sin(an));vec2 lo=vec2(position.x,-position.z)*aS.xy*.5;vec2 ml=mp+vec2(lo.x*cs.x-lo.y*cs.y,lo.x*cs.y+lo.y*cs.x);float hb=aS.w*.4;transformed=vec3(ml.x,(alt(mp)-.6+position.y*hb*${EXB}),-ml.y)*.01;`;
      const oB = {
        cle: 'boite',
        vh: VB,
        vn: `float an0=aS.z*.01227185;vec2 c0=vec2(cos(an0),sin(an0));vec2 n0=vec2(normal.x,-normal.z);objectNormal=vec3(n0.x*c0.x-n0.y*c0.y,normal.y,-(n0.x*c0.y+n0.y*c0.x));`,
        v:
          vb +
          `vS=fract(sin(dot(aP,vec2(12.9898,78.233)))*43758.5453);vF=vec4(abs(normal.x)>.5?lo.y+aS.y*.25:lo.x+aS.x*.25,position.y*hb,normal.y>.5?1.:0.,hb);if(normal.y>.5)vF.xy=vec2(min(aS.x*.25-abs(lo.x),aS.y*.25-abs(lo.y)),hb);vB=smoothstep(900.,520.,distance(mp,vec2(${centre[0].toFixed(1)},${centre[1].toFixed(1)})));`,
        fh: 'varying vec4 vF;varying float vS;varying float vB;',
        ...facade(),
      };
      const mB = mat(oB),
        dB = profondeur(oB),
        aP = new Int16Array(D.bx.length * 2),
        aS = new Uint8Array(D.bx.length * 4),
        ar = new Float32Array(D.bx.length);
      for (let i = 0; i < D.bx.length; i++) {
        aP[i * 2] = D.bx[i];
        aP[i * 2 + 1] = D.by[i];
        aS[i * 4] = D.bw[i];
        aS[i * 4 + 1] = D.bd[i];
        aS[i * 4 + 2] = D.ba[i];
        aS[i * 4 + 3] = D.bh[i];
        ar[i] = ((D.bw[i] * D.bd[i]) / 4) * (1 + D.bh[i] / 30);
      }
      let o = 0;
      const boule = (t, h = 1.2) =>
        new T.Sphere(
          new T.Vector3(
            (t % 22) * 20 - 220 + 10,
            alt((t % 22) * 2000 - H + 1000, Math.trunc(t / 22) * 2000 - H + 1000) * EXA * 0.01 + h * 0.3,
            -(Math.trunc(t / 22) * 20 - 220 + 10),
          ),
          15.5,
        );
      for (let t = 0; t < 484; t++) {
        const c = D.bt[t];
        if (!c) continue;
        const q = new T.InstancedBufferGeometry();
        q.setAttribute('position', boite.attributes.position);
        q.setAttribute('normal', boite.attributes.normal);
        q.setIndex(idx);
        q.setAttribute('aP', new T.InstancedBufferAttribute(aP.subarray(o * 2, (o + c) * 2), 2));
        q.setAttribute('aS', new T.InstancedBufferAttribute(aS.subarray(o * 4, (o + c) * 4), 4));
        q.instanceCount = c;
        q.boundingSphere = boule(t);
        const m = new T.Mesh(q, mB);
        m.customDepthMaterial = dB;
        m.castShadow = m.receiveShadow = true;
        s.add(m);
        tuiles.boites.push({ m, a: ar.subarray(o, o + c), c, p: q.boundingSphere.center });
        o += c;
      }
      /* Grands bâtiments : leur emprise réelle, extrudée. */
      const oG = {
          cle: 'bloc',
          vh: 'attribute vec4 aF;varying vec4 vF;varying float vS;varying float vB;',
          v: `vF=aF;vS=fract(aF.w*7.31+.17);vB=smoothstep(900.,520.,distance(vec2(position.x,-position.z)*100.,vec2(${centre[0].toFixed(1)},${centre[1].toFixed(1)})));`,
          fh: 'varying vec4 vF;varying float vS;varying float vB;',
          ...facade(),
        },
        mG = mat(oG);
      let pi = 0,
        ps = 0;
      const file = [];
      for (let t = 0; t < 484; t++) {
        const c = D.pt[t];
        if (!c) continue;
        const a = pi,
          b = ps;
        for (let i = 0; i < c; i++) ps += D.pn[pi + i];
        pi += c;
        file.push([t, a, b, c]);
      }
      const cx = -17,
        cz = 0;
      file.sort(
        (a, b) =>
          Math.hypot((a[0] % 22) * 20 - 210 - cx, Math.trunc(a[0] / 22) * 20 - 210) -
          Math.hypot((b[0] % 22) * 20 - 210 - cx, Math.trunc(b[0] / 22) * 20 - 210),
      );
      const bloc = ([t, a, b, c]) => {
        const po = [],
          no = [],
          af = [],
          ends = [],
          au = [];
        let q = b;
        for (let i = 0; i < c; i++) {
          const k = D.pn[a + i],
            h = D.ph[a + i] * 0.4,
            pts = [];
          let mx = 0,
            my = 0,
            A = 0;
          for (let j = 0; j < k; j++) {
            const x = D.px[q + j] * D.Q,
              y = D.py[q + j] * D.Q;
            pts.push(new T.Vector2(x, y));
            mx += x / k;
            my += y / k;
          }
          q += k;
          const z0 = alt(mx, my) * EXA - 0.8,
            z1 = z0 + h * EXB,
            sd = (mx * 0.013 + my * 0.017) % 1;
          for (let j = 0; j < k; j++) {
            const p = pts[j],
              r = pts[(j + 1) % k],
              dx = r.x - p.x,
              dy = r.y - p.y,
              l = Math.hypot(dx, dy) || 1,
              nx = dy / l,
              ny = -dx / l;
            A += p.x * r.y - r.x * p.y;
            const W = [
              [p, 0, 0],
              [r, l, 0],
              [r, l, 1],
              [p, 0, 0],
              [r, l, 1],
              [p, 0, 1],
            ];
            for (const [e, u, up] of W) {
              po.push(e.x * 0.01, (up ? z1 : z0) * 0.01, -e.y * 0.01);
              no.push(nx, 0, -ny);
              af.push(u, up ? h : 0, 0, h + sd);
            }
          }
          for (const f of T.ShapeUtils.triangulateShape(pts, []))
            for (const j of f) {
              const e = pts[j];
              po.push(e.x * 0.01, z1 * 0.01, -e.y * 0.01);
              no.push(0, 1, 0);
              af.push(3, h, 1, h + sd);
            }
          ends.push(po.length / 3);
          au.push(Math.abs(A / 2));
        }
        const g = new T.BufferGeometry();
        g.setAttribute('position', new T.Float32BufferAttribute(po, 3));
        g.setAttribute('normal', new T.Float32BufferAttribute(no, 3));
        g.setAttribute('aF', new T.Float32BufferAttribute(af, 4));
        g.boundingSphere = boule(t);
        const m = new T.Mesh(g, mG);
        m.castShadow = m.receiveShadow = true;
        s.add(m);
        tuiles.blocs.push({ m, a: au, ends, p: g.boundingSphere.center });
      };
      M.buildMore = ms => {
        const t0 = performance.now();
        while (file.length && performance.now() - t0 < ms) bloc(file.shift());
        return file.length;
      };
      /* Rues et voies ferrées : un ruban par tronçon, dont la largeur ne descend jamais sous un minimum à l'écran. */
      const ruban = new T.PlaneGeometry(1, 1).translate(0.5, 0, 0),
        RU = [
          [17, 1.7, 0.9],
          [12, 1.35, 0.8],
          [9, 1.0, 0.62],
          [7, 0.55, 0.42],
          [5, 0, 0.22],
        ];
      const mR = (w, px, nuit, cle, col) => {
        const m = mat(
          {
            cle,
            uniforms: { uW: { value: new T.Vector3(w, px, nuit) }, uC: { value: new T.Color(col) } },
            vh: 'attribute vec2 aA,aB;uniform vec3 uW;varying vec2 vR;varying float vV;',
            v: `vec2 A=aA*${D.Q},B=aB*${D.Q};float lg=max(length(B),.01);vec2 di=B/lg,no=vec2(-di.y,di.x);vec2 c0=A+di*position.x*lg;float al=alt(c0);float ds=distance(vec3(c0.x,al,-c0.y)*.01,cameraPosition);float mpp=ds*uPx*100.;float la=max(uW.x,uW.y*mpp);vV=clamp(uW.x/mpp*(uW.y>0.?1.:.8),0.,1.);vV=uW.y>0.?mix(.62,1.,vV):smoothstep(.22,1.,vV);vec2 q=A+di*(position.x*lg+(position.x-.5)*la*.9)+no*position.y*la;vR=vec2(position.x*lg,position.y*2.);transformed=vec3(q.x,alt(q)+1.2+mpp*.05,-q.y)*.01;`,
            vn: 'objectNormal=vec3(0.,1.,0.);',
            fh: 'uniform vec3 uW,uC;varying vec2 vR;varying float vV;',
            c: 'float bo=smoothstep(1.,.8,abs(vR.y));float fm=fwidth(vR.y);diffuseColor=vec4(mix(uC*.8,uC,smoothstep(.98,.7,abs(vR.y))),bo*vV);float pz=smoothstep(.10,.03,fm);if(uW.y>0.&&pz>0.){vec3 as=mix(vec3(.36,.37,.39),vec3(.42,.42,.43),bruit(vW.xz*60.));float tr=step(fract(vR.x/9.),.45)*step(abs(abs(vR.y)-.02),.022)+step(abs(abs(vR.y)-.80),.016);diffuseColor.rgb=mix(diffuseColor.rgb,mix(mix(as,vec3(.86,.84,.79),step(.86,abs(vR.y))),vec3(.95),clamp(tr,0.,1.)),pz*.9);}',
            e: 'diffuseColor.rgb*=mix(1.,.35,uN);totalEmissiveRadiance+=mix(vec3(1.,.55,.20),vec3(1.,.78,.48),uW.z)*uN*uW.z*exp(-vR.y*vR.y*2.2)*1.25;',
          },
          { transparent: true, depthWrite: false, polygonOffset: true, polygonOffsetFactor: -4, polygonOffsetUnits: -8 },
        );
        m.uniforms = 1;
        return m;
      };
      const trait = (x, y, dx, dy, a, b, m, ord, sphere) => {
        const c = b - a,
          A = new Int16Array(c * 2),
          B = new Int16Array(c * 2);
        for (let i = 0; i < c; i++) {
          A[i * 2] = x[a + i];
          A[i * 2 + 1] = y[a + i];
          B[i * 2] = dx[a + i];
          B[i * 2 + 1] = dy[a + i];
        }
        const g = new T.InstancedBufferGeometry();
        g.setAttribute('position', ruban.attributes.position);
        g.setAttribute('normal', ruban.attributes.normal);
        g.setIndex(ruban.index);
        g.setAttribute('aA', new T.InstancedBufferAttribute(A, 2));
        g.setAttribute('aB', new T.InstancedBufferAttribute(B, 2));
        g.instanceCount = c;
        const e = new T.Mesh(g, m);
        e.renderOrder = ord;
        e.receiveShadow = true;
        if (sphere) g.boundingSphere = sphere;
        else e.frustumCulled = false;
        s.add(e);
        return e;
      };
      let r0 = 0;
      for (let k = 0; k < 4; k++) {
        trait(D.rx, D.ry, D.sx, D.sy, r0, r0 + D.rc[k], mR(...RU[k], 'rue' + k, ['#f7efe0', '#f6f1e8', '#efece6', '#e6e4df'][k]), 5 - k);
        r0 += D.rc[k];
      }
      const mr = mR(...RU[4], 'rue4', '#dbd8d2');
      for (let t = 0; t < 484; t++) {
        const c = D.rt[t];
        if (c) {
          const e = trait(D.rx, D.ry, D.sx, D.sy, r0, r0 + c, mr, 1, boule(t));
          tuiles.rues.push({ m: e, p: e.geometry.boundingSphere.center });
          r0 += c;
        }
      }
      trait(D.fx, D.fy, D.gx, D.gy, 0, D.fx.length, mR(4.5, 0.8, 0.05, 'rail', '#7a7f88'), 6);
      /* Arbres */
      const feu = new T.IcosahedronGeometry(1, 0).scale(1, 1.25, 1).translate(0, 1.15, 0),
        oA = {
          cle: 'arbre',
          vh: 'attribute vec2 aP;varying float vS;',
          v: `vec2 mp=aP*${D.Q};float r=fract(sin(dot(aP,vec2(12.9898,78.233)))*43758.5453);vS=r;transformed=(vec3(mp.x,alt(mp)-.4,-mp.y)+position*(2.1+r*2.2)*vec3(1.,1.1,1.))*.01;`,
          fh: 'varying float vS;',
          c: 'diffuseColor.rgb=mix(vec3(.13,.24,.09),vec3(.30,.38,.15),vS);',
        },
        mA = mat(oA, { flatShading: true }),
        dA = profondeur(oA);
      const ap = new Int16Array(D.ax.length * 2);
      for (let i = 0; i < D.ax.length; i++) {
        ap[i * 2] = D.ax[i];
        ap[i * 2 + 1] = D.ay[i];
      }
      let a0 = 0;
      for (let t = 0; t < 484; t++) {
        const c = D.at[t];
        if (!c) continue;
        const g = new T.InstancedBufferGeometry();
        g.setAttribute('position', feu.attributes.position);
        g.setAttribute('normal', feu.attributes.normal);
        g.setAttribute('aP', new T.InstancedBufferAttribute(ap.subarray(a0 * 2, (a0 + c) * 2), 2));
        g.instanceCount = c;
        g.boundingSphere = boule(t);
        const m = new T.Mesh(g, mA);
        m.customDepthMaterial = dA;
        m.castShadow = true;
        m.receiveShadow = true;
        s.add(m);
        tuiles.arbres.push({ m, c, p: g.boundingSphere.center });
        a0 += c;
      }
      lignes(LG);
      const mo = monuments(M, V3, EXB);
      s.add(mo);
      veh = vehicules(M, L, V3);
      s.add(veh.g);
      M.setFleet = f => {
        veh.set(f);
        reveil();
      };
      gl.shadowMap.needsUpdate = true;
    }

    /* Façades : fenêtres le jour, lumières la nuit, acrotère des toits plats, murs blancs et bleus à Sidi Bou Saïd. */
    function facade() {
      return {
        c: `float cote=1.-vF.z;vec2 cel=vec2(vF.x/2.9,vF.y/3.1);vec2 fw=fwidth(cel);float net=cote*smoothstep(.75,.22,max(fw.x,fw.y));vec2 fc=fract(cel);float fen=step(.24,fc.x)*step(fc.x,.76)*step(.30,fc.y)*step(fc.y,.80)*step(3.0,vF.w);
        vec3 mur=mix(vec3(.93,.90,.84),vec3(.86,.81,.73),vS);mur=mix(mur,vec3(.95,.94,.92),step(.62,fract(vS*7.)));mur=mix(mur,vec3(.88,.80,.70),step(.93,fract(vS*13.)));mur=mix(mur,vec3(.98,.98,.97),vB);
        vec3 toit=mix(vec3(.95,.925,.88),vec3(.84,.81,.76),fract(vS*5.));toit=mix(toit,vec3(.70,.42,.30),step(.965,fract(vS*17.))*(1.-vB));toit=mix(toit,vec3(.97),vB);toit*=mix(1.05,.90,smoothstep(.45,.65,vF.x)*vF.z);if(vF.z>.5){vec2 tp=vW.xz*100.;float fr=smoothstep(.8,.25,length(fwidth(tp)));vec2 tc=floor(tp/5.5),tf=fract(tp/5.5);float th=hash(tc+3.);float ed=step(.28,tf.x)*step(tf.x,.72)*step(.3,tf.y)*step(tf.y,.68)*step(2.2,vF.x)*fr;toit=mix(toit,mix(vec3(.97),mix(vec3(.62,.60,.57),vec3(.35,.45,.58),step(.95,th)),step(.86,th)),ed*step(.80,th));toit*=1.+(bruit(tp*.35)-.5)*.10*fr;}
        vec3 vit=mix(vec3(.30,.36,.42),vec3(.10,.32,.72),vB);mur=mix(mur,vit,fen*net*.72);mur*=mix(.74,1.,smoothstep(0.,7.,vF.y));diffuseColor.rgb=mix(mur,toit,vF.z);diffuseColor.rgb=mix(diffuseColor.rgb,vec3(.93),uGris*.75);`,
        e: `float al=hash(floor(cel)+floor(vS*911.));float on=step(1.-uLit*(.35+vS*.5),al);vec3 lu=mix(vec3(1.,.66,.32),vec3(1.,.86,.62),fract(al*9.));lu=mix(lu,vec3(.72,.86,1.),step(.93,fract(al*23.)));diffuseColor.rgb*=mix(1.,.5,uN);totalEmissiveRadiance+=uN*cote*(fen*net*on*lu*1.55+(1.-net)*vec3(1.,.66,.34)*uLit*.34*(.4+vS));totalEmissiveRadiance+=uN*vec3(1.,.55,.22)*.10*cote*smoothstep(9.,0.,vF.y);`,
      };
    }

    /* Dôme du ciel : dégradé, halo du soleil, étoiles discrètes. */
    function dome() {
      const m = new T.Mesh(
        new T.SphereGeometry(900, 48, 24),
        new T.ShaderMaterial({
          side: T.BackSide,
          depthWrite: false,
          uniforms: U,
          vertexShader: 'varying vec3 vD;void main(){vD=position;gl_Position=projectionMatrix*modelViewMatrix*vec4(position,1.);}',
          fragmentShader: `uniform vec3 uHor,uZen,uGlow,uSun,uSunC;uniform float uN;varying vec3 vD;float h2(vec3 p){return fract(sin(dot(p,vec3(12.98,78.23,37.71)))*43758.5453);}void main(){vec3 d=normalize(vD);float h=clamp(d.y,0.,1.);vec3 c=mix(uHor,uZen,pow(h,.55));float g=max(dot(d,uSun),0.);float ho=max(dot(normalize(d*vec3(1.,.35,1.)),normalize(uSun*vec3(1.,.2,1.))),0.);c=mix(c,uGlow,pow(ho,7.)*.75*exp(-h*7.));c+=uGlow*pow(g,40.)*.5+uSunC*smoothstep(.99955,.9998,g)*3.;vec3 q=floor(d*170.);c+=vec3(.8,.85,1.)*step(.9975,h2(q))*uN*smoothstep(.05,.4,h)*.55;gl_FragColor=vec4(c,1.);
#include <tonemapping_fragment>
#include <colorspace_fragment>
}`,
        }),
      );
      m.renderOrder = -10;
      m.frustumCulled = false;
      s.add(m);
      M.dome = m;
    }

    /* ---- Lignes : rubans, arrêts et relief d'affluence ---- */
    function lignes(LG) {
      for (const id in LG) {
        const d = LG[id],
          P = d.p,
          n = P.length,
          S = [0];
        for (let i = 1; i < n; i++) S.push(S[i - 1] + Math.hypot(P[i][0] - P[i - 1][0], P[i][1] - P[i - 1][1]));
        const f = d.len / S[n - 1];
        for (let i = 0; i < n; i++) S[i] *= f;
        const N = P.map((_, i) => {
          const a = P[Math.max(0, i - 1)],
            b = P[Math.min(n - 1, i + 1)],
            x = b[0] - a[0],
            y = b[1] - a[1],
            l = Math.hypot(x, y) || 1;
          return [-y / l, x / l];
        });
        const l = (L[id] = {
          id,
          P,
          S,
          N,
          len: d.len,
          s: d.s,
          n: d.s.length,
          c: { value: new T.Color('#888') },
          k: { value: 1 },
          on: 1,
          h: new Float32Array(d.s.length),
          ht: new Float32Array(d.s.length),
        });
        /* Position, sens et décalage à une distance donnée du départ */
        l.at = (m, o = {}) => {
          m = clamp(m, 0, l.len);
          let a = 0,
            b = n - 1;
          while (b - a > 1) {
            const c = (a + b) >> 1;
            S[c] <= m ? (a = c) : (b = c);
          }
          const t = (m - S[a]) / Math.max(0.001, S[b] - S[a]);
          o.x = mix(P[a][0], P[b][0], t);
          o.y = mix(P[a][1], P[b][1], t);
          o.nx = mix(N[a][0], N[b][0], t);
          o.ny = mix(N[a][1], N[b][1], t);
          o.o = mix(P[a][2], P[b][2], t);
          return o;
        };
        const pos = [],
          att = [],
          ix = [];
        for (let i = 0; i < n; i++)
          for (const c of [-1, 1]) {
            pos.push(P[i][0], c, P[i][1]);
            att.push(N[i][0], N[i][1], P[i][2], S[i]);
          }
        for (let i = 0; i < n - 1; i++) {
          const a = i * 2;
          ix.push(a, a + 2, a + 1, a + 1, a + 2, a + 3);
        }
        const g = new T.BufferGeometry();
        g.setAttribute('position', new T.Float32BufferAttribute(pos, 3));
        g.setAttribute(
          'normal',
          new T.Float32BufferAttribute(
            new Array(pos.length).fill(0).map((_, i) => (i % 3 === 1 ? 1 : 0)),
            3,
          ),
        );
        g.setAttribute('aL', new T.Float32BufferAttribute(att, 4));
        g.setIndex(ix);
        l.mode = d.mode;
        l.bus = d.mode === 'bus';
        l.w = l.bus ? 6.5 : 9;
        const vs = `vec2 q=position.xz;float al=alt(q);float ds=distance(vec3(q.x,al,-q.y)*.01,cameraPosition);float la=max(uLw.y,uLw.x*ds*uPx*100.);vR=vec2(aL.w,position.y);vM=la;q+=aL.xy*(aL.z*la*1.12+position.y*la*.5);transformed=vec3(q.x,alt(q)+3.+ds*uPx*20.,-q.y)*.01;`,
          uni = { uC: l.c, uK: l.k, uLw: { value: new T.Vector2(l.w, l.bus ? 9 : 12) } },
          vh = 'attribute vec4 aL;uniform vec2 uLw;varying vec2 vR;varying float vM;';
        const mk = (cle, ex, o) =>
          mat(
            {
              cle,
              uniforms: uni,
              vh,
              v: vs,
              vn: 'objectNormal=vec3(0.,1.,0.);',
              fh: 'uniform vec3 uC;uniform float uK;varying vec2 vR;varying float vM;',
              c: `float e=abs(vR.y);float aa=fwidth(vR.y);float co=smoothstep(.70+aa,.70-aa,e);vec3 li=mix(mix(vec3(.62,.65,.70),vec3(.16,.20,.29),uN),uC,uK);diffuseColor=vec4(mix(mix(vec3(1.),vec3(.03,.05,.10),uN),li,co),smoothstep(1.,1.-aa*1.4,e)*mix(.55,1.,uK)${ex});`,
              e: 'diffuseColor.rgb*=mix(1.,.35,uN);totalEmissiveRadiance+=mix(vec3(.30,.36,.5),uC,uK)*co*uN*mix(.18,1.05,uK)+uC*co*.10*(1.-uN);',
            },
            { transparent: true, depthWrite: false, ...o },
          );
        l.m = new T.Mesh(g, mk('ligne', '', { polygonOffset: true, polygonOffsetFactor: -8, polygonOffsetUnits: -16 }));
        l.m.renderOrder = l.bus ? 20 : 22;
        l.x = new T.Mesh(g, mk('lignex', '*.34', { depthFunc: T.GreaterDepth }));
        l.x.renderOrder = 60;
        [l.m, l.x].forEach(m => {
          m.frustumCulled = false;
          s.add(m);
        });
        /* Arrêts */
        const ge = new T.InstancedBufferGeometry(),
          dq = new T.CircleGeometry(1, 24).rotateX(-Math.PI / 2);
        ge.setAttribute('position', dq.attributes.position);
        ge.setAttribute('normal', dq.attributes.normal);
        ge.setIndex(dq.index);
        const aa = [],
          ab = [],
          o = {};
        d.s.forEach((m, i) => {
          l.at(m, o);
          aa.push(o.x, o.y);
          ab.push(o.nx, o.ny, o.o, i === 0 || i === d.s.length - 1 ? 1.5 : 1);
        });
        ge.setAttribute('aA', new T.InstancedBufferAttribute(new Float32Array(aa), 2));
        ge.setAttribute('aL', new T.InstancedBufferAttribute(new Float32Array(ab), 4));
        ge.instanceCount = d.s.length;
        l.st = new T.Mesh(
          ge,
          mat(
            {
              cle: 'arret',
              uniforms: uni,
              vh: 'attribute vec2 aA;attribute vec4 aL;uniform vec2 uLw;varying vec2 vR;',
              vn: 'objectNormal=vec3(0.,1.,0.);',
              v: 'float ds=distance(vec3(aA.x,alt(aA),-aA.y)*.01,cameraPosition);float mpp=ds*uPx*100.;float la=max(uLw.y,uLw.x*mpp);vec2 q=aA+aL.xy*aL.z*la*1.12;float ra=la*.62*aL.w*smoothstep(60.,22.,mpp/aL.w);vR=position.xz;transformed=vec3(q.x+position.x*ra,alt(q)+3.6+mpp*.25,-q.y+position.z*ra)*.01;',
              fh: 'uniform vec3 uC;uniform float uK;varying vec2 vR;',
              c: 'float r=length(vR);diffuseColor=vec4(mix(vec3(1.),uC*.55,smoothstep(.62,.72,r)),uK);',
              e: 'totalEmissiveRadiance+=mix(vec3(1.),uC*.5,smoothstep(.62,.72,r))*.75*uN;',
            },
            { transparent: true, depthWrite: false, polygonOffset: true, polygonOffsetFactor: -12, polygonOffsetUnits: -24 },
          ),
        );
        l.st.renderOrder = 24;
        l.st.frustumCulled = false;
        s.add(l.st);
        /* Rideau d'affluence : la hauteur au-dessus de la voie est le nombre de montées. */
        const rp = [],
          rs = [],
          ri = [];
        for (let i = 0; i < n; i++)
          for (const u of [0, 1]) {
            rp.push(P[i][0], u, P[i][1]);
            rs.push(0, N[i][0] * P[i][2], N[i][1] * P[i][2]);
          }
        for (let i = 0; i < n - 1; i++) {
          const a = i * 2;
          ri.push(a, a + 2, a + 1, a + 1, a + 2, a + 3);
        }
        const rg = new T.BufferGeometry();
        rg.setAttribute('position', new T.Float32BufferAttribute(rp, 3));
        rg.setAttribute(
          'normal',
          new T.Float32BufferAttribute(
            new Array(rp.length).fill(0).map((_, i) => (i % 3 === 1 ? 1 : 0)),
            3,
          ),
        );
        l.ra = new T.Float32BufferAttribute(rs, 3);
        rg.setAttribute('aR', l.ra);
        rg.setIndex(ri);
        l.r = new T.Mesh(
          rg,
          mat(
            {
              cle: 'rideau',
              uniforms: uni,
              vh: 'attribute vec3 aR;uniform vec2 uLw;varying vec2 vR;',
              vn: 'objectNormal=vec3(0.,1.,0.);',
              v: 'vec2 q=position.xz;float ds=distance(vec3(q.x,alt(q),-q.y)*.01,cameraPosition);float la=max(uLw.y,uLw.x*ds*uPx*100.);q+=aR.yz*la*1.12;vR=vec2(position.y,aR.x);transformed=vec3(q.x,alt(q)+3.+position.y*aR.x,-q.y)*.01;',
              fh: 'uniform vec3 uC;uniform float uK;varying vec2 vR;',
              c: 'float hm=vR.x*vR.y;float raie=smoothstep(.5,.0,abs(fract(hm/160.)-.5)*0.+.0);float cr=smoothstep(1.-fwidth(vR.x)*2.6,1.,vR.x);diffuseColor=vec4(mix(uC,vec3(1.),cr*.75),(mix(.30,.80,pow(vR.x,1.6))+cr*.3)*uK*step(2.,vR.y));',
              e: 'totalEmissiveRadiance+=diffuseColor.rgb*(uN*.9+.22);',
            },
            { transparent: true, depthWrite: false, side: T.DoubleSide },
          ),
        );
        l.r.renderOrder = 40;
        l.r.frustumCulled = false;
        l.r.visible = false;
        s.add(l.r);
        l.monte = () => {
          let j = 0;
          for (let i = 0; i < n; i++) {
            while (j < l.n - 2 && S[i] > l.s[j + 1]) j++;
            const a = l.s[j],
              b = l.s[j + 1],
              t = clamp((S[i] - a) / Math.max(1, b - a), 0, 1),
              z = mix(l.h[j], l.h[j + 1], t * t * (3 - 2 * t));
            l.ra.array[i * 6] = l.ra.array[i * 6 + 3] = z;
          }
          l.ra.needsUpdate = true;
        };
      }
    }

    /* ---- Cadre, caméra et boucle ---- */
    let el = null,
      R = null,
      rr = null,
      rad = 0,
      opt = {},
      W = 0,
      Hh = 0,
      etat = { hour: 8, mode: '', focus: null, curtain: false, flow: null, follow: null, network: true, vehicles: true, hidden: null, grey: 0 },
      hs = null,
      now = 0,
      last = 0,
      raf = 0,
      rideau = 0,
      sig = '',
      lent = 0,
      vu = 0,
      mpp = 1,
      ombreT = 0;
    const C = { x: -900, y: 1500, d: 26000, az: 0.35, el: 0.9 },
      A0 = { ...C },
      B0 = { ...C };
    let vol = 1,
      dur = 1,
      hop = 0,
      main = null,
      libre = false;
    M.cam = C;
    M.target = B0;
    const pad = { l: 0, t: 0, r: 0, b: 0 },
      pv = { l: 0, t: 0, r: 0, b: 0 };
    const angle = (a, b) => Math.atan2(Math.sin(b - a), Math.cos(b - a));
    M.fly = (v, o = {}) => {
      const n = { ...B0, ...v };
      if (!o.force && ['x', 'y', 'd', 'az', 'el'].every(k => Math.abs(n[k] - B0[k]) < 1e-3) && !libre) return;
      libre = false;
      Object.assign(A0, C);
      Object.assign(B0, n);
      B0.az = C.az + angle(C.az, n.az);
      const de = Math.hypot(B0.x - A0.x, B0.y - A0.y);
      hop = o.hop ?? clamp(de * 0.42 - Math.max(A0.d, B0.d) * 0.5, 0, 14000);
      vol = o.instant || still.matches ? 1 : 0;
      dur = o.duration || clamp(1.1 + de / 14000 + Math.abs(Math.log(B0.d / A0.d)) * 0.35, 1.1, 3.6);
      if (vol === 1) Object.assign(C, B0);
      reveil();
    };
    /* Cadrer un rectangle de terrain dans la zone libre du cadre */
    M.fit = (pts, o = {}) => {
      let x0 = 1e9,
        x1 = -1e9,
        y0 = 1e9,
        y1 = -1e9;
      pts.forEach(p => {
        x0 = Math.min(x0, p[0]);
        x1 = Math.max(x1, p[0]);
        y0 = Math.min(y0, p[1]);
        y1 = Math.max(y1, p[1]);
      });
      const az = o.az ?? 0,
        r = el ? rect(el) : { w: innerWidth, h: innerHeight },
        w = Math.max(80, r.w - pad.l - pad.r),
        h = Math.max(80, r.h - pad.t - pad.b),
        c = Math.abs(Math.cos(az)),
        n = Math.abs(Math.sin(az)),
        X = (x1 - x0) * c + (y1 - y0) * n,
        Z = (x1 - x0) * n + (y1 - y0) * c,
        e = o.maxTilt ? clamp(Math.asin(Math.min(1, ((X / w) * h) / Z)), o.el, o.maxTilt) : (o.el ?? 0.92),
        Y = Z * Math.sin(e),
        /* maxTilt : cadre plus haut que large, on regarde de plus haut pour le remplir */ t = Math.tan((FOV * Math.PI) / 360) * 2,
        d = Math.max(X / ((w / r.h) * t), Y / ((h / r.h) * t)) * (o.margin || 1.18) + (o.extra ?? 300);
      return { x: (x0 + x1) / 2, y: (y0 + y1) / 2, d: clamp(d, o.min || 900, 60000), az, el: e };
    };
    M.mount = (e, o = {}) => {
      el = e;
      opt = o;
      const p = o.pad || {};
      pad.l = p.l || 0;
      pad.t = p.t || 0;
      pad.r = p.r || 0;
      pad.b = p.b || 0;
      if (!e) {
        cv.style.visibility = 'hidden';
        rr = null;
        return;
      }
      if (!rr) {
        rr = rect(e);
        Object.assign(pv, pad);
      }
      cv.style.visibility = 'visible';
      branche(e);
      reveil();
    };
    const rect = e => {
      const b = e.getBoundingClientRect();
      return { x: b.left, y: b.top, w: b.width, h: b.height, r: Number.parseFloat(getComputedStyle(e).borderTopLeftRadius) || 0 };
    };
    M.update = o => {
      if (o.follow && !etat.follow) hs = o.hour ?? etat.hour;
      Object.assign(etat, o);
      if (o.colors) for (const i in o.colors) if (L[i]) L[i].c.value.set(o.colors[i]);
      if (etat.flow) for (const i in L) for (let k = 0; k < L[i].n; k++) L[i].ht[k] = etat.flow(i, k, etat.hour);
      reveil();
    };
    /* Un geste fait pendant un mouvement s'ajoute à lui : il part d'où la vue allait. */
    M.zoom = f => {
      libre = true;
      const but = vol < 1 ? B0 : C;
      Object.assign(A0, C);
      Object.assign(B0, but, { d: clamp(but.d * f, 260, 62000) });
      vol = 0;
      hop = 0;
      dur = 0.45;
      reveil();
    };
    M.rotate = (a, e = 0) => {
      libre = true;
      const but = vol < 1 ? B0 : C;
      Object.assign(A0, C);
      Object.assign(B0, but, { az: but.az + a, el: clamp(but.el + e, 0.16, 1.5) });
      vol = 0;
      hop = 0;
      dur = 0.6;
      reveil();
    };
    M.flyTo = (x, y, d) => M.fly({ x, y, d: d || Math.min(C.d, 2600) });
    M.isFree = () => libre;
    M.night = () => U.uN.value;
    M.sunAt = soleil;

    let bE = null;
    function branche(e) {
      if (bE === e) return;
      bE = e;
      if (e.dataset.free === undefined) return;
      e.style.touchAction = 'none';
      e.addEventListener('pointerdown', v => {
        if (v.target.closest('button,a,input,[data-island]')) return;
        main = { x: v.clientX, y: v.clientY, r: v.button === 2 || v.shiftKey || v.ctrlKey, m: 0, id: v.pointerId };
        e.setPointerCapture(v.pointerId);
      });
      e.addEventListener('contextmenu', v => v.preventDefault());
      e.addEventListener('pointermove', v => {
        const b = rect(e);
        M.pointer = [v.clientX - b.x, v.clientY - b.y, v.clientX, v.clientY];
        if (!main) {
          M.onHover && M.onHover();
          return;
        }
        const dx = v.clientX - main.x,
          dy = v.clientY - main.y;
        main.x = v.clientX;
        main.y = v.clientY;
        main.m += Math.abs(dx) + Math.abs(dy);
        if (main.m < 4) return;
        libre = true;
        vol = 1;
        if (main.r) {
          C.az -= dx * 0.006;
          C.el = clamp(C.el + dy * 0.005, 0.16, 1.5);
        } else {
          const k = C.d * U.uPx.value,
            c = Math.cos(C.az),
            n = Math.sin(C.az),
            ax = -dx * k,
            ay = (dy * k) / Math.max(0.35, Math.sin(C.el));
          C.x = clamp(C.x + ax * c - ay * n, -21000, 21000);
          C.y = clamp(C.y + ax * n + ay * c, -21000, 21000);
        }
        Object.assign(B0, C);
        M.onMove && M.onMove();
        reveil();
      });
      const fin = v => {
        if (main && main.m < 5) {
          const b = rect(e);
          M.onClick && M.onClick(v.clientX - b.x, v.clientY - b.y);
        }
        main = null;
      };
      e.addEventListener('pointerup', fin);
      e.addEventListener('pointercancel', () => (main = null));
      e.addEventListener('pointerleave', () => {
        M.pointer = null;
        M.onHover && M.onHover();
      });
      e.addEventListener(
        'wheel',
        v => {
          if (v.target.closest('[data-island]')) return;
          v.preventDefault();
          libre = true;
          vol = 1;
          const f = Math.exp(clamp(v.deltaY, -160, 160) * 0.0016);
          C.d = clamp(C.d * f, 260, 62000);
          Object.assign(B0, C);
          M.onMove && M.onMove();
          reveil();
        },
        { passive: false },
      );
    }

    const tg = new T.Vector3(),
      p3 = new T.Vector3();
    function place() {
      const t = tg.set(C.x * 0.01, alt(C.x, C.y) * EXA * 0.01, -C.y * 0.01),
        r = C.d * 0.01,
        ce = Math.cos(C.el);
      cam.position.set(t.x + Math.sin(C.az) * ce * r, t.y + Math.sin(C.el) * r, t.z + Math.cos(C.az) * ce * r);
      const sol = alt(cam.position.x * 100, -cam.position.z * 100) * EXA * 0.01 + 0.25;
      if (cam.position.y < sol) cam.position.y = sol;
      cam.near = Math.max(0.05, r * 0.03);
      cam.far = 2000;
      cam.lookAt(t);
    }
    function detail() {
      const lim = 1.5 / M.q,
        pers = U.uPx.value,
        cp = cam.position;
      const dt = p => Math.max(0.6, p.distanceTo(cp) - 12);
      for (const t of tuiles.boites) {
        const z = dt(t.p) * 100 * pers * lim,
          th = z * z;
        let a = 0,
          b = t.c;
        if (t.a[0] < th) b = 0;
        else
          while (a < b) {
            const m = (a + b) >> 1;
            t.a[m] >= th ? (a = m + 1) : (b = m);
          }
        t.m.geometry.instanceCount = b;
        t.m.visible = b > 0;
      }
      for (const t of tuiles.blocs) {
        const z = dt(t.p) * 100 * pers * lim,
          th = z * z;
        let a = 0,
          b = t.a.length;
        if (t.a[0] < th) b = 0;
        else
          while (a < b) {
            const m = (a + b) >> 1;
            t.a[m] >= th ? (a = m + 1) : (b = m);
          }
        t.m.visible = b > 0;
        t.m.geometry.setDrawRange(0, b ? t.ends[b - 1] : 0);
      }
      for (const t of tuiles.rues) t.m.visible = dt(t.p) * 100 * pers < 15 * M.q;
      for (const t of tuiles.arbres) {
        const m = dt(t.p) * 100 * pers;
        t.m.visible = m < 5.5 * M.q;
        t.m.geometry.instanceCount = Math.ceil(t.c * clamp(1.25 - m / 5.5, 0.12, 1));
      }
    }
    function ombre(dt) {
      const ok = C.d < 9000 && uJ.el > 0.04 && M.q > 0.55;
      if (sun.castShadow !== ok) {
        sun.castShadow = ok;
        sig = '';
      }
      if (!ok) return;
      const S = clamp(C.d * 0.0085, 4.5, 60),
        o = tg,
        k = Math.round((o.x / S) * 7) + ',' + Math.round((o.z / S) * 7) + ',' + S.toFixed(0) + ',' + hs.toFixed(2) + ',' + tuiles.blocs.length;
      ombreT += dt;
      if (k === sig && !(C.d < 2600 && ombreT > 0.05)) return;
      sig = k;
      ombreT = 0;
      sun.target.position.copy(o);
      sun.position.copy(o).addScaledVector(U.uSun.value, 160);
      const c = sun.shadow.camera;
      c.left = c.bottom = -S;
      c.right = c.top = S;
      c.near = 40;
      c.far = 280;
      c.updateProjectionMatrix();
      sun.shadow.normalBias = S * 0.0016;
      gl.shadowMap.needsUpdate = true;
    }
    let uJ = { el: 1 };
    let defil = scrollY;
    function tick(dt) {
      now += dt;
      U.uT.value = now;
      if (!M.ready || !el || !el.isConnected) return;
      M.buildMore(M.paused ? 1e9 : 7);
      /* Le cadre glisse d'un écran à l'autre */
      const dy0 = scrollY - defil;
      defil = scrollY;
      rr.y -= dy0;
      const g = rect(el),
        f = still.matches || M.paused ? 1 : 1 - Math.exp(-dt * 9),
        glisse = opt.sticky && Math.abs(rr.w - g.w) < 2 && Math.abs(rr.h - g.h) < 2;
      for (const k of ['x', 'y', 'w', 'h', 'r']) rr[k] = glisse || Math.abs(g[k] - rr[k]) < 0.4 ? g[k] : rr[k] + (g[k] - rr[k]) * f;
      const nw = innerWidth,
        nh = innerHeight,
        dp = Math.min(M.dpr || devicePixelRatio || 1, 2) * Math.min(1, 0.62 + M.q * 0.38);
      if (nw !== W || nh !== Hh || Math.abs(gl.getPixelRatio() - dp) > 0.01) {
        W = nw;
        Hh = nh;
        gl.setPixelRatio(dp);
        gl.setSize(W, Hh, false);
        cv.style.width = W + 'px';
        cv.style.height = Hh + 'px';
      }
      if (rr.y > Hh || rr.y + rr.h < 0 || rr.w < 4 || rr.h < 4) {
        cv.style.clipPath = 'inset(100%)';
        return;
      }
      cv.style.clipPath = `inset(${Math.max(0, rr.y).toFixed(1)}px ${Math.max(0, W - rr.x - rr.w).toFixed(1)}px ${Math.max(0, Hh - rr.y - rr.h).toFixed(1)}px ${Math.max(0, rr.x).toFixed(1)}px round ${rr.r.toFixed(1)}px)`;
      if (vol < 1) {
        vol = Math.min(1, vol + dt / dur);
        const t = doux(vol);
        C.x = mix(A0.x, B0.x, t);
        C.y = mix(A0.y, B0.y, t);
        C.d = Math.exp(mix(Math.log(A0.d), Math.log(B0.d), t)) + hop * Math.sin(Math.PI * t);
        C.az = mix(A0.az, B0.az, t);
        C.el = mix(A0.el, B0.el, t);
      } else if (opt.drift && !still.matches && !main && !libre) {
        C.az += dt * opt.drift;
        B0.az = C.az;
      }
      if (etat.follow && veh) {
        const p = veh.locate(etat.follow);
        if (p) {
          const k = vol < 1 ? 1 : Math.min(1, dt * 5);
          if (vol < 1) {
            B0.x = p.x;
            B0.y = p.y;
          } else {
            C.x += (p.x - C.x) * k;
            C.y += (p.y - C.y) * k;
            if (!libre) {
              C.az += angle(C.az, p.az + 0.55) * Math.min(1, dt * 0.5);
            }
            Object.assign(B0, C);
          }
        }
      }
      for (const k in pad) pv[k] = Math.abs(pad[k] - pv[k]) < 0.4 ? pad[k] : pv[k] + (pad[k] - pv[k]) * f;
      cam.aspect = rr.w / rr.h;
      cam.fov = FOV * (cam.aspect < 1 ? Math.min(1.5, 1 / Math.sqrt(cam.aspect)) : 1);
      const dx = (pv.r - pv.l) / 2,
        dy = (pv.b - pv.t) / 2;
      if (dx || dy) cam.setViewOffset(rr.w, rr.h, dx, dy, rr.w, rr.h);
      else cam.clearViewOffset();
      place();
      cam.updateProjectionMatrix();
      cam.updateMatrixWorld();
      U.uPx.value = (2 * Math.tan((cam.fov * Math.PI) / 360)) / rr.h;
      mpp = C.d * U.uPx.value;
      M.metersPerPixel = mpp;
      hs = hs === null || still.matches || M.paused ? etat.hour : hs + (etat.hour - hs) * Math.min(1, dt * 6);
      uJ = ciel(hs, U, sun, hemi);
      U.uBr.value = clamp(0.36 / (C.d * 0.01 + 60), 0.0006, 0.0034) * (opt.haze || 1);
      U.uGris.value += ((etat.grey || 0) - U.uGris.value) * (M.paused ? 1 : Math.min(1, dt * 4));
      M.dome.position.copy(cam.position);
      M.dome.updateMatrixWorld();
      /* Lignes */
      rideau += ((etat.curtain ? 1 : 0) - rideau) * (still.matches || M.paused ? 1 : Math.min(1, dt * 4));
      const mo = etat.mode;
      for (const id in L) {
        const l = L[id],
          me = etat.follow ? veh.locate(etat.follow)?.line : etat.focus,
          md = l.mode;
        l.off = (mo && mo !== md && me !== id) || etat.hidden?.includes(id);
        const k = l.off ? 0 : me && me !== id ? 0.12 : 1;
        l.k.value += (k - l.k.value) * (M.paused || still.matches ? 1 : Math.min(1, dt * 6));
        const v = etat.network !== false;
        l.m.visible = l.x.visible = v;
        l.x.visible = v && l.k.value > 0.5;
        l.st.visible = v && l.k.value > 0.4;
        l.r.visible = rideau > 0.02 && l.k.value > 0.15 && v;
        if (l.r.visible) {
          let ch = false;
          for (let i = 0; i < l.n; i++) {
            const z = l.ht[i] * rideau * l.k.value,
              q = l.h[i] + (z - l.h[i]) * (M.paused || still.matches ? 1 : Math.min(1, dt * 7));
            if (Math.abs(q - l.h[i]) > 0.3) ch = true;
            l.h[i] = q;
          }
          if (ch || !l.fait) {
            l.monte();
            l.fait = true;
          }
        }
      }
      veh && veh.tick(dt, { ...etat, hs, mpp, night: U.uN.value, curtain: rideau > 0.5 });
      detail();
      ombre(dt);
      M.onFrame && M.onFrame(dt);
      const vy = Hh - rr.y - rr.h;
      gl.setScissorTest(true);
      gl.setViewport(rr.x, vy, rr.w, rr.h);
      gl.setScissor(Math.max(0, rr.x), Math.max(0, vy), rr.w, rr.h);
      gl.clear();
      gl.render(s, cam);
    }
    M.project = (x, y, h = 0) => {
      p3.copy(V3(x, y, h)).project(cam);
      return [((p3.x + 1) / 2) * rr.w, ((1 - p3.y) / 2) * rr.h, p3.z < 1];
    };
    M.ground = (px, py) => {
      const v = new T.Vector3((px / rr.w) * 2 - 1, 1 - (py / rr.h) * 2, 0.5).unproject(cam).sub(cam.position),
        t = (tg.y - cam.position.y) / v.y;
      return t > 0 ? [(cam.position.x + v.x * t) * 100, -(cam.position.z + v.z * t) * 100] : null;
    };
    M.frame = () => rr;
    M.hit = (x, y) => (veh ? veh.hit(x, y, M.project) : null);
    M.locate = id => veh?.locate(id) ?? null;
    M.pads = p => Object.assign(pad, p);
    /* Si l'appareil peine, on allège la définition. Sans accélération graphique (plus de 200 ms par image, sans répit), on passe aux vues fixes. */
    let lourd = 0,
      nLourd = 0,
      perdu = 0;
    M.giveUp = () => {
      if (!M.supported) return;
      M.supported = false;
      cancelAnimationFrame(raf);
      raf = -1;
      el = null;
      gl.domElement.remove();
      gl.dispose();
      M.onFailure && M.onFailure(true);
    };
    gl.domElement.addEventListener('webglcontextlost', () => {
      perdu = setTimeout(M.giveUp, 5000);
    });
    gl.domElement.addEventListener('webglcontextrestored', () => {
      clearTimeout(perdu);
      gl.shadowMap.needsUpdate = true;
    });
    function qualite(ms) {
      if (ms > 200) {
        lourd += Math.min(ms, 1500);
        if (++nLourd > 4 && lourd > 3000) {
          nLourd = lourd = 0;
          if (M.q > 0.4) M.q = 0.4;
          else M.giveUp();
        }
        return;
      }
      nLourd = lourd = 0;
      if (opt.fps) return;
      lent = lent * 0.94 + ms * 0.06;
      if (++vu > 70) {
        if (lent > 30 && M.q > 0.4) {
          M.q = Math.max(0.4, M.q - 0.2);
          vu = 0;
        } else if (lent < 14 && M.q < 1 && vu > 600) {
          M.q = Math.min(1, M.q + 0.1);
          vu = 0;
        }
      }
    }
    const glisse0 = () => {
      const g = rect(el);
      return Math.abs(g.x - rr.x) + Math.abs(g.y - rr.y) + Math.abs(g.w - rr.w) + Math.abs(g.h - rr.h) > 1;
    };
    function boucle(t) {
      /* Aucun cadre à l'écran : la boucle s'arrête, le prochain cadre la relance. */
      if (!el) {
        raf = 0;
        return;
      }
      raf = requestAnimationFrame(boucle);
      if (M.paused || document.hidden) {
        last = t;
        return;
      }
      if (opt.fps && vol >= 1 && t - last < 1000 / opt.fps && !glisse0()) return;
      const ms = t - last;
      last = t;
      qualite(ms - (opt.fps ? 1000 / opt.fps : 0));
      if (!M.supported) return;
      tick(Math.min(opt.fps ? 0.2 : 0.05, ms / 1000));
    }
    function reveil() {
      if (!raf) {
        last = performance.now();
        raf = requestAnimationFrame(boucle);
      }
    }
    M.step = (dt, n = 1) => {
      for (let i = 0; i < n; i++) tick(dt);
    };
    M.scene = s;
    M.camera = cam;
    M.gl = gl;
    M.state = etat;
    M.settle = () => {
      Object.assign(C, B0);
      vol = 1;
      Object.assign(pv, pad);
      if (el) rr = rect(el);
    };
  }
  return M;
}
