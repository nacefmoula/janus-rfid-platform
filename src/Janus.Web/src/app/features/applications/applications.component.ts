import { ChangeDetectionStrategy, Component, DestroyRef, OnInit, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { Router } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { ApplicationDecision, ApplicationList, ApplicationReview, ApplicationStatus } from '../../core/models/online.model';
import { ApplicationsApiService } from '../../core/services/applications-api.service';
import { NotificationService } from '../../core/services/notification.service';
import { apiErrorMessage } from '../../core/utils/api-errors';
import { formatMoment, formatMoney, formatPlural } from '../../core/utils/format';
import { APPLICATION_STATES, DOCUMENT_NAMES, EVENT_NAMES, PHOTO_ISSUES, REASON_CHOICES } from '../../core/utils/online-texts';
import { Reading } from '../../core/utils/reading';
import { formatDay } from '../../core/utils/service-day';
import { AskField, AskService } from '../../shared/ask/ask.service';
import { IconComponent } from '../../shared/components/icon/icon.component';
import { QrComponent } from '../../shared/components/qr/qr.component';

interface Picture {
  readonly id: number;
  readonly url: string;
}

/** Dossiers en ligne, vus par un agent : la photo, le document, la décision, puis le titre délivré. */
@Component({
  selector: 'app-applications',
  imports: [IconComponent, QrComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './applications.component.html',
  styleUrl: './applications.component.css'
})
export class ApplicationsComponent implements OnInit {
  private readonly api = inject(ApplicationsApiService);
  private readonly ask = inject(AskService);
  private readonly notifications = inject(NotificationService);
  private readonly router = inject(Router);

  /** Dossier ouvert, dans l'adresse. */
  readonly dossier = input<string>();

  readonly filters: readonly (readonly [ApplicationStatus | 'TO_REFUND' | '', string])[] = [['SUBMITTED', 'À étudier'], ['APPROVED', 'À payer'], ['ISSUED', 'Délivrés'], ['TO_REFUND', 'À rembourser'], ['', 'Tous']];
  readonly filter = signal<ApplicationStatus | 'TO_REFUND' | ''>('SUBMITTED');
  readonly list = new Reading<ApplicationList>();
  readonly review = new Reading<ApplicationReview>();
  readonly pictures = signal<readonly Picture[]>([]);
  readonly pictureError = signal('');
  /** Photo peut-être explicite : floutée tant que l'agent ne demande pas à la voir. */
  readonly blurred = signal(false);
  readonly sheet = signal<{ readonly ticket: string; readonly photo: string } | null>(null);

  readonly day = formatDay;
  readonly moment = formatMoment;
  readonly money = formatMoney;
  readonly plural = formatPlural;
  readonly stateOf = (status: ApplicationStatus): readonly [string, string] => APPLICATION_STATES[status];
  readonly documentName = (type: string): string => DOCUMENT_NAMES[type] ?? type;
  readonly doubts = computed(() => (this.review.value()?.application.photo?.issues ?? []).map(issue => PHOTO_ISSUES[issue] ?? issue));
  readonly refunds = computed(() => this.review.value()?.payments.filter(payment => payment.status === 'TO_REFUND') ?? []);

  /** La page est quittée : une image qui arrive encore n'est plus gardée. */
  private closed = false;

  constructor() {
    inject(DestroyRef).onDestroy(() => {
      this.closed = true;
      this.forgetPictures();
    });
    effect(() => {
      const id = Number(this.dossier());
      untracked(() => void this.open(id || null));
    });
  }

  ngOnInit(): void {
    this.read('SUBMITTED');
  }

  read(filter: ApplicationStatus | 'TO_REFUND' | ''): void {
    this.filter.set(filter);
    void this.list.load(this.api.list(filter));
  }

  choose(id: number | null): void {
    void this.router.navigate([], { queryParams: { dossier: id }, replaceUrl: true });
  }

  pictureOf(id: number): string {
    return this.pictures().find(picture => picture.id === id)?.url ?? '';
  }

  eventText(event: { type: string; detail: string | null }): string {
    const detail = event.type === 'FILE_VIEWED' && event.detail ? ` : ${event.detail === 'PHOTO' ? 'photo' : this.documentName(event.detail).toLowerCase()}` : '';
    return (EVENT_NAMES[event.type] ?? event.type) + detail;
  }

  private async open(id: number | null): Promise<void> {
    this.forgetPictures();
    this.review.clear();
    if (!id) return;
    const review = await this.review.load(this.api.get(id));
    if (review) await this.loadPictures(review);
  }

  private async loadPictures(review: ApplicationReview): Promise<void> {
    const { id, photo, proofs } = review.application;
    this.blurred.set(photo?.issues.includes('MAYBE_EXPLICIT') ?? false);
    const files = [...(photo ? [photo.id] : []), ...proofs.filter(proof => !proof.erased).map(proof => proof.id)];
    await Promise.all(
      files.map(async file => {
        try {
          const picture = await firstValueFrom(this.api.picture(id, file));
          // Un autre dossier a pu être ouvert entre-temps : ses images ne se mélangent pas.
          if (this.closed || this.review.value()?.application.id !== id || this.pictureOf(file)) return;
          this.pictures.update(pictures => [...pictures, { id: file, url: URL.createObjectURL(picture) }]);
        } catch (error) {
          this.pictureError.set(apiErrorMessage(error));
        }
      })
    );
  }

  private forgetPictures(): void {
    this.pictures().forEach(picture => URL.revokeObjectURL(picture.url));
    this.pictures.set([]);
    this.pictureError.set('');
    this.sheet.set(null);
  }

  approve(review: ApplicationReview): Promise<void> {
    const { documentTypes, priceMillimes } = review.application;
    const fields: AskField[] = documentTypes.length
      ? [
          { id: 'documentReference', label: 'Référence lue sur le document', maxLength: 32, hint: 'Numéro du certificat ou de la carte.' },
          { id: 'issuer', label: 'Établissement ou administration', maxLength: 80, optional: true },
          ...(review.needsValidUntil ? [{ id: 'validUntil', label: 'Fin de validité du document', type: 'date' as const }] : []),
          { id: 'same', label: 'Le nom, la date de naissance et le visage correspondent', type: 'check' }
        ]
      : [{ id: 'same', label: "La photo montre bien le visage d'une seule personne", type: 'check' }];
    return this.decide(review, {
      title: `Accorder à ${review.firstName} ${review.lastName} ?`,
      text: `${documentTypes.length ? 'Le document est effacé aussitôt : il ne reste que sa référence. ' : ''}${priceMillimes ? 'La personne pourra payer.' : 'Le titre est délivré tout de suite, sans paiement.'}`,
      fields,
      action: 'Accorder',
      decision: values => ({
        action: 'APPROVE',
        documentReference: values['documentReference']?.trim() || undefined,
        issuer: values['issuer']?.trim() || undefined,
        validUntil: values['validUntil'] || undefined
      }),
      done: priceMillimes ? 'Le voyageur peut payer.' : 'Le titre est délivré.'
    });
  }

  askFix(review: ApplicationReview): Promise<void> {
    return this.decide(review, {
      title: 'Demander une correction',
      text: 'La personne lit le motif et peut renvoyer son dossier.',
      fields: [{ id: 'reason', label: 'À corriger', type: 'select', options: REASON_CHOICES.filter(([code]) => code !== 'DUPLICATE' && code !== 'SUSPECTED_FORGERY') }],
      action: 'Demander',
      decision: values => ({ action: 'FIX', reason: values['reason'] }),
      done: 'Le voyageur est invité à corriger son dossier.'
    });
  }

  reject(review: ApplicationReview): Promise<void> {
    return this.decide(review, {
      title: 'Refuser ce dossier ?',
      text: 'Sa photo et ses documents sont effacés. La personne lit le motif et peut ouvrir un autre dossier.',
      fields: [{ id: 'reason', label: 'Motif', type: 'select', options: REASON_CHOICES }],
      action: 'Refuser',
      danger: true,
      decision: values => ({ action: 'REJECT', reason: values['reason'] }),
      done: 'Le dossier est refusé.'
    });
  }

  private async decide(
    review: ApplicationReview,
    question: { title: string; text: string; fields: AskField[]; action: string; danger?: boolean; decision: (values: Readonly<Record<string, string>>) => ApplicationDecision; done: string }
  ): Promise<void> {
    const { decision, done, ...request } = question;
    const answer = await this.ask.open({ ...request, run: values => this.api.decide(review.application.id, decision(values)) });
    if (!answer) return;
    this.notifications.success('Décision enregistrée', done);
    this.read(this.filter());
    this.choose(null);
  }

  async block(review: ApplicationReview): Promise<void> {
    const answer = await this.ask.open({
      title: 'Bloquer ce titre ?',
      text: "C'est définitif. Les contrôleurs le refusent dès que leur téléphone a vu le réseau, et tous au plus tard après deux jours. Un remboursement se fait à part.",
      fields: [{ id: 'reason', label: 'Motif', maxLength: 256, hint: 'Il reste dans le journal. Sans nom.' }],
      action: 'Bloquer',
      danger: true,
      run: ({ reason }) => this.api.blockPass(review.application.passId!, reason)
    });
    if (!answer) return;
    this.notifications.success('Titre bloqué', 'Il ne peut plus être présenté.');
    await this.open(review.application.id);
  }

  async refund(review: ApplicationReview, payment: ApplicationReview['payments'][number]): Promise<void> {
    const answer = await this.ask.open({
      title: `${formatMoney(payment.amountMillimes)} sont rendus ?`,
      text: "Rendez d'abord l'argent chez le prestataire de paiement, avec sa référence. Janus garde votre nom et l'heure ; cela ne s'annule pas.",
      fields: [{ id: 'done', label: "J'ai fait le remboursement chez le prestataire", type: 'check' }],
      action: 'Noter le remboursement',
      run: () => this.api.refund(review.application.id, payment.id)
    });
    if (!answer) return;
    this.notifications.success('Remboursement noté', 'Le paiement est classé.');
    this.read(this.filter());
    await this.open(review.application.id);
  }

  /** Prépare la feuille ; la personne l'imprime ensuite avec le bouton de la page. Sans photo, une feuille se prêterait à n'importe qui. */
  async print(review: ApplicationReview): Promise<void> {
    const photo = this.pictureOf(review.application.photo?.id ?? 0);
    if (!photo) {
      this.notifications.error('Pas de photo', "Le titre ne s'imprime pas sans la photo. Rouvrez le dossier pour la recharger.");
      return;
    }
    const answer = await this.ask.open({
      title: 'Imprimer le titre ?',
      text: "Pour une personne sans téléphone Android. Une feuille imprimée avant ne vaudra plus rien. Vérifiez la pièce d'identité.",
      action: 'Préparer la feuille',
      run: () => this.api.printPass(review.application.passId!)
    });
    if (answer) this.sheet.set({ ticket: (answer.result as { ticket: string }).ticket, photo });
  }

  sendToPrinter(): void {
    window.print();
  }
}
