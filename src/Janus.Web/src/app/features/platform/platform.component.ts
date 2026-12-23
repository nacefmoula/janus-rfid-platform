import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { CityScene, CityStageComponent } from '../../city/city-stage.component';
import { NotificationService } from '../../core/services/notification.service';
import { PlatformApiService, PlatformOrganization, PlatformOverview } from '../../core/services/platform-api.service';
import { formatCount, formatMoment, formatPlural, formatTime } from '../../core/utils/format';
import { Reading } from '../../core/utils/reading';
import { AskService } from '../../shared/ask/ask.service';
import { AccountMenuComponent } from '../../shared/components/account-menu/account-menu.component';
import { IconComponent } from '../../shared/components/icon/icon.component';
import { MarkComponent } from '../../shared/components/mark/mark.component';

/** La plateforme ne lit le réseau d'aucune société : tous les tracés de la carte ont donc la même couleur. */
const TRACES = Object.fromEntries(['1', '2', '3', '4', '5', '6', 'TGM', '20B', '33', '51A', '104', '635'].map(code => [code, '#5fa2ff']));

/** L'administrateur de la plateforme : le service répond-il, qui s'en sert, avec quelles clés et quels logiciels. */
@Component({
  selector: 'app-platform',
  imports: [AccountMenuComponent, CityStageComponent, IconComponent, MarkComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './platform.component.html',
  styleUrl: './platform.component.css'
})
export class PlatformComponent {
  private readonly api = inject(PlatformApiService);
  private readonly ask = inject(AskService);
  private readonly notifications = inject(NotificationService);

  readonly overview = new Reading<PlatformOverview>();
  readonly count = formatCount;
  readonly plural = formatPlural;
  readonly time = formatTime;
  readonly moment = formatMoment;

  readonly lamps = computed(() => {
    const value = this.overview.value();
    const sum = (of: (organization: PlatformOrganization) => number): number => value?.organizations.reduce((total, item) => total + of(item), 0) ?? 0;
    return [
      { name: 'Serveur et base de données', text: value ? 'En marche' : this.overview.busy() ? 'Vérification…' : 'Pas de réponse', on: !!value },
      { name: "Passages reçus aujourd'hui", text: value ? formatCount(sum(item => item.passagesToday)) : '', on: sum(item => item.passagesToday) > 0 },
      { name: "Ventes reçues aujourd'hui", text: value ? formatCount(sum(item => item.salesToday)) : '', on: sum(item => item.salesToday) > 0 }
    ];
  });

  readonly night: CityScene = {
    key: 'night',
    state: { hour: 21.5, colors: TRACES, vehicles: false },
    camera: city => city.fit(Object.values(city.lines).flatMap(line => line.P), { az: 0.35, el: 0.85, margin: 0.9 })
  };
  readonly frame = { drift: 0.012 };

  constructor() {
    this.load();
  }

  load(): void {
    void this.overview.load(this.api.overview());
  }

  equipmentName(type: string): string {
    return type === 'COUNTER' ? 'Guichets' : 'Bornes';
  }

  async create(): Promise<void> {
    const answer = await this.ask.open({
      title: 'Nouvelle société',
      text: 'Elle commence sans ligne, sans tarif et sans compte. Le code sert dans les adresses et ne change plus.',
      fields: [
        { id: 'name', label: 'Nom', maxLength: 120 },
        { id: 'code', label: 'Code', maxLength: 32, pattern: '[A-Za-z0-9][A-Za-z0-9\\-]{1,31}', hint: 'De 2 à 32 lettres, chiffres ou tirets' }
      ],
      action: 'Créer la société',
      run: values => this.api.create(values['code'].toUpperCase(), values['name'])
    });
    if (!answer) return;
    this.notifications.success('Société créée', answer.values['name']);
    this.load();
  }

  async changeStatus(organization: PlatformOrganization): Promise<void> {
    const suspends = organization.status === 'Active';
    const answer = await this.ask.open({
      title: `${suspends ? 'Suspendre' : 'Remettre en service'} ${organization.name}`,
      text: suspends
        ? 'Ses bornes, ses guichets et ses comptes sont refusés tout de suite. Les passages et les ventes gardés par les équipements arriveront à la reprise.'
        : 'Ses équipements et ses comptes peuvent de nouveau se connecter.',
      fields: [{ id: 'reason', label: 'Motif', maxLength: 200 }],
      action: suspends ? 'Suspendre la société' : 'Remettre en service',
      danger: suspends,
      run: values => this.api.changeStatus(organization.code, suspends ? 'Suspended' : 'Active', values['reason'])
    });
    if (!answer) return;
    this.notifications.success(suspends ? 'Société suspendue' : 'Société en service', organization.name);
    this.load();
  }
}
