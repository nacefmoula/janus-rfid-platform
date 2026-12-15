import { ChangeDetectionStrategy, Component, computed, inject, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Observable, map } from 'rxjs';
import { CounterApiService } from '../../../core/services/counter-api.service';
import { NotificationService } from '../../../core/services/notification.service';
import { CounterOutcome, Identified, ProfileRequest } from '../../../core/models/counter.model';
import { formatDay } from '../../../core/utils/service-day';
import { newCardUid } from '../shared/counter-messages';
import { CounterStore } from '../shared/counter-store';

/** Attribution d'un profil : émission d'une carte (`issue`) ou renouvellement sur la carte choisie (`renew`). */
@Component({
  selector: 'app-profile-form',
  standalone: true,
  imports: [FormsModule],
  changeDetection: ChangeDetectionStrategy.Eager,
  templateUrl: './profile-form.component.html',
  styleUrls: ['../../referential/shared/referential.shared.css']
})
export class ProfileFormComponent {
  private readonly api = inject(CounterApiService);
  private readonly notification = inject(NotificationService);
  readonly store = inject(CounterStore);

  readonly mode = input.required<'issue' | 'renew'>();
  readonly chosenProfile = signal<string | null>(null);
  readonly chosenProof = signal<number | null>(null);
  readonly linkHolder = signal(false);
  readonly error = signal<string | null>(null);
  readonly formatDay = formatDay;

  readonly profiles = computed(() => this.store.catalog()!.profiles);
  /** Profil choisi ; à défaut, celui de la carte pour un renouvellement (jamais un autre profil sans choix explicite). */
  readonly profile = computed(() => {
    const code = this.chosenProfile() ?? (this.mode() === 'renew' ? this.store.card()?.profile.profileCode : undefined);
    return this.profiles().find(p => p.profileCode === code) ?? this.profiles().at(0) ?? null;
  });
  readonly needsProof = computed(() => this.profile() !== null && this.profile()!.nature !== 'CIVIL');
  /** Justificatifs du porteur ouvert, valables aujourd'hui pour ce profil : celui qui dure le plus longtemps en premier. */
  readonly proofs = computed(() => (this.store.holder()?.proofs ?? [])
    .filter(p => p.status === 'VALID' && p.profileCode === this.profile()?.profileCode)
    .sort((a, b) => b.lastValidDay.localeCompare(a.lastValidDay)));
  readonly proof = computed(() => this.proofs().find(p => p.id === this.chosenProof()) ?? this.proofs().at(0) ?? null);

  /** UID de la carte à émettre : gardé tant que le journal ne contient pas son émission. */
  private uid = newCardUid();

  submit(): void {
    const profile = this.profile();
    if (!profile || this.store.locked()) return;
    const holder = this.store.holder();
    const proof = this.needsProof() ? this.proof() : null;
    if (this.needsProof() && !proof) {
      this.error.set('Ce profil exige un justificatif valable : ouvrez le dossier du porteur et ajoutez-le.');
      return;
    }
    const issuing = this.mode() === 'issue';
    if (issuing && this.store.cards().includes(this.uid)) this.uid = newCardUid();
    const cardUid = issuing ? this.uid : this.store.cardUid()!;
    const request: ProfileRequest = {
      cardUid,
      profileCode: profile.profileCode,
      holderId: holder && (proof || this.linkHolder()) ? holder.id : null,
      proofId: proof?.id ?? null,
      proofLastValidDay: proof?.lastValidDay ?? null
    };
    this.error.set(null);
    this.store.write(issuing ? 'CARD_ISSUE' : 'PROFILE_RENEWAL', request, identified => this.send(issuing, identified)).subscribe(result => {
      if (!result.done) {
        this.error.set(result.message);
        return;
      }
      this.linkHolder.set(false);
      this.notification.success(issuing ? 'Carte émise' : 'Profil renouvelé', `Carte ${cardUid}, profil ${profile.name}.`);
    });
  }

  private send(issuing: boolean, request: Identified<ProfileRequest>): Observable<CounterOutcome> {
    return issuing ? this.api.issueCard(request).pipe(map(result => result.outcome)) : this.api.renewProfile(request);
  }
}
