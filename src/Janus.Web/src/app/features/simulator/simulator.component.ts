import { Component, inject, OnInit, OnDestroy, signal, computed, ChangeDetectionStrategy } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Observable, Subscription, of, switchMap, map } from 'rxjs';
import { JanusApiService } from '../../core/services/api.service';
import { SessionService } from '../../core/services/session.service';
import { ValidationSessionService } from '../../core/services/validation-session.service';
import { NotificationService } from '../../core/services/notification.service';
import { SectionSource, SimulatorPassageRequest, SimulatorPassageResult } from '../../core/models/terminal-simulator.model';
import { BadgeComponent } from '../../shared/components/badge/badge.component';

/** Profil et produit du catalogue de démonstration (DEMO-TRANSIT) utilisés pour émettre une carte de test. */
export const DEMO_PROFILE_CODE = 'CIVIL';
export const DEMO_PRODUCT_CODE = 'RESEAU-30';

/** Libellés des motifs de la règle en 6 étapes (ADR-010 §5) et des signaux propres à la borne. */
export const PASSAGE_REASON_LABELS: Readonly<Record<string, string>> = {
  SUBSCRIPTION_VALID: 'Abonnement valable',
  NO_SUBSCRIPTION: 'Aucun abonnement sur la carte',
  ALREADY_VALIDATED: 'Déjà validée il y a moins de 60 s (anti-retour)',
  CARD_OPPOSED: 'Carte en opposition (perte, vol ou révocation)',
  PROFILE_EXPIRED: 'Profil expiré',
  SUBSCRIPTION_NOT_IN_PERIOD: 'Abonnement hors de sa période',
  OUTSIDE_PERIMETER: 'Hors du périmètre de l\'abonnement',
  DAY_NOT_COVERED: 'Jour non couvert par l\'abonnement',
  CARD_EXPIRED: 'Carte expirée',
  CARD_NOT_AUTHENTICATED: 'Carte non authentifiée',
  CARD_DATA_INVALID: 'Données de la carte invalides',
  CARD_COUNTER_REWIND: 'Compteur de la carte en recul',
  EQUIPMENT_OPPOSED: 'Borne en opposition',
  SAM_UNAVAILABLE: 'Module de sécurité indisponible',
  CARD_WRITE_ABORTED: 'Carte retirée pendant l\'écriture : présentez-la à nouveau',
  JOURNAL_UNAVAILABLE: 'Journal de la borne indisponible'
};

/**
 * Simulateur de borne (lot 7.3a, décision R8) : la borne TERMINAL-DEMO-01 hébergée par l'API lit et écrit les cartes
 * virtuelles émises par le guichet de démonstration, applique la règle en 6 étapes et envoie chaque passage par la vraie
 * route des lots. Aucun montant ni solde. Session administrateur, API en Development seulement.
 */
@Component({
  selector: 'app-simulator',
  standalone: true,
  imports: [CommonModule, FormsModule, BadgeComponent],
  templateUrl: './simulator.component.html',
  changeDetection: ChangeDetectionStrategy.Eager,
  styleUrls: ['./simulator.component.css']
})
export class SimulatorComponent implements OnInit, OnDestroy {
  private readonly api = inject(JanusApiService);
  readonly session = inject(SessionService);
  readonly validationSession = inject(ValidationSessionService);
  private readonly notification = inject(NotificationService);

  readonly demoProductCode = DEMO_PRODUCT_CODE;
  readonly isAdmin = computed(() => this.session.activeRole() === 'ADMIN');

  /** Cartes virtuelles émises par le guichet de démonstration depuis le démarrage de l'API (la plus récente d'abord). */
  readonly demoCards = signal<string[]>([]);
  readonly loadingCards = signal(false);
  readonly simulatorUnavailable = signal<string | null>(null);
  readonly isIssuing = signal(false);
  readonly isProcessing = signal(false);

  selectedUid = '';
  lineId = '3';
  sectionId = 'S01';
  sectionSource: SectionSource = 'GPS';

  readonly currentResult = signal<SimulatorPassageResult | null>(null);
  readonly currentError = signal<{ status: number; error: string; message: string } | null>(null);
  readonly lastDurationMs = signal<number>(0);
  readonly lastRequestSent = signal<SimulatorPassageRequest | null>(null);

  private sessionSub?: Subscription;
  private cardsSub?: Subscription;
  private issueSub?: Subscription;
  private passageSub?: Subscription;

  ngOnInit(): void {
    if (this.isAdmin()) {
      this.loadDemoCards();
    }
    this.sessionSub = this.session.sessionChanges$.subscribe((role) => this.onSessionChanged(role));
  }

  ngOnDestroy(): void {
    this.sessionSub?.unsubscribe();
    this.cardsSub?.unsubscribe();
    this.issueSub?.unsubscribe();
    this.passageSub?.unsubscribe();
  }

  reasonLabel(code: string | null | undefined): string {
    if (!code) return '';
    return PASSAGE_REASON_LABELS[code] ?? code;
  }

  private onSessionChanged(role: string): void {
    this.cardsSub?.unsubscribe();
    this.issueSub?.unsubscribe();
    this.passageSub?.unsubscribe();

    this.demoCards.set([]);
    this.selectedUid = '';
    this.currentResult.set(null);
    this.currentError.set(null);
    this.lastRequestSent.set(null);
    this.simulatorUnavailable.set(null);
    this.loadingCards.set(false);
    this.isIssuing.set(false);
    this.isProcessing.set(false);

    if (role === 'ADMIN') {
      this.loadDemoCards();
    }
  }

