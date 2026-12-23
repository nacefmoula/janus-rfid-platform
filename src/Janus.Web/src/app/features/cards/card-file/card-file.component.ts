import { ChangeDetectionStrategy, Component, ElementRef, effect, inject, input, output, signal, untracked, viewChild } from '@angular/core';
import { DatePipe, SlicePipe } from '@angular/common';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { TransitCard } from '../../../core/models/card.model';
import { SessionService } from '../../../core/services/session.service';
import { formatDay } from '../../../core/utils/service-day';
import { IconComponent } from '../../../shared/components/icon/icon.component';
import { MillimesPipe } from '../../../shared/pipes/millimes.pipe';
import { cardNumber } from '../../counter/shared/counter-messages';
import { fullName } from '../../counter/shared/labels';
import { hasWalletHistory } from './card-file.rules';
import { CardFileStore } from './card-file.store';
import { replacementText, saleText, stateLabel, stateText, stateTone } from './card-file.texts';
import { LossDeclarationComponent } from './loss-declaration.component';

/** Carte à modifier ; l'état d'une carte déclarée perdue ou volée ne change plus. */
export interface CardEdit {
  card: TransitCard;
  declared: boolean;
}

/** Fiche d'une carte. Affichage seulement : lectures dans `CardFileStore`, règles et textes dans leurs fichiers. */
@Component({
  selector: 'app-card-file',
  imports: [DatePipe, IconComponent, LossDeclarationComponent, MillimesPipe, SlicePipe],
  providers: [CardFileStore],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './card-file.component.html',
  styleUrl: './card-file.component.css',
  host: { '(document:keydown.escape)': 'close($event)' }
})
export class CardFileComponent {
  readonly uid = input.required<string>();
  readonly closed = output<void>();
  /** Ouvrir une autre carte : l'ancienne ou celle qui la remplace. */
  readonly opened = output<string>();
  readonly edited = output<CardEdit>();
  /** L'état de la carte a changé : la liste est à relire. */
  readonly changed = output<void>();

  readonly store = inject(CardFileStore);
  readonly session = inject(SessionService);
  readonly asking = signal(false);
  private readonly closeButton = viewChild<ElementRef<HTMLButtonElement>>('closeButton');

  readonly cardNumber = cardNumber;
  readonly formatDay = formatDay;
  readonly fullName = fullName;
  readonly hasWalletHistory = hasWalletHistory;
  readonly replacementText = replacementText;
  readonly saleText = saleText;
  readonly stateLabel = stateLabel;
  readonly stateText = stateText;
  readonly stateTone = stateTone;

  constructor() {
    effect(() => {
      const uid = this.uid();
      untracked(() => {
        this.asking.set(false);
        this.store.open(uid);
      });
    });
    // Le bouton utilisé disparaît quand une autre carte s'ouvre : le clavier reste dans la fiche.
    effect(() => {
      this.uid();
      this.closeButton()?.nativeElement.focus();
    });
    this.store.declared.pipe(takeUntilDestroyed()).subscribe(() => {
      this.asking.set(false);
      this.closeButton()?.nativeElement.focus();
      this.changed.emit();
    });
  }

  /** Pas pendant une déclaration : le responsable doit en voir l'issue. */
  close(event?: Event): void {
    if (this.store.declaring()) return;
    event?.preventDefault();
    this.closed.emit();
  }

  /** Après une modification faite ailleurs que dans la fiche. */
  reload(): void {
    this.store.open(this.uid());
  }

  edit(): void {
    const card = this.store.card();
    if (card) this.edited.emit({ card, declared: this.store.declaration() !== null });
  }
}
