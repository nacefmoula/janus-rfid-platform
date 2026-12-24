import { Injectable, computed, inject, signal } from '@angular/core';
import { HttpClient, HttpContext } from '@angular/common/http';
import { Observable, catchError, firstValueFrom, map, of, tap } from 'rxjs';
import { SKIP_ERROR_TOAST_CONTEXT } from '../interceptors/error.interceptor';
import { AccountSession, ConnectedDevice, DemoAccount, Permission, SecondFactorEnrollment } from '../models/session.model';

/**
 * Session de la personne connectée (ADR-011). Le jeton vit dans un cookie que la page ne peut pas lire ; ici, seulement ce
 * que le serveur dit de la session. Rien n'est écrit dans le navigateur : une page rechargée redemande sa session.
 */
@Injectable({ providedIn: 'root' })
export class SessionService {
  private readonly http = inject(HttpClient);
  private readonly current = signal<AccountSession | null>(null);
  private readonly silent = { context: new HttpContext().set(SKIP_ERROR_TOAST_CONTEXT, true) };
  private loading?: Promise<AccountSession | null>;

  /** Session en cours ; null si personne n'est connecté. */
  readonly account = this.current.asReadonly();
  readonly signedIn = computed(() => this.current() !== null);
  /** Société de la session, pour composer les adresses ; vide pour la plateforme. */
  readonly organization = computed(() => this.current()?.organizationCode ?? '');
  /** La session s'est terminée sans que la personne l'ait demandé. */
  readonly expired = signal(false);
  /** L'accès a été refait ailleurs, au guichet ou par un responsable : si elle ne l'a pas demandé, la personne doit le savoir. */
  readonly givenAgain = signal(false);
  /** Le serveur n'a pas répondu à la lecture de la session. */
  readonly unreachable = signal(false);
  /** Quelqu'un est parti de cette page : elle garde peut-être encore ce qu'il a lu. */
  readonly used = signal(false);

  /** Lit la session du cookie, une seule fois par chargement de page. */
  load(): Promise<AccountSession | null> {
    return (this.loading ??= firstValueFrom(
      this.http.get<AccountSession | null>('/api/session', this.silent).pipe(
        tap(session => {
          this.unreachable.set(false);
          this.current.set(session);
        }),
        catchError(() => {
          this.unreachable.set(true);
          this.loading = undefined;
          return of(null);
        })
      )
    ));
  }

  signIn(login: string, password: string, code: string | null): Observable<AccountSession> {
    return this.http.post<AccountSession>('/api/session', { login, password, code }, this.silent).pipe(tap(session => this.open(session)));
  }

  signOut(): Observable<void> {
    return this.http.post<void>('/api/session/end', {}, this.silent).pipe(tap(() => this.close()));
  }

  changePassword(currentPassword: string, newPassword: string): Observable<AccountSession> {
    return this.http
      .post<AccountSession>('/api/session/password', { currentPassword, newPassword }, this.silent)
      .pipe(tap(session => this.open(session)));
  }

  requestSecondFactor(currentPassword: string): Observable<SecondFactorEnrollment> {
    return this.http.post<SecondFactorEnrollment>('/api/session/second-factor', { currentPassword }, this.silent);
  }

  activateSecondFactor(code: string): Observable<AccountSession> {
    return this.http
      .post<AccountSession>('/api/session/second-factor/activation', { code }, this.silent)
      .pipe(tap(session => this.open(session)));
  }

  /** Sessions ouvertes de la personne : ce site et ses téléphones (ADR-014). */
  devices(): Observable<ConnectedDevice[]> {
    return this.http.get<ConnectedDevice[]>('/api/account/devices', this.silent);
  }

  disconnect(id: number): Observable<void> {
    return this.http.post<void>(`/api/account/devices/${id}/end`, {}, this.silent);
  }

  /** Comptes de démonstration ; la route n'existe pas hors Development. */
  demoAccounts(): Observable<DemoAccount[]> {
    return this.http.get<DemoAccount[]>('/api/session/demo-accounts', this.silent).pipe(
      map(accounts => (Array.isArray(accounts) ? accounts : [])),
      catchError(() => of([]))
    );
  }

  /** Vrai si le compte porte ce droit. L'écran s'en sert pour ne pas proposer une action inutile ; le serveur, lui, la refuse. */
  can(permission: Permission): boolean {
    return this.current()?.permissions.includes(permission) ?? false;
  }

  /** Le serveur ne reconnaît plus la session, ou l'accès a été remis à neuf. Faux si la page le savait déjà. */
  expire(givenAgain = false): boolean {
    if (!this.current()) return false;
    this.close();
    this.givenAgain.set(givenAgain);
    this.expired.set(true);
    return true;
  }

  /** Le serveur n'a pas pu fermer la session : la page l'oublie, et le dit. */
  forget(): void {
    this.close();
    this.unreachable.set(true);
  }

  private open(session: AccountSession): void {
    this.expired.set(false);
    this.givenAgain.set(false);
    this.unreachable.set(false);
    this.set(session);
  }

  private close(): void {
    this.used.set(true);
    this.set(null);
  }

  /** La lecture faite au chargement ne vaut plus : une garde ne doit pas y retrouver la personne partie. */
  private set(session: AccountSession | null): void {
    this.current.set(session);
    this.loading = Promise.resolve(session);
  }
}
