import { textOf } from './text-of';

const ACTIONS: Readonly<Record<string, string>> = {
  ADMIN_CARD_UPDATED: 'État ou libellé changé',
  CARD_LOSS_DECLARED: 'Déclarée perdue ou volée',
  CREATED: 'Dossier créé',
  RECTIFIED: 'Identité corrigée',
  PROOF_ADDED: 'Document ajouté',
  PROOF_WITHDRAWN: 'Document retiré',
  ERASED: 'Dossier effacé',
  TERMINAL_ENROLLED: 'Ajouté',
  TERMINAL_REVOKED: 'Révoqué',
  TERMINAL_CREDENTIALS_RENEWED: 'Clé et certificat renouvelés',
  TERMINAL_CREDENTIALS_RESET: 'Nouvelle clé donnée',
  ACCOUNT_CREATED: 'Compte créé',
  LOGIN_SUCCEEDED: 'Connexion',
  LOGIN_LOCKED: 'Bloqué après trop d’essais',
  LOGIN_REFUSED: 'Bon mot de passe, mauvaise application',
  CHECK_ACCEPTED: 'Contrôle : en règle',
  CHECK_REFUSED: 'Contrôle : pas en règle',
  PASSWORD_CHANGED: 'Mot de passe changé',
  ACCESS_RESET: 'Accès refait',
  SECOND_FACTOR_ENABLED: 'Double vérification activée',
  ACCOUNT_DISABLED: 'Accès coupé',
  ACCOUNT_ENABLED: 'Accès rendu',
  COUNTER_ASSIGNED: 'Guichet confié',
  LINE_PUBLISHED: 'Version de ligne publiée',
  PROFILE_PUBLISHED: 'Version de profil publiée',
  PRODUCT_CREATED: 'Produit créé',
  PRICE_GRID_PUBLISHED: 'Grille de prix publiée',
  HOLIDAY_ADDED: 'Jour férié ajouté',
  HOLIDAY_REMOVED: 'Jour férié retiré',
  ARABIC_NAME_SAVED: 'Nom arabe enregistré',
  ARABIC_NAME_REMOVED: 'Nom arabe retiré'
};

const REASONS: Readonly<Record<string, string>> = {
  HOLDER_REQUEST: 'Demande du client',
  DATA_ENTRY_ERROR: 'Erreur de saisie',
  DOCUMENT_INVALID: 'Document non valable',
  FRAUD_SUSPECTED: 'Fraude possible',
  PURPOSE_ENDED: 'Fin de la durée de conservation',
  FIRST_ACCESS: 'Premier accès',
  FORGOTTEN_PASSWORD: 'Mot de passe oublié',
  PHONE_CHANGED: 'Téléphone perdu ou changé',
  LOST: 'Perdue',
  STOLEN: 'Volée'
};

/** Nom d'une action du journal. */
export const journalAction = (code: string): string => textOf(ACTIONS, code);

/** Motif : un code connu est traduit, une phrase saisie est gardée telle quelle. */
export const reasonText = (reason: string | null): string => (reason ? textOf(REASONS, reason) : '');
