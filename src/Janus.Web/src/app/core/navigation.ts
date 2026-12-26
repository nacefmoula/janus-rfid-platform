import { IconName } from '../shared/components/icon/icon.component';
import { AccountRole } from './models/session.model';

export interface NavigationItem {
  readonly path: string;
  readonly label: string;
  readonly icon: IconName;
  /** D'autres entrées du menu sont rangées sous cette adresse. */
  readonly exact?: boolean;
}

export interface NavigationGroup {
  readonly label: string;
  readonly items: readonly NavigationItem[];
}

/** Page d'arrivée de chaque rôle. */
export const HOME_PATHS: Readonly<Record<AccountRole, string>> = {
  MANAGER: '/exploitation/direct',
  COUNTER_CLERK: '/guichet',
  INSPECTOR: '/controle',
  ACCOUNTANT: '/finance',
  TRAVELLER: '/voyageur',
  PLATFORM: '/plateforme'
};

/** Menu du responsable d'exploitation : un écran par travail, rangé dans l'ordre de la journée. */
export const OPERATIONS_MENU: readonly NavigationGroup[] = [
  {
    label: 'Exploitation',
    items: [
      { path: '/exploitation/direct', label: 'En direct', icon: 'live' },
      { path: '/exploitation/frequentation', label: 'Fréquentation', icon: 'stats' },
      { path: '/exploitation/anomalies', label: 'Anomalies', icon: 'warning' },
      { path: '/exploitation/recette', label: 'Recette', icon: 'receipt' }
    ]
  },
  {
    label: 'Voyageurs',
    items: [
      { path: '/exploitation/cartes', label: 'Cartes', icon: 'cards' },
      { path: '/exploitation/clients', label: 'Clients', icon: 'clients' },
      { path: '/exploitation/demandes', label: 'Demandes en ligne', icon: 'online' },
      { path: '/guichet', label: 'Guichet', icon: 'till' },
      { path: '/guichet/cartes', label: 'Guichet des cartes', icon: 'card' }
    ]
  },
  {
    label: 'Réseau',
    items: [
      { path: '/exploitation/lignes', label: 'Lignes', icon: 'network' },
      { path: '/exploitation/tarifs', label: 'Tarifs et calendrier', icon: 'tag' },
      { path: '/exploitation/bus', label: 'Autocollants', icon: 'bus' },
      { path: '/exploitation/equipements', label: 'Équipements', icon: 'reader' },
      { path: '/exploitation/borne', label: 'Borne', icon: 'contactless' }
    ]
  },
  {
    label: 'Suivi',
    items: [
      { path: '/exploitation/equipe', label: 'Équipe et terrain', icon: 'team' },
      { path: '/exploitation/journal', label: 'Journal', icon: 'journal' },
      { path: '/finance/mois', label: 'Comptabilité', icon: 'bank' }
    ]
  }
];

/** Menu du comptable : du mois entier jusqu'à la preuve d'une seule vente. */
export const ACCOUNTING_MENU: readonly NavigationGroup[] = [
  {
    label: 'Argent',
    items: [
      { path: '/finance/mois', label: 'Le mois', icon: 'flow' },
      { path: '/finance/caisses', label: 'Caisses', icon: 'tills' },
      { path: '/finance/banque', label: 'Banque', icon: 'bank' },
      { path: '/finance/compensation', label: 'Compensation', icon: 'document' }
    ]
  },
  {
    label: 'Comptes',
    items: [
      { path: '/finance/etalement', label: 'Étalement', icon: 'spread' },
      { path: '/finance/repartition', label: 'Part des lignes', icon: 'share' },
      { path: '/finance/ecritures', label: 'Écritures', icon: 'entries' },
      { path: '/finance/chaine', label: 'Preuve des ventes', icon: 'chain' }
    ]
  }
];

/** Menu de l'agent de guichet hors de son guichet. */
const COUNTER_MENU: readonly NavigationGroup[] = [
  { label: 'Guichet', items: [
    { path: '/guichet', label: 'Vendre un titre', icon: 'phone', exact: true }, { path: '/guichet/caisse', label: 'Caisse', icon: 'till' }, { path: '/demandes', label: 'Demandes en ligne', icon: 'online' },
    { path: '/guichet/cartes', label: 'Vendre une carte', icon: 'card' }
  ] }
];

const BACK_TO_OPERATIONS: NavigationGroup = { label: 'Exploitation', items: [{ path: '/exploitation/direct', label: "Retour à l'exploitation", icon: 'previous' }] };

/** Menu de bureau d'un rôle. Le responsable lit aussi les comptes : il y trouve le même menu que le comptable, et le chemin du retour. */
export function menuOf(role: AccountRole | undefined, section: string | undefined): readonly NavigationGroup[] {
  if (role === 'ACCOUNTANT') return ACCOUNTING_MENU;
  if (role === 'COUNTER_CLERK') return COUNTER_MENU;
  if (role !== 'MANAGER') return [];
  return section === 'finance' ? [BACK_TO_OPERATIONS, ...ACCOUNTING_MENU] : OPERATIONS_MENU;
}

export interface PocketMenu {
  /** Nom de l'application, écrit en haut de l'écran. */
  readonly name: string;
  readonly items: readonly NavigationItem[];
}

/** Onglets des deux métiers qui se servent d'un téléphone, rangés par première partie de l'adresse. */
export const POCKET_MENUS: Readonly<Record<string, PocketMenu>> = {
  controle: {
    name: 'Janus Contrôle',
    items: [
      { path: '/controle/cartes', label: 'Contrôler', icon: 'contactless' },
      { path: '/controle/journee', label: 'Ma journée', icon: 'journal' },
      { path: '/controle/signaler', label: 'Signaler', icon: 'warning' },
      { path: '/controle/messages', label: 'Messages', icon: 'bell' }
    ]
  },
  voyageur: {
    name: 'Janus Voyageur',
    items: [
      { path: '/voyageur/carte', label: 'Ma carte', icon: 'card' },
      { path: '/voyageur/abonnement', label: 'Abonnement', icon: 'phone' },
      { path: '/voyageur/trajets', label: 'Trajets', icon: 'tram' },
      { path: '/voyageur/lignes', label: 'Lignes', icon: 'network' },
      { path: '/voyageur/rappels', label: 'Rappels', icon: 'bell' }
    ]
  }
};
