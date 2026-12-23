import { Injectable, inject } from '@angular/core';
import { Router } from '@angular/router';

/** Ouvre la fiche d'une carte depuis un autre écran. Le numéro passe par la mémoire, jamais par l'adresse : l'historique du navigateur ne le garde pas. */
@Injectable({ providedIn: 'root' })
export class CardOpening {
  private readonly router = inject(Router);
  private asked: string | null = null;

  open(uid: string): Promise<boolean> {
    this.asked = uid;
    return this.router.navigateByUrl('/exploitation/cartes');
  }

  /** Carte demandée, donnée une seule fois à l'écran qui s'ouvre. */
  take(): string | null {
    const uid = this.asked;
    this.asked = null;
    return uid;
  }
}
