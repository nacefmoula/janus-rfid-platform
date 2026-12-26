import { ChangeDetectionStrategy, Component, DOCUMENT, DestroyRef, OnInit, computed, inject, input, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { toSignal } from '@angular/core/rxjs-interop';
import { Observable, firstValueFrom } from 'rxjs';
import { ApplicationProof, OnlineShop, SubscriptionApplication, TravellerPass } from '../../core/models/online.model';
import { NotificationService } from '../../core/services/notification.service';
import { OnlineApiService } from '../../core/services/online-api.service';
import { apiErrorMessage } from '../../core/utils/api-errors';
import { CLOCK } from '../../core/utils/clock';
import { formatMoney, formatPlural } from '../../core/utils/format';
import { LOAD_PAGE } from '../../core/utils/load-page';
import { DECISION_REASONS, DOCUMENT_NAMES, PHOTO_ISSUES } from '../../core/utils/online-texts';
import { preparePicture } from '../../core/utils/picture';
import { Reading } from '../../core/utils/reading';
import { addDays, formatDay, serviceDayAt } from '../../core/utils/service-day';
import { AskService } from '../../shared/ask/ask.service';
import { IconComponent } from '../../shared/components/icon/icon.component';

/** Un abonnement commence dans les trente jours, comme au guichet. */
const LATEST_START = 30;

/** Abonnement en ligne du voyageur : il choisit, envoie sa photo et son document, paie, puis reçoit son titre sur son téléphone. */
@Component({
  selector: 'app-traveller-subscription',
  imports: [IconComponent, ReactiveFormsModule, RouterLink],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './subscription.component.html',
  styleUrls: ['../field/field.shared.css', './subscription.component.css']
})
export class TravellerSubscriptionComponent implements OnInit {
  private readonly api = inject(OnlineApiService);
  private readonly ask = inject(AskService);
  private readonly notifications = inject(NotificationService);
  private readonly loadPage = inject(LOAD_PAGE);
  private readonly router = inject(Router);
  private readonly origin = inject(DOCUMENT).location.origin;

  /** « retour » quand le prestataire de paiement renvoie la personne ici. */
  readonly paiement = input<string>();

  readonly today = serviceDayAt(inject(CLOCK)());
  readonly latest = addDays(this.today, LATEST_START);
  readonly money = formatMoney;
  readonly day = formatDay;
  readonly plural = formatPlural;
  readonly documentName = (type: string): string => DOCUMENT_NAMES[type] ?? type;

  readonly shop = new Reading<OnlineShop>();
  readonly file = new Reading<SubscriptionApplication | null>();
  readonly passes = new Reading<TravellerPass[]>();
  /** Dossier à jour : le dernier rendu par le serveur, quelle que soit la demande qui l'a rendu. */
  private readonly latestAnswer = signal<SubscriptionApplication | null>(null);
  readonly application = computed(() => this.latestAnswer() ?? this.file.value());
  /** Dossier que la personne peut encore changer. */
  readonly editable = computed(() => ['DRAFT', 'TO_FIX'].includes(this.application()?.status ?? ''));
  /** Elle repart de zéro, ou change son choix. */
  readonly choosing = signal(false);

  readonly form = inject(FormBuilder).nonNullable.group({ profileCode: '', productCode: '', firstServiceDay: this.today, guardianName: '', consent: false });
  private readonly choice = toSignal(this.form.valueChanges, { initialValue: this.form.getRawValue() });
  readonly profile = computed(() => this.shop.value()?.catalog.profiles.find(profile => profile.code === this.choice().profileCode) ?? null);
  /** Produits vendus au tarif choisi, avec leur prix. */
  readonly products = computed(() =>
    (this.shop.value()?.catalog.products ?? []).flatMap(product => {
      const price = product.prices.find(entry => entry.profileCode === this.choice().profileCode);
      return price ? [{ ...product, price: price.priceMillimes }] : [];
    })
  );

  readonly busy = signal('');
  readonly error = signal('');
  readonly photoIssues = signal<readonly string[]>([]);
  readonly picture = signal('');
  readonly documentType = signal('');
  readonly reason = computed(() => DECISION_REASONS[this.application()?.decisionReason ?? ''] ?? '');
  private requestId = crypto.randomUUID();

  constructor() {
    inject(DestroyRef).onDestroy(() => this.showPicture(null));
  }

  ngOnInit(): void {
    void this.open();
  }

  async open(): Promise<void> {
    void this.shop.load(this.api.shop());
    // Au retour du paiement, le serveur interroge le prestataire : l'adresse, elle, ne prouve rien.
    const application = await this.file.load(this.paiement() ? this.api.checkPayment() : this.api.application());
    if (this.paiement()) void this.router.navigate([], { queryParams: { paiement: null }, replaceUrl: true });
    if (application) this.accept(application);
    void this.passes.load(this.api.passes());
  }

  /** Ouvre le choix, rempli avec le dossier en cours s'il y en a un. */
  choose(): void {
    const current = this.editable() ? this.application() : null;
    if (!current) this.requestId = crypto.randomUUID();
    this.form.reset({
      profileCode: current?.profileCode ?? '',
      productCode: current?.productCode ?? '',
      firstServiceDay: current && current.requestedFirstDay > this.today ? current.requestedFirstDay : this.today,
      guardianName: current?.guardianName ?? '',
      consent: !!current
    });
    this.error.set('');
    this.choosing.set(true);
  }

  async saveChoice(): Promise<void> {
    const { profileCode, productCode, firstServiceDay, guardianName, consent } = this.form.getRawValue();
    if (!this.products().some(product => product.code === productCode)) {
      this.error.set('Choisissez votre tarif, puis un abonnement.');
      return;
    }
    if (!consent) {
      this.error.set("Sans votre accord pour la photo et les documents, le dossier ne peut pas s'ouvrir. Le guichet reste à votre disposition.");
      return;
    }
    if (await this.run('choice', this.api.choose({ requestId: this.requestId, profileCode, productCode, firstServiceDay, guardianName: guardianName.trim() || null, consent }))) this.choosing.set(false);
  }

  async sendPhoto(field: HTMLInputElement): Promise<void> {
    this.photoIssues.set([]);
    const picture = await this.read('photo', field);
    if (!picture) return;
    const answer = await this.run('photo', this.api.sendPhoto(picture), upload => upload.application);
    if (!answer) return;
    this.photoIssues.set(answer.verdict === 'REFUSED' ? answer.issues.map(issue => PHOTO_ISSUES[issue] ?? issue) : []);
  }

  async sendProof(field: HTMLInputElement): Promise<void> {
    const picture = await this.read('proof', field);
    const type = this.documentType() || this.application()!.documentTypes[0];
    if (picture) await this.run('proof', this.api.sendProof(type, picture));
  }

  removeProof(proof: ApplicationProof): Promise<unknown> {
    return this.run('proof', this.api.removeProof(proof.id));
  }

  submit(): Promise<unknown> {
    return this.run('submit', this.api.submit());
  }

  /** Mène à la page du prestataire : aucun numéro de carte n'est saisi ici. */
  async pay(): Promise<void> {
    const page = await this.run('pay', this.api.pay(), () => null);
    if (page) this.loadPage(new URL(page.paymentUrl, this.origin).href);
  }

  checkPayment(): Promise<unknown> {
    return this.run('pay', this.api.checkPayment());
  }

  async cancel(): Promise<void> {
    const answer = await this.ask.open({
      title: 'Annuler ce dossier ?',
      text: 'Votre photo et vos documents sont effacés tout de suite. Vous pourrez en ouvrir un autre.',
      action: 'Annuler le dossier',
      danger: true,
      run: () => this.api.cancel()
    });
    if (answer) this.accept(answer.result as SubscriptionApplication);
  }

  async release(pass: TravellerPass): Promise<void> {
    const answer = await this.ask.open({
      title: 'Retirer le titre de votre téléphone ?',
      text: "Faites-le si votre téléphone est perdu ou volé : il est aussi déconnecté de Janus. Connectez-vous ensuite sur un autre téléphone et demandez-y votre titre. Trois changements au plus en trente jours.",
      action: 'Retirer le titre',
      danger: true,
      run: () => this.api.releasePhone(pass.id)
    });
    if (!answer) return;
    this.notifications.success('Titre retiré', 'Les contrôleurs le refusent dès que leur téléphone a vu le réseau, et tous après deux jours.');
    void this.passes.load(this.api.passes());
  }

  /** Image choisie, réduite dans la page ; null si rien n'est choisi ou si ce n'est pas une image. */
  private async read(what: 'photo' | 'proof', field: HTMLInputElement): Promise<Blob | null> {
    const chosen = field.files?.[0];
    // Le même fichier peut être choisi deux fois de suite.
    field.value = '';
    if (!chosen || this.busy()) return null;
    this.error.set('');
    // Réduire une grande photo prend du temps sur un petit téléphone : la page le montre, et n'en prend pas une seconde.
    this.busy.set(what);
    const picture = await preparePicture(chosen).finally(() => this.busy.set(''));
    if (!picture) this.error.set("Ce fichier n'est pas une image. Prenez une photo, ou une capture d'écran du document.");
    return picture;
  }

  /** Envoie une demande : garde le dossier rendu, ou dit pourquoi elle est refusée. */
  private async run<T>(what: string, request: Observable<T>, applicationOf: (answer: T) => SubscriptionApplication | null = answer => answer as unknown as SubscriptionApplication): Promise<T | null> {
    if (this.busy()) return null;
    this.busy.set(what);
    this.error.set('');
    try {
      const answer = await firstValueFrom(request);
      const application = applicationOf(answer);
      if (application) this.accept(application);
      return answer;
    } catch (error) {
      this.error.set(apiErrorMessage(error));
      return null;
    } finally {
      this.busy.set('');
    }
  }

  private accept(application: SubscriptionApplication): void {
    const before = this.latestAnswer();
    this.latestAnswer.set(application);
    if (application.photo?.id !== before?.photo?.id) {
      if (application.photo) void firstValueFrom(this.api.photo()).then(photo => this.showPicture(photo), () => this.showPicture(null));
      else this.showPicture(null);
    }
    if (application.status === 'ISSUED' && before && before.status !== 'ISSUED') void this.passes.load(this.api.passes());
  }

  private showPicture(photo: Blob | null): void {
    if (this.picture()) URL.revokeObjectURL(this.picture());
    this.picture.set(photo ? URL.createObjectURL(photo) : '');
  }
}
