import { HttpClient, HttpContext } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, catchError, of } from 'rxjs';
import { SKIP_ERROR_TOAST_CONTEXT } from '../interceptors/error.interceptor';
import { FieldActivity, FieldMessage, FieldReport, InspectionCheck, InspectionDay } from '../models/field.model';
import { Page } from '../utils/reading';
import { OrganizationHttp } from './organization-http';

/** Carte de démonstration à présenter au contrôleur. */
export interface InspectionDemoCard {
  readonly cardUid: string;
  readonly situation: 'RUNNING' | 'ENDED' | 'BLOCKED';
  readonly productName: string | null;
}

/** Le terrain, vu du bureau (constats, activité, messages) et vu du contrôleur (contrôles de sa journée). */
@Injectable({ providedIn: 'root' })
export class FieldApiService {
  private readonly http = inject(HttpClient);
  private readonly organization = inject(OrganizationHttp);
  private readonly options = { context: new HttpContext().set(SKIP_ERROR_TOAST_CONTEXT, true) };

  activity(): Observable<FieldActivity> {
    return this.organization.get('field/activity');
  }

  reports(afterId?: number): Observable<Page<FieldReport>> {
    return this.organization.get('field/reports', { afterId });
  }

  messages(): Observable<FieldMessage[]> {
    return this.organization.get('field/messages');
  }

  send(text: string): Observable<FieldMessage> {
    return this.organization.post('field/messages', { text });
  }

  check(request: { requestId: string; cardUid: string; lineCode: string; sectionCode: string }): Observable<InspectionCheck> {
    // Un navigateur ne lit pas de carte : le numéro est toujours tapé.
    return this.http.post<InspectionCheck>('/api/inspection/checks', { ...request, source: 'TYPED' }, this.options);
  }

  day(): Observable<InspectionDay> {
    return this.http.get<InspectionDay>('/api/inspection/checks', this.options);
  }

  report(request: { requestId: string; checkId: number | null; kind: string; lineCode: string; sectionCode: string | null; note: string | null }): Observable<FieldReport> {
    return this.http.post<FieldReport>('/api/inspection/reports', request, this.options);
  }

  received(): Observable<FieldMessage[]> {
    return this.http.get<FieldMessage[]>('/api/inspection/messages', this.options);
  }

  /** Cartes de démonstration ; la route n'existe pas sur un vrai serveur. */
  demoCards(): Observable<InspectionDemoCard[]> {
    return this.http.get<InspectionDemoCard[]>('/api/simulator/inspection/cards', this.options).pipe(catchError(() => of([])));
  }
}
