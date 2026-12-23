import { LineVersion } from '../../core/models/referential.model';
import { counterName } from './month-flow';

/** Arrêt où se trouve un guichet. */
export interface CounterPlace {
  readonly line: string;
  readonly stop: number;
}

const plain = (text: string): string => text.normalize('NFD').replace(/[\u0300-\u036f]/g, '').toLowerCase().trim();

/** Un guichet porte le nom de son arrêt : c'est ce qui le place sur la carte. Un guichet d'un autre nom reste dans les listes. */
export function counterPlace(label: string, lines: readonly LineVersion[]): CounterPlace | null {
  const wanted = plain(counterName(label));
  if (!wanted) return null;
  for (const same of [(name: string) => name === wanted, (name: string) => name.startsWith(wanted) || wanted.startsWith(name)]) {
    for (const line of lines) {
      const stop = line.sections.findIndex(section => same(plain(section.name)));
      if (stop >= 0) return { line: line.lineCode, stop };
    }
  }
  return null;
}
