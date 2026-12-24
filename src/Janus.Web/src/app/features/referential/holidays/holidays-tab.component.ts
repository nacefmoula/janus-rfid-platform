import { ChangeDetectionStrategy, Component, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Observable, forkJoin, map } from 'rxjs';
import { Holiday, HolidayEvent } from '../../../core/models/referential.model';
import { ChangeFieldsComponent } from '../shared/change-fields.component';
import { checkName, checkOpenDay, checkReason, firstError } from '../shared/referential-rules';
import { ReferentialTab } from '../shared/referential-tab';
import { TabStateComponent } from '../shared/tab-state.component';

interface HolidayData {
  holidays: Holiday[];
  events: HolidayEvent[];
}

interface HolidayDraft {
  mode: 'add' | 'move' | 'remove';
  /** Jour férié à déplacer ou à retirer. */
  target: Holiday | null;
  name: string;
  day: string;
  reason: string;
}

@Component({
  selector: 'app-holidays-tab',
  standalone: true,
  imports: [DatePipe, FormsModule, ChangeFieldsComponent, TabStateComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './holidays-tab.component.html',
  styleUrls: ['../shared/referential.shared.css']
})
export class HolidaysTabComponent extends ReferentialTab<HolidayData> {
  readonly draft = signal<HolidayDraft | null>(null);

  /** Calendrier de l'année en cours et de la suivante. */
  protected override load(organization: string): Observable<HolidayData> {
    const year = Number.parseInt(this.serviceDay().slice(0, 4), 10);
    return forkJoin({
      holidays: this.api.getHolidays(organization, `${year}-01-01`, `${year + 1}-12-31`).pipe(map(calendar => calendar.holidays)),
      events: this.api.getHolidayEvents(organization).pipe(map(events => [...events].sort((a, b) => b.id - a.id)))
    });
  }

  protected override resetForm(): void {
    this.draft.set(null);
  }

  /** Un jour férié ne change que jusqu'à la veille. */
  canChange(day: string): boolean {
    return day >= this.minDay();
  }

  start(mode: HolidayDraft['mode'], target: Holiday | null = null): void {
    this.closeForm();
    this.draft.set({ mode, target, name: '', day: this.minDay(), reason: '' });
  }

  save(): void {
    const draft = this.draft();
    if (!draft || this.saving()) return;
    const error = firstError(
      draft.mode === 'add' ? checkName(draft.name, 'Nom du jour férié') : null,
      draft.mode === 'remove' ? null : checkOpenDay(draft.day, this.serviceDay()),
      draft.mode === 'move' && draft.day === draft.target?.day ? 'Le jour férié doit être déplacé vers une autre journée.' : null,
      checkReason(draft.reason)
    );
    if (error) {
      this.formError.set(error);
      return;
    }
    this.publish(this.request(draft), event => {
      const day = this.formatDay(event.day);
      if (draft.mode === 'remove') return `« ${event.name} » n'est plus férié le ${day}.`;
      return `« ${event.name} » est férié le ${day}.`;
    });
  }

  private request(draft: HolidayDraft): Observable<HolidayEvent> {
    const organization = this.organization();
    const reason = draft.reason.trim();
    if (!draft.target) return this.api.addHoliday(organization, draft.day, draft.name.trim(), reason);
    return draft.mode === 'move'
      ? this.api.moveHoliday(organization, draft.target.day, draft.day, reason)
      : this.api.removeHoliday(organization, draft.target.day, reason);
  }
}
