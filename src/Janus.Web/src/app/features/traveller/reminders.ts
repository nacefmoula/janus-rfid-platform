import { TravellerCard, TravellerCards, TravellerNetwork } from '../../core/models/traveller.model';
import { formatLongDay, formatMoment } from '../../core/utils/format';
import { daysBetween, formatDay } from '../../core/utils/service-day';

export interface Reminder {
  readonly key: string;
  readonly title: string;
  readonly text: string;
  readonly tone: 'bad' | 'warn' | 'ok';
}

/** Jours avant la fin d'un abonnement, d'un tarif réduit et de la carte où le rappel apparaît. */
export const SUBSCRIPTION_NOTICE = 14;
export const PROFILE_NOTICE = 60;
export const CARD_NOTICE = 90;
export const HOLIDAY_NOTICE = 21;

export const isLost = (card: TravellerCard): boolean => card.state === 'LOST' || card.state === 'STOLEN';

/** Abonnements commencés et pas encore finis, celui qui va le plus loin d'abord. */
export const runningContracts = (card: TravellerCard, today: string) =>
  card.contracts.filter(contract => contract.firstServiceDay <= today && contract.lastServiceDay >= today).sort((a, b) => b.lastServiceDay.localeCompare(a.lastServiceDay));

/** Jours restants, aujourd'hui compris. */
export const daysLeft = (today: string, lastDay: string): number => daysBetween(today, lastDay) + 1;

const inDays = (count: number): string => (count <= 0 ? "aujourd'hui" : count === 1 ? 'demain' : `dans ${count} jours`);

/** Ce que le voyageur doit savoir ou faire, le plus pressé d'abord. Tout vient de ses cartes : rien n'est envoyé ni enregistré. */
export function remindersOf(cards: TravellerCards | null, network: TravellerNetwork | null): Reminder[] {
  const reminders: Reminder[] = [];
  const today = cards?.serviceDay ?? '';
  for (const card of cards?.cards ?? []) {
    const key = card.cardUid;
    if (isLost(card)) {
      if (!card.replacedBy) {
        reminders.push({
          key: `${key}-lost`, tone: 'bad', title: 'Votre carte est bloquée pour toujours',
          text: `Déclarée le ${formatMoment(card.declaredAt!)}. Passez à un guichet avec une pièce d'identité : vos abonnements seront remis sur une nouvelle carte.`
        });
      }
      continue;
    }
    if (card.state === 'BLOCKED') {
      reminders.push({ key: `${key}-blocked`, tone: 'bad', title: 'Votre carte est arrêtée', text: 'Demandez la raison à un guichet : elle peut être remise en service.' });
      continue;
    }
    const [best] = runningContracts(card, today);
    const later = card.contracts.some(contract => contract.firstServiceDay > (best?.lastServiceDay ?? today));
    if (!best && !later) {
      reminders.push({ key: `${key}-none`, tone: 'warn', title: "Vous n'avez pas d'abonnement en cours", text: 'Il se vend au guichet, avec votre carte.' });
    } else if (best && !later && daysLeft(today, best.lastServiceDay) <= SUBSCRIPTION_NOTICE) {
      reminders.push({
        key: `${key}-ending`, tone: 'warn', title: `Votre abonnement finit ${inDays(daysBetween(today, best.lastServiceDay))}`,
        text: `${best.productName}, jusqu'au ${formatDay(best.lastServiceDay)} compris. Le suivant se vend au guichet.`
      });
    }
    if (card.profileLastServiceDay && daysBetween(today, card.profileLastServiceDay) <= PROFILE_NOTICE) {
      const left = daysBetween(today, card.profileLastServiceDay);
      reminders.push({
        key: `${key}-profile`, tone: 'warn', title: left < 0 ? 'Votre tarif réduit est fini' : `Votre tarif réduit finit ${inDays(left)}`,
        text: `Tarif ${card.profileName?.toLowerCase() ?? ''}, jusqu'au ${formatDay(card.profileLastServiceDay)}. Apportez un nouveau document au guichet.`
      });
    }
    if (card.cardLastServiceDay && daysBetween(today, card.cardLastServiceDay) <= CARD_NOTICE) {
      reminders.push({ key: `${key}-card`, tone: 'warn', title: 'Votre carte arrive à sa date de fin', text: `Elle marche jusqu'au ${formatDay(card.cardLastServiceDay)}. Le guichet la remplacera.` });
    }
  }
  const holiday = network?.nextHoliday;
  if (holiday && daysBetween(network.serviceDay, holiday.day) <= HOLIDAY_NOTICE) {
    reminders.push({ key: 'holiday', tone: 'ok', title: `Jour férié ${inDays(daysBetween(network.serviceDay, holiday.day))}`, text: `${holiday.name}, ${formatLongDay(holiday.day).toLowerCase()}.` });
  }
  const order = { bad: 0, warn: 1, ok: 2 } as const;
  return reminders.sort((a, b) => order[a.tone] - order[b.tone]);
}
