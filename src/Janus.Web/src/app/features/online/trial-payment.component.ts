import { ChangeDetectionStrategy, Component, OnInit, inject, input, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { Router } from '@angular/router';
import { OnlineApiService } from '../../core/services/online-api.service';
import { apiErrorMessage } from '../../core/utils/api-errors';
import { formatMoney } from '../../core/utils/format';
import { Reading } from '../../core/utils/reading';

/** Page de paiement d'essai, en développement seulement. Elle ne demande aucun numéro de carte et le dit : rien n'est débité. */
@Component({
  selector: 'app-trial-payment',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <main class="sheet-page">
      <p class="notice warn"><span><b>Essai.</b> Aucun argent n'est débité, et aucun numéro de carte n'est demandé.</span></p>
      <h1>Paiement simulé</h1>
      @if (payment.error() || error()) {
        <p class="notice bad" role="alert">{{ payment.error() || error() }}</p>
      }
      @if (payment.value(); as asked) {
        <p class="amount" id="amount">{{ money(asked.amountMillimes) }}</p>
        <div class="choices">
          <button type="button" class="btn btn-primary btn-lg" id="payMobile" [disabled]="busy()" (click)="answer(true, 'MOBILE')">Payer comme avec D17</button>
          <button type="button" class="btn btn-primary btn-lg" id="payCard" [disabled]="busy()" (click)="answer(true, 'CARD')">Payer comme avec une carte bancaire</button>
          <button type="button" class="btn btn-lg" id="payRefuse" [disabled]="busy()" (click)="answer(false, 'UNKNOWN')">Refuser le paiement</button>
        </div>
      }
    </main>
  `,
  styleUrl: './online.shared.css'
})
export class TrialPaymentComponent implements OnInit {
  private readonly api = inject(OnlineApiService);
  private readonly router = inject(Router);

  /** Référence du paiement, dans l'adresse. */
  readonly id = input.required<string>();
  readonly money = formatMoney;
  readonly payment = new Reading<{ amountMillimes: number; status: string }>();
  readonly busy = signal(false);
  readonly error = signal('');

  ngOnInit(): void {
    void this.payment.load(this.api.simulatedPayment(this.id()));
  }

  async answer(paid: boolean, method: string): Promise<void> {
    this.busy.set(true);
    try {
      await firstValueFrom(this.api.answerSimulatedPayment(this.id(), paid, method));
      await this.router.navigateByUrl('/voyageur/abonnement?paiement=retour');
    } catch (error) {
      this.error.set(apiErrorMessage(error));
      this.busy.set(false);
    }
  }
}
