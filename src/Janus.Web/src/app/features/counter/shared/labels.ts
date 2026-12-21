import { CounterCatalog, Holder } from '../../../core/models/counter.model';
import { Product } from '../../../core/models/referential.model';

/** Nom du client, tel qu'on le dit au guichet. */
export function fullName(holder: Holder): string {
  return holder.erased ? 'Client effacé' : `${holder.firstName} ${holder.lastName}`;
}

/** Où et quand l'abonnement est valable. */
export function coverage(product: Product, catalog: CounterCatalog): string {
  const where = product.wholeNetwork ? 'Toutes les lignes'
    : product.lines.map(({ lineCode, sectionCodes }) => {
      const line = catalog.lines.find(l => l.lineCode === lineCode);
      return `${line?.name ?? `Ligne ${lineCode}`}${line && sectionCodes.length < line.sections.length ? ' (une partie de la ligne)' : ''}`;
    }).join(', ');
  return product.variant === 'SUNDAYS_AND_HOLIDAYS' ? `${where}. Dimanches et jours fériés seulement` : where;
}

/** Journée en toutes lettres : « lundi 21 décembre 2026 ». Calcul en UTC, sans le fuseau du navigateur. */
export function longDay(day: string): string {
  return new Intl.DateTimeFormat('fr-FR', { dateStyle: 'full', timeZone: 'UTC' }).format(new Date(`${day}T00:00:00Z`));
}
