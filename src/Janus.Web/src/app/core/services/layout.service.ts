import { Injectable, signal } from '@angular/core';

/** Cadre de l'application : un écran peut demander toute la page, sans le menu ni l'en-tête techniques. */
@Injectable({
  providedIn: 'root'
})
export class LayoutService {
  readonly fullPage = signal(false);
}
