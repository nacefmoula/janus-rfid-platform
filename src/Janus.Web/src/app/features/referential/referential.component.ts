import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { FormsModule } from '@angular/forms';
import { takeUntilDestroyed, toObservable } from '@angular/core/rxjs-interop';
import { EMPTY, catchError, switchMap } from 'rxjs';
import { ReferentialApiService } from '../../core/services/referential-api.service';
import { SessionService } from '../../core/services/session.service';
import { Organization } from '../../core/models/referential.model';
import { addDays, formatDay, isServiceDay } from '../../core/utils/service-day';
import { HolidaysTabComponent } from './holidays/holidays-tab.component';
import { LinesTabComponent } from './lines/lines-tab.component';
import { PricesTabComponent } from './prices/prices-tab.component';
import { ProductsTabComponent } from './products/products-tab.component';
import { ProfilesTabComponent } from './profiles/profiles-tab.component';
import { referentialErrorMessage } from './shared/referential-errors';

const DEFAULT_ORGANIZATION = 'DEMO-TRANSIT';

type TabId = 'lines' | 'holidays' | 'profiles' | 'products' | 'prices';

/**
 * Écran du référentiel (lot 7.2d) : lignes, jours fériés, profils, produits et prix d'une organisation, sur les routes
 * du lot 7.1. Réservé à l'administrateur : sans ce rôle, aucune route n'est appelée.
 */
@Component({
  selector: 'app-referential',
  standalone: true,
  imports: [FormsModule, HolidaysTabComponent, LinesTabComponent, PricesTabComponent, ProductsTabComponent, ProfilesTabComponent],
  changeDetection: ChangeDetectionStrategy.Eager,
  templateUrl: './referential.component.html',
  styleUrls: ['./shared/referential.shared.css', './referential.component.css']
})
export class ReferentialComponent {
  private readonly api = inject(ReferentialApiService);
  private readonly session = inject(SessionService);

  readonly tabs: readonly { id: TabId; label: string }[] = [
    { id: 'lines', label: 'Lignes et sections' },
    { id: 'holidays', label: 'Jours fériés' },
    { id: 'profiles', label: 'Profils' },
    { id: 'products', label: 'Produits' },
    { id: 'prices', label: 'Grille de prix' }
  ];

  readonly isAdmin = computed(() => this.session.activeRole() === 'ADMIN');
  readonly organizations = signal<Organization[]>([]);
  readonly organization = signal<string | null>(null);
  readonly serviceDay = signal<string | null>(null);
  readonly day = signal<string | null>(null);
  readonly activeTab = signal<TabId>('lines');
  readonly error = signal<string | null>(null);
  readonly tomorrow = computed(() => addDays(this.serviceDay()!, 1));
  readonly formatDay = formatDay;

  private readonly attempts = signal(0);
  private readonly access = computed(() => ({ admin: this.isAdmin(), session: this.session.sessionVersion(), attempt: this.attempts() }));
  private readonly dayRequest = computed(() => ({ organization: this.organization(), session: this.access() }));

  constructor() {
    toObservable(this.access).pipe(
      switchMap(({ admin }) => {
        this.organizations.set([]);
        this.organization.set(null);
        this.error.set(null);
        return admin ? this.api.getOrganizations().pipe(catchError((error: HttpErrorResponse) => this.fail(error))) : EMPTY;
      }),
      takeUntilDestroyed()
    ).subscribe(organizations => {
      this.organizations.set(organizations);
      this.organization.set((organizations.find(o => o.code === DEFAULT_ORGANIZATION) ?? organizations.at(0))?.code ?? null);
    });

    // La journée de service vient toujours de l'API, jamais de l'horloge du navigateur.
    toObservable(this.dayRequest).pipe(
      switchMap(({ organization }) => {
        this.serviceDay.set(null);
        this.day.set(null);
        return organization ? this.api.getLines(organization).pipe(catchError((error: HttpErrorResponse) => this.fail(error))) : EMPTY;
      }),
      takeUntilDestroyed()
    ).subscribe(result => {
      this.day.set(result.serviceDay);
      this.serviceDay.set(result.serviceDay);
    });
  }

  retry(): void {
    this.attempts.update(count => count + 1);
  }

  selectOrganization(code: string): void {
    this.error.set(null);
    this.organization.set(code);
  }

  selectDay(day: string): void {
    if (isServiceDay(day)) this.day.set(day);
  }

  private fail(error: HttpErrorResponse): typeof EMPTY {
    this.error.set(referentialErrorMessage(error));
    return EMPTY;
  }
}
