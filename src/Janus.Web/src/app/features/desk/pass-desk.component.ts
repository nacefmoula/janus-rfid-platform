import { ChangeDetectionStrategy, Component, DestroyRef, computed, effect, inject, input, signal, untracked, viewChild } from '@angular/core';
import { FormBuilder, ReactiveFormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { toSignal } from '@angular/core/rxjs-interop';
import { HttpErrorResponse } from '@angular/common/http';
import { Observable, firstValueFrom } from 'rxjs';
import { Holder } from '../../core/models/counter.model';
import { DeskPass, DeskState, PassOrder, PassSale } from '../../core/models/desk.model';
import { PhotoUpload, SubscriptionApplication } from '../../core/models/online.model';
import { ApplicationsApiService } from '../../core/services/applications-api.service';
import { DeskApiService } from '../../core/services/desk-api.service';
import { HoldersApiService } from '../../core/services/holders-api.service';
import { SessionService } from '../../core/services/session.service';
import { apiErrorMessage } from '../../core/utils/api-errors';
import { CLOCK } from '../../core/utils/clock';
import { formatMoney, formatPlural, formatTime } from '../../core/utils/format';
import { DOCUMENT_NAMES, PHOTO_ISSUES } from '../../core/utils/online-texts';
import { preparePicture } from '../../core/utils/picture';
import { Reading } from '../../core/utils/reading';
import { addDays, formatDay, serviceDayAt } from '../../core/utils/service-day';
import { AskService } from '../../shared/ask/ask.service';
import { TravellerAccessDesk } from '../../shared/ask/traveller-access';
import { PassSheet, PassSheetComponent, sheetOf } from '../../shared/components/pass-sheet/pass-sheet.component';
import { IconComponent } from '../../shared/components/icon/icon.component';
import { TillOwner } from '../counter/shared/till-owner';
import { TillStore } from '../counter/shared/till-store';
import { CashComponent } from '../counter/steps/cash.component';
import { CameraComponent } from './camera.component';
import { ClientFinderComponent } from './client-finder.component';
import { DeskCounter } from './desk-counter.service';

export type DeskStep = 'choice' | 'photo' | 'payment';

/** Un abonnement commence dans les trente jours. */
const LATEST_START = 30;

/**
 * Guichet des titres numériques (ADR-020) : la personne, son abonnement, sa photo, l'argent, puis le titre sur papier ou sur téléphone.
 * Une question à la fois. Rien n'est vendu avant le dernier bouton.
 */
@Component({
  selector: 'app-pass-desk',
  imports: [CameraComponent, CashComponent, ClientFinderComponent, IconComponent, PassSheetComponent, ReactiveFormsModule, RouterLink],
  providers: [{ provide: TillOwner, useExisting: DeskCounter }, TillStore],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './pass-desk.component.html',
  styleUrl: './pass-desk.component.css'
})
export class PassDeskComponent {
  private readonly api = inject(DeskApiService);
  private readonly holders = inject(HoldersApiService);
  private readonly applications = inject(ApplicationsApiService);
  private readonly session = inject(SessionService);
  private readonly ask = inject(AskService);
  private readonly access = inject(TravellerAccessDesk);
  private readonly router = inject(Router);
  readonly desk = inject(DeskCounter);
  readonly till = inject(TillStore);
  private readonly cash = viewChild(CashComponent);

  /** Client ouvert, dans l'adresse : un numéro interne, sans donnée personnelle. */
  readonly client = input<string>();

  readonly today = serviceDayAt(inject(CLOCK)());
  readonly latest = addDays(this.today, LATEST_START);
  readonly day = formatDay;
  readonly money = formatMoney;
  readonly plural = formatPlural;
  readonly time = formatTime;

  readonly holder = new Reading<Holder>();
  readonly state = new Reading<DeskState>();
  /** Dossier à jour : le dernier rendu par le serveur. */
  readonly application = signal<SubscriptionApplication | null>(null);
  readonly step = signal<DeskStep>('choice');
  readonly sold = signal<PassSale | null>(null);
  readonly sheet = signal<PassSheet | null>(null);
  readonly busy = signal('');
  readonly error = signal('');
  readonly photoIssues = signal<readonly string[]>([]);
  readonly picture = signal('');
  /** Photo peut-être explicite : floutée tant que l'agent ne demande pas à la voir. */
  readonly blurred = signal(false);
  /** Vente partie sans réponse : on ne sait pas si elle est faite. Rien d'autre ne se vend avant de le savoir. */
  readonly unanswered = signal<{ readonly counter: string; readonly order: PassOrder } | null>(null);

  readonly fullName = computed(() => {
    const holder = this.holder.value();
    return holder ? `${holder.firstName} ${holder.lastName}` : '';
  });
  /** Envoyé en ligne : il se décide d'abord, avec ses images. */
  readonly waiting = computed(() => this.application()?.status === 'SUBMITTED');
  readonly reviewPath = computed(() => (this.session.account()?.role === 'MANAGER' ? '/exploitation/demandes' : '/demandes'));

  readonly form = inject(FormBuilder).nonNullable.group({
    profileCode: '', productCode: '', firstServiceDay: this.today, guardianName: '', consent: false, proofId: 0, reference: '', issuer: '', validUntil: ''
  });
  private readonly choice = toSignal(this.form.valueChanges, { initialValue: this.form.getRawValue() });
  readonly profile = computed(() => this.state.value()?.catalog?.profiles.find(profile => profile.code === this.choice().profileCode) ?? null);
  /** Abonnements vendus au tarif choisi, avec leur prix. */
  readonly products = computed(() =>
    (this.state.value()?.catalog?.products ?? []).flatMap(product => {
      const price = product.prices.find(entry => entry.profileCode === this.choice().profileCode);
      return price ? [{ ...product, price: price.priceMillimes }] : [];
    })
  );
  readonly needsDocument = computed(() => !!this.profile()?.documentTypes.length);
  /** « Attestation d'inscription ou carte d'étudiant » */
  readonly documentNames = computed(() =>
    (this.profile()?.documentTypes ?? []).map(type => DOCUMENT_NAMES[type] ?? type).map((name, i) => (i ? name.charAt(0).toLowerCase() + name.slice(1) : name)).join(' ou ')
  );
  /** Documents déjà vus et encore valables pour ce tarif, le plus long d'abord. */
  readonly documents = computed(() =>
    (this.holder.value()?.proofs ?? [])
      .filter(proof => proof.status === 'VALID' && proof.profileCode === this.choice().profileCode)
      .sort((a, b) => b.lastValidDay.localeCompare(a.lastValidDay))
  );
  /** Nouveau document : aucun n'est connu, ou l'agent en a un autre devant lui. */
  readonly newDocument = computed(() => this.needsDocument() && !this.documents().some(proof => proof.id === this.choice().proofId));

  readonly amount = computed(() => this.application()?.priceMillimes ?? 0);
  readonly payable = computed(() => !this.busy() && !this.unanswered() && !this.till.closed() && !!this.till.state.value() && !this.cash()?.problem());
  readonly payLabel = computed(() => {
    if (this.busy() === 'sell') return 'Un instant…';
    if (!this.amount()) return 'Délivrer le titre';
    return this.till.method() === 'CARD' ? `Payé par carte, ${formatMoney(this.amount())}` : `J'ai encaissé ${formatMoney(this.amount())}`;
  });

  private choiceRequest = crypto.randomUUID();
  /** Un document recopié garde sa clé tant que sa saisie ne change pas. */
  private documentRequest = { text: '', id: '' };
  private closed = false;

  constructor() {
    void this.desk.load();
    inject(DestroyRef).onDestroy(() => {
      this.closed = true;
      this.forget();
    });
    effect(() => {
      if (this.desk.counterCode()) untracked(() => this.till.load());
    });
    effect(() => {
      const id = Number(this.client());
      untracked(() => void this.open(id > 0 ? id : null));
    });
  }

  /** Client suivant, ou retour à la recherche. */
  choose(id: number | null): void {
    void this.router.navigate([], { queryParams: { client: id }, replaceUrl: true });
  }

  /** Un tarif de plus à lire : le document le plus long est proposé d'office. */
  chooseProfile(): void {
    this.form.patchValue({ productCode: '', proofId: this.documents().at(0)?.id ?? 0 });
  }

  async saveChoice(): Promise<void> {
    const holder = this.holder.value()!;
    const { profileCode, productCode, firstServiceDay, guardianName, consent } = this.form.getRawValue();
    if (!this.products().some(product => product.code === productCode)) return this.error.set('Choisissez le tarif, puis un abonnement.');
    if (this.state.value()?.minor && !guardianName.trim()) return this.error.set("Cette personne a moins de 18 ans : écrivez le nom du parent ou du tuteur qui l'accompagne.");
    if (!consent) return this.error.set("Dites à la personne à quoi sert sa photo. Sans son accord, le titre ne peut pas être vendu.");
    let proofId: number | null = null;
    if (this.needsDocument()) {
      proofId = await this.document(holder);
      if (!proofId) return;
    }
    const application = await this.run('choice', this.api.choose(holder.id, { requestId: this.choiceRequest, profileCode, productCode, firstServiceDay, guardianName: guardianName.trim() || null, consent, proofId }));
    if (!application) return;
    if (!application.lastServiceDay) return this.error.set('Le tarif réduit finit avant le premier jour choisi. Choisissez un autre jour.');
    this.accept(application);
    this.step.set('photo');
  }

  async sendPhoto(taken: Blob): Promise<void> {
    const holder = this.holder.value()!;
    this.photoIssues.set([]);
    const picture = await preparePicture(taken);
    // La personne suivante est peut-être déjà ouverte : cette photo n'est pas la sienne.
    if (this.holder.value()?.id !== holder.id) return;
    if (!picture) return this.error.set("Ce fichier n'est pas une image lisible.");
    const answer: PhotoUpload | null = await this.run('photo', this.api.sendPhoto(holder.id, picture));
    if (!answer) return;
    this.photoIssues.set(answer.verdict === 'REFUSED' ? answer.issues.map(issue => PHOTO_ISSUES[issue] ?? issue) : []);
    this.accept(answer.application);
  }

  async reusePhoto(): Promise<void> {
    this.photoIssues.set([]);
    const application = await this.run('photo', this.api.reusePhoto(this.holder.value()!.id));
    if (application) this.accept(application);
  }

  /** Relit le dossier avant de demander l'argent : le prix ou la photo a pu changer depuis. */
  async toPayment(): Promise<void> {
    const holder = this.holder.value()!;
    const state = await this.run('photo', this.api.state(holder.id));
    if (!state) return;
    const before = this.application();
    this.accept(state.application);
    this.till.load();
    if (state.application?.photo?.id !== before?.photo?.id || !state.application || state.application.missing) return this.error.set('Ce dossier vient de changer. Vérifiez de nouveau la photo.');
    this.step.set('payment');
  }

  sell(): Promise<void> {
    const application = this.application()!;
    return this.order(this.desk.counterCode(), {
      applicationId: application.id, expectedAmountMillimes: this.amount(), productCode: application.productCode, firstServiceDay: application.firstServiceDay!, photoId: application.photo!.id,
      method: this.amount() ? this.till.method() : null
    });
  }

  /** Redemande la vente restée sans réponse : déjà faite, elle revient telle quelle ; sinon elle se fait maintenant. */
  verify(): Promise<void> {
    const { counter, order } = this.unanswered()!;
    return this.order(counter, order);
  }

  private async order(counter: string, order: PassOrder): Promise<void> {
    if (this.busy()) return;
    const holder = this.holder.value()!.id;
    this.busy.set('sell');
    this.error.set('');
    try {
      const sale = await firstValueFrom(this.api.sell(counter, order));
      if (this.holder.value()?.id !== holder) return;
      this.unanswered.set(null);
      this.till.method.set('CASH');
      this.sold.set(sale);
    } catch (error) {
      if (this.holder.value()?.id !== holder) return;
      // Sans réponse claire, l'argent est peut-être déjà compté : la même demande le dira.
      const unknown = !(error instanceof HttpErrorResponse) || error.status === 0 || error.status >= 500;
      this.unanswered.set(unknown ? { counter, order } : null);
      if (!unknown) await this.read(holder);
      this.error.set(unknown ? '' : apiErrorMessage(error));
    } finally {
      this.busy.set('');
      this.till.load();
    }
  }

  async giveUp(): Promise<void> {
    const answer = await this.ask.open({
      title: 'Abandonner cette vente ?', text: 'La photo est effacée tout de suite. Rien n\'est vendu.', action: 'Abandonner', danger: true,
      run: () => this.api.cancel(this.holder.value()!.id)
    });
    if (answer) this.choose(null);
  }

  giveAccess(): Promise<void> {
    return this.access.give(this.holder.value()!.id, this.fullName());
  }

  async reprint(pass: DeskPass): Promise<void> {
    const answer = await this.ask.open({
      title: 'Imprimer de nouveau ?', text: "La feuille d'avant ne vaudra plus rien. Vérifiez la pièce d'identité.", action: 'Préparer la feuille'
    });
    if (answer) await this.print(pass.applicationId, pass.id);
  }

  /** Prépare la feuille ; l'agent l'imprime ensuite. */
  async print(applicationId: number, passId: number): Promise<void> {
    const review = await this.run('print', this.applications.get(applicationId));
    if (!review) return;
    if (!review.application.photo) return this.error.set("La photo de ce titre n'est plus gardée : il ne s'imprime pas sans elle.");
    const photo = await this.run('print', this.applications.picture(applicationId, review.application.photo.id));
    const paper = photo && (await this.run('print', this.applications.printPass(passId)));
    if (paper && !this.closed) this.sheet.set(sheetOf(review, paper.ticket, URL.createObjectURL(photo)));
  }

  closeSheet(): void {
    const sheet = this.sheet();
    if (sheet) URL.revokeObjectURL(sheet.photo);
    this.sheet.set(null);
  }

  private async open(id: number | null): Promise<void> {
    this.forget();
    this.holder.clear();
    this.state.clear();
    this.sold.set(null);
    this.unanswered.set(null);
    this.till.method.set('CASH');
    if (id) await this.read(id);
  }

  private async read(id: number): Promise<void> {
    this.choiceRequest = crypto.randomUUID();
    const [holder, state] = await Promise.all([this.holder.load(this.holders.get(id)), this.state.load(this.api.state(id))]);
    if (!holder || !state || Number(this.client()) !== id) return;
    this.accept(state.application);
    this.step.set(state.application?.status === 'APPROVED' ? 'payment' : 'choice');
    const known = state.application;
    this.form.reset({
      profileCode: known?.profileCode ?? '', productCode: known?.productCode ?? '', firstServiceDay: known && known.requestedFirstDay > this.today ? known.requestedFirstDay : this.today,
      guardianName: known?.guardianName ?? '', consent: false, proofId: 0, reference: '', issuer: '', validUntil: ''
    });
    this.form.patchValue({ proofId: this.documents().at(0)?.id ?? 0 });
  }

  /** Document choisi, ou recopié à l'instant ; null s'il manque quelque chose. */
  private async document(holder: Holder): Promise<number | null> {
    const { proofId, profileCode, reference, issuer, validUntil } = this.form.getRawValue();
    if (!this.newDocument()) return proofId;
    const free = this.profile()?.nature === 'FREE';
    if (!reference.trim() || (free && !validUntil)) {
      this.error.set(free ? 'Recopiez le numéro du document et sa date de fin.' : 'Recopiez le numéro du document.');
      return null;
    }
    const proof = await this.run('choice', this.holders.addProof(holder.id, {
      requestId: this.documentKey(holder.id, profileCode, reference, issuer, validUntil), profileCode, documentReference: reference.trim().toUpperCase(), issuer: issuer.trim() || null, validUntil: free ? validUntil : null
    }));
    if (!proof) return null;
    await this.holder.load(this.holders.get(holder.id));
    this.form.patchValue({ proofId: proof.id, reference: '', issuer: '', validUntil: '' });
    return proof.id;
  }

  /** La même saisie renvoyée ne crée pas deux documents ; une autre saisie est une autre demande. */
  private documentKey(...entry: (string | number)[]): string {
    const text = entry.join('\n');
    if (this.documentRequest.text !== text) this.documentRequest = { text, id: crypto.randomUUID() };
    return this.documentRequest.id;
  }

  /** Envoie une demande. La réponse est ignorée si une autre personne a été ouverte entre-temps. */
  private async run<T>(what: string, request: Observable<T>): Promise<T | null> {
    if (this.busy()) return null;
    const client = this.client();
    this.busy.set(what);
    this.error.set('');
    try {
      const answer = await firstValueFrom(request);
      return client === this.client() ? answer : null;
    } catch (error) {
      if (client === this.client()) this.error.set(apiErrorMessage(error));
      return null;
    } finally {
      this.busy.set('');
    }
  }

  private accept(application: SubscriptionApplication | null): void {
    const before = this.application()?.photo?.id;
    this.application.set(application);
    const photo = application?.photo?.id;
    if (photo === before) return;
    this.showPicture(null);
    this.blurred.set(application?.photo?.issues.includes('MAYBE_EXPLICIT') ?? false);
    if (!photo) return;
    // Un autre client a pu être ouvert entre-temps : sa photo ne se mélange pas à celle-ci.
    void firstValueFrom(this.applications.picture(application.id, photo)).then(picture => {
      if (!this.closed && this.application()?.photo?.id === photo) this.showPicture(picture);
    }, () => undefined);
  }

  private showPicture(picture: Blob | null): void {
    if (this.picture()) URL.revokeObjectURL(this.picture());
    this.picture.set(picture ? URL.createObjectURL(picture) : '');
  }

  private forget(): void {
    this.closeSheet();
    this.showPicture(null);
    this.application.set(null);
    this.blurred.set(false);
    this.photoIssues.set([]);
    this.error.set('');
  }
}
