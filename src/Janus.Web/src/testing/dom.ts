/** Gestes d'une personne sur un écran : lire, cliquer, saisir. */
export abstract class Dom {
  abstract readonly root: HTMLElement;
  abstract refresh(): void;

  /** Texte de l'écran ; les espaces insécables sont lues comme des espaces. */
  get text(): string {
    return read(this.root);
  }

  all<E extends HTMLElement = HTMLElement>(selector: string): E[] {
    return Array.from(this.root.querySelectorAll<E>(selector));
  }

  one<E extends HTMLElement = HTMLElement>(selector: string): E {
    const element = this.root.querySelector<E>(selector);
    if (!element) throw new Error(`Élément absent : ${selector}`);
    return element;
  }

  has(selector: string): boolean {
    return this.root.querySelector(selector) !== null;
  }

  /** Texte de chaque élément trouvé. */
  texts(selector: string): string[] {
    return this.all(selector).map(read);
  }

  click(selector: string, index = 0): void {
    const element = this.all(selector).at(index);
    if (!element) throw new Error(`Élément absent : ${selector} [${index}]`);
    element.click();
    this.refresh();
  }

  type(selector: string, value: string, index = 0): void {
    const element = this.all<HTMLInputElement | HTMLSelectElement>(selector).at(index);
    if (!element) throw new Error(`Élément absent : ${selector} [${index}]`);
    element.value = value;
    element.dispatchEvent(new Event(element instanceof HTMLSelectElement ? 'change' : 'input', { bubbles: true }));
    this.refresh();
  }
}

export const read = (element: Element): string => (element.textContent ?? '').replace(/\s+/g, ' ').trim();
