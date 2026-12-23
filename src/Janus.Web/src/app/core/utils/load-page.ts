import { DOCUMENT, InjectionToken, inject } from '@angular/core';

/** Charge une adresse comme le ferait le navigateur : la page repart de zéro, et sa mémoire avec elle. */
export const LOAD_PAGE = new InjectionToken<(url: string) => void>('charger une page', {
  factory: () => {
    const { location } = inject(DOCUMENT);
    return url => location.assign(url);
  }
});
