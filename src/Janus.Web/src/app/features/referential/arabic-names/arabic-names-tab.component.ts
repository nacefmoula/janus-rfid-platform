import { ChangeDetectionStrategy, Component, computed, signal } from '@angular/core';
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
  readonly search = signal('');
  readonly missingOnly = signal(false);
  /** Nom français en cours de modification, et le nom arabe saisi. */
  readonly editing = signal<string | null>(null);
  readonly typed = signal('');

  readonly missing = computed(() => (this.data() ?? []).filter(name => !name.arabicName).length);
  readonly shown = computed(() => {
    const search = this.search().trim().toLocaleLowerCase('fr');
    return (this.data() ?? []).filter(name => (!this.missingOnly() || !name.arabicName || name.name === this.editing())
      && (!search || name.name.toLocaleLowerCase('fr').includes(search) || (name.arabicName ?? '').includes(search)));
  });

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
    this.formError.set(null);
    this.typed.set(name.arabicName ?? '');
    this.editing.set(name.name);
  }

  save(name: ArabicName): void {
    if (this.saving()) return;
    const typed = this.typed().trim();
    if (typed && !ARABIC.test(typed)) {
      this.formError.set('Écrivez ce nom en arabe, ou laissez vide pour le retirer.');
      return;
    }
    this.saving.set(true);
    this.formError.set(null);
    this.api.saveArabicName(this.organization(), name.name, typed).subscribe({
      next: saved => {
        this.saving.set(false);
        // La liste garde sa place : on corrige souvent plusieurs noms à la suite.
        this.data.update(names => (names ?? []).map(known => (known.name === saved.name ? { ...known, arabicName: saved.arabicName } : known)));
        this.editing.set(null);
      },
      error: (error: HttpErrorResponse) => {
        this.saving.set(false);
        this.formError.set(referentialErrorMessage(error));
      }
    });
  }
}
