import { JournalVerification, SignedSale } from '../app/core/models/accounting.model';

const hex = (bytes: ArrayBuffer): string => [...new Uint8Array(bytes)].map(byte => byte.toString(16).padStart(2, '0')).join('').toUpperCase();
const PREVIOUS = 3;
const AMOUNT = 19;

/** Un journal de guichet vraiment signé, avec une clé tirée pour ce test. */
export async function signedJournal(counterCode: string, count: number): Promise<JournalVerification> {
  const pair = await crypto.subtle.generateKey({ name: 'ECDSA', namedCurve: 'P-256' }, true, ['sign', 'verify']);
  const publicKey = btoa(String.fromCharCode(...new Uint8Array(await crypto.subtle.exportKey('spki', pair.publicKey))));
  const latest: SignedSale[] = [];
  for (let saleNumber = 1; saleNumber <= count; saleNumber++) {
    const previousHash = latest.at(-1)?.lineHash ?? '0'.repeat(64);
    const amountMillimes = saleNumber * 10_000;
    const fields = Array.from({ length: 24 }, (_, rank) => (rank === PREVIOUS ? previousHash : rank === AMOUNT ? String(amountMillimes) : `${rank}`));
    fields[2] = String(saleNumber);
    const line = fields.join('|');
    const bytes = new TextEncoder().encode(line);
    latest.push({
      saleNumber, soldAt: '2026-12-22T09:00:00Z', type: 'SUBSCRIPTION', amountMillimes, previousHash, line, lineHash: hex(await crypto.subtle.digest('SHA-256', bytes)),
      signature: hex(await crypto.subtle.sign({ name: 'ECDSA', hash: 'SHA-256' }, pair.privateKey, bytes)), hashValid: true, linkValid: true, signatureValid: true
    });
  }
  return { counterCode, counterLabel: counterCode, checked: count, fromNumber: 1, toNumber: count, valid: true, firstInvalidNumber: null, missingNumbers: 0, publicKey, latest };
}
