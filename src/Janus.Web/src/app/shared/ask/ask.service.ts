import { Injectable, signal } from '@angular/core';
import { Observable } from 'rxjs';

export type AskValues = Readonly<Record<string, string>>;

/** Un champ d'une question. Une case à cocher vaut `true` une fois cochée ; elle est toujours obligatoire. */
export interface AskField {
  readonly id: string;
  readonly label: string;
  readonly type?: 'text' | 'date' | 'number' | 'email' | 'password' | 'select' | 'check' | 'textarea';
  readonly value?: string;
  readonly options?: readonly (readonly [value: string, label: string])[];
  readonly min?: string;
  readonly max?: string;
  readonly maxLength?: number;
  readonly pattern?: string;
  readonly hint?: string;
  readonly optional?: boolean;
}

/** Une question posée par-dessus l'écran : ce qui va se passer, ce qu'il faut saisir, et le bouton qui le fait. */
export interface AskRequest {
  readonly title: string;
  readonly text?: string;
  readonly fields?: readonly AskField[];
  /** Verbe de l'action. Sans lui, la fenêtre informe et n'a qu'un bouton « Fermer ». */
  readonly action?: string;
  readonly danger?: boolean;
  /** Valeur à copier, montrée une seule fois. */
  readonly secret?: string;
  /** Même valeur sous forme de code, à scanner avec un téléphone. */
  readonly scan?: { readonly text: string; readonly label: string };
  /** Envoi au serveur : la fenêtre reste ouverte tant qu'il n'a pas accepté, avec la saisie et la raison du refus. */
  readonly run?: (values: AskValues) => Observable<unknown>;
}

export interface OpenQuestion extends AskRequest {
  readonly close: (values: AskValues | null, result?: unknown) => void;
}

export interface AskAnswer {
  readonly values: AskValues;
  /** Réponse du serveur, si la question en attendait une. */
  readonly result: unknown;
}

/** Questions et confirmations de toute l'application : une seule fenêtre, une seule façon de répondre. */
@Injectable({ providedIn: 'root' })
export class AskService {
  readonly question = signal<OpenQuestion | null>(null);

  /** Pose la question. La réponse est nulle si la personne renonce. */
  open(request: AskRequest): Promise<AskAnswer | null> {
    this.question()?.close(null);
    return new Promise(resolve => {
      const question: OpenQuestion = {
        ...request,
        close: (values, result) => {
          this.question.update(current => (current === question ? null : current));
          resolve(values && { values, result });
        }
      };
      this.question.set(question);
    });
  }
}
