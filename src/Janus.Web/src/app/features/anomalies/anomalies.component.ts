import { HttpClient, HttpContext } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { map } from 'rxjs';
import { SKIP_ERROR_TOAST_CONTEXT } from '../../core/interceptors/error.interceptor';
import { SaleAnomaly } from '../../core/models/sale.model';
import { CardOpening } from '../../core/services/card-opening.service';
import { paramsOf } from '../../core/services/organization-http';
import { SalesApiService } from '../../core/services/sales-api.service';
import { SessionService } from '../../core/services/session.service';
import { AnomalyLevel, LEVEL_NAMES, anomalyText } from '../../core/utils/anomaly-texts';
import { shortCardNumber } from '../../core/utils/card-number';
import { formatMoment } from '../../core/utils/format';
import { Listing, Page } from '../../core/utils/reading';

type Source = 'sales' | 'edge';

interface Anomaly {
  readonly id: number;
  readonly type: string;
  readonly from: string;
  readonly cardUid: string | null;
  readonly saleNumber: number | null;
  readonly detail: string | null;
  readonly at: string;
}

interface EdgeAnomaly {
  readonly id: number;
  readonly type: string;
  readonly terminalId: string;
  readonly cardUid: string | null;
  readonly detail: string | null;
  readonly detectedAt: string;
}

const LEVEL_ORDER: readonly AnomalyLevel[] = ['do', 'watch', 'none'];

/** Ce qui ne s'est pas passé comme prévu, rangé par ce qu'il y a à faire. */
@Component({
  selector: 'app-anomalies',
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './anomalies.component.html',
  styleUrl: './anomalies.component.css'
})
export class AnomaliesComponent {
  readonly cards = inject(CardOpening);
  private readonly http = inject(HttpClient);
  private readonly sales = inject(SalesApiService);
  private readonly session = inject(SessionService);

  readonly sources: readonly (readonly [Source, string])[] = [['sales', 'Ventes'], ['edge', 'Bornes']];
  readonly levelNames = LEVEL_NAMES;
  readonly moment = formatMoment;
  readonly shortCard = shortCardNumber;
  readonly source = signal<Source>('sales');
  readonly list = new Listing<Anomaly>(afterId => (this.source() === 'sales' ? this.saleAnomalies(afterId) : this.edgeAnomalies(afterId)));

  /** Une fiche par type : ce qui s'est passé, ce qu'il faut faire, puis chaque cas. */
  readonly groups = computed(() => {
    const groups = new Map<string, Anomaly[]>();
    for (const anomaly of this.list.items()) groups.set(anomaly.type, [...(groups.get(anomaly.type) ?? []), anomaly]);
    return [...groups]
      .map(([type, items]) => ({ type, items, ...anomalyText(type) }))
      .sort((a, b) => LEVEL_ORDER.indexOf(a.level) - LEVEL_ORDER.indexOf(b.level));
  });
  readonly todo = computed(() => this.groups().filter(group => group.level === 'do').reduce((sum, group) => sum + group.items.length, 0));

  constructor() {
    effect(() => {
      this.source();
      untracked(() => void this.list.open());
    });
  }

  private saleAnomalies(afterId?: number) {
    return this.sales.anomalies(this.session.organization(), { afterId }).pipe(
      map(page => ({ ...page, items: page.items.map(({ counterCode, detectedAt, ...anomaly }: SaleAnomaly) => ({ ...anomaly, from: counterCode, at: detectedAt })) }))
    );
  }

  private edgeAnomalies(afterId?: number) {
    return this.http
      .get<Page<EdgeAnomaly>>('/api/edge-anomalies', { params: paramsOf({ afterId }), context: new HttpContext().set(SKIP_ERROR_TOAST_CONTEXT, true) })
      .pipe(map(page => ({ ...page, items: page.items.map(({ terminalId, detectedAt, ...anomaly }) => ({ ...anomaly, saleNumber: null, from: terminalId, at: detectedAt })) })));
  }
}
