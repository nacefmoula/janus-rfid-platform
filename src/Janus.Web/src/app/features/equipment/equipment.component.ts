import { ChangeDetectionStrategy, Component, OnInit, computed, inject, input, signal } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { CityScene, CityStageComponent } from '../../city/city-stage.component';
import { CityLabel, lineLabelsOf } from '../../city/labels';
import type { Point } from '../../city/engine/city.js';
import { LivePassages, TerminalPosition } from '../../core/models/passage.model';
import { NetworkService } from '../../core/services/network.service';
import { NotificationService } from '../../core/services/notification.service';
import { PassageApiService } from '../../core/services/passage-api.service';
import { SessionService } from '../../core/services/session.service';
import { Equipment, EquipmentType, TerminalsApiService } from '../../core/services/terminals-api.service';
import { formatCount, formatMoment, formatPlural, formatTime } from '../../core/utils/format';
import { Reading } from '../../core/utils/reading';
import { AskService } from '../../shared/ask/ask.service';
import { IconComponent } from '../../shared/components/icon/icon.component';
import { LineBadgeComponent } from '../../shared/components/line-badge/line-badge.component';

const CODE = '[A-Z0-9][A-Z0-9\\-]{2,79}';

/** Bornes et guichets : lesquels travaillent, où ils ont été vus, et leur clé d'accès. */
@Component({
  selector: 'app-equipment',
  imports: [CityStageComponent, IconComponent, LineBadgeComponent, RouterLink],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './equipment.component.html',
  styleUrl: './equipment.component.css'
})
export class EquipmentComponent implements OnInit {
  readonly network = inject(NetworkService);
  private readonly api = inject(TerminalsApiService);
  private readonly passages = inject(PassageApiService);
  private readonly session = inject(SessionService);
  private readonly ask = inject(AskService);
  private readonly notifications = inject(NotificationService);
  private readonly router = inject(Router);

  /** Équipement demandé dans l'adresse. */
  readonly code = input<string>();

  readonly types: readonly (readonly [EquipmentType | '', string])[] = [['', 'Tous'], ['TERMINAL', 'Bornes'], ['COUNTER', 'Guichets']];
  readonly type = signal<EquipmentType | ''>('');
  readonly search = signal('');
  readonly count = formatCount;
  readonly plural = formatPlural;
  readonly time = formatTime;
  readonly moment = formatMoment;

  readonly list = new Reading<Equipment[]>();
  private readonly live = new Reading<LivePassages>();
  private readonly positions = computed(() => new Map(this.live.value()?.terminals.map(position => [position.terminalCode, position])));

  readonly rows = computed(() => {
    const words = this.search().trim().toLowerCase();
    return (this.list.value() ?? [])
      .filter(item => (!this.type() || item.type === this.type()) && (!words || `${item.code} ${item.label}`.toLowerCase().includes(words)))
      .map(item => ({ ...item, position: this.positions().get(item.code) ?? null }))
      .sort((a, b) => Number(b.status === 'Active') - Number(a.status === 'Active') || a.code.localeCompare(b.code, 'fr', { numeric: true }));
  });
  readonly seen = computed(() => this.rows().filter(row => row.position).length);
  readonly chosen = computed(() => {
    const item = this.list.value()?.find(row => row.code === this.code());
    return item ? { ...item, position: this.positions().get(item.code) ?? null } : null;
  });

  readonly scene = computed<CityScene>(() => {
    const chosen = this.chosen()?.position;
    return {
      key: chosen ? `equipement-${chosen.terminalCode}` : 'equipements',
      state: { hour: 10.7, focus: chosen?.lineCode ?? null, vehicles: false, colors: Object.fromEntries(this.network.lines().map(line => [line.lineCode, line.color])) },
      camera: city => {
        const stop = chosen && this.stopOf(city.lines, chosen);
        return stop ? { x: stop[0], y: stop[1], d: 2600, az: 0.35, el: 0.8 } : city.fit(Object.values(city.lines).flatMap(line => line.P), { az: 0.35, el: 0.95, margin: 1.02 });
      },
      labels: city => [
        ...lineLabelsOf(city.lines, this.network.captions(city), chosen?.lineCode ?? null),
        ...this.devices(city.lines)
      ]
    };
  });

