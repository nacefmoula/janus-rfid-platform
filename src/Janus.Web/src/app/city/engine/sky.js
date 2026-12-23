/* Le soleil de Tunis un 22 décembre, calculé, et la lumière qui va avec. */
import { Color } from 'three';
const D = Math.PI / 180,
  PHI = 36.8 * D,
  DEC = -23.43 * D,
  MIDI = 12.29;
export const soleil = h => {
  const H = (h - MIDI) * 15 * D,
    se = Math.sin(PHI) * Math.sin(DEC) + Math.cos(PHI) * Math.cos(DEC) * Math.cos(H),
    el = Math.asin(se),
    az = Math.atan2(-Math.sin(H) * Math.cos(DEC), Math.sin(DEC) * Math.cos(PHI) - Math.cos(DEC) * Math.sin(PHI) * Math.cos(H));
  return { el, az: (az + 2 * Math.PI) % (2 * Math.PI) };
};
/* hauteur du soleil, zénith, horizon, halo, soleil, force, ambiance haute, ambiance basse, force, nuit, fenêtres */
const K = [
  [-90, '#050a18', '#0e1a33', '#13213f', '#8fa9ff', 0.42, '#465c98', '#121a30', 0.72, 1, 0.34],
  [-14, '#060c1d', '#13213f', '#22335c', '#8fa9ff', 0.42, '#4c63a4', '#141c34', 0.8, 1, 0.55],
  [-7, '#121f45', '#54507c', '#c0606a', '#9aa6ff', 0.35, '#6673ae', '#26263c', 1.15, 0.88, 0.62],
  [-2, '#2f4a86', '#d59a8c', '#ff8a52', '#ff9a6a', 0.25, '#a3aed6', '#5a5260', 1.75, 0.5, 0.55],
  [1.5, '#5b86bd', '#f4c7a0', '#ff9a4d', '#ff9c58', 1.9, '#bccbe6', '#7a6c62', 1.85, 0.2, 0.35],
  [7, '#6fa3d6', '#f3dcc2', '#ffc27a', '#ffc48c', 3.1, '#c6d8ee', '#8d8272', 1.75, 0.02, 0.1],
  [16, '#5a9bdb', '#dfe9f0', '#ffe2b8', '#ffe3bf', 3.5, '#cfe2f6', '#968f80', 1.6, 0, 0],
  [32, '#4a90d9', '#dcebf5', '#fff0d8', '#fff1dc', 3.6, '#cfe3f8', '#968f80', 1.45, 0, 0],
].map(k => k.map((v, i) => (typeof v === 'string' ? new Color(v) : v)));
export function ciel(h, U, sun, hemi) {
  const p = soleil(((h % 24) + 24) % 24),
    e = p.el / D;
  let i = 0;
  while (i < K.length - 2 && K[i + 1][0] <= e) i++;
  const a = K[i],
    b = K[i + 1],
    t = Math.min(1, Math.max(0, (e - a[0]) / (b[0] - a[0]))),
    n = j => a[j] + (b[j] - a[j]) * t;
  U.uZen.value.copy(a[1]).lerp(b[1], t);
  U.uHor.value.copy(a[2]).lerp(b[2], t);
  U.uGlow.value.copy(a[3]).lerp(b[3], t);
  sun.color.copy(a[4]).lerp(b[4], t);
  sun.intensity = n(5);
  U.uSunC.value.copy(sun.color);
  hemi.color.copy(a[6]).lerp(b[6], t);
  hemi.groundColor.copy(a[7]).lerp(b[7], t);
  hemi.intensity = n(8);
  U.uN.value = n(9);
  /* Fenêtres : pleines en soirée, rares au milieu de la nuit, un peu plus nombreuses avant l'aube. */
  const veille = h < 5 ? 0.22 : h < 6 ? 0.4 : h < 8 ? 0.8 : h < 22 ? 1 : h < 23 ? 0.75 : 0.45;
  U.uLit.value = n(10) * veille;
  const el = p.el > -0.02 ? Math.max(p.el, 0.035) : 0.9,
    az = p.el > -0.02 ? p.az : 3.6;
  sun.position.set(Math.sin(az) * Math.cos(el), Math.sin(el), -Math.cos(az) * Math.cos(el));
  U.uSun.value.set(Math.sin(p.az) * Math.cos(p.el), Math.sin(p.el), -Math.cos(p.az) * Math.cos(p.el)).normalize();
  if (p.el <= -0.02) {
    sun.target.position.set(0, 0, 0);
    sun.position.multiplyScalar(160);
  }
  if (p.el <= -0.02) {
    sun.target.updateMatrixWorld();
  } else {
    sun.target.position.set(0, 0, 0);
    sun.position.multiplyScalar(160);
    sun.target.updateMatrixWorld();
  }
  return p;
}
