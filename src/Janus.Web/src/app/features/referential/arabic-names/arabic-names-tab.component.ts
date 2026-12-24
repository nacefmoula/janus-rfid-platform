import { ChangeDetectionStrategy, Component, ElementRef, Injector, afterNextRender, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { HttpErrorResponse } from '@angular/common/http';
import { Observable } from 'rxjs';
import { ArabicName, ArabicNameKind } from '../../../core/models/referential.model';
import { referentialErrorMessage } from '../shared/referential-errors';
import { ReferentialTab } from '../shared/referential-tab';
import { TabStateComponent } from '../shared/tab-state.component';

const KINDS: Readonly<Record<ArabicNameKind, string>> = { STOP: 'Arrêt', PRODUCT: 'Produit', PROFILE: 'Profil', HOLIDAY: 'Jour férié' };

/** Lettres arabes : l'API applique la vraie règle, celle-ci évite un aller-retour. */
const ARABIC = /[\u0620-\u064A\u0671-\u06D3]/;

/** Noms arabes montrés par l'application du voyageur. Un nom sans traduction s'y affiche en français. */
@Component({
  selector: 'app-arabic-names-tab',
  imports: [FormsModule, TabStateComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './arabic-names-tab.component.html',
  styleUrls: ['../shared/referential.shared.css', './arabic-names-tab.component.css']
})
export class ArabicNamesTabComponent extends ReferentialTab<ArabicName[]> {
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly injector = inject(Injector);

  readonly search = signal('');
  readonly missingOnly = signal(false);
  /** Nom français en cours de modification, et le nom arabe saisi. */
  readonly editing = signal<string | null>(null);
  readonly typed = signal('');

  readonly missing = computed(() => (this.data() ?? []).filter(name => !name.arabicName).length);
  /** Le nom en cours de modification reste visible, quoi que dise la recherche. */
  readonly shown = computed(() => {
    const search = this.search().trim().toLocaleLowerCase('fr');
    return (this.data() ?? []).filter(name => name.name === this.editing() || ((!this.missingOnly() || !name.arabicName)
      && (!search || name.name.toLocaleLowerCase('fr').includes(search) || (name.arabicName ?? '').includes(search))));
  });
  /** Le texte saisi a été refusé ; un simple rappel n'en fait pas une erreur. */
  readonly refused = signal(false);

  kindLabel(kind: ArabicNameKind): string {
    return KINDS[kind];
  }

  protected override load(organization: string): Observable<ArabicName[]> {
    return this.api.getArabicNames(organization);
  }

  protected override resetForm(): void {
    this.editing.set(null);
  }

  edit(name: ArabicName): void {
    if (this.unsaved()) {
      this.refused.set(false);
      this.formError.set(`Enregistrez ou annulez d'abord « ${this.editing()!} ».`);
      this.focus('#arabicInput');
      return;
    }
    this.formError.set(null);
    this.typed.set(name.arabicName ?? '');
    this.editing.set(name.name);
    this.focus('#arabicInput');
  }

  cancel(name: ArabicName): void {
    const row = this.rowOf(name);
    this.closeForm();
    this.backTo(row);
  }

  // Le nom en cours a changé et n'est pas enregistré.
  private unsaved(): boolean {
    const editing = this.editing();
    return editing !== null && this.typed().trim() !== ((this.data() ?? []).find(known => known.name === editing)?.arabicName ?? '');
  }

  // Le champ et les boutons d'une ligne se remplacent : sans cela, le clavier repartirait du haut de la page.
  private focus(selector: string): void {
    afterNextRender(() => this.host.nativeElement.querySelector<HTMLElement>(selector)?.focus(), { injector: this.injector });
  }

  private rowOf(name: ArabicName): number {
    return this.shown().findIndex(known => known.name === name.name);
  }

  // La même ligne ; si le filtre vient de la retirer, celle qui a pris sa place, puis la dernière, puis le filtre.
  private backTo(row: number): void {
    afterNextRender(() => {
      const buttons = this.host.nativeElement.querySelectorAll<HTMLElement>('.edit-arabic');
      (buttons.item(Math.min(row, buttons.length - 1)) ?? this.host.nativeElement.querySelector<HTMLElement>('#missingOnly'))?.focus();
    }, { injector: this.injector });
  }

  save(name: ArabicName): void {
    if (this.saving()) return;
    const typed = this.typed().trim();
    if (typed && !ARABIC.test(typed)) {
      this.refused.set(true);
      this.formError.set('Écrivez ce nom en arabe, ou laissez vide pour le retirer.');
      this.focus('#arabicInput');
      return;
    }
    this.saving.set(true);
    this.formError.set(null);
    this.api.saveArabicName(this.organization(), name.name, typed).subscribe({
      next: saved => {
        this.saving.set(false);
        const row = this.rowOf(name);
        // La liste garde sa place : on corrige souvent plusieurs noms à la suite.
        this.data.update(names => (names ?? []).map(known => (known.name === saved.name ? { ...known, arabicName: saved.arabicName } : known)));
        this.editing.set(null);
        this.notification.success(saved.arabicName ? 'Nom arabe enregistré' : 'Nom arabe retiré', name.name);
        this.backTo(row);
      },
      error: (error: HttpErrorResponse) => {
        this.saving.set(false);
        this.refused.set(true);
        this.formError.set(referentialErrorMessage(error));
        this.focus('#arabicInput');
      }
    });
  }
}
