import { ChangeDetectionStrategy, Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { FormsModule } from '@angular/forms';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Observable, catchError, finalize, map, of, switchMap, throwError } from 'rxjs';
import { CounterApiService } from '../../../core/services/counter-api.service';
import { HolderSearchResult, KnownCard } from '../../../core/models/counter.model';
import { formatDay } from '../../../core/utils/service-day';
import { ChoiceComponent } from '../shared/choice.component';
import { cardNumber, counterErrorMessage, parseCardNumber } from '../shared/counter-messages';
import { COUNTER_ORGANIZATION, CounterStore } from '../shared/counter-store';
import { IconComponent } from '../../../shared/components/icon/icon.component';
import { fullName } from '../shared/labels';
import { LossFlow, lostCardDetail } from '../shared/loss-flow';
import { StepComponent } from '../shared/step.component';
import { PendingSalesComponent } from './pending-sales.component';

/** Retrouver la carte perdue : par le nom du client, ou par le numéro que le client a noté. */
@Component({
  selector: 'app-lost-card-step',
  standalone: true,
  imports: [ChoiceComponent, FormsModule, IconComponent, PendingSalesComponent, StepComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <app-step heading="Quelle carte est perdue ou volée&nbsp;?" [primary]="primary()" [disabled]="blocked()" [problem]="error() || store.holderError()" (confirmed)="act()">
      <div class="choices" id="lookup">
        <app-choice label="Avec le nom du client" detail="La carte est à son nom" [selected]="byName() === true" (chosen)="lookUp(true)"></app-choice>
        <app-choice label="Avec le numéro de la carte" detail="Carte sans nom : le client l'a noté" [selected]="byName() === false" (chosen)="lookUp(false)"></app-choice>
      </div>
      @if (byName() === true) {
        <div class="row">
          <label class="field">Nom
            <input id="lostName" maxlength="64" autocomplete="off" [ngModel]="lastName()" (ngModelChange)="lastName.set($event); forget()" />
          </label>
          <label class="field">Date de naissance (facultatif)
            <input id="lostBirthDate" type="date" autocomplete="off" [ngModel]="birthDate()" (ngModelChange)="birthDate.set($event); forget()" />
          </label>
        </div>
        @if (people(); as r) {
          <div class="stack" id="people">
            @if (r.totalCount > r.items.length) { <p class="note warn">{{ r.items.length }} personnes affichées sur {{ r.totalCount }} : ajoutez la date de naissance.</p> }
            <div class="choices">
              @for (s of r.items; track s.id) {
                <app-choice [label]="s.firstName + ' ' + s.lastName" [detail]="'Date de naissance : ' + formatDay(s.birthDate)" [disabled]="busy()" (chosen)="openClient(s.id)"></app-choice>
              } @empty { <p class="note" role="status">Personne à ce nom. Vérifiez l'orthographe, ou cherchez avec le numéro de la carte.</p> }
            </div>
          </div>
        }
      } @else if (byName() === false) {
        <label class="field">Numéro de la carte
          <input id="lostNumber" maxlength="30" autocomplete="off" autocapitalize="characters" [ngModel]="number()" (ngModelChange)="number.set($event); forget()" />
        </label>
        <p class="muted" id="noNumber">Sans nom ni numéro, la carte ne peut pas être retrouvée : ni déclaration ni remplacement ne sont possibles.</p>
      }
      @if (cards(); as list) {
        <div class="stack" id="lostCards">
          <h2 role="status">{{ store.holder() ? 'Cartes au nom de ' + fullName(store.holder()!) : 'Carte trouvée' }}</h2>
          <div class="choices">
            @for (c of list; track c.cardUid) {
              <app-choice [label]="'Carte n° ' + cardNumber(c.cardUid)" [detail]="detail(c)" [selected]="c === loss.lost()" [disabled]="!usable(c)" (chosen)="loss.choose(c)"></app-choice>
            } @empty { <p class="note">Aucune carte à son nom n'est connue. Cherchez avec le numéro de la carte.</p> }
          </div>
        </div>
      }
      <app-pending-sales></app-pending-sales>
      @if (loss.lost()?.state === 'USABLE') {
        <p class="note"><app-icon name="card"></app-icon><span>Vérifiez avec le client que c'est bien cette carte.</span></p>
      }
    </app-step>
  `,
  styleUrl: '../shared/counter.shared.css'
})
export class LostCardStepComponent {
  private readonly api = inject(CounterApiService);
  private readonly destroyRef = inject(DestroyRef);
  readonly store = inject(CounterStore);
  readonly loss = inject(LossFlow);

  readonly byName = signal<boolean | null>(null);
  readonly lastName = signal('');
  readonly birthDate = signal('');
  readonly number = signal('');
  readonly people = signal<HolderSearchResult | null>(null);
  readonly cards = signal<KnownCard[] | null>(null);
  /** Client de la carte trouvée : son nom est montré avant de déclarer. */
  readonly holderId = signal<number | null>(null);
  readonly busy = signal(false);
  readonly error = signal<string | null>(null);
  readonly formatDay = formatDay;
  readonly fullName = fullName;
  readonly cardNumber = cardNumber;

  readonly primary = computed(() => {
    const lost = this.loss.lost();
    if (lost) return lost.state === 'USABLE' ? 'Continuer' : this.ready(lost) ? 'Reprendre le remplacement' : 'Remplacer cette carte';
    if (this.cards()) return 'Continuer';
    return this.byName() === false ? 'Chercher la carte' : 'Chercher le client';
  });
  readonly blocked = computed(() => this.busy() || (this.holderId() !== null && !this.store.holder()) || this.byName() === null || (this.cards() !== null && !this.loss.lost())
    || (this.people() !== null && !this.cards()));

  constructor() {
    // Retour depuis la déclaration : on cherche de nouveau.
    this.loss.choose(null);
    this.store.closeHolder();
  }

  lookUp(byName: boolean): void {
    this.byName.set(byName);
    this.forget();
  }

  /** Une autre saisie : ce qui a été trouvé ne vaut plus. */
  forget(): void {
    this.people.set(null);
    this.cards.set(null);
    this.holderId.set(null);
    this.error.set(null);
    this.loss.choose(null);
    this.store.closeHolder();
  }

  act(): void {
    const lost = this.loss.lost();
    if (!lost) return this.byName() ? this.searchClient() : this.searchCard();
    if (lost.state === 'USABLE') this.loss.flow.next();
    else this.loss.open(lost.cardUid);
  }

  openClient(id: number): void {
    this.send(this.api.getHolderCards(COUNTER_ORGANIZATION, id), cards => {
      this.people.set(null);
      this.showHolder(id);
      this.cards.set(cards);
    });
  }

  detail(card: KnownCard): string {
    return lostCardDetail(card, this.ready(card));
  }

  /** À déclarer, à remplacer, ou à terminer. */
  usable(card: KnownCard): boolean {
    return card.state === 'USABLE' || (card.state !== 'BLOCKED' && (!card.replacementCardUid || this.ready(card)));
  }

  private showHolder(id: number): void {
    this.holderId.set(id);
    this.store.openHolder(id);
  }

  private ready(card: KnownCard): boolean {
    return this.store.readyReplacements().some(r => r.lostCardUid === card.cardUid);
  }

  private searchClient(): void {
    const name = this.lastName().trim();
    if (name.length < 2) {
      this.error.set('Saisissez au moins 2 lettres du nom.');
      return;
    }
    this.send(this.api.searchHolders(COUNTER_ORGANIZATION, name, this.birthDate() || null), people => this.people.set(people));
  }

  private searchCard(): void {
    const uid = parseCardNumber(this.number());
    if (!uid) {
      this.error.set('Un numéro de carte a de 8 à 20 caractères : des chiffres et des lettres de A à F.');
      return;
    }
    const found = this.api.getCardStatus(uid).pipe(
      switchMap(({ status }) => status === 'Active' ? of<KnownCard>({ cardUid: uid, state: 'USABLE', replacementCardUid: null }) : this.stopped(uid)),
      switchMap(card => this.api.getCardHolder(uid).pipe(
        map(link => ({ card, holderId: link.holderId as number | null })),
        catchError((error: HttpErrorResponse) => error.status === 404 ? of({ card, holderId: null }) : throwError(() => error))
      ))
    );
    this.send(found, ({ card, holderId }) => {
      if (holderId) this.showHolder(holderId);
      this.cards.set([card]);
    }, uid);
  }

  /** Carte qui ne marche plus : perdue ou volée si elle a un plan de remplacement, sinon bloquée par le responsable. */
  private stopped(uid: string): Observable<KnownCard> {
    return this.api.getReplacementPlan(uid).pipe(
      map((plan): KnownCard => ({ cardUid: uid, state: plan.reason, replacementCardUid: plan.replacementCardUid })),
      catchError((error: HttpErrorResponse) => error.status === 409
        ? of<KnownCard>({ cardUid: uid, state: 'BLOCKED', replacementCardUid: null }) : throwError(() => error))
    );
  }

  private send<T>(request: Observable<T>, done: (result: T) => void, uid?: string): void {
    if (this.busy()) return;
    this.busy.set(true);
    this.error.set(null);
    request.pipe(finalize(() => this.busy.set(false)), takeUntilDestroyed(this.destroyRef)).subscribe({
      next: done,
      error: (error: HttpErrorResponse) => this.error.set(error.status === 404 && uid && this.store.cards().includes(uid)
        ? 'Cette carte a été créée ici et n\'est pas encore envoyée. Elle pourra être déclarée quand ses ventes seront envoyées.'
        : counterErrorMessage(error))
    });
  }
}
