import { ChangeDetectionStrategy, Component, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Observable, map } from 'rxjs';
import { ProfileNature, ProfileVersion, ReferentialStatus } from '../../../core/models/referential.model';
import { isEndOfYear } from '../../../core/utils/service-day';
import { ChangeFieldsComponent } from '../shared/change-fields.component';
import { NATURE_LABELS, checkCode, checkName, checkOpenDay, checkReason, firstError, hasEndOfYear, normalizeCode } from '../shared/referential-rules';
import { VersionedTab } from '../shared/referential-tab';
import { StatusBadgeComponent } from '../shared/status-badge.component';
import { TabStateComponent } from '../shared/tab-state.component';
import { VersionHistoryComponent } from '../shared/version-history.component';

interface ProfileDraft {
  /** 0 pour une création, sinon la dernière version publiée connue. */
  baseVersion: number;
  code: string;
  nature: ProfileNature;
  name: string;
  status: ReferentialStatus;
  endOfYear: string;
  effectiveFrom: string;
  reason: string;
}

@Component({
  selector: 'app-profiles-tab',
  standalone: true,
  imports: [FormsModule, ChangeFieldsComponent, StatusBadgeComponent, TabStateComponent, VersionHistoryComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './profiles-tab.component.html',
  styleUrls: ['../shared/referential.shared.css']
})
export class ProfilesTabComponent extends VersionedTab<ProfileVersion[], ProfileVersion> {
  readonly draft = signal<ProfileDraft | null>(null);
  readonly natureLabels = NATURE_LABELS;
  readonly natures = Object.keys(NATURE_LABELS) as ProfileNature[];
  readonly hasEndOfYear = hasEndOfYear;

  protected override load(organization: string, day: string): Observable<ProfileVersion[]> {
    return this.api.getProfiles(organization, day).pipe(map(result => result.profiles));
  }

  protected override versionsOf(code: string): Observable<ProfileVersion[]> {
    return this.api.getProfileVersions(this.organization(), code);
  }

  protected override resetForm(): void {
    this.draft.set(null);
  }

  startCreate(): void {
    this.closeForm();
    this.draft.set({ baseVersion: 0, code: '', nature: 'CIVIL', name: '', status: 'ACTIVE', endOfYear: '', effectiveFrom: this.minDay(), reason: '' });
  }

  startVersion(code: string): void {
    this.closeForm();
    this.readLatest(code, latest => {
      this.noticeLatest(latest);
      this.draft.set({
        baseVersion: latest.version,
        code: latest.profileCode,
        nature: latest.nature,
        name: latest.name,
        status: latest.status,
        endOfYear: latest.endOfYear ?? '',
        effectiveFrom: this.proposedDay(latest),
        reason: ''
      });
    });
  }

  save(): void {
    const draft = this.draft();
    if (!draft || this.saving()) return;
    const endOfYear = hasEndOfYear(draft.nature) ? draft.endOfYear.trim() : null;
    const error = firstError(
      checkCode(draft.code, 'Code du profil'),
      checkName(draft.name, 'Nom du profil'),
      endOfYear === null || isEndOfYear(endOfYear) ? null : 'La fin d\'année (MM-jj, par exemple 06-30) doit exister chaque année : le 29 février est refusé.',
      checkOpenDay(draft.effectiveFrom, this.serviceDay()),
      checkReason(draft.reason)
    );
    if (error) {
      this.formError.set(error);
      return;
    }
    const code = normalizeCode(draft.code);
    const common = { name: draft.name.trim(), endOfYear, effectiveFrom: draft.effectiveFrom, reason: draft.reason.trim() };
    const request = draft.baseVersion === 0
      ? this.api.createProfile(this.organization(), { code, nature: draft.nature, ...common })
      : this.api.publishProfileVersion(this.organization(), code, { baseVersion: draft.baseVersion, status: draft.status, ...common });
    this.publish(request, v => `Profil ${v.profileCode}, version ${v.version} : effet le ${this.formatDay(v.effectiveFrom)}.`,
      () => this.readLatest(code, latest => {
        draft.baseVersion = latest.version;
        this.noticeStale(latest);
      }));
  }
}
