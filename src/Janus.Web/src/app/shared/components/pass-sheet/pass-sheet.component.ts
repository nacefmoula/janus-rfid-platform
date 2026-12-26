import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { ApplicationReview } from '../../../core/models/online.model';
import { formatDay } from '../../../core/utils/service-day';
import { QrComponent } from '../qr/qr.component';

/** Titre papier : ce qui est imprimé, et rien d'autre. */
export interface PassSheet {
  readonly name: string;
  readonly productName: string;
  readonly firstDay: string;
  readonly lastDay: string;
  /** Texte signé du code. */
  readonly ticket: string;
  /** Adresse de la photo dans la page. */
  readonly photo: string;
}

/** Feuille d'un dossier délivré. */
export const sheetOf = ({ firstName, lastName, application }: ApplicationReview, ticket: string, photo: string): PassSheet => ({
  name: `${firstName} ${lastName}`, productName: application.productName, firstDay: application.firstServiceDay!, lastDay: application.lastServiceDay!, ticket, photo
});

/** Feuille d'un titre, prête à imprimer. Le reste de la page se cache à l'impression. */
@Component({
  selector: 'app-pass-sheet',
  imports: [QrComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <section class="panel paper" aria-label="Titre à imprimer">
      <div class="paper-actions">
        <button type="button" class="btn btn-primary" id="sendToPrinter" (click)="print()">Imprimer</button>
        <button type="button" class="btn" id="closeSheet" (click)="closed.emit()">Fermer la feuille</button>
      </div>
      <div class="paper-title">
        <img [src]="sheet().photo" alt="Photo du voyageur" />
        <div>
          <h2>{{ sheet().name }}</h2>
          <p>{{ sheet().productName }}</p>
          <p><b>Du {{ day(sheet().firstDay) }} au {{ day(sheet().lastDay) }}</b></p>
          <p>Titre personnel, valable avec la photo. Une copie ne sert à personne d'autre.</p>
        </div>
        <app-qr [text]="sheet().ticket" label="Code du titre, à montrer au contrôleur" />
      </div>
    </section>
  `,
  styleUrl: './pass-sheet.component.css'
})
export class PassSheetComponent {
  readonly sheet = input.required<PassSheet>();
  readonly closed = output();
  readonly day = formatDay;

  print(): void {
    window.print();
  }
}
