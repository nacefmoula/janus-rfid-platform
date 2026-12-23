import { ChangeDetectionStrategy, Component, signal, WritableSignal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Observable, forkJoin, map } from 'rxjs';
import { Price, PriceGrid, Product, ProfileVersion } from '../../../core/models/referential.model';
import { formatMillimesInput, parseMillimes } from '../../../core/utils/millimes-input';
import { MillimesPipe } from '../../../shared/pipes/millimes.pipe';
import { ChangeFieldsComponent } from '../shared/change-fields.component';
import { NATURE_LABELS, checkOpenDay, checkReason, firstError } from '../shared/referential-rules';
import { ReferentialTab } from '../shared/referential-tab';
import { TabStateComponent } from '../shared/tab-state.component';

interface PricesData {
  grid: PriceGrid | null;
  products: Product[];
  profiles: ProfileVersion[];
}

interface GridDraft {
  /** Dernière grille connue, 0 s'il n'en existe aucune. */
  baseVersion: number;
  effectiveFrom: string;
  fee: string;
  /** Montants saisis par couple ; une case vide veut dire « non vendu ». */
  cells: Record<string, string>;
  /** Profils actifs à la journée d'effet ; null pendant leur lecture. */
  readonly profiles: WritableSignal<ProfileVersion[] | null>;
  reason: string;
}

@Component({
  selector: 'app-prices-tab',
  standalone: true,
  imports: [FormsModule, MillimesPipe, ChangeFieldsComponent, TabStateComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './prices-tab.component.html',
  styleUrls: ['../shared/referential.shared.css']
})
export class PricesTabComponent extends ReferentialTab<PricesData> {
  readonly draft = signal<GridDraft | null>(null);
  /** Grille publiée entre-temps, dont l'administrateur peut reprendre les prix. */
  readonly newerGrid = signal<PriceGrid | null>(null);
  readonly natureLabels = NATURE_LABELS;

  protected override load(organization: string, day: string): Observable<PricesData> {
    return forkJoin({
      grid: this.api.getPriceGridInEffect(organization, day),
      products: this.api.getProducts(organization),
      profiles: this.api.getProfiles(organization, day).pipe(map(result => result.profiles))
    });
  }

  protected override resetForm(): void {
    this.draft.set(null);
    this.newerGrid.set(null);
  }

  priceOf(grid: PriceGrid, productCode: string, profileCode: string): number | null {
    return grid.prices.find(p => p.productCode === productCode && p.profileCode === profileCode)?.priceMillimes ?? null;
  }

  cellKey(productCode: string, profileCode: string): string {
    return `${productCode}|${profileCode}`;
  }

  isInvalid(text: string | undefined): boolean {
    return !!text?.trim() && parseMillimes(text) === null;
  }

  startGrid(): void {
    this.closeForm();
    const grid = this.data()?.grid ?? null;
    const draft: GridDraft = {
      baseVersion: grid?.version ?? 0, effectiveFrom: this.minDay(), fee: '', cells: {}, profiles: signal(null), reason: ''
    };
    if (grid) this.fill(draft, grid);
    this.draft.set(draft);
    this.readProfiles(draft);
  }

  /** Les profils vendables dépendent de la journée d'effet. */
  changeDay(draft: GridDraft, day: string): void {
    draft.effectiveFrom = day;
    draft.profiles.set(null);
    if (checkOpenDay(day, this.serviceDay()) === null) this.readProfiles(draft);
  }

  /** Profils qui ont un prix saisi ou repris, mais pas de colonne : leurs prix ne seront pas publiés. */
  inactiveProfiles(draft: GridDraft): string {
    const profiles = draft.profiles();
    if (!profiles) return '';
    const active = new Set(profiles.map(profile => profile.profileCode));
    const priced = Object.entries(draft.cells).filter(([, text]) => text.trim()).map(([key]) => key.split('|')[1]);
    return [...new Set(priced)].filter(code => !active.has(code)).join(', ');
  }

  /** Profil à gratuité : vendu à 0, ou non vendu. */
  toggleFree(draft: GridDraft, key: string): void {
    draft.cells[key] = draft.cells[key]?.trim() ? '' : formatMillimesInput(0);
  }

  useNewerGrid(draft: GridDraft, grid: PriceGrid): void {
    this.fill(draft, grid);
    this.newerGrid.set(null);
    this.formNotice.set(`Prix et frais repris de la version ${grid.version}.`);
  }

  save(): void {
    const draft = this.draft();
    if (!draft || this.saving()) return;
    const fee = parseMillimes(draft.fee);
    const prices = this.prices(draft);
    const error = firstError(
      checkOpenDay(draft.effectiveFrom, this.serviceDay()),
      draft.profiles() ? null : 'Les profils de la journée d\'effet ne sont pas encore chargés.',
      fee === null ? 'Frais de nouvelle carte : un montant de 0 à 1 000 DT, avec au plus 3 décimales.' : null,
      prices === null ? 'Un prix est invalide : de 0 à 1 000 DT, avec au plus 3 décimales (exemple : 3,500).' : null,
      prices?.length === 0 ? 'La grille doit contenir au moins un prix.' : null,
      checkReason(draft.reason)
    );
    if (error || fee === null || prices === null) {
      this.formError.set(error);
      return;
    }
    this.publish(this.api.publishPriceGrid(this.organization(), {
      baseVersion: draft.baseVersion,
      effectiveFrom: draft.effectiveFrom,
      newCardFeeMillimes: fee,
      prices,
      reason: draft.reason.trim()
    }), grid => `Grille version ${grid.version} : effet le ${this.formatDay(grid.effectiveFrom)}.`,
    currentVersion => this.readNewerGrid(draft, currentVersion));
  }

  private readNewerGrid(draft: GridDraft, currentVersion: number | null): void {
    if (currentVersion === null) return;
    this.read(this.api.getPriceGrid(this.organization(), currentVersion), grid => {
      draft.baseVersion = grid.version;
      this.newerGrid.set(grid);
      this.formError.set(null);
      this.formNotice.set(`La grille version ${grid.version} (effet le ${this.formatDay(grid.effectiveFrom)}, motif « ${grid.reason} ») est la dernière publiée. `
        + 'Votre saisie est conservée : vérifiez-la, puis publiez à nouveau pour remplacer cette grille.');
    });
  }

  private readProfiles(draft: GridDraft): void {
    this.read(this.api.getProfiles(this.organization(), draft.effectiveFrom), result => {
      draft.profiles.set(result.profiles.filter(profile => profile.status === 'ACTIVE'));
    });
  }

  private fill(draft: GridDraft, grid: PriceGrid): void {
    draft.fee = formatMillimesInput(grid.newCardFeeMillimes);
    draft.cells = Object.fromEntries(grid.prices.map(p => [this.cellKey(p.productCode, p.profileCode), formatMillimesInput(p.priceMillimes)]));
  }

  /** Prix des seules cases remplies, pour les colonnes affichées ; null si un montant est invalide. */
  private prices(draft: GridDraft): Price[] | null {
    const prices: Price[] = [];
    for (const product of this.data()?.products ?? []) {
      for (const profile of draft.profiles() ?? []) {
        const text = draft.cells[this.cellKey(product.code, profile.profileCode)]?.trim();
        if (!text) continue;
        const priceMillimes = profile.nature === 'FREE' ? 0 : parseMillimes(text);
        if (priceMillimes === null) return null;
        prices.push({ productCode: product.code, profileCode: profile.profileCode, priceMillimes });
      }
    }
    return prices;
  }
}
