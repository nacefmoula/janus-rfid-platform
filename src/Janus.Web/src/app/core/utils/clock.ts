import { InjectionToken } from '@angular/core';

/** L'heure de l'appareil. Les tests en donnent une autre : un écran ne doit pas changer de résultat selon l'heure où on l'essaie. */
export const CLOCK = new InjectionToken<() => Date>('CLOCK', { providedIn: 'root', factory: () => () => new Date() });
