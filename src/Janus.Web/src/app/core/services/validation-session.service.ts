import { Injectable, signal, computed } from '@angular/core';
import { SimulatedPassageSessionEntry } from '../models/terminal-simulator.model';

/** Passages présentés à la borne de démonstration pendant la session (vidé à chaque changement de session). */
@Injectable({
  providedIn: 'root'
})
export class ValidationSessionService {
  private readonly entriesSignal = signal<SimulatedPassageSessionEntry[]>([]);

  readonly entries = computed(() => this.entriesSignal());
  readonly lastEntry = computed(() => this.entriesSignal()[0] ?? null);
  readonly count = computed(() => this.entriesSignal().length);

  addEntry(entry: SimulatedPassageSessionEntry): void {
    // Insère le plus récent au début
    this.entriesSignal.update(list => [entry, ...list]);
  }

  clear(): void {
    this.entriesSignal.set([]);
  }
}
