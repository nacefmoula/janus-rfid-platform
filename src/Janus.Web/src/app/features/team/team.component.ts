import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { FieldActivity, FieldMessage, FieldReport, reportName } from '../../core/models/field.model';
import { ROLE_NAMES } from '../../core/models/session.model';
import { AccountAccess, AccountsApiService, TeamAccount } from '../../core/services/accounts-api.service';
import { FieldApiService } from '../../core/services/field-api.service';
import { NetworkService } from '../../core/services/network.service';
import { NotificationService } from '../../core/services/notification.service';
import { SessionService } from '../../core/services/session.service';
import { TerminalsApiService } from '../../core/services/terminals-api.service';
import { formatCount, formatMoment, formatPlural } from '../../core/utils/format';
import { Listing, Reading } from '../../core/utils/reading';
import { firstValueFrom } from 'rxjs';
import { AskService } from '../../shared/ask/ask.service';
import { IconComponent } from '../../shared/components/icon/icon.component';
import { LineBadgeComponent } from '../../shared/components/line-badge/line-badge.component';

type Tab = 'accounts' | 'field' | 'messages';

/** Rôles qu'un responsable donne ; le compte d'un voyageur naît de son dossier, celui de la plateforme n'est pas à lui. */
const TEAM_ROLES = ['COUNTER_CLERK', 'INSPECTOR', 'ACCOUNTANT', 'MANAGER'] as const;

/** L'équipe : les comptes, ce que les contrôleurs relèvent, et les messages qu'ils reçoivent. */
@Component({
  selector: 'app-team',
  imports: [IconComponent, LineBadgeComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './team.component.html',
  styleUrl: './team.component.css'
})
export class TeamComponent {
  readonly network = inject(NetworkService);
  private readonly api = inject(AccountsApiService);
  private readonly field = inject(FieldApiService);
  private readonly terminals = inject(TerminalsApiService);
  private readonly session = inject(SessionService);
  private readonly ask = inject(AskService);
  private readonly notifications = inject(NotificationService);

  readonly tabs: readonly (readonly [Tab, string])[] = [['accounts', 'Comptes'], ['field', 'Terrain'], ['messages', 'Messages']];
  readonly tab = signal<Tab>('accounts');
  readonly roleNames = ROLE_NAMES;
  readonly moment = formatMoment;
  readonly count = formatCount;
  readonly plural = formatPlural;
  readonly reportName = reportName;

  readonly accounts = new Reading<{ items: TeamAccount[] }>();
  readonly activity = new Reading<FieldActivity>();
  readonly reports = new Listing<FieldReport>(afterId => this.field.reports(afterId));
  readonly messages = new Reading<FieldMessage[]>();
  readonly own = computed(() => this.session.account()?.login);
  readonly checked = computed(() => (this.activity.value()?.inspectors ?? []).reduce((sum, inspector) => sum + inspector.checked, 0));

  constructor() {
    void this.network.load();
    this.open('accounts');
  }

  /** Ce que le responsable doit savoir avant de croire un signalement : envoyé plus tard, numéro tapé, réponses contraires. */
  doubts(report: FieldReport): string {
    const { check } = report;
    return [
      report.receivedAt && `Heure donnée par le téléphone, reçu le ${formatMoment(report.receivedAt)}.`,
      check?.source === 'TYPED' && 'Numéro tapé, pas lu.',
      check?.contradicted && "Un autre contrôle de cette carte, le même jour, a donné la réponse contraire."
    ].filter(Boolean).join(' ');
  }

  open(tab: Tab): void {
    this.tab.set(tab);
    if (tab === 'accounts') void this.accounts.load(this.api.list());
    else if (tab === 'messages') void this.messages.load(this.field.messages());
    else {
      void this.activity.load(this.field.activity());
      void this.reports.open();
    }
  }

  async add(): Promise<void> {
    const equipment = await firstValueFrom(this.terminals.list()).catch(() => []);
    const counters = equipment.filter(item => item.type === 'COUNTER' && item.status === 'Active');
    const answer = await this.ask.open({
      title: 'Ajouter un compte',
      text: 'Un compte par personne. Elle choisira son mot de passe à sa première connexion.',
      fields: [
        { id: 'displayName', label: 'Prénom et nom', maxLength: 120 },
        { id: 'login', label: 'Identifiant', pattern: '[a-z0-9][a-z0-9.\\-]{2,63}', hint: 'En minuscules, par exemple prenom.nom. Il ne changera plus.' },
        { id: 'role', label: 'Rôle', type: 'select', options: TEAM_ROLES.map(role => [role, ROLE_NAMES[role]]) },
        { id: 'counterCode', label: 'Guichet confié', type: 'select', options: [['', 'Aucun'], ...counters.map(item => [item.code, item.label] as const)], hint: 'Pour un agent de guichet seulement.' }
      ],
      action: 'Ajouter',
      run: values => this.api.create({ login: values['login'].trim(), displayName: values['displayName'].trim(), role: values['role'], counterCode: values['counterCode'] || null })
    });
    if (answer) await this.showAccess(answer.result as AccountAccess);
  }

  async reset(account: TeamAccount): Promise<void> {
    const answer = await this.ask.open({
      title: `Refaire l'accès de ${account.displayName ?? account.login} ?`,
      text: "Son mot de passe et sa double vérification sont effacés, et ses sessions se ferment. Vérifiez d'abord que la demande vient bien de cette personne.",
      fields: [{ id: 'reason', label: 'Motif' }],
      action: "Refaire l'accès",
      run: ({ reason }) => this.api.resetAccess(account.id, reason)
    });
    if (answer) await this.showAccess(answer.result as AccountAccess);
  }

  async setEnabled(account: TeamAccount, enabled: boolean): Promise<void> {
    const name = account.displayName ?? account.login;
    const answer = await this.ask.open({
      title: enabled ? `Rendre l'accès à ${name} ?` : `Couper l'accès de ${name} ?`,
      text: enabled ? 'La personne pourra se connecter avec son mot de passe.' : 'Ses sessions se ferment tout de suite. Ce qu’elle a fait reste dans le journal.',
      fields: [{ id: 'reason', label: 'Motif' }],
      action: enabled ? "Rendre l'accès" : "Couper l'accès",
      danger: !enabled,
      run: ({ reason }) => this.api.setEnabled(account.id, enabled, reason)
    });
    if (!answer) return;
    this.notifications.success(name, enabled ? 'La personne peut se connecter.' : 'La personne ne peut plus se connecter.');
    this.open('accounts');
  }

  async write(): Promise<void> {
    const answer = await this.ask.open({
      title: 'Message aux contrôleurs',
      fields: [{ id: 'text', label: 'Message', type: 'textarea', maxLength: 160, hint: '160 caractères au plus. Il ne peut plus être changé.' }],
      action: 'Envoyer',
      run: ({ text }) => this.field.send(text)
    });
    if (answer) this.open('messages');
  }

  private async showAccess({ account, temporaryPassword }: AccountAccess): Promise<void> {
    this.open('accounts');
    await this.ask.open({
      title: `Accès de ${account.login}`,
      text: 'Donnez ce mot de passe provisoire à la personne, de la main à la main. Il ne sera plus jamais montré.',
      secret: temporaryPassword
    });
  }
}