  loadDemoCards(selectUid?: string): void {
    this.cardsSub?.unsubscribe();
    const expectedVersion = this.session.sessionVersion();
    this.loadingCards.set(true);

    this.cardsSub = this.api.getDemoCounterJournal().subscribe({
      next: (journal) => {
        if (this.session.sessionVersion() !== expectedVersion) return;
        const uids = [...new Set(journal.entries
          .filter(e => e.type === 'CARD_ISSUE')
          .map(e => e.cardUid)
          .reverse())];
        this.demoCards.set(uids);
        this.simulatorUnavailable.set(null);
        this.loadingCards.set(false);
        if (selectUid && uids.includes(selectUid)) {
          this.selectedUid = selectUid;
        } else if (!uids.includes(this.selectedUid)) {
          this.selectedUid = uids[0] ?? '';
        }
      },
      error: (err) => {
        if (this.session.sessionVersion() !== expectedVersion) return;
        this.demoCards.set([]);
        this.loadingCards.set(false);
        this.simulatorUnavailable.set(err?.status === 404
          ? 'Le simulateur n\'est monté que si l\'API tourne en Development avec CardSecurity__Mode=Simulation.'
          : (err?.error?.message || 'Guichet de démonstration indisponible.'));
      }
    });
  }

  /**
   * Émet une carte civile au guichet de démonstration, lui vend l'abonnement de démonstration si demandé, puis envoie
   * les ventes à la plateforme : la carte existe alors côté plateforme et la borne peut la contrôler.
   */
  issueDemoCard(withSubscription: boolean): void {
    this.issueSub?.unsubscribe();
    const expectedVersion = this.session.sessionVersion();
    this.isIssuing.set(true);

    this.issueSub = this.api.issueDemoCard(DEMO_PROFILE_CODE).pipe(
      switchMap(issued => {
        if (!issued.outcome.succeeded) {
          throw new Error(`Émission refusée : ${issued.outcome.refusal ?? 'motif inconnu'}`);
        }
        return withSubscription ? this.sellDemoSubscription(issued.cardUid) : of(issued.cardUid);
      }),
      switchMap(uid => this.api.syncDemoCounter().pipe(map(() => uid)))
    ).subscribe({
      next: (uid) => {
        if (this.session.sessionVersion() !== expectedVersion) return;
        this.isIssuing.set(false);
        this.notification.success('Carte émise', withSubscription
          ? `Carte ${uid} émise avec l'abonnement ${DEMO_PRODUCT_CODE}.`
          : `Carte ${uid} émise sans abonnement.`);
        this.loadDemoCards(uid);
      },
      error: (err) => {
        if (this.session.sessionVersion() !== expectedVersion) return;
        this.isIssuing.set(false);
        this.notification.warning('Guichet de démonstration', err?.error?.message || err?.message || 'Émission impossible.');
      }
    });
  }

  private sellDemoSubscription(uid: string): Observable<string> {
    return this.api.quoteDemoSubscription(uid, DEMO_PRODUCT_CODE).pipe(
      switchMap(quote => {
        if (!quote.isAllowed || quote.amountMillimes === null || !quote.lastServiceDay) {
          throw new Error(`Vente refusée : ${quote.refusal ?? 'motif inconnu'}`);
        }
        return this.api.sellDemoSubscription(uid, DEMO_PRODUCT_CODE, quote.amountMillimes, quote.lastServiceDay);
      }),
      map(outcome => {
        if (!outcome.succeeded) {
          throw new Error(`Vente refusée : ${outcome.refusal ?? 'motif inconnu'}`);
        }
        return uid;
      })
    );
  }

  /** Présente la carte sélectionnée à la borne de démonstration. */
  presentCard(): void {
    const uid = this.selectedUid;
    if (!uid) {
      this.notification.warning('Carte requise', 'Émettez ou sélectionnez d\'abord une carte de démonstration.');
      return;
    }
    const request: SimulatorPassageRequest = {
      cardUid: uid,
      lineId: this.lineId.trim().toUpperCase(),
      sectionId: this.sectionId.trim().toUpperCase(),
      sectionSource: this.sectionSource
    };

    this.passageSub?.unsubscribe();
    const expectedVersion = this.session.sessionVersion();
    this.isProcessing.set(true);
    this.currentResult.set(null);
    this.currentError.set(null);
    this.lastRequestSent.set(request);
    const start = performance.now();

    this.passageSub = this.api.simulatePassage(request).subscribe({
      next: (res) => {
        if (this.session.sessionVersion() !== expectedVersion) return;
        const duration = Math.round(performance.now() - start);
        this.lastDurationMs.set(duration);
        this.currentResult.set(res);
        this.isProcessing.set(false);
        this.validationSession.addEntry({ id: crypto.randomUUID(), timestamp: new Date(), request, response: res, durationMs: duration });
      },
      error: (err) => {
        if (this.session.sessionVersion() !== expectedVersion) return;
        const duration = Math.round(performance.now() - start);
        this.lastDurationMs.set(duration);
        this.isProcessing.set(false);
        const errorInfo = {
          status: err?.status || 0,
          error: err?.error?.error || 'HTTP_ERROR',
          message: err?.error?.message || err?.message || 'Erreur lors du passage'
        };
        this.currentError.set(errorInfo);
        this.validationSession.addEntry({ id: crypto.randomUUID(), timestamp: new Date(), request, error: errorInfo, durationMs: duration });
      }
    });
  }
}
