import { Injectable, inject } from '@angular/core';
import { HttpClient, HttpContext, HttpHeaders, HttpParams } from '@angular/common/http';
import { Observable, map } from 'rxjs';
import { ApiHealth, PrometheusMetricsSummary } from '../models/health.model';
import { TransitCard, SimulatorCard, CardDetail, CardUpsertRequest, CardAuditResponse, PagedResult, CardCreditRequest, CardCreditResult } from '../models/card.model';
import { ValidationRequest, ValidationResult } from '../models/validation.model';
import {
  DemoCardIssueResult, DemoCounterJournal, DemoCounterOutcome, DemoCounterSyncResult, DemoSubscriptionQuote,
  SimulatorPassageRequest, SimulatorPassageResult
} from '../models/terminal-simulator.model';
import { SKIP_AUTH_CONTEXT, SKIP_AUTH_HEADER } from '../interceptors/auth.interceptor';
import { SKIP_ERROR_TOAST_CONTEXT, SKIP_GLOBAL_ERROR_TOAST_HEADER } from '../interceptors/error.interceptor';

export interface ValidationRequestOptions {
  skipAuth?: boolean;
  skipErrorToast?: boolean;
}

@Injectable({
  providedIn: 'root'
})
export class JanusApiService {
  private readonly http = inject(HttpClient);

  // Utilise le chemin relatif (fonctionne avec le proxy Angular en dev et le reverse-proxy Nginx en prod)
  private readonly basePath = '';

  /**
   * Vérifie la santé de l'API (sélecteur public / healthcheck).
   */
  getHealth(): Observable<ApiHealth> {
    return this.http.get<ApiHealth>(`${this.basePath}/health`);
  }

  /**
   * Récupère l'inventaire paginé des cartes pour l'administration (avec solde financier et filtres serveur).
   * Requiert STRICTEMENT les droits Admin : GET /api/cards?page={page}&pageSize={pageSize}&q={q}&status={status}
   */
  getCards(page = 1, pageSize = 25, q?: string, status?: string): Observable<PagedResult<TransitCard>> {
    let params = new HttpParams()
      .set('page', page.toString())
      .set('pageSize', pageSize.toString());

    if (q && q.trim()) {
      params = params.set('q', q.trim());
    }
    if (status && status !== 'ALL') {
      params = params.set('status', status.trim());
    }

    return this.http.get<PagedResult<TransitCard>>(`${this.basePath}/api/cards`, { params });
  }

  /**
   * Récupère la liste minimale des cartes (uid, status, label sans solde financier) pour le simulateur ou la vue lecture borne.
   * Accessible aux rôles Terminal et Admin : GET /api/simulator/cards
   */
  getSimulatorCards(limit?: number, offset?: number): Observable<SimulatorCard[]> {
    let params = new HttpParams();
    if (limit !== undefined) params = params.set('limit', limit.toString());
    if (offset !== undefined) params = params.set('offset', offset.toString());
    return this.http.get<SimulatorCard[]>(`${this.basePath}/api/simulator/cards`, {
      params: params.keys().length > 0 ? params : undefined
    });
  }

  /**
   * JANUS-SEC-002: Vérifie la présence et le statut d'une carte sans exposer son solde ni ses transactions.
   * Accessible aux rôles Terminal et Admin : GET /api/simulator/cards/{uid}/presence
   */
  getCardPresence(uid: string): Observable<{ uid: string; status: string }> {
    return this.http.get<{ uid: string; status: string }>(
      `${this.basePath}/api/simulator/cards/${encodeURIComponent(uid.trim())}/presence`
    );
  }

  /**
   * Consulte le solde, le statut et l'historique de débit d'une carte spécifique.
   * JANUS-SEC-002: Requiert STRICTEMENT les droits Admin.
   * GET /api/cards/{uid}?limit={limit}&offset={offset}
   */
  getCard(uid: string, limit = 50, offset = 0): Observable<CardDetail> {
    const params = new HttpParams()
      .set('limit', limit.toString())
      .set('offset', offset.toString());

    return this.http.get<CardDetail>(`${this.basePath}/api/cards/${encodeURIComponent(uid.trim())}`, { params });
  }

  /**
   * Consulte les journaux d'audit administratif d'une carte avec pagination serveur.
   * Requiert STRICTEMENT les droits Admin (HTTP 403 si token terminal).
   * GET /api/cards/{uid}/audit?page={page}&pageSize={pageSize}
   */
  getCardAudit(uid: string, page = 1, pageSize = 25): Observable<CardAuditResponse> {
    const params = new HttpParams()
      .set('page', page.toString())
      .set('pageSize', pageSize.toString());

    return this.http.get<CardAuditResponse>(`${this.basePath}/api/cards/${encodeURIComponent(uid.trim())}/audit`, { params });
  }

