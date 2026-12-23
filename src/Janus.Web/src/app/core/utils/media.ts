import { DestroyRef, Signal, inject, signal } from '@angular/core';

/** Suit une condition d'affichage, par exemple `(min-width: 1000px)`. À appeler pendant la création d'un composant ou d'un service. */
export function mediaSignal(query: string): Signal<boolean> {
  const media = matchMedia(query);
  const matches = signal(media.matches);
  const update = (): void => matches.set(media.matches);
  media.addEventListener('change', update);
  inject(DestroyRef).onDestroy(() => media.removeEventListener('change', update));
  return matches.asReadonly();
}
