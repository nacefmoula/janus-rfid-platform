import { ChangeDetectionStrategy, Component, effect, inject, signal, untracked } from '@angular/core';
import { RouterLink } from '@angular/router';
import { CardOpening } from '../../core/services/card-opening.service';
import { OrganizationHttp } from '../../core/services/organization-http';
import { shortCardNumber } from '../../core/utils/card-number';
import { formatMoment } from '../../core/utils/format';
import { journalAction, reasonText } from '../../core/utils/journal-texts';
import { refusalName } from '../../core/utils/refusals';
import { Listing, Page } from '../../core/utils/reading';

type Register = 'cards' | 'holders' | 'equipment' | 'accounts' | 'inspections' | 'pass-inspections' | 'referential';

interface JournalEntry {
  readonly id: number | null;
  readonly at: string;
  readonly action: string;
  readonly subject: string;
  readonly actor: string;
  readonly reason: string | null;
  /** Heure de réception d'un acte fait sans réseau et envoyé plus tard. */
  readonly receivedAt: string | null;
}

/** Qui a fait quoi, registre par registre. Rien ne s'y efface et rien ne s'y corrige. */
@Component({
  selector: 'app-journal',
  imports: [RouterLink],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="page">
      <header class="page-head">
        <h1>Journal</h1>
        <span class="spacer"></span>
        <div class="segmented" role="group" aria-label="Registre">
          @for (item of registers; track item[0]) {
            <button type="button" [attr.aria-pressed]="register() === item[0]" (click)="register.set(item[0])">{{ item[1] }}</button>
          }
        </div>
      </header>
      <section class="panel">
        @if (list.error()) {
          <p class="notice bad" role="alert">{{ list.error() }}</p>
        }
        <div class="table-container">
          <table class="data-table stack">
            <thead><tr><th>Date</th><th>Action</th><th>{{ subjects[register()] }}</th><th>Par</th><th>Motif</th></tr></thead>
            <tbody>
              @for (entry of list.items(); track $index) {
                <tr>
                  <td data-label="Date">
                    {{ moment(entry.at) }}
                    @if (entry.receivedAt) {
                      <small>reçu le {{ moment(entry.receivedAt) }}</small>
                    }
                  </td>
                  <td data-label="Action"><b>{{ action(entry.action) }}</b></td>
                  <td [attr.data-label]="subjects[register()]">
                    @switch (register()) {
                      @case ('cards') {
                        <button type="button" class="btn-link" (click)="cards.open(entry.subject)">{{ shortCard(entry.subject) }}</button>
                      }
                      @case ('holders') {
                        <a routerLink="/exploitation/clients" [queryParams]="{ client: entry.subject }">n° {{ entry.subject }}</a>
                      }
                      @default {
                        {{ entry.subject }}
                      }
                    }
                  </td>
                  <td data-label="Par">{{ entry.actor }}</td>
                  <td data-label="Motif">{{ register() === 'inspections' || register() === 'pass-inspections' ? refusal(entry.reason ?? '') : reason(entry.reason) }}</td>
                </tr>
              }
            </tbody>
          </table>
        </div>
        @if (!list.busy() && !list.items().length && !list.error()) {
          <p class="empty">Ce registre est vide.</p>
        }
        @if (list.more()) {
          <button type="button" class="btn" [disabled]="list.busy()" (click)="list.append()">Voir plus ancien</button>
        }
      </section>
    </div>
  `,
  styles: `
    .panel > .btn { margin-top: 16px; }
    td:first-child { white-space: nowrap; }
    td small { display: block; color: var(--ink-2); }
  `
})
export class JournalComponent {
  readonly cards = inject(CardOpening);
  private readonly http = inject(OrganizationHttp);

  readonly registers: readonly (readonly [Register, string])[] = [['cards', 'Cartes'], ['holders', 'Clients'], ['equipment', 'Équipements'], ['accounts', 'Comptes'], ['inspections', 'Contrôles de cartes'], ['pass-inspections', 'Contrôles de titres'], ['referential', 'Lignes et tarifs']];
  readonly subjects: Readonly<Record<Register, string>> = { cards: 'Carte', holders: 'Client', equipment: 'Équipement', accounts: 'Compte', inspections: 'Carte, ligne, arrêt', 'pass-inspections': 'Titre, ligne, arrêt', referential: 'Élément' };
  readonly register = signal<Register>('cards');
  readonly moment = formatMoment;
  readonly shortCard = shortCardNumber;
  readonly action = journalAction;
  readonly reason = reasonText;
  readonly refusal = refusalName;
  readonly list = new Listing<JournalEntry>(afterId => this.http.get<Page<JournalEntry>>(`journal/${this.register()}`, { afterId }));

  constructor() {
    effect(() => {
      this.register();
      untracked(() => void this.list.open());
    });
  }
}
