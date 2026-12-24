import { Directive, computed, inject, input, signal } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { takeUntilDestroyed, toObservable } from '@angular/core/rxjs-interop';
import { EMPTY, Observable, Subscription, catchError, switchMap, tap } from 'rxjs';
import { ReferentialApiService } from '../../../core/services/referential-api.service';
import { NotificationService } from '../../../core/services/notification.service';
import { ReferentialVersion } from '../../../core/models/referential.model';
import { formatDay } from '../../../core/utils/service-day';
import { isStaleVersion, referentialErrorMessage } from './referential-errors';
import { firstOpenDay } from './referential-rules';

/** Socle d'un onglet du référentiel : chargement (une réponse dépassée est abandonnée), publication et erreurs. */
@Directive()
export abstract class ReferentialTab<T> {
  protected readonly api = inject(ReferentialApiService);
  protected readonly notification = inject(NotificationService);

  readonly organization = input.required<string>();
  /** Journée de service en cours, donnée par l'API. */
  readonly serviceDay = input.required<string>();
  /** Journée consultée. */
  readonly day = input.required<string>();

  readonly data = signal<T | null>(null);
  readonly isLoading = signal(false);
  readonly loadError = signal<string | null>(null);
  readonly saving = signal(false);
  readonly formError = signal<string | null>(null);
  readonly formNotice = signal<string | null>(null);
  readonly minDay = computed(() => firstOpenDay(this.serviceDay()));
  readonly formatDay = formatDay;

  private readonly reloads = signal(0);
  private readonly query = computed(() => ({ organization: this.organization(), day: this.day(), serviceDay: this.serviceDay(), reload: this.reloads() }));
  private reading?: Subscription;

  constructor() {
    toObservable(this.query).pipe(
      tap(() => {
        this.isLoading.set(true);
        this.loadError.set(null);
        this.data.set(null);
      }),
      switchMap(query => this.load(query.organization, query.day).pipe(
        catchError((error: HttpErrorResponse) => {
          this.isLoading.set(false);
          this.loadError.set(referentialErrorMessage(error));
          return EMPTY;
        })
      )),
      takeUntilDestroyed()
    ).subscribe(data => {
      this.data.set(data);
      this.isLoading.set(false);
    });
  }

  protected abstract load(organization: string, day: string): Observable<T>;

  /** Ferme le formulaire ouvert. */
  protected abstract resetForm(): void;

  reload(): void {
    this.reloads.update(count => count + 1);
  }

  closeForm(): void {
    this.reading?.unsubscribe();
    this.formError.set(null);
    this.formNotice.set(null);
    this.resetForm();
  }

  /** Lecture liée au formulaire ou à l'historique ; une nouvelle lecture remplace la précédente. */
  protected read<R>(request: Observable<R>, done: (result: R) => void): void {
    this.reading?.unsubscribe();
    this.reading = request.subscribe({
      next: done,
      error: (error: HttpErrorResponse) => this.formError.set(referentialErrorMessage(error))
    });
  }

  /**
   * Envoie une modification. `stale` reçoit un refus 409 stale_version : l'onglet relit la dernière version et garde la
   * saisie. Rien n'est jamais renvoyé automatiquement.
   */
  protected publish<R>(request: Observable<R>, message: (result: R) => string, stale?: (currentVersion: number | null) => void): void {
    this.saving.set(true);
    this.formError.set(null);
    request.subscribe({
      next: result => {
        this.saving.set(false);
        this.notification.success('Référentiel modifié', message(result));
        this.closeForm();
        this.reload();
      },
      error: (error: HttpErrorResponse) => {
        this.saving.set(false);
        this.formError.set(referentialErrorMessage(error));
        if (stale && isStaleVersion(error)) stale((error.error as { currentVersion?: number } | null)?.currentVersion ?? null);
      }
    });
  }
}

/** Onglet dont les éléments ont des versions datées (lignes, profils) : historique et version de base. */
@Directive()
export abstract class VersionedTab<T, V extends ReferentialVersion> extends ReferentialTab<T> {
  readonly expanded = signal<string | null>(null);
  readonly history = signal<V[] | null>(null);

  private historyReading?: Subscription;

  protected abstract versionsOf(code: string): Observable<V[]>;

  override reload(): void {
    this.closeHistory();
    super.reload();
  }

  /** Ouvre ou ferme l'historique, sans toucher au formulaire en cours de saisie. */
  toggleHistory(code: string): void {
    const opening = this.expanded() !== code;
    this.closeHistory();
    if (!opening) return;
    this.expanded.set(code);
    this.historyReading = this.versionsOf(code).subscribe({
      next: versions => this.history.set(versions),
      error: (error: HttpErrorResponse) => {
        this.closeHistory();
        this.formError.set(referentialErrorMessage(error));
      }
    });
  }

  private closeHistory(): void {
    this.historyReading?.unsubscribe();
    this.expanded.set(null);
    this.history.set(null);
  }

  /** Lit la dernière version publiée, qui peut ne pas être encore en vigueur : c'est elle que la publication remplace. */
  protected readLatest(code: string, done: (latest: V) => void): void {
    this.read(this.versionsOf(code), versions => done(versions.reduce((a, b) => (b.version > a.version ? b : a))));
  }

  /** Journée d'effet proposée : celle d'une version encore future, sinon la première journée modifiable. */
  protected proposedDay(latest: V): string {
    return latest.effectiveFrom > this.minDay() ? latest.effectiveFrom : this.minDay();
  }

  protected noticeLatest(latest: V): void {
    this.formNotice.set(latest.effectiveFrom > this.serviceDay()
      ? `La version ${latest.version}, prévue le ${formatDay(latest.effectiveFrom)}, n'est pas encore en vigueur : cette publication la remplacera.`
      : null);
  }

  protected noticeStale(latest: V): void {
    this.formError.set(null);
    this.formNotice.set(`La version ${latest.version} (« ${latest.name} », effet le ${formatDay(latest.effectiveFrom)}) a été publiée entre-temps. `
      + 'Votre saisie est conservée : vérifiez-la, puis publiez à nouveau pour remplacer cette version.');
  }
}
