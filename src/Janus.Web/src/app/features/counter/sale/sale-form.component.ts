import { ChangeDetectionStrategy, Component, OnDestroy, computed, effect, inject, signal } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { FormsModule } from '@angular/forms';
import { Subscription } from 'rxjs';
import { CounterApiService } from '../../../core/services/counter-api.service';
import { NotificationService } from '../../../core/services/notification.service';
import { SaleRequest } from '../../../core/models/counter.model';
import { addDays, formatDay } from '../../../core/utils/service-day';
import { MillimesPipe } from '../../../shared/pipes/millimes.pipe';
import { counterErrorMessage, refusalMessage } from '../shared/counter-messages';
import { CounterStore } from '../shared/counter-store';

/** Devis affiché : exactement ce que la vente enverra. */
interface DisplayedQuote {
  sale: SaleRequest;
  firstDay: string;
  truncated: boolean;
}

/**
 * Vente d'un abonnement : devis, puis confirmation aux valeurs du devis. Changer de carte, de produit ou de journée efface le
 * devis, et un devis ne sert qu'à une seule vente.
 */
@Component({
  selector: 'app-sale-form',
  standalone: true,
  imports: [FormsModule, MillimesPipe],
  changeDetection: ChangeDetectionStrategy.Eager,
  templateUrl: './sale-form.component.html',
  styleUrls: ['../../referential/shared/referential.shared.css']
})
export class SaleFormComponent implements OnDestroy {
  private readonly api = inject(CounterApiService);
  private readonly notification = inject(NotificationService);
  readonly store = inject(CounterStore);

  readonly chosenProduct = signal<string | null>(null);
  readonly firstDay = signal('');
  readonly quote = signal<DisplayedQuote | null>(null);
  readonly quoting = signal(false);
  readonly error = signal<string | null>(null);
  readonly formatDay = formatDay;
  readonly minDay = computed(() => this.store.catalog()!.serviceDay);
  readonly maxDay = computed(() => addDays(this.minDay(), 30));

  /** Produits vendus au profil de la carte, d'après la grille en vigueur. */
  readonly products = computed(() => {
    const { products, grid } = this.store.catalog()!;
    const profileCode = this.store.card()?.profile.profileCode;
    const sold = new Set((grid?.prices ?? []).filter(p => p.profileCode === profileCode).map(p => p.productCode));
    return products.filter(p => sold.has(p.code));
  });
  readonly product = computed(() => this.products().find(p => p.code === this.chosenProduct()) ?? this.products().at(0) ?? null);

  private quoteReading?: Subscription;

  constructor() {
    effect(() => {
      this.store.card();
      this.dropQuote();
    });
  }

  ngOnDestroy(): void {
    this.quoteReading?.unsubscribe();
  }

  chooseProduct(code: string): void {
    this.chosenProduct.set(code);
    this.dropQuote();
    this.error.set(null);
  }

  chooseDay(day: string): void {
    this.firstDay.set(day);
    this.dropQuote();
    this.error.set(null);
  }

  askQuote(): void {
    const card = this.store.card();
    const product = this.product();
    if (!card || !product || this.store.locked()) return;
    this.dropQuote();
    this.error.set(null);
    this.quoting.set(true);
    const request = { cardUid: card.cardUid, productCode: product.code, firstServiceDay: this.firstDay() || null };
    this.quoteReading = this.api.quote(request).subscribe({
      next: quote => {
        this.quoting.set(false);
        if (!quote.isAllowed || quote.amountMillimes === null || !quote.firstServiceDay || !quote.lastServiceDay) {
          this.error.set(refusalMessage(quote.refusal));
          return;
        }
        this.quote.set({
          sale: { ...request, expectedAmountMillimes: quote.amountMillimes, expectedLastServiceDay: quote.lastServiceDay },
          firstDay: quote.firstServiceDay,
          truncated: quote.truncatedByProfile
        });
      },
      error: (error: HttpErrorResponse) => {
        this.quoting.set(false);
        this.error.set(counterErrorMessage(error));
      }
    });
  }

  sell(): void {
    const quote = this.quote();
    if (!quote || this.store.locked()) return;
    const { sale } = quote;
    this.dropQuote();
    this.store.write('SUBSCRIPTION', sale, request => this.api.sell(request)).subscribe(result => {
      if (!result.done) {
        this.error.set(result.message);
        return;
      }
      this.firstDay.set('');
      this.notification.success('Abonnement vendu', `Vente n° ${result.saleNumber}, carte ${sale.cardUid}.`);
    });
  }

  private dropQuote(): void {
    this.quoteReading?.unsubscribe();
    this.quoting.set(false);
    this.quote.set(null);
  }
}
