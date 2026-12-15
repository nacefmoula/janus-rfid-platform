import { ChangeDetectionStrategy, Component, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Observable, map } from 'rxjs';
import { LineVersion, ReferentialStatus, SectionInput } from '../../../core/models/referential.model';
import { ChangeFieldsComponent } from '../shared/change-fields.component';
import { checkCode, checkName, checkOpenDay, checkReason, firstError, normalizeCode } from '../shared/referential-rules';
import { VersionedTab } from '../shared/referential-tab';
import { StatusBadgeComponent } from '../shared/status-badge.component';
import { TabStateComponent } from '../shared/tab-state.component';
import { VersionHistoryComponent } from '../shared/version-history.component';

interface LineDraft {
  /** 0 pour une création, sinon la dernière version publiée connue. */
  baseVersion: number;
  code: string;
  name: string;
  status: ReferentialStatus;
  sections: SectionInput[];
  effectiveFrom: string;
  reason: string;
}

const MAX_SECTIONS = 64;

@Component({
  selector: 'app-lines-tab',
  standalone: true,
  imports: [FormsModule, ChangeFieldsComponent, StatusBadgeComponent, TabStateComponent, VersionHistoryComponent],
  changeDetection: ChangeDetectionStrategy.Eager,
  templateUrl: './lines-tab.component.html',
  styleUrls: ['../shared/referential.shared.css']
})
export class LinesTabComponent extends VersionedTab<LineVersion[], LineVersion> {
  readonly draft = signal<LineDraft | null>(null);

  protected override load(organization: string, day: string): Observable<LineVersion[]> {
    return this.api.getLines(organization, day).pipe(map(result => result.lines));
  }

  protected override versionsOf(code: string): Observable<LineVersion[]> {
    return this.api.getLineVersions(this.organization(), code);
  }

  protected override resetForm(): void {
    this.draft.set(null);
  }

  startCreate(): void {
    this.closeForm();
    this.draft.set({
      baseVersion: 0, code: '', name: '', status: 'ACTIVE', sections: [{ code: '', name: '' }], effectiveFrom: this.minDay(), reason: ''
    });
  }

  startVersion(code: string): void {
    this.closeForm();
    this.readLatest(code, latest => {
      this.noticeLatest(latest);
      this.draft.set({
        baseVersion: latest.version,
        code: latest.lineCode,
        name: latest.name,
        status: latest.status,
        sections: latest.sections.map(s => ({ code: s.code, name: s.name })),
        effectiveFrom: this.proposedDay(latest),
        reason: ''
      });
    });
  }

  addSection(draft: LineDraft): void {
    if (draft.sections.length < MAX_SECTIONS) draft.sections.push({ code: '', name: '' });
  }

  removeSection(draft: LineDraft, index: number): void {
    draft.sections.splice(index, 1);
  }

  moveSection(draft: LineDraft, index: number, offset: -1 | 1): void {
    const target = index + offset;
    if (target < 0 || target >= draft.sections.length) return;
    [draft.sections[index], draft.sections[target]] = [draft.sections[target], draft.sections[index]];
  }

  save(): void {
    const draft = this.draft();
    if (!draft || this.saving()) return;
    const error = this.check(draft);
    if (error) {
      this.formError.set(error);
      return;
    }
    const code = normalizeCode(draft.code);
    const common = {
      name: draft.name.trim(),
      effectiveFrom: draft.effectiveFrom,
      // Une ligne inactive n'a aucune section : la saisie reste à l'écran, mais n'est pas envoyée.
      sections: draft.status === 'ACTIVE' ? draft.sections.map(s => ({ code: normalizeCode(s.code), name: s.name.trim() })) : [],
      reason: draft.reason.trim()
    };
    const request = draft.baseVersion === 0
      ? this.api.createLine(this.organization(), { code, ...common })
      : this.api.publishLineVersion(this.organization(), code, { baseVersion: draft.baseVersion, status: draft.status, ...common });
    this.publish(request, v => `Ligne ${v.lineCode}, version ${v.version} : effet le ${this.formatDay(v.effectiveFrom)}.`,
      () => this.readLatest(code, latest => {
        draft.baseVersion = latest.version;
        this.noticeStale(latest);
      }));
  }

  private check(draft: LineDraft): string | null {
    return firstError(
      checkCode(draft.code, 'Code de la ligne'),
      checkName(draft.name, 'Nom de la ligne'),
      draft.status === 'ACTIVE' ? this.checkSections(draft.sections) : null,
      checkOpenDay(draft.effectiveFrom, this.serviceDay()),
      checkReason(draft.reason)
    );
  }

  private checkSections(sections: SectionInput[]): string | null {
    if (sections.length === 0) return 'Une ligne active a au moins une section.';
    if (new Set(sections.map(s => normalizeCode(s.code))).size !== sections.length) return 'Un code de section apparaît deux fois dans la ligne.';
    return firstError(...sections.flatMap((s, i) => [
      checkCode(s.code, `Code de la section ${i + 1}`),
      checkName(s.name, `Nom de la section ${i + 1}`)
    ]));
  }
}
