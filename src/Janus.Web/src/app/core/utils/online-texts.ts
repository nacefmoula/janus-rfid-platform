import { ApplicationStatus } from '../models/online.model';

/** Défaut d'une photo : ce qui ne va pas, puis ce qu'il faut faire. */
export const PHOTO_ISSUES: Readonly<Record<string, string>> = {
  NO_FACE: "Aucun visage n'est visible. Il faut une photo de vous, pas d'un animal, d'un objet ou d'un paysage.",
  UNCLEAR_FACE: 'Le visage se voit mal : enlevez les lunettes de soleil ou ce qui le cache.',
  SEVERAL_FACES: 'Il y a plusieurs personnes. Soyez seul sur la photo.',
  FACE_TOO_SMALL: 'Le visage est trop loin. Rapprochez-vous.',
  FACE_CUT: "Le visage est coupé. Placez-le au milieu de l'image.",
  FACE_TILTED: 'La tête est penchée ou tournée. Regardez droit devant vous.',
  BLURRED: "La photo est floue. Tenez le téléphone sans bouger, et essuyez l'objectif.",
  TOO_DARK: 'La photo est trop sombre. Placez-vous face à une fenêtre.',
  TOO_BRIGHT: 'La photo est trop claire. Évitez le soleil direct et le flash.',
  EXPLICIT: "Cette image n'est pas acceptée. Envoyez une photo de votre visage, habillé.",
  MAYBE_EXPLICIT: 'Un agent doit regarder cette photo.',
  CONTENT_NOT_CHECKED: 'Un agent doit regarder cette photo.'
};

/** Motif d'une correction ou d'un refus, dit au voyageur. */
export const DECISION_REASONS: Readonly<Record<string, string>> = {
  PHOTO_UNUSABLE: 'La photo ne permet pas de vous reconnaître. Envoyez-en une autre.',
  DOCUMENT_UNREADABLE: 'Le document est illisible ou coupé. Photographiez-le en entier, à plat et bien éclairé.',
  DOCUMENT_EXPIRED: "Le document est périmé, ou d'une autre année.",
  WRONG_DOCUMENT: 'Ce document ne donne pas droit à ce tarif.',
  IDENTITY_MISMATCH: 'Le nom ou la date de naissance ne correspond pas au document.',
  DUPLICATE: 'Un dossier ou un abonnement existe déjà à ce nom.',
  SUSPECTED_FORGERY: "Le document n'a pas pu être accepté. Présentez l'original à un guichet."
};

/** Les mêmes motifs, en deux mots, pour la liste d'un agent. */
export const REASON_CHOICES: readonly (readonly [string, string])[] = [
  ['PHOTO_UNUSABLE', 'Photo inutilisable'],
  ['DOCUMENT_UNREADABLE', 'Document illisible'],
  ['DOCUMENT_EXPIRED', 'Document périmé'],
  ['WRONG_DOCUMENT', 'Mauvais document'],
  ['IDENTITY_MISMATCH', 'Nom ou date différents'],
  ['DUPLICATE', 'Déjà un dossier'],
  ['SUSPECTED_FORGERY', 'Document suspect']
];

export const DOCUMENT_NAMES: Readonly<Record<string, string>> = {
  SCHOOL_CERTIFICATE: 'Certificat de présence',
  UNIVERSITY_CERTIFICATE: "Attestation d'inscription",
  STUDENT_CARD: "Carte d'étudiant",
  MILITARY_CARD: 'Carte de service militaire',
  DISABILITY_CARD: 'Carte de handicap'
};

/** État d'un dossier : son nom et son ton. */
export const APPLICATION_STATES: Readonly<Record<ApplicationStatus, readonly [string, '' | 'ok' | 'warn' | 'bad']>> = {
  DRAFT: ['En préparation', ''],
  SUBMITTED: ['À étudier', 'warn'],
  TO_FIX: ['À corriger', 'warn'],
  APPROVED: ['À payer', ''],
  ISSUED: ['Délivré', 'ok'],
  REJECTED: ['Refusé', 'bad'],
  CANCELLED: ['Annulé', ''],
  EXPIRED: ['Sans suite', '']
};

export const EVENT_NAMES: Readonly<Record<string, string>> = {
  CREATED: 'Dossier ouvert',
  CHANGED: 'Choix modifié',
  PHOTO_CHECKED: 'Photo analysée',
  PHOTO_REUSED: 'Photo du titre précédent reprise',
  PROOF_ADDED: 'Document déposé',
  PROOF_REMOVED: 'Document retiré',
  SUBMITTED: 'Dossier envoyé',
  FILE_VIEWED: 'Image ouverte',
  APPROVED: 'Accordé',
  FIX_REQUESTED: 'Correction demandée',
  REFUNDED: 'Paiement remboursé',
  REJECTED: 'Refusé',
  CANCELLED: 'Annulé',
  PAID: 'Paiement reçu',
  REFUND_NEEDED: 'Paiement à rembourser',
  ISSUED: 'Titre délivré',
  EXPIRED: 'Fermé sans suite',
  PASS_BLOCKED: 'Titre bloqué',
  PAPER_PRINTED: 'Titre imprimé'
};
