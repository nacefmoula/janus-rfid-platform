import { ChangeDetectionStrategy, Component, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Observable, forkJoin, map } from 'rxjs';
import { LineVersion, PerimeterLine, Product, ProductVariant } from '../../../core/models/referential.model';
import { ChangeFieldsComponent } from '../shared/change-fields.component';
import { checkCode, checkName, checkReason, firstError, normalizeCode } from '../shared/referential-rules';
import { ReferentialTab } from '../shared/referential-tab';
import { TabStateComponent } from '../shared/tab-state.component';

interface ProductsData {
  products: Product[];
  /** Lignes actives en vigueur la journée consultée, proposées dans le périmètre. */
  lines: LineVersion[];
}

interface ProductDraft {
  code: string;
  name: string;
  durationDays: number;
  variant: ProductVariant;
  wholeNetwork: boolean;
  /** Sections choisies par ligne. */
  sections: Map<string, Set<string>>;
  reason: string;
}

@Component({
  selector: 'app-products-tab',
  standalone: true,
  imports: [FormsModule, ChangeFieldsComponent, TabStateComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './products-tab.component.html',
  styleUrls: ['../shared/referential.shared.css']
})
export class ProductsTabComponent extends ReferentialTab<ProductsData> {
  readonly draft = signal<ProductDraft | null>(null);
  readonly durations = [7, 30, 182, 365];

  protected override load(organization: string, day: string): Observable<ProductsData> {
    return forkJoin({
      products: this.api.getProducts(organization),
      lines: this.api.getLines(organization, day).pipe(map(result => result.lines.filter(line => line.status === 'ACTIVE')))
    });
  }

  protected override resetForm(): void {
    this.draft.set(null);
  }

  startCreate(): void {
    this.closeForm();
    this.draft.set({ code: '', name: '', durationDays: 30, variant: 'ALL_DAYS', wholeNetwork: true, sections: new Map(), reason: '' });
  }

  isSelected(draft: ProductDraft, lineCode: string, sectionCode: string): boolean {
    return draft.sections.get(lineCode)?.has(sectionCode) ?? false;
  }

  isLineSelected(draft: ProductDraft, line: LineVersion): boolean {
    return line.sections.every(section => this.isSelected(draft, line.lineCode, section.code));
  }

  toggleSection(draft: ProductDraft, lineCode: string, sectionCode: string): void {
    const selected = draft.sections.get(lineCode) ?? new Set<string>();
    if (!selected.delete(sectionCode)) selected.add(sectionCode);
    draft.sections.set(lineCode, selected);
  }

  toggleLine(draft: ProductDraft, line: LineVersion): void {
    draft.sections.set(line.lineCode, new Set(this.isLineSelected(draft, line) ? [] : line.sections.map(section => section.code)));
  }

  perimeterText(product: Product): string {
    return product.wholeNetwork
      ? 'Tout le réseau'
      : product.lines.map(line => `${line.lineCode} (${line.sectionCodes.join(', ')})`).join(' ; ');
  }

  save(): void {
    const draft = this.draft();
    if (!draft || this.saving()) return;
    const lines = draft.wholeNetwork ? [] : this.perimeter(draft);
    const error = firstError(
      checkCode(draft.code, 'Code du produit'),
      checkName(draft.name, 'Nom du produit'),
      draft.wholeNetwork || lines.length > 0 ? null : 'Choisissez au moins une section, ou tout le réseau.',
      checkReason(draft.reason)
    );
    if (error) {
      this.formError.set(error);
      return;
    }
    this.publish(this.api.createProduct(this.organization(), {
      code: normalizeCode(draft.code),
      name: draft.name.trim(),
      durationDays: draft.durationDays,
      variant: draft.variant,
      wholeNetwork: draft.wholeNetwork,
      lines,
      reason: draft.reason.trim()
    }), product => `Produit ${product.code} créé. Il sera vendu quand une grille lui donnera un prix.`);
  }

  /** Sections toujours citées une à une : le produit couvre exactement ce que l'écran montre. */
  private perimeter(draft: ProductDraft): PerimeterLine[] {
    return [...draft.sections]
      .filter(([, sections]) => sections.size > 0)
      .map(([lineCode, sections]) => ({ lineCode, sectionCodes: [...sections] }));
  }
}
