import { ChangeDetectionStrategy, Component, effect, inject, untracked } from '@angular/core';
import { Router } from '@angular/router';
import { TillScreenComponent } from '../counter/screens/till-screen.component';
import { TillOwner } from '../counter/shared/till-owner';
import { TillStore } from '../counter/shared/till-store';
import { DeskCounter } from './desk-counter.service';

/** Caisse du guichet : l'ouvrir avant la première vente, la compter et la clôturer le soir. */
@Component({
  selector: 'app-desk-till',
  imports: [TillScreenComponent],
  providers: [{ provide: TillOwner, useExisting: DeskCounter }, TillStore],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="page">
      @if (desk.counterCode()) {
        <app-till-screen (left)="leave()" />
      } @else if (desk.ready()) {
        <p class="notice warn" id="noCounter">Aucun guichet ne vous est confié. Demandez au responsable.</p>
      }
    </div>
  `
})
export class DeskTillComponent {
  readonly desk = inject(DeskCounter);
  private readonly till = inject(TillStore);
  private readonly router = inject(Router);

  constructor() {
    void this.desk.load();
    void this.desk.readWaiting();
    effect(() => {
      if (this.desk.counterCode()) untracked(() => this.till.load());
    });
  }

  leave(): void {
    void this.router.navigateByUrl('/guichet');
  }
}
