/** `do` : quelqu'un doit agir. `watch` : à garder à l'œil. `none` : déjà réglé par le système. */
export type AnomalyLevel = 'do' | 'watch' | 'none';

export interface AnomalyText {
  readonly level: AnomalyLevel;
  /** Ce qui s'est passé. */
  readonly what: string;
  /** Ce qu'il faut faire. */
  readonly todo: string;
}

export const LEVEL_NAMES: Readonly<Record<AnomalyLevel, string>> = { do: 'À faire', watch: 'À surveiller', none: 'Rien à faire' };

const SUPPORT = 'Appelez le support technique avec le numéro de la vente.';
const NOTHING = 'Rien : c’est une donnée de l’ancien porte-monnaie, fermé.';

const TEXTS: Readonly<Record<string, readonly [AnomalyLevel, string, string]>> = {
  SALE_MALFORMED: ['do', "Une vente est arrivée mal écrite. Elle n'est pas enregistrée.", SUPPORT],
  SALE_SIGNATURE_INVALID: ['do', "La signature d'une vente est fausse. Elle n'est pas enregistrée.", 'Vérifiez ce guichet : quelqu’un a peut-être touché à ses ventes ou à sa clé.'],
  SALE_CHAIN_BROKEN: ['do', "Le journal du guichet ne suit plus celui déjà reçu. La vente n'est pas enregistrée.", 'Vérifiez ce guichet : son journal a pu être réécrit ou remplacé.'],
  SALE_OTHER_ORGANIZATION: ['do', "La vente cite une carte ou un client d'une autre société. Elle n'est pas enregistrée.", 'Demandez à l’agent quelle carte il a lue.'],
  SALE_NUMBER_CONFLICT: ['do', 'Le guichet a signé deux ventes différentes sous le même numéro.', 'Arrêtez ce guichet et comparez les deux ventes avec l’agent.'],
  SALE_SEQUENCE_GAP: ['watch', 'Des numéros de vente manquent avant celle-ci.', 'Vérifiez que ce guichet a tout envoyé.'],
  SALE_PRICE_MISMATCH: ['do', "Le montant n'est pas celui de la grille du jour.", 'Vérifiez la vente avec l’agent, et la version des prix de son guichet.'],
  SALE_NOT_IN_GRID: ['do', "Le produit ou le tarif vendu n'était pas au catalogue ce jour-là.", 'Vérifiez le catalogue et la version reçue par ce guichet.'],
  SALE_START_OUT_OF_RANGE: ['watch', "L'abonnement commence avant la vente, ou plus de 30 jours après.", 'Vérifiez la date avec le client.'],
  SALE_TERM_MISMATCH: ['watch', "Les dates écrites sur la carte ne sont pas celles des règles.", 'Ouvrez la carte et comparez les dates.'],
  SALE_PROOF_MISSING: ['do', 'Un tarif réduit a été donné sans document valable.', 'Demandez le document au client, puis enregistrez-le dans son dossier.'],
  SALE_HOLDER_REQUIRED: ['do', 'Un tarif réduit a été donné sur une carte sans client.', 'Retrouvez le client avec l’agent. La carte se remplace au guichet.'],
  SALE_HOLDER_MISMATCH: ['do', "La vente cite un autre client que celui de la carte. Le client de la carte n'a pas changé.", 'Vérifiez à qui est la carte.'],
  SALE_SLOT_IN_USE: ['watch', 'Un abonnement encore valable a été remplacé sur la carte.', 'Demandez au client s’il a perdu des jours.'],
  SALE_CARD_UNKNOWN: ['watch', "La carte vendue n'est pas encore connue du serveur.", 'Attendez les ventes en retard de ce guichet. Au-delà d’un jour, appelez-le.'],
  SALE_CARD_ALREADY_ISSUED: ['do', 'Une carte déjà en circulation a été vendue comme neuve.', 'Ouvrez la carte. En cas de doute, bloquez-la.'],
  SALE_CARD_SEAL_INVALID: ['do', "La preuve d'écriture de la carte est fausse.", 'Ouvrez la carte et bloquez-la, puis vérifiez ce guichet.'],
  SALE_ORIGINAL_NOT_FOUND: ['watch', "Un abonnement a été remis, mais sa vente d'origine n'est pas encore reçue.", 'Vérifiez que l’autre guichet a tout envoyé.'],
  SALE_FEE_WITHOUT_LOSS: ['do', 'Des frais de nouvelle carte ont été pris sans déclaration de perte.', 'Déclarez la perte, ou rendez les frais au client.'],
  SALE_REPLACEMENT_WITHOUT_LOSS: ['do', "Une carte a été remplacée sans que l'ancienne soit déclarée perdue ou volée.", 'Déclarez l’ancienne carte perdue ou volée.'],
  SALE_ALREADY_RECONSTITUTED: ['do', 'Le même abonnement a été remis deux fois.', 'Ouvrez les deux cartes et bloquez celle que le client n’a pas.'],
  SALE_ORIGINAL_NOT_REPLACED: ['do', "L'abonnement remis vient d'une carte que celle-ci ne remplace pas.", 'Ouvrez les deux cartes et vérifiez avec l’agent.'],
  SALE_CARD_BLOCKED: ['do', 'Le guichet a vendu sur une carte déjà bloquée, perdue ou volée.', 'Ouvrez la fiche de la carte. Si elle est perdue ou volée, le client doit la faire remplacer au guichet.'],
  CARD_COUNTER_GAP: ['watch', 'Il manque des écritures entre deux passages de la carte.', 'Attendez les bornes en retard. Au-delà de 7 jours, cherchez laquelle n’a pas tout envoyé.'],
  CARD_COUNTER_REWIND: ['do', "La carte est revenue à un état plus ancien. C'est peut-être une copie.", 'Ouvrez la carte. En cas de doute, bloquez-la.'],
  CARD_MAC_INVALID: ['do', "La preuve d'écriture d'un passage est fausse.", 'Ouvrez la carte et bloquez-la, puis vérifiez cette borne.'],
  CLOCK_SKEW: ['watch', "L'horloge de la borne est décalée. L'heure du passage a été corrigée.", 'Faites régler l’heure de la borne.'],
  STALE_EVENT: ['watch', 'Un passage est arrivé plus de 7 jours après.', 'Vérifiez que cette borne se connecte chaque jour.'],
  OPPOSED_AT_EVENT_TIME: ['watch', "Une carte perdue ou volée a été acceptée : la borne n'avait pas encore reçu la liste.", 'Rien pour ce passage. S’il y en a beaucoup, vérifiez que la borne se connecte bien.'],
  UNKNOWN_CARD_ACCEPTED: ['do', 'Une borne a accepté une carte que la société ne connaît pas.', 'Attendez les ventes en retard. Au-delà d’un jour, appelez le support technique.'],
  LISTS_STALE: ['watch', 'La borne a travaillé avec des listes trop anciennes.', 'Vérifiez que cette borne se connecte bien.'],
  TERMINAL_SEQUENCE_GAP: ['watch', "Des passages manquent dans l'envoi de la borne.", 'Attendez son prochain envoi, puis faites relire sa mémoire.'],
  CARD_DATA_INVALID: ['do', "Les données d'une carte ont été modifiées ou copiées d'une autre carte.", 'Ouvrez la carte et bloquez-la.'],
  SERVICE_DAY_MISMATCH: ['watch', "La borne ne compte pas la même journée que le serveur. La journée du serveur est gardée.", 'Faites vérifier le fuseau et l’heure de fin de journée de la borne.'],
  CONTRACT_WITHOUT_SALE: ['do', "Un abonnement a servi, mais sa vente n'est toujours pas reçue après 7 jours.", 'Vérifiez que le guichet a tout envoyé. Sinon, appelez le support technique.'],
  MIRROR_MISMATCH: ['none', 'Le solde de la carte était différent du compte.', NOTHING],
  ZONE_DEFAULTED: ['none', 'La borne a pris la zone de départ par défaut.', NOTHING],
  FARE_NOT_FOUND: ['none', 'Aucun prix ne correspondait au trajet.', NOTHING]
};

export function anomalyText(type: string): AnomalyText {
  if (!Object.hasOwn(TEXTS, type)) return { level: 'do', what: `Une anomalie inconnue de cet écran a été relevée (${type}).`, todo: SUPPORT };
  const [level, what, todo] = TEXTS[type];
  return { level, what, todo };
}
