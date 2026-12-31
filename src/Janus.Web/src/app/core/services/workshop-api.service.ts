import { HttpClient, HttpContext } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { SKIP_ERROR_TOAST_CONTEXT } from '../interceptors/error.interceptor';
import { TrialPass, TrialPassRequest, TrialPassResult, TrialPassageRequest, TrialPassageResult } from '../models/terminal-simulator.model';

/** Borne de démonstration : la vraie règle et le vrai envoi, avec des cartes virtuelles. */
@Injectable({ providedIn: 'root' })
export class WorkshopApiService {
  private readonly http = inject(HttpClient);

  present(request: TrialPassageRequest): Observable<TrialPassageResult> {
    return this.http.post<TrialPassageResult>('/api/simulator/terminal/passages', request, { context: new HttpContext().set(SKIP_ERROR_TOAST_CONTEXT, true) });
  }

  passes(): Observable<TrialPass[]> {
    return this.http.get<TrialPass[]>('/api/simulator/terminal/passes', { context: new HttpContext().set(SKIP_ERROR_TOAST_CONTEXT, true) });
  }

  scan(request: TrialPassRequest): Observable<TrialPassResult> {
    return this.http.post<TrialPassResult>('/api/simulator/terminal/pass-passages', request, { context: new HttpContext().set(SKIP_ERROR_TOAST_CONTEXT, true) });
  }
}
