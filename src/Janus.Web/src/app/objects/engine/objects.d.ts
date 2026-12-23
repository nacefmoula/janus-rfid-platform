/** Dessin de la carte : un par famille de tarif. */
export type CardKind = 'civil' | 'uni' | 'sco' | 'grat';

export interface CardFace {
  readonly uid: string;
  readonly kind: CardKind;
  /** Deux lignes imprimées sur la carte. */
  readonly title: string;
  readonly detail: string;
}

export interface TerminalScene {
  setLine(line: { readonly code: string; readonly color: string }): void;
  showCard(face: CardFace): void;
  present(face: CardFace, answer: { readonly accepted: boolean; readonly text: string }): Promise<void>;
}

export interface ReaderScene {
  showCard(face: CardFace | null, refused?: boolean): void;
}

export interface Objects {
  readonly supported: true;
  readonly canvas: HTMLCanvasElement;
  mount(host: HTMLElement, kind: 'terminal'): TerminalScene;
  mount(host: HTMLElement, kind: 'reader'): ReaderScene;
  release(host: HTMLElement): void;
}

export function createObjects(): Objects | { readonly supported: false };