  /**
   * Met à jour le solde (en millimes), le statut et/ou le libellé d'une carte avec motif d'audit.
   * Requiert STRICTEMENT les droits Admin (HTTP 403 si token terminal).
   * PUT /api/cards/{uid}
   */
  upsertCard(uid: string, request: CardUpsertRequest): Observable<TransitCard> {
    return this.http.put<TransitCard>(`${this.basePath}/api/cards/${encodeURIComponent(uid.trim())}`, request);
  }

  /**
   * Crédite une carte d'un montant (delta) de façon idempotente : rejouer le même operationId ne crédite qu'une fois.
   * Requiert STRICTEMENT les droits Admin (HTTP 403 si token terminal).
   * POST /api/cards/{uid}/credits
   */
  creditCard(uid: string, request: CardCreditRequest): Observable<CardCreditResult> {
    return this.http.post<CardCreditResult>(`${this.basePath}/api/cards/${encodeURIComponent(uid.trim())}/credits`, request);
  }

  /**
   * Soumet une transaction de validation de transport au validateur RFID.
   * Requiert le token Terminal.
   * POST /api/validations
   */
  validate(request: ValidationRequest, options?: ValidationRequestOptions): Observable<ValidationResult> {
    if (!options?.skipAuth && !options?.skipErrorToast) {
      return this.http.post<ValidationResult>(`${this.basePath}/api/validations`, request);
    }

    let context = new HttpContext();
    let headers = new HttpHeaders();

    if (options.skipAuth) {
      context = context.set(SKIP_AUTH_CONTEXT, true);
      headers = headers.set(SKIP_AUTH_HEADER, 'true');
    }
    if (options.skipErrorToast) {
      context = context.set(SKIP_ERROR_TOAST_CONTEXT, true);
      headers = headers.set(SKIP_GLOBAL_ERROR_TOAST_HEADER, 'true');
    }

    return this.http.post<ValidationResult>(`${this.basePath}/api/validations`, request, { context, headers });
  }

  /**
   * Présente une carte virtuelle à la borne de démonstration TERMINAL-DEMO-01 hébergée par l'API (lot 7.3a) : règle en
   * 6 étapes, écriture de la carte, puis envoi du passage par la vraie route des lots. Admin, Development seulement.
   * POST /api/simulator/terminal/passages
   */
  simulatePassage(request: SimulatorPassageRequest): Observable<SimulatorPassageResult> {
    return this.http.post<SimulatorPassageResult>(`${this.basePath}/api/simulator/terminal/passages`, request, {
      context: new HttpContext().set(SKIP_ERROR_TOAST_CONTEXT, true),
      headers: new HttpHeaders().set(SKIP_GLOBAL_ERROR_TOAST_HEADER, 'true')
    });
  }

  /** Journal signé du guichet de démonstration (cartes émises depuis le démarrage de l'API). GET /api/simulator/counter/journal */
  getDemoCounterJournal(): Observable<DemoCounterJournal> {
    return this.http.get<DemoCounterJournal>(`${this.basePath}/api/simulator/counter/journal`);
  }

  /** Émet une carte virtuelle au guichet de démonstration. POST /api/simulator/counter/cards */
  issueDemoCard(profileCode: string): Observable<DemoCardIssueResult> {
    return this.http.post<DemoCardIssueResult>(`${this.basePath}/api/simulator/counter/cards`, { profileCode });
  }

  /** Devis d'un abonnement sur une carte virtuelle. POST /api/simulator/counter/quotes */
  quoteDemoSubscription(cardUid: string, productCode: string): Observable<DemoSubscriptionQuote> {
    return this.http.post<DemoSubscriptionQuote>(`${this.basePath}/api/simulator/counter/quotes`, { cardUid, productCode });
  }

  /** Vente d'un abonnement aux valeurs du devis. POST /api/simulator/counter/sales */
  sellDemoSubscription(cardUid: string, productCode: string, expectedAmountMillimes: number, expectedLastServiceDay: string): Observable<DemoCounterOutcome> {
    return this.http.post<DemoCounterOutcome>(`${this.basePath}/api/simulator/counter/sales`,
      { cardUid, productCode, expectedAmountMillimes, expectedLastServiceDay });
  }

  /** Envoie les ventes du guichet de démonstration à la plateforme. POST /api/simulator/counter/sync */
  syncDemoCounter(): Observable<DemoCounterSyncResult> {
    return this.http.post<DemoCounterSyncResult>(`${this.basePath}/api/simulator/counter/sync`, {});
  }

  /**
   * Récupère la synthèse métier du tableau de bord via l'endpoint dédié GET /api/dashboard/summary
   * (sans exposer l'endpoint interne /metrics ni de secret de scraping Prometheus au navigateur).
   */
  getMetricsSummary(): Observable<PrometheusMetricsSummary> {
    return this.http.get<PrometheusMetricsSummary>(`${this.basePath}/api/dashboard/summary`).pipe(
      map(summary => ({
        ...summary,
        scrapedAt: summary.scrapedAt ? new Date(summary.scrapedAt) : new Date()
      }))
    );
  }
}
