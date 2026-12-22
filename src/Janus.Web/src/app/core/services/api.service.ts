import { Injectable, inject } from '@angular/core';
import { HttpClient, HttpContext, HttpHeaders, HttpParams } from '@angular/common/http';
import { Observable, map } from 'rxjs';
import { ApiHealth, PrometheusMetricsSummary } from '../models/health.model';
import {
  TransitCard, SimulatorCard, CardDetail, CardUpdateRequest, CardUpdateResult, CardAuditResponse, CardLedgerResponse, PagedResult
} from '../models/card.model';
import {
  DemoCardIssueResult, DemoCounterJournal, DemoCounterOutcome, DemoCounterSyncResult, DemoSubscriptionQuote,
  SimulatorPassageRequest, SimulatorPassageResult
} from '../models/terminal-simulator.model';
import { SKIP_ERROR_TOAST_CONTEXT, SKIP_GLOBAL_ERROR_TOAST_HEADER } from '../interceptors/error.interceptor';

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
   * Récupère l'inventaire paginé des cartes pour l'administration (filtres serveur ; aucun solde depuis le lot 7.3b).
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
   * Consulte le statut, la société, le solde historique figé et les débits historiques d'une carte (lecture seule).
   * La fiche affiche elle-même l'erreur.
   * JANUS-SEC-002: Requiert STRICTEMENT les droits Admin.
   * GET /api/cards/{uid}?limit={limit}&offset={offset}
   */
  getCard(uid: string, limit = 50, offset = 0): Observable<CardDetail> {
    const params = new HttpParams()
      .set('limit', limit.toString())
      .set('offset', offset.toString());

    return this.http.get<CardDetail>(`${this.basePath}/api/cards/${encodeURIComponent(uid.trim())}`, {
      params, context: new HttpContext().set(SKIP_ERROR_TOAST_CONTEXT, true)
    });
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
   * Journal comptable historique d'une carte (porte-monnaie retiré au lot 7.3b, en lecture seule), paginé.
   * Requiert STRICTEMENT les droits Admin. GET /api/cards/{uid}/ledger?page={page}&pageSize={pageSize}
   */
  getCardLedger(uid: string, page = 1, pageSize = 25): Observable<CardLedgerResponse> {
    const params = new HttpParams()
      .set('page', page.toString())
      .set('pageSize', pageSize.toString());

    return this.http.get<CardLedgerResponse>(`${this.basePath}/api/cards/${encodeURIComponent(uid.trim())}/ledger`, {
      params, context: new HttpContext().set(SKIP_ERROR_TOAST_CONTEXT, true)
    });
  }

  /**
   * Change le statut et/ou le libellé d'une carte existante, avec motif d'audit (lot 7.3b : jamais de solde, jamais de
   * création). Requiert STRICTEMENT les droits Admin (HTTP 403 si token terminal). PUT /api/cards/{uid}
   */
  updateCard(uid: string, request: CardUpdateRequest): Observable<CardUpdateResult> {
    return this.http.put<CardUpdateResult>(`${this.basePath}/api/cards/${encodeURIComponent(uid.trim())}`, request);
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
    return this.http.post<DemoCardIssueResult>(`${this.basePath}/api/simulator/counter/cards`, { requestId: crypto.randomUUID(), profileCode });
  }

  /** Devis d'un abonnement sur une carte virtuelle. POST /api/simulator/counter/quotes */
  quoteDemoSubscription(cardUid: string, productCode: string): Observable<DemoSubscriptionQuote> {
    return this.http.post<DemoSubscriptionQuote>(`${this.basePath}/api/simulator/counter/quotes`, { cardUid, productCode });
  }

  /** Vente d'un abonnement aux valeurs du devis. POST /api/simulator/counter/sales */
  sellDemoSubscription(cardUid: string, productCode: string, expectedAmountMillimes: number, expectedLastServiceDay: string): Observable<DemoCounterOutcome> {
    return this.http.post<DemoCounterOutcome>(`${this.basePath}/api/simulator/counter/sales`,
      { requestId: crypto.randomUUID(), cardUid, productCode, expectedAmountMillimes, expectedLastServiceDay });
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
