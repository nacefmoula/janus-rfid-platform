import { Injectable, inject } from '@angular/core';
import { HttpClient, HttpContext, HttpErrorResponse, HttpParams } from '@angular/common/http';
import { Observable, catchError, of, throwError } from 'rxjs';
import { SKIP_ERROR_TOAST_CONTEXT } from '../interceptors/error.interceptor';
import {
  ArabicName, HolidayCalendar, HolidayEvent, LineCreateRequest, LinesInEffect, LineVersion, LineVersionRequest, Organization, PriceGrid,
  PriceGridRequest, Product, ProductCreateRequest, ProfileCreateRequest, ProfilesInEffect, ProfileVersion, ProfileVersionRequest
} from '../models/referential.model';
import { apiErrorCode } from '../utils/api-errors';

/**
 * Routes du référentiel (lot 7.1), toutes réservées à l'administrateur. Les erreurs sont affichées par l'écran lui-même :
 * aucun appel ne déclenche la notification globale.
 */
@Injectable({
  providedIn: 'root'
})
export class ReferentialApiService {
  private readonly http = inject(HttpClient);

  getOrganizations(): Observable<Organization[]> {
    return this.get<Organization[]>('/api/organizations');
  }

  /** Lignes en vigueur ; sans journée, celles de la journée de service en cours (renvoyée dans `serviceDay`). */
  getLines(organization: string, day?: string): Observable<LinesInEffect> {
    return this.get<LinesInEffect>(this.path(organization, 'lines'), { day });
  }

  getLineVersions(organization: string, lineCode: string): Observable<LineVersion[]> {
    return this.get<LineVersion[]>(this.path(organization, 'lines', lineCode, 'versions'));
  }

  createLine(organization: string, request: LineCreateRequest): Observable<LineVersion> {
    return this.post<LineVersion>(this.path(organization, 'lines'), request);
  }

  publishLineVersion(organization: string, lineCode: string, request: LineVersionRequest): Observable<LineVersion> {
    return this.post<LineVersion>(this.path(organization, 'lines', lineCode, 'versions'), request);
  }

  getHolidays(organization: string, from: string, to: string): Observable<HolidayCalendar> {
    return this.get<HolidayCalendar>(this.path(organization, 'holidays'), { from, to });
  }

  getHolidayEvents(organization: string): Observable<HolidayEvent[]> {
    return this.get<HolidayEvent[]>(this.path(organization, 'holidays', 'events'));
  }

  addHoliday(organization: string, day: string, name: string, reason: string): Observable<HolidayEvent> {
    return this.post<HolidayEvent>(this.path(organization, 'holidays'), { day, name, reason });
  }

  moveHoliday(organization: string, day: string, to: string, reason: string): Observable<HolidayEvent> {
    return this.post<HolidayEvent>(this.path(organization, 'holidays', day, 'move'), { to, reason });
  }

  removeHoliday(organization: string, day: string, reason: string): Observable<HolidayEvent> {
    return this.post<HolidayEvent>(this.path(organization, 'holidays', day, 'removal'), { reason });
  }

  getArabicNames(organization: string): Observable<ArabicName[]> {
    return this.get<ArabicName[]>(this.path(organization, 'arabic-names'));
  }

  /** Un nom arabe vide retire la traduction : le nom français s'affiche de nouveau. */
  saveArabicName(organization: string, name: string, arabicName: string): Observable<ArabicName> {
    return this.http.put<ArabicName>(this.path(organization, 'arabic-names'), { name, arabicName }, { context: this.silent() });
  }

  getProfiles(organization: string, day: string): Observable<ProfilesInEffect> {
    return this.get<ProfilesInEffect>(this.path(organization, 'profiles'), { day });
  }

  getProfileVersions(organization: string, profileCode: string): Observable<ProfileVersion[]> {
    return this.get<ProfileVersion[]>(this.path(organization, 'profiles', profileCode, 'versions'));
  }

  createProfile(organization: string, request: ProfileCreateRequest): Observable<ProfileVersion> {
    return this.post<ProfileVersion>(this.path(organization, 'profiles'), request);
  }

  publishProfileVersion(organization: string, profileCode: string, request: ProfileVersionRequest): Observable<ProfileVersion> {
    return this.post<ProfileVersion>(this.path(organization, 'profiles', profileCode, 'versions'), request);
  }

  getProducts(organization: string): Observable<Product[]> {
    return this.get<Product[]>(this.path(organization, 'products'));
  }

  createProduct(organization: string, request: ProductCreateRequest): Observable<Product> {
    return this.post<Product>(this.path(organization, 'products'), request);
  }

  /** Grille en vigueur une journée ; null si aucune grille ne l'est encore. */
  getPriceGridInEffect(organization: string, day: string): Observable<PriceGrid | null> {
    return this.get<PriceGrid>(this.path(organization, 'price-grids'), { day }).pipe(
      catchError((error: HttpErrorResponse) =>
        error.status === 404 && apiErrorCode(error) === 'price_grid_not_found' ? of(null) : throwError(() => error))
    );
  }

  getPriceGrid(organization: string, version: number): Observable<PriceGrid> {
    return this.get<PriceGrid>(this.path(organization, 'price-grids', version.toString()));
  }

  publishPriceGrid(organization: string, request: PriceGridRequest): Observable<PriceGrid> {
    return this.post<PriceGrid>(this.path(organization, 'price-grids'), request);
  }

  private path(organization: string, ...segments: string[]): string {
    return ['/api/organizations', ...[organization, ...segments].map(encodeURIComponent)].join('/');
  }

  private get<T>(url: string, query: Record<string, string | undefined> = {}): Observable<T> {
    let params = new HttpParams();
    for (const [name, value] of Object.entries(query)) {
      if (value) params = params.set(name, value);
    }
    return this.http.get<T>(url, { params, context: this.silent() });
  }

  private post<T>(url: string, body: object): Observable<T> {
    return this.http.post<T>(url, body, { context: this.silent() });
  }

  private silent(): HttpContext {
    return new HttpContext().set(SKIP_ERROR_TOAST_CONTEXT, true);
  }
}
