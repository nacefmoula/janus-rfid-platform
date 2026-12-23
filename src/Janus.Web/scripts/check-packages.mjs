// Après une coupure réseau, « npm ci » peut réussir sans certains paquets natifs : ils sont facultatifs, donc ignorés en silence.
// La compilation échoue alors plus loin, avec un message sans rapport. Ce contrôle les nomme et fait échouer l'installation.
import { existsSync, readFileSync } from 'node:fs';

const { packages } = JSON.parse(readFileSync('package-lock.json', 'utf8'));
const libc = process.report.getReport().header.glibcVersionRuntime ? 'glibc' : 'musl';
const fits = (allowed, value) => !allowed || allowed.includes(value);

const missing = Object.entries(packages)
  .filter(([, p]) => (p.os || p.cpu) && fits(p.os, process.platform) && fits(p.cpu, process.arch) && fits(p.libc, libc))
  .map(([path]) => path)
  .filter((path) => !existsSync(`${path}/package.json`));

if (missing.length > 0) {
  console.error(`Paquets manquants après l'installation : ${missing.join(', ')}`);
  process.exit(1);
}
