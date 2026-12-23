import { ChangeDetectionStrategy, Component, ElementRef, effect, inject, signal, viewChild } from '@angular/core';
import { apiErrorMessage } from '../../core/utils/api-errors';
import { QrComponent } from '../components/qr/qr.component';
import { AskField, AskService } from './ask.service';

/** La fenêtre des questions, posée une fois à la racine. Échap, « Annuler » et la croix du navigateur valent renoncement. */
@Component({
  selector: 'app-ask',
  imports: [QrComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './ask.component.html',
  styleUrl: './ask.component.css'
})
export class AskComponent {
  private readonly service = inject(AskService);
  private readonly dialog = viewChild.required<ElementRef<HTMLDialogElement>>('dialog');

  readonly question = this.service.question;
  readonly busy = signal(false);
  readonly error = signal('');
  readonly copied = signal(false);
  /** Le navigateur ne prête son presse-papiers qu'à une page chiffrée. */
  readonly canCopy = 'clipboard' in navigator;

  constructor() {
    effect(() => {
      const open = this.question() !== null;
      this.busy.set(false);
      this.error.set('');
      this.copied.set(false);
      const dialog = this.dialog().nativeElement;
      if (open && !dialog.open) dialog.showModal();
      if (!open && dialog.open) dialog.close();
    });
  }

  cancel(event?: Event): void {
    event?.preventDefault();
    if (!this.busy()) this.question()?.close(null);
  }

  submit(event: Event): void {
    event.preventDefault();
    const question = this.question();
    if (!question || this.busy()) return;
    const form = event.target as HTMLFormElement;
    const values = Object.fromEntries((question.fields ?? []).map(field => [field.id, this.read(form, field)]));
    if (!question.run) return question.close(values);
    this.busy.set(true);
    this.error.set('');
    question.run(values).subscribe({
      next: result => question.close(values, result),
      error: (error: unknown) => {
        this.busy.set(false);
        this.error.set(apiErrorMessage(error));
      }
    });
  }

  async copy(secret: string): Promise<void> {
    await navigator.clipboard.writeText(secret);
    this.copied.set(true);
  }

  private read(form: HTMLFormElement, field: AskField): string {
    const input = form.elements.namedItem(field.id) as HTMLInputElement;
    return field.type === 'check' ? String(input.checked) : input.value.trim();
  }
}