  ngOnInit(): void {
    void this.network.load();
    void this.list.load(this.api.list());
    void this.live.load(this.passages.live(this.session.organization()));
  }

  choose(code: string | null): void {
    void this.router.navigate([], { queryParams: { code }, replaceUrl: true });
  }

  async add(): Promise<void> {
    const answer = await this.ask.open({
      title: 'Ajouter un équipement',
      text: 'Janus donne une clé une seule fois : gardez-la pour régler la borne ou le guichet.',
      fields: [
        { id: 'type', label: 'Type', type: 'select', options: [['TERMINAL', 'Borne à bord'], ['COUNTER', 'Guichet']] },
        { id: 'code', label: 'Code', pattern: CODE, hint: 'Majuscules, chiffres et tirets, par exemple RAME-4-05.' },
        { id: 'label', label: 'Nom', maxLength: 120, hint: 'Là où il se trouve : ligne, station ou véhicule.' },
        { id: 'journalPublicKey', label: 'Clé publique du guichet', type: 'textarea', optional: true, hint: 'Guichet seulement : le poste la donne à son installation. Elle sert à vérifier chacune de ses ventes.' }
      ],
      action: 'Ajouter',
      run: ({ type, code, label, journalPublicKey }) => this.api.enroll({ type: type as EquipmentType, code: code.trim(), label: label.trim(), journalPublicKey: journalPublicKey.trim() || undefined })
    });
    if (!answer) return;
    const added = answer.result as Equipment & { token: string };
    await this.list.load(this.api.list());
    this.choose(added.code);
    await this.showKey(added);
  }

  /** Équipement réparé, ou clé peut-être connue de quelqu'un : tout ce qu'il avait est refusé, il garde son code. */
  async resetKey(item: Equipment): Promise<void> {
    const answer = await this.ask.open({
      title: `Donner une nouvelle clé à ${item.code} ?`,
      text: "Sa clé et son certificat actuels sont refusés aussitôt. L'équipement s'arrête jusqu'à ce que la nouvelle clé y soit saisie.",
      fields: [{ id: 'reason', label: 'Motif', hint: 'Il reste dans le journal.' }],
      action: 'Donner une nouvelle clé',
      run: ({ reason }) => this.api.resetKey(item.code, reason)
    });
    if (!answer) return;
    await this.list.load(this.api.list());
    await this.showKey(answer.result as Equipment & { token: string });
  }

  async revoke(item: Equipment): Promise<void> {
    const answer = await this.ask.open({
      title: `Révoquer ${item.code} ?`,
      text: "Sa clé ne marchera plus jamais. Pour s'en servir de nouveau, il faudra l'ajouter avec un autre code.",
      fields: [{ id: 'reason', label: 'Motif', hint: 'Il reste dans le journal.' }],
      action: 'Révoquer',
      danger: true,
      run: ({ reason }) => this.api.revoke(item.code, reason)
    });
    if (!answer) return;
    this.notifications.success(`${item.code} est révoqué`, 'Le serveur refuse désormais sa clé.');
    await this.list.load(this.api.list());
  }

  private showKey(equipment: { code: string; token: string }): Promise<unknown> {
    return this.ask.open({ title: `Clé de ${equipment.code}`, text: 'Copiez-la maintenant. Elle ne sera plus jamais montrée.', secret: equipment.token });
  }

  /** Une étiquette par borne vue aujourd'hui, à l'arrêt de son dernier passage. */
  private devices(lines: Parameters<typeof lineLabelsOf>[0]): CityLabel[] {
    return [...this.positions().values()].flatMap(position => {
      const stop = this.stopOf(lines, position);
      const chosen = position.terminalCode === this.code();
      return stop
        ? [{ key: position.terminalCode, text: position.terminalCode, kind: 'device' as const, anchors: [stop], priority: chosen ? 100 : 30, action: true, line: position.lineCode, color: this.network.color(position.lineCode) }]
        : [];
    });
  }

  /** Point de l'arrêt où une borne a été vue. */
  private stopOf(lines: Parameters<typeof lineLabelsOf>[0], position: TerminalPosition): Point | null {
    const line = lines[position.lineCode];
    const distance = line?.s[this.network.stopIndex(position.lineCode, position.sectionCode)];
    if (distance === undefined) return null;
    const { x, y } = line.at(distance);
    return [x, y];
  }
}
