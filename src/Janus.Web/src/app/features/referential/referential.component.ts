import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { FormsModule } from '@angular/forms';
import { takeUntilDestroyed, toObservable } from '@angular/core/rxjs-interop';
import { EMPTY, catchError, switchMap } from 'rxjs';
import { ReferentialApiService } from '../../core/services/referential-api.service';
import { SessionService } from '../../core/services/session.service';
import { addDays, formatDay, isServiceDay } from '../../core/utils/service-day';
import { ArabicNamesTabComponent } from './arabic-names/arabic-names-tab.component';
import { HolidaysTabComponent } from './holidays/holidays-tab.component';
import { PricesTabComponent } from './prices/prices-tab.component';
import { ProductsTabComponent } from './products/products-tab.component';
import { ProfilesTabComponent } from './profiles/profiles-tab.component';
import { referentialErrorMessage } from './shared/referential-errors';

type TabId = 'prices' | 'products' | 'profiles' | 'holidays' | 'arabic';

/** Tarifs et calendrier de la société : prix, produits, profils et jours fériés. Les lignes ont leur propre écran. */
@Component({
  selector: 'app-referential',
  imports: [FormsModule, ArabicNamesTabComponent, HolidaysTabComponent, PricesTabComponent, ProductsTabComponent, ProfilesTabComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './referential.component.html',
  styleUrls: ['./shared/referential.shared.css', './referential.component.css']
})
export class ReferentialComponent {
  private readonly api = inject(ReferentialApiService);
  private readonly session = inject(SessionService);

  readonly tabs: readonly { id: TabId; label: string }[] = [
    { id: 'prices', label: 'Grille de prix' },
    { id: 'products', label: 'Produits' },
    { id: 'profiles', label: 'Profils' },
    { id: 'holidays', label: 'Jours fériés' },
    { id: 'arabic', label: 'Noms en arabe' }
  ];

  readonly organization = this.session.organization;
  readonly serviceDay = signal<string | null>(null);
  readonly day = signal<string | null>(null);
  readonly activeTab = signal<TabId>('prices');
  readonly error = signal<string | null>(null);
  /** Ces deux parties ne dépendent pas d'une journée consultée. */
  readonly hasDay = computed(() => this.activeTab() !== 'holidays' && this.activeTab() !== 'arabic');
  readonly tomorrow = computed(() => addDays(this.serviceDay()!, 1));
  readonly formatDay = formatDay;

  private readonly attempts = signal(0);
  private readonly dayRequest = computed(() => ({ organization: this.organization(), attempt: this.attempts() }));

  constructor() {
    // La journée de service vient toujours de l'API, jamais de l'horloge du navigateur.
    toObservable(this.dayRequest).pipe(
      switchMap(({ organization }) => {
        this.error.set(null);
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

  selectDay(day: string): void {
    if (isServiceDay(day)) this.day.set(day);
  }

  private fail(error: HttpErrorResponse): typeof EMPTY {
    this.error.set(referentialErrorMessage(error));
    return EMPTY;
  }
}
