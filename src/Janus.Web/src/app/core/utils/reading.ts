import { signal } from '@angular/core';
import { Observable, firstValueFrom } from 'rxjs';
import { apiErrorMessage } from './api-errors';

/** Une lecture du serveur : sa valeur, son attente et la raison d'un échec. Une réponse dépassée par une autre demande est ignorée. */
export class Reading<T> {
  private readonly current = signal<T | null>(null);
  private asked = 0;

  readonly value = this.current.asReadonly();
  readonly busy = signal(false);
  readonly error = signal('');

  async load(source: Observable<T>): Promise<T | null> {
    const rank = ++this.asked;
    this.busy.set(true);
    this.error.set('');
    try {
      const value = await firstValueFrom(source);
      if (rank !== this.asked) return null;
      this.current.set(value);
      return value;
    } catch (error) {
      if (rank === this.asked) {
        this.current.set(null);
        this.error.set(apiErrorMessage(error));
      }
      return null;
    } finally {
      if (rank === this.asked) this.busy.set(false);
    }
  }

  clear(): void {
    this.asked++;
    this.current.set(null);
    this.busy.set(false);
    this.error.set('');
  }
}

export interface Page<T> {
  readonly items: readonly T[];
  readonly nextAfterId: number | null;
}

/** Une liste lue page après page, du plus récent au plus ancien. */
export class Listing<T> {
  private readonly page = new Reading<Page<T>>();
  private readonly rows = signal<readonly T[]>([]);
  private readonly next = signal<number | null>(null);

  readonly items = this.rows.asReadonly();
  readonly busy = this.page.busy;
  readonly error = this.page.error;
  readonly more = this.next.asReadonly();

  constructor(private readonly read: (afterId?: number) => Observable<Page<T>>) {}

  open(): Promise<void> {
    this.rows.set([]);
    this.next.set(null);
    return this.append();
  }

  /** Page suivante, ajoutée à la suite. */
  append(): Promise<void> {
    return this.page.load(this.read(this.next() ?? undefined)).then(page => {
      if (!page) return;
      this.rows.update(rows => [...rows, ...page.items]);
      this.next.set(page.nextAfterId);
    });
  }
}
