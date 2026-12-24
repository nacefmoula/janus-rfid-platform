import { ChangeDetectionStrategy, Component, OnInit, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { Router } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { CardState, Holder, HolderProof, HolderSearchResult, KnownCard } from '../../core/models/counter.model';
import { ProfileVersion } from '../../core/models/referential.model';
import { CardOpening } from '../../core/services/card-opening.service';
import { HolderPurgePreview, HoldersApiService, TravellerAccess } from '../../core/services/holders-api.service';
import { NetworkService } from '../../core/services/network.service';
import { NotificationService } from '../../core/services/notification.service';
import { ReferentialApiService } from '../../core/services/referential-api.service';
import { SessionService } from '../../core/services/session.service';
import { accessCode } from '../../core/utils/access-code';
import { shortCardNumber } from '../../core/utils/card-number';
import { formatCount } from '../../core/utils/format';
import { Reading } from '../../core/utils/reading';
import { formatDay } from '../../core/utils/service-day';
import { AskField, AskService } from '../../shared/ask/ask.service';
import { IconComponent } from '../../shared/components/icon/icon.component';

const CORRECTION_REASONS = [['DATA_ENTRY_ERROR', 'Erreur de saisie'], ['HOLDER_REQUEST', 'Demande du client']] as const;
const WITHDRAWAL_REASONS = [['DOCUMENT_INVALID', 'Document non valable'], ['DATA_ENTRY_ERROR', 'Erreur de saisie'], ['FRAUD_SUSPECTED', 'Fraude suspectée'], ['HOLDER_REQUEST', 'Demande du client']] as const;
const ACCESS_REASONS = [['FIRST_ACCESS', 'Premier accès'], ['FORGOTTEN_PASSWORD', 'Mot de passe oublié'], ['PHONE_CHANGED', 'Téléphone perdu ou changé']] as const;
const ERASURE_REASONS = [['HOLDER_REQUEST', 'Demande du client'], ['PURPOSE_ENDED', 'Dossier devenu inutile']] as const;

const CARD_STATES: Readonly<Record<CardState, string>> = { USABLE: 'En service', BLOCKED: 'Bloquée', LOST: 'Perdue', STOLEN: 'Volée' };
const PROOF_STATES: Readonly<Record<string, readonly [label: string, tone: string]>> = {
  VALID: ['Valable', 'ok'], EXPIRED: ['Expiré', 'warn'], WITHDRAWN: ['Retiré', 'bad']
};

/** Clients de la société : retrouver un dossier, le corriger, et suivre ses cartes et ses documents. */
@Component({
  selector: 'app-clients',
  imports: [IconComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './clients.component.html',
  styleUrl: './clients.component.css'
})
export class ClientsComponent implements OnInit {
  private readonly api = inject(HoldersApiService);
  private readonly referential = inject(ReferentialApiService);
  private readonly session = inject(SessionService);
  private readonly network = inject(NetworkService);
  private readonly ask = inject(AskService);
  private readonly notifications = inject(NotificationService);
  private readonly router = inject(Router);
  readonly cardOpening = inject(CardOpening);

  /** Dossier ouvert, dans l'adresse : un numéro interne, sans donnée personnelle. */
  readonly client = input<string>();

  readonly name = signal('');
  readonly birthDate = signal('');
  readonly results = new Reading<HolderSearchResult>();
  readonly holder = new Reading<Holder>();
  readonly cards = new Reading<KnownCard[]>();
  readonly purge = new Reading<HolderPurgePreview>();
  private readonly profiles = signal<readonly ProfileVersion[]>([]);

  readonly canErase = computed(() => this.session.can('holders:erase'));
  readonly fullName = computed(() => {
    const holder = this.holder.value();
    return !holder ? '' : holder.erased ? 'Client effacé' : `${holder.firstName} ${holder.lastName}`;
  });

  readonly shortCard = shortCardNumber;
  readonly formatDay = formatDay;
  readonly count = formatCount;
  readonly cardState = (state: CardState): string => CARD_STATES[state];
  readonly proofState = (proof: HolderProof) => PROOF_STATES[proof.status] ?? [proof.status, ''];
  readonly profileName = (code: string): string => this.profiles().find(profile => profile.profileCode === code)?.name ?? code;

  private searching?: ReturnType<typeof setTimeout>;

  constructor() {
    effect(() => {
      const id = Number(this.client());
      untracked(() => (id > 0 ? this.read(id) : this.close()));
    });
  }

  ngOnInit(): void {
    void this.readProfiles();
    if (this.canErase()) void this.purge.load(this.api.purgePreview());
  }

  /** La recherche attend la fin de la frappe, et au moins deux lettres du nom. */
  search(): void {
    clearTimeout(this.searching);
    if (this.name().trim().length < 2) {
      this.results.clear();
      return;
    }
    this.searching = setTimeout(() => void this.results.load(this.api.search(this.name().trim(), this.birthDate() || null)), 250);
  }

  open(id: number | null): void {
    void this.router.navigate([], { queryParams: { client: id }, replaceUrl: true });
  }

  async correct(holder: Holder): Promise<void> {
    const answer = await this.ask.open({
      title: 'Corriger ce dossier',
      fields: [
        { id: 'lastName', label: 'Nom', value: holder.lastName ?? '', maxLength: 64 },
        { id: 'firstName', label: 'Prénom', value: holder.firstName ?? '', maxLength: 64 },
        { id: 'birthDate', label: 'Date de naissance', type: 'date', value: holder.birthDate ?? '' },
        { id: 'reasonCode', label: 'Motif', type: 'select', options: CORRECTION_REASONS }
      ],
      action: 'Enregistrer',
      run: ({ lastName, firstName, birthDate, reasonCode }) => this.api.correct(holder.id, { expectedRevision: holder.revision, lastName, firstName, birthDate, reasonCode })
    });
    if (answer) this.done('Dossier corrigé', 'La correction est dans le journal.', holder.id);
  }

  async addProof(holder: Holder): Promise<void> {
    const requestId = crypto.randomUUID();
    const reduced = this.profiles().filter(profile => profile.nature !== 'CIVIL' && profile.status === 'ACTIVE');
    const fields: AskField[] = [
      { id: 'profileCode', label: 'Tarif demandé', type: 'select', options: reduced.map(profile => [profile.profileCode, profile.name] as const) },
      { id: 'documentReference', label: 'Référence du document', maxLength: 32, hint: 'Aucune copie n’est gardée, seulement la référence.' },
      { id: 'issuer', label: 'Établissement', maxLength: 80, optional: true },
      { id: 'validUntil', label: 'Fin du document', type: 'date', optional: true, hint: 'Pour une gratuité seulement. Les autres tarifs finissent avec l’année.' }
    ];
    const answer = await this.ask.open({
      title: 'Ajouter un document',
      fields,
      action: 'Ajouter',
      run: values => this.api.addProof(holder.id, {
        requestId, profileCode: values['profileCode'], documentReference: values['documentReference'].trim().toUpperCase(), issuer: values['issuer'].trim() || null, validUntil: values['validUntil'] || null
      })
    });
    if (answer) this.done('Document ajouté', 'Le client peut demander son tarif au guichet.', holder.id);
  }

  async withdraw(holder: Holder, proof: HolderProof): Promise<void> {
    const answer = await this.ask.open({
      title: 'Retirer ce document ?',
      text: "Il ne donnera plus droit au tarif réduit. L'abonnement déjà vendu reste valable jusqu'à sa fin.",
      fields: [{ id: 'reasonCode', label: 'Motif', type: 'select', options: WITHDRAWAL_REASONS }],
      action: 'Retirer',
      danger: true,
      run: ({ reasonCode }) => this.api.withdrawProof(holder.id, proof.id, reasonCode)
    });
    if (answer) this.done('Document retiré', 'Le retrait est dans le journal.', holder.id);
  }

  async erase(holder: Holder): Promise<void> {
    const answer = await this.ask.open({
      title: `Effacer le dossier de ${this.fullName()} ?`,
      text: "Le nom, la date de naissance et les références des documents disparaissent pour toujours. Les ventes restent, sans nom.",
      fields: [{ id: 'reasonCode', label: 'Motif', type: 'select', options: ERASURE_REASONS }],
      action: 'Effacer pour toujours',
      danger: true,
      run: ({ reasonCode }) => this.api.erase(holder.id, reasonCode)
    });
    if (!answer) return;
    this.results.clear();
    this.name.set('');
    this.done('Dossier effacé', "Il n'y a plus de donnée personnelle dans ce dossier.", holder.id);
  }

  async giveAccess(holder: Holder): Promise<void> {
    const answer = await this.ask.open({
      title: `Donner un accès à ${this.fullName()} ?`,
      text: "Vérifiez d'abord sa pièce d'identité. Il verra sa carte, ses trajets et les lignes. S'il a déjà un accès, ses appareils sont déconnectés, avec un message, et ses anciens trajets ne sont plus montrés.",
      fields: [{ id: 'reason', label: 'Motif', type: 'select', options: ACCESS_REASONS }],
      action: "Donner l'accès",
      run: values => this.api.giveAccess(holder.id, values['reason'])
    });
    if (!answer) return;
    const { login, temporaryPassword } = answer.result as TravellerAccess;
    await this.ask.open({
      title: `Accès : ${login}`,
      text: "Remettez cet identifiant et ce mot de passe provisoire au client, ou laissez-le scanner le code avec l'application Janus Voyageur. Ils ne seront plus jamais montrés.",
      secret: temporaryPassword,
      scan: { text: accessCode(login, temporaryPassword), label: "Accès à scanner avec l'application Janus Voyageur" }
    });
  }

  private read(id: number): void {
    void this.holder.load(this.api.get(id));
    void this.cards.load(this.api.cards(id));
  }

  private close(): void {
    this.holder.clear();
    this.cards.clear();
  }

  private done(title: string, message: string, id: number): void {
    this.notifications.success(title, message);
    this.read(id);
    this.search();
  }

  private async readProfiles(): Promise<void> {
    await this.network.load();
    const { profiles } = await firstValueFrom(this.referential.getProfiles(this.session.organization(), this.network.serviceDay())).catch(() => ({ profiles: [] }));
    this.profiles.set(profiles);
  }
}
