import { AfterViewInit, ChangeDetectionStrategy, Component, ElementRef, inject, viewChild } from '@angular/core';
import { CounterFlow } from '../shared/counter-flow';
import { CounterStore } from '../shared/counter-store';
import { writeLabel } from '../shared/counter-messages';
import { IconComponent } from '../shared/icon.component';

/** La réponse s'est perdue : aucune autre opération avant de savoir si celle-ci est enregistrée. */
@Component({
  selector: 'app-unverified-screen',
  standalone: true,
  imports: [IconComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="page stack" id="unverified" role="alert">
      <app-icon name="warning" [size]="88" [weight]="1.5"></app-icon>
      <h1 #title tabindex="-1">{{ ['SUBSCRIPTION', 'REPLACEMENT'].includes(store.unverified()!.type) ? 'N\\'encaissez pas une deuxième fois' : 'Ne recommencez pas' }}</h1>
      <p class="lead">La connexion s'est coupée pendant l'opération « {{ writeLabel(store.unverified()!.type) }} ». On ne sait pas encore si elle est enregistrée. Laissez la carte sur le lecteur et vérifiez.</p>
      @if (flow.error()) { <p class="note bad" id="verifyError">{{ flow.error() }}</p> }
      <p class="note warn">Rien d'autre n'est possible avant cette vérification.</p>
      <div><button type="button" class="big main" id="verify" [disabled]="store.busy()" (click)="flow.verify()">{{ store.busy() ? 'Vérification…' : 'Vérifier' }}</button></div>
    </div>
  `,
  styleUrl: '../shared/counter.shared.css',
  styles: `
    .page { max-width: 860px; margin: 0 auto; padding: 48px 32px; }
    .lead { font-size: 1.3125rem; }
    app-icon { color: var(--color-warning-text); }
  `
})
export class UnverifiedScreenComponent implements AfterViewInit {
  readonly flow = inject(CounterFlow);
  readonly store = inject(CounterStore);
  private readonly title = viewChild.required<ElementRef<HTMLElement>>('title');
  readonly writeLabel = writeLabel;

  ngAfterViewInit(): void {
    this.title().nativeElement.focus();
  }
}
