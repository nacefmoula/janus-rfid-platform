import { SignedSale } from '../../core/models/accounting.model';

/** Rangs, dans la ligne signée `JANUS-SALE/1`, de l'empreinte précédente et du montant (`SaleJournalFormat`). */
const PREVIOUS_HASH = 3;
const AMOUNT = 19;

/** Une vente telle que le navigateur la vérifie lui-même, sans croire le serveur. */
export interface ChainLink {
  readonly saleNumber: number;
  readonly type: string;
  readonly amountMillimes: number;
  readonly line: string;
  readonly previousHash: string;
  readonly hash: string;
  /** L'empreinte gardée est bien celle de la vente d'avant. */
  readonly linked: boolean;
  /** La signature du guichet correspond à la ligne. */
  readonly signed: boolean;
}

/** Une vente modifiée après coup. `rehash` : le fraudeur refait aussi les empreintes des ventes suivantes. */
export interface Forgery {
  readonly saleNumber: number;
  readonly amountMillimes: number;
  readonly rehash: boolean;
}

const bytesOfHex = (hex: string): Uint8Array<ArrayBuffer> => Uint8Array.from(hex.match(/../g) ?? [], pair => Number.parseInt(pair, 16));
const bytesOfBase64 = (text: string): Uint8Array<ArrayBuffer> => Uint8Array.from(atob(text), letter => letter.charCodeAt(0));

function withField(line: string, rank: number, value: string): string {
  const fields = line.split('|');
  fields[rank] = value;
  return fields.join('|');
}

export async function fingerprint(line: string): Promise<string> {
  const digest = await crypto.subtle.digest('SHA-256', new TextEncoder().encode(line));
  return [...new Uint8Array(digest)].map(byte => byte.toString(16).padStart(2, '0')).join('').toUpperCase();
}

/** Refait dans le navigateur les empreintes et les signatures des ventes, avec une falsification si on en demande une. */
export async function checkChain(sales: readonly SignedSale[], publicKey: string, forgery: Forgery | null = null): Promise<ChainLink[]> {
  const algorithm = { name: 'ECDSA', namedCurve: 'P-256' };
  const key = await crypto.subtle.importKey('spki', bytesOfBase64(publicKey), algorithm, false, ['verify']);
  const links: ChainLink[] = [];
  for (const sale of sales) {
    const before = links.at(-1);
    let line = sale.line;
    if (forgery?.saleNumber === sale.saleNumber) line = withField(line, AMOUNT, String(forgery.amountMillimes));
    if (forgery?.rehash && before && sale.saleNumber > forgery.saleNumber) line = withField(line, PREVIOUS_HASH, before.hash);
    const fields = line.split('|');
    links.push({
      saleNumber: sale.saleNumber, type: sale.type, line, amountMillimes: Number(fields[AMOUNT]), previousHash: fields[PREVIOUS_HASH], hash: await fingerprint(line),
      linked: !before || before.saleNumber !== sale.saleNumber - 1 || before.hash === fields[PREVIOUS_HASH],
      signed: await crypto.subtle.verify({ name: 'ECDSA', hash: 'SHA-256' }, key, bytesOfHex(sale.signature), new TextEncoder().encode(line))
    });
  }
  return links;
}

/** Vérifier dans le navigateur demande une connexion sûre et la clé publique du guichet. */
export const canCheckHere = (publicKey: string | null): publicKey is string => !!publicKey && typeof crypto !== 'undefined' && !!crypto.subtle;
