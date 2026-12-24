import { ChangeDetectionStrategy, Component, ElementRef, computed, effect, inject, signal, viewChild } from '@angular/core';
import { InspectionCheck, offencesFor } from '../../core/models/field.model';
import { FieldApiService, InspectionDemoCard } from '../../core/services/field-api.service';
import { NotificationService } from '../../core/services/notification.service';
import { cardNumber, parseCardNumber } from '../../core/utils/card-number';
import { formatTime } from '../../core/utils/format';
import { Reading } from '../../core/utils/reading';
import { refusalName } from '../../core/utils/refusals';
import { formatDay } from '../../core/utils/service-day';
import { PocketStage } from '../../shell/pocket-stage.service';
import { AskService } from '../../shared/ask/ask.service';
import { IconComponent } from '../../shared/components/icon/icon.component';
import { LineBadgeComponent } from '../../shared/components/line-badge/line-badge.component';
import { adviceOf, likelyOffence } from './check-texts';
import { FieldDuty } from './duty';

const SITUATIONS: Readonly<Record<InspectionDemoCard['situation'], string>> = { RUNNING: 'En cours', ENDED: 'Terminé', BLOCKED: 'Carte bloquée' };

/** Contrôler une carte : choisir sa ligne, lire le numéro, montrer la réponse en grand. La carte n'est jamais écrite. */
@Component({
  selector: 'app-field-check',
  imports: [IconComponent, LineBadgeComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './check.component.html',
  styleUrls: ['./field.shared.css', './check.component.css'],
  host: { '[class.yes]': 'check.value()?.accepted === true', '[class.no]': 'check.value()?.accepted === false' }
})
export class FieldCheckComponent {
  readonly duty = inject(FieldDuty);
  readonly network = this.duty.network;
  private readonly api = inject(FieldApiService);
  private readonly ask = inject(AskService);
  private readonly notifications = inject(NotificationService);

  readonly chosenLine = signal('');
  readonly chosenStop = signal('');
  readonly check = new Reading<InspectionCheck>();
  readonly mistake = signal('');
  readonly reported = signal(false);
  readonly demo = signal<readonly InspectionDemoCard[]>([]);

  readonly number = cardNumber;
  readonly time = formatTime;
  readonly day = formatDay;
  readonly reason = refusalName;
  readonly advice = adviceOf;
  readonly situations = SITUATIONS;

  readonly stops = computed(() => this.network.line(this.chosenLine())?.sections ?? []);
  readonly ready = computed(() => this.stops().some(stop => stop.code === this.chosenStop()));

  private readonly input = viewChild<ElementRef<HTMLInputElement>>('uid');
  /** Une même lecture garde son numéro de demande : renvoyée après une coupure, elle n'est pas comptée deux fois. */
  private pending: { uid: string; place: string; requestId: string } | null = null;

  constructor() {
    const stage = inject(PocketStage);
    void this.network.load();
    effect(() => stage.show(this.duty.scene()));
    effect(() => {
      if (!this.check.value() && this.duty.place()) this.input()?.nativeElement.focus({ preventScroll: true });
    });
    this.api.demoCards().subscribe(cards => this.demo.set(cards));
  }

  chooseLine(code: string): void {
    this.chosenLine.set(code);
    this.chosenStop.set(this.stops()[0]?.code ?? '');
  }

  start(): void {
    if (this.ready()) this.duty.move({ line: this.chosenLine(), stop: this.chosenStop() });
  }

  advance(): void {
    const next = this.duty.nextStop();
    if (next) this.duty.move({ line: this.duty.place()!.line, stop: next.code });
  }

  leave(): void {
    this.next();
    this.chosenLine.set('');
    this.chosenStop.set('');
    this.duty.move(null);
  }

  submit(event: Event, text: string): void {
    event.preventDefault();
    const uid = parseCardNumber(text);
    this.mistake.set(uid ? '' : 'Un numéro de carte a de 8 à 20 caractères : des chiffres et les lettres A à F.');
    if (uid) void this.read(uid);
  }

  async read(uid: string): Promise<void> {
    const place = this.duty.place();
    if (!place || this.check.busy()) return;
    const key = `${place.line}/${place.stop}`;
    if (this.pending?.uid !== uid || this.pending.place !== key) this.pending = { uid, place: key, requestId: crypto.randomUUID() };
    this.mistake.set('');
    this.reported.set(false);
    const answer = await this.check.load(this.api.check({ requestId: this.pending.requestId, cardUid: uid, lineCode: place.line, sectionCode: place.stop }));
    if (!answer) return;
    this.pending = null;
    navigator.vibrate?.(answer.accepted ? 60 : [90, 70, 90]);
  }

  next(): void {
    this.check.clear();
    this.mistake.set('');
    this.reported.set(false);
  }

  async report(check: InspectionCheck): Promise<void> {
    const requestId = crypto.randomUUID();
    const answer = await this.ask.open({
      title: 'Dresser un constat',
      text: `Carte ${cardNumber(check.cardUid)}. Le constat part au responsable. Aucune amende ne se paie ici.`,
      fields: [
        { id: 'kind', label: 'Motif', type: 'select', options: offencesFor(check.accepted), value: likelyOffence(check) },
        { id: 'note', label: 'Précision, sans nom de personne', type: 'textarea', maxLength: 240, optional: true }
      ],
      action: 'Envoyer le constat',
      danger: true,
      run: values => this.api.report({ requestId, checkId: check.id, kind: values['kind'], lineCode: check.lineCode, sectionCode: check.sectionCode, note: values['note'] || null })
    });
    if (!answer) return;
    this.reported.set(true);
    this.notifications.success('Constat envoyé', 'Le responsable le voit dès maintenant.');
  }
}
