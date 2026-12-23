import { CameraView } from './engine/city.js';

/** Lieu nommé sur la ville. Positions lues dans OpenStreetMap : longitude, latitude. */
export interface Place {
  readonly name: string;
  readonly lon: number;
  readonly lat: number;
}

/** Quartiers et communes ; l'importance (1 à 3) décide de l'échelle à laquelle leur nom apparaît. */
export const DISTRICTS: readonly (Place & { readonly rank: 1 | 2 | 3 })[] = [
  { name: 'Médina', lon: 10.1703, lat: 36.799, rank: 3 },
  { name: 'La Marsa', lon: 10.329, lat: 36.8805, rank: 3 },
  { name: 'Sidi Bou Saïd', lon: 10.3462, lat: 36.8707, rank: 3 },
  { name: 'Carthage', lon: 10.327, lat: 36.856, rank: 3 },
  { name: 'La Goulette', lon: 10.305, lat: 36.818, rank: 3 },
  { name: 'Le Bardo', lon: 10.139, lat: 36.8095, rank: 3 },
  { name: 'Ariana', lon: 10.193, lat: 36.8625, rank: 3 },
  { name: 'La Manouba', lon: 10.0975, lat: 36.808, rank: 3 },
  { name: 'Ben Arous', lon: 10.222, lat: 36.753, rank: 3 },
  { name: 'Radès', lon: 10.2705, lat: 36.769, rank: 3 },
  { name: 'El Mourouj', lon: 10.207, lat: 36.723, rank: 3 },
  { name: 'Gammarth', lon: 10.299, lat: 36.907, rank: 3 },
  { name: 'Hammam-Lif', lon: 10.3346, lat: 36.729, rank: 2 },
  { name: 'Les Berges du Lac', lon: 10.2373, lat: 36.836, rank: 2 },
  { name: 'El Aouina', lon: 10.262, lat: 36.8515, rank: 2 },
  { name: 'La Soukra', lon: 10.2444, lat: 36.8748, rank: 2 },
  { name: 'Ennasr', lon: 10.164, lat: 36.8614, rank: 2 },
  { name: 'El Manar', lon: 10.1566, lat: 36.8389, rank: 2 },
  { name: 'Ettadhamen', lon: 10.1061, lat: 36.8275, rank: 2 },
  { name: 'Mégrine', lon: 10.2339, lat: 36.7683, rank: 2 },
  { name: 'Ezzahra', lon: 10.308, lat: 36.7454, rank: 2 },
  { name: 'Fouchana', lon: 10.166, lat: 36.6995, rank: 2 },
  { name: 'Mghira', lon: 10.17, lat: 36.717, rank: 2 },
  { name: 'Sidi Hassine', lon: 10.1117, lat: 36.77, rank: 2 },
  { name: 'Ezzouhour', lon: 10.133, lat: 36.79, rank: 2 },
  { name: 'Raoued', lon: 10.1773, lat: 36.9441, rank: 2 },
  { name: 'Oued Ellil', lon: 10.041, lat: 36.834, rank: 2 },
  { name: 'Mnihla', lon: 10.1165, lat: 36.8576, rank: 1 },
  { name: 'Le Kram', lon: 10.317, lat: 36.833, rank: 1 },
  { name: 'La Charguia', lon: 10.209, lat: 36.842, rank: 1 },
  { name: 'El Menzah', lon: 10.175, lat: 36.845, rank: 1 },
  { name: 'El Ouardia', lon: 10.191, lat: 36.776, rank: 1 },
  { name: 'Montfleury', lon: 10.1728, lat: 36.788, rank: 1 },
  { name: 'Mellassine', lon: 10.1575, lat: 36.7965, rank: 1 },
  { name: 'Le Belvédère', lon: 10.1745, lat: 36.821, rank: 1 },
  { name: 'Bab Souika', lon: 10.1679, lat: 36.806, rank: 1 },
  { name: 'El Omrane', lon: 10.156, lat: 36.82, rank: 1 },
  { name: 'Borj Louzir', lon: 10.201, lat: 36.868, rank: 1 },
];

export const MONUMENTS: readonly (Place & { readonly height: number })[] = [
  { name: 'Mosquée Zitouna', lon: 10.1711, lat: 36.7973, height: 60 },
  { name: 'Bab el Bhar', lon: 10.1744, lat: 36.7994, height: 40 },
  { name: 'Cathédrale', lon: 10.1789, lat: 36.8004, height: 50 },
  { name: 'Horloge de l’avenue', lon: 10.1886, lat: 36.8009, height: 55 },
  { name: 'Cité de la Culture', lon: 10.1839, lat: 36.8088, height: 70 },
  { name: 'Aéroport Tunis-Carthage', lon: 10.217, lat: 36.847, height: 30 },
  { name: 'Thermes d’Antonin', lon: 10.3349, lat: 36.8546, height: 30 },
  { name: 'Colline de Byrsa', lon: 10.3236, lat: 36.8528, height: 60 },
  { name: 'Pont de Radès', lon: 10.2915, lat: 36.801, height: 60 },
  { name: 'Port de La Goulette', lon: 10.3075, lat: 36.8075, height: 20 },
  { name: 'Stade de Radès', lon: 10.2745, lat: 36.7475, height: 60 },
];

/** Eaux et relief ; `until` est l'échelle, en mètres par pixel, au-delà de laquelle le nom disparaît. */
export const WATERS: readonly (Place & { readonly until: number; readonly land?: true })[] = [
  { name: 'Golfe de Tunis', lon: 10.392, lat: 36.842, until: 60 },
  { name: 'Lac de Tunis', lon: 10.2475, lat: 36.8235, until: 34 },
  { name: 'Sebkha Séjoumi', lon: 10.156, lat: 36.755, until: 34 },
  { name: 'Sebkha Ariana', lon: 10.2385, lat: 36.915, until: 34 },
  { name: 'Djebel Boukornine', lon: 10.337, lat: 36.703, until: 34, land: true },
];

/** Lieux où la caméra sait se rendre d'un geste. */
export const DESTINATIONS: readonly (Place & Pick<Required<CameraView>, 'd' | 'az' | 'el'>)[] = [
  { name: 'Centre-ville', lon: 10.1822, lat: 36.8003, d: 1500, az: 0.9, el: 0.5 },
  { name: 'Médina', lon: 10.1712, lat: 36.7975, d: 820, az: 0.4, el: 0.5 },
  { name: 'Sidi Bou Saïd', lon: 10.3462, lat: 36.8707, d: 1250, az: 0.95, el: 0.42 },
  { name: 'Carthage', lon: 10.33, lat: 36.853, d: 1900, az: 2.0, el: 0.42 },
  { name: 'La Goulette', lon: 10.304, lat: 36.817, d: 2300, az: 2.6, el: 0.42 },
  { name: 'La Marsa', lon: 10.33, lat: 36.881, d: 1700, az: 2.4, el: 0.45 },
  { name: 'Aéroport', lon: 10.217, lat: 36.847, d: 3400, az: 0.5, el: 0.5 },
  { name: 'Le Bardo', lon: 10.139, lat: 36.808, d: 1500, az: 0.3, el: 0.5 },
];
