import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { Holder, HolderCreateRequest, HolderIdentity, HolderProof, HolderProofRequest, HolderSearchResult, KnownCard } from '../models/counter.model';
import { OrganizationHttp } from './organization-http';

/** Dossiers dont la durée de conservation est finie : le serveur les efface la nuit. */
export interface HolderPurgePreview {
  readonly retentionDays: number;
  readonly dueCount: number;
}

export interface TravellerAccess {
  readonly login: string;
  readonly temporaryPassword: string;
}

/** Dossiers des clients. Un nom et une date de naissance voyagent dans le corps, jamais dans l'adresse. */
@Injectable({ providedIn: 'root' })
export class HoldersApiService {
  private readonly http = inject(OrganizationHttp);

  search(lastName: string, birthDate: string | null): Observable<HolderSearchResult> {
    return this.http.post('holders/search', { lastName, birthDate });
  }

  get(id: number): Observable<Holder> {
    return this.http.get(`holders/${id}`);
  }

  cards(id: number): Observable<KnownCard[]> {
    return this.http.get(`holders/${id}/cards`);
  }

  create(request: HolderCreateRequest): Observable<Holder> {
    return this.http.post('holders', request);
  }

  correct(id: number, request: HolderIdentity & { expectedRevision: number; reasonCode: string }): Observable<Holder> {
    return this.http.put(`holders/${id}/identity`, request);
  }

  addProof(id: number, request: HolderProofRequest): Observable<HolderProof> {
    return this.http.post(`holders/${id}/proofs`, request);
  }

  withdrawProof(id: number, proofId: number, reasonCode: string): Observable<HolderProof> {
    return this.http.post(`holders/${id}/proofs/${proofId}/withdrawal`, { reasonCode });
  }

  erase(id: number, reasonCode: string): Observable<Holder> {
    return this.http.post(`holders/${id}/erasure`, { reasonCode });
  }

  /** Compte du voyageur. Redemandé, il efface l'accès précédent et en donne un nouveau. */
  giveAccess(id: number, reason: string): Observable<TravellerAccess> {
    return this.http.post(`holders/${id}/account`, { reason });
  }

  purgePreview(): Observable<HolderPurgePreview> {
    return this.http.get('holders/purge-preview');
  }
}
