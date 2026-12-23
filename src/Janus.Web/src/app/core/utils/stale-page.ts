import { DOCUMENT, inject } from '@angular/core';
import { NavigationError } from '@angular/router';

const KEY = 'janus.reloaded-for';

/**
 * Après une mise à jour du site, une page restée ouverte demande des morceaux de l'ancienne version, qui n'existent
 * plus. La page demandée est alors rechargée en entier, une seule fois : une vraie panne ne tourne pas en boucle.
 */
export function reloadStalePage(error: NavigationError): void {
  const text = error.error instanceof Error ? error.error.message : '';
  if (!/dynamically imported module|module script failed/i.test(text)) return;
  const page = inject(DOCUMENT).defaultView!;
  if (page.sessionStorage.getItem(KEY) === error.url) return;
  page.sessionStorage.setItem(KEY, error.url);
  page.location.assign(error.url);
}
