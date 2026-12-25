import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { ApplicationDecision, ApplicationList, ApplicationReview, ApplicationStatus, Vehicle } from '../models/online.model';
import { OrganizationHttp } from './organization-http';

/** Dossiers en ligne, titres numériques et autocollants, côté société. */
@Injectable({ providedIn: 'root' })
export class ApplicationsApiService {
  private readonly http = inject(OrganizationHttp);

  /** `TO_REFUND` n'est pas un état de dossier : il réunit ceux dont un paiement est à rendre. */
  list(status: ApplicationStatus | 'TO_REFUND' | ''): Observable<ApplicationList> {
    return this.http.get('applications', status === 'TO_REFUND' ? { toRefund: true } : { status });
  }

  get(id: number): Observable<ApplicationReview> {
    return this.http.get(`applications/${id}`);
  }

  /** Image d'un dossier. Le serveur note qui l'ouvre. */
  picture(id: number, fileId: number): Observable<Blob> {
    return this.http.download(`applications/${id}/files/${fileId}`);
  }

  decide(id: number, decision: ApplicationDecision): Observable<ApplicationReview> {
    return this.http.post(`applications/${id}/decision`, decision);
  }

  /** Note que l'argent a été rendu chez le prestataire. */
  refund(id: number, paymentId: number): Observable<ApplicationReview> {
    return this.http.post(`applications/${id}/payments/${paymentId}/refund`);
  }

  blockPass(passId: number, reason: string): Observable<unknown> {
    return this.http.post(`passes/${passId}/block`, { reason });
  }

  /** Feuille signée ; la précédente ne vaut plus rien. */
  printPass(passId: number): Observable<{ ticket: string; expiresAt: string }> {
    return this.http.post(`passes/${passId}/paper`);
  }

  vehicles(): Observable<Vehicle[]> {
    return this.http.get('vehicles');
  }

  addVehicle(code: string, lineCode: string | null): Observable<Vehicle> {
    return this.http.post('vehicles', { code, lineCode });
  }

  changeLine(code: string, lineCode: string | null): Observable<unknown> {
    return this.http.put(`vehicles/${encodeURIComponent(code)}/line`, { lineCode });
  }
}
