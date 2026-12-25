import { Injectable, inject } from '@angular/core';
import { HoldersApiService, TravellerAccess } from '../../core/services/holders-api.service';
import { accessCode } from '../../core/utils/access-code';
import { AskService } from './ask.service';

const REASONS = [['FIRST_ACCESS', 'Premier accès'], ['FORGOTTEN_PASSWORD', 'Mot de passe oublié'], ['PHONE_CHANGED', 'Téléphone perdu ou changé']] as const;

/** Accès d'un voyageur à l'application et au site, remis en main propre après contrôle de son identité. */
@Injectable({ providedIn: 'root' })
export class TravellerAccessDesk {
  private readonly api = inject(HoldersApiService);
  private readonly ask = inject(AskService);

  async give(holderId: number, name: string): Promise<void> {
    const answer = await this.ask.open({
      title: `Donner un accès à ${name} ?`,
      text: "Vérifiez d'abord sa pièce d'identité. Il verra son titre ou sa carte, ses trajets et les lignes. S'il a déjà un accès, ses appareils sont déconnectés, avec un message, et ses anciens trajets ne sont plus montrés.",
      fields: [{ id: 'reason', label: 'Motif', type: 'select', options: REASONS }],
      action: "Donner l'accès",
      run: values => this.api.giveAccess(holderId, values['reason'])
    });
    if (!answer) return;
    const { login, temporaryPassword } = answer.result as TravellerAccess;
    await this.ask.open({
      title: `Accès : ${login}`,
      text: "Remettez cet identifiant et ce mot de passe provisoire au client, ou laissez-le scanner le code avec l'application Janus Voyageur. Ils ne seront plus jamais montrés.",
      secret: temporaryPassword,
      scan: { text: accessCode(login, temporaryPassword), label: "Accès à scanner avec l'application Janus Voyageur" }
    });
  }
}
