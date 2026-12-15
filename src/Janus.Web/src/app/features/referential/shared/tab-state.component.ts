import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';

/** État d'une liste : erreur de lecture, chargement ou liste vide. */
@Component({
  selector: 'app-tab-state',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.Eager,
  styleUrls: ['./referential.shared.css'],
  template: `
    @if (error()) {
      <p class="form-error" role="alert">
        {{ error() }}
        <button type="button" class="btn btn-secondary btn-sm" (click)="retry.emit()">Réessayer</button>
      </p>
    } @else if (loading()) {
      <p class="state-text" role="status">Chargement…</p>
    } @else if (empty()) {
      <p class="state-text">{{ emptyText() }}</p>
    }
  `
})
export class TabStateComponent {
  readonly loading = input.required<boolean>();
  readonly error = input.required<string | null>();
  readonly empty = input.required<boolean>();
  readonly emptyText = input.required<string>();
  readonly retry = output<void>();
}
