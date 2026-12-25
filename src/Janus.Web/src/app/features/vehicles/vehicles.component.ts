import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { Vehicle } from '../../core/models/online.model';
import { ApplicationsApiService } from '../../core/services/applications-api.service';
import { NetworkService } from '../../core/services/network.service';
import { formatMoment, formatPlural } from '../../core/utils/format';
import { Reading } from '../../core/utils/reading';
import { AskService } from '../../shared/ask/ask.service';
import { LineBadgeComponent } from '../../shared/components/line-badge/line-badge.component';
import { QrComponent } from '../../shared/components/qr/qr.component';

/** Bus et leurs autocollants : un numéro à scanner à la montée, sans machine à bord. */
@Component({
  selector: 'app-vehicles',
  imports: [LineBadgeComponent, QrComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './vehicles.component.html',
  styleUrl: './vehicles.component.css'
})
export class VehiclesComponent implements OnInit {
  private readonly api = inject(ApplicationsApiService);
  private readonly ask = inject(AskService);
  readonly network = inject(NetworkService);

  readonly list = new Reading<Vehicle[]>();
  /** Bus dont l'autocollant est à imprimer. */
  readonly picked = signal<ReadonlySet<string>>(new Set());
  readonly stickers = computed(() => (this.list.value() ?? []).filter(vehicle => this.picked().has(vehicle.code)));
  readonly boardings = computed(() => (this.list.value() ?? []).reduce((sum, vehicle) => sum + vehicle.boardingsToday, 0));
  readonly plural = formatPlural;
  readonly moment = formatMoment;

  ngOnInit(): void {
    void this.network.load();
    this.read();
  }

  read(): void {
    void this.list.load(this.api.vehicles());
  }

  pick(code: string): void {
    this.picked.update(picked => {
      const next = new Set(picked);
      if (!next.delete(code)) next.add(code);
      return next;
    });
  }

  async add(): Promise<void> {
    const answer = await this.ask.open({
      title: 'Ajouter un bus',
      fields: [
        { id: 'code', label: 'Numéro du bus', pattern: '[A-Za-z0-9][A-Za-z0-9\\-]{0,15}', hint: 'Celui écrit sur le bus. Il ne change plus.' },
        this.lineField('')
      ],
      action: 'Ajouter',
      run: ({ code, line }) => this.api.addVehicle(code.trim().toUpperCase(), line || null)
    });
    if (!answer) return;
    this.pick((answer.result as Vehicle).code);
    this.read();
  }

  async changeLine(vehicle: Vehicle): Promise<void> {
    const answer = await this.ask.open({
      title: `Ligne du bus ${vehicle.code}`,
      text: 'Les montées reçues ensuite comptent pour cette ligne.',
      fields: [this.lineField(vehicle.lineCode ?? '')],
      action: 'Enregistrer',
      run: ({ line }) => this.api.changeLine(vehicle.code, line || null)
    });
    if (answer) this.read();
  }

  print(): void {
    window.print();
  }

  private lineField(value: string) {
    return {
      id: 'line', label: 'Ligne habituelle', type: 'select' as const, value, optional: true,
      options: [['', 'Il change de ligne'], ...this.network.lines().map(line => [line.lineCode, `Ligne ${line.lineCode}`] as const)] as const
    };
  }
}
