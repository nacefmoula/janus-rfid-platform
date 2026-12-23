// Après une coupure réseau, « npm ci » peut réussir sans certains paquets natifs : ils sont facultatifs, donc ignorés en silence.
// La compilation échoue alors plus loin, avec un message sans rapport. Ce contrôle les nomme et fait échouer l'installation.
import { existsSync, readFileSync } from 'node:fs';
import { join } from 'node:path';

/** Système de cette machine, dans les termes de package-lock.json. */
export const thisHost = () => ({
  platform: process.platform,
  arch: process.arch,
  libc: process.report.getReport().header.glibcVersionRuntime ? 'glibc' : 'musl',
});

/** Paquets natifs prévus pour ce système par package-lock.json, mais absents de l'installation. */
export function missingPackages(directory, { platform, arch, libc }) {
  const { packages } = JSON.parse(readFileSync(join(directory, 'package-lock.json'), 'utf8'));
  const fits = (allowed, value) => !allowed || allowed.includes(value);
  return Object.entries(packages)
    .filter(([, p]) => (p.os || p.cpu) && fits(p.os, platform) && fits(p.cpu, arch) && fits(p.libc, libc))
    .map(([path]) => path)
    .filter((path) => !existsSync(join(directory, path, 'package.json')));
}

/** Code de sortie du contrôle : 0 si l'installation est complète, 1 sinon, avec le nom des paquets manquants. */
export function check(directory, host = thisHost(), report = console.error) {
  const missing = missingPackages(directory, host);
  if (missing.length > 0) report(`Paquets manquants après l'installation : ${missing.join(', ')}`);
  return missing.length > 0 ? 1 : 0;
}

if (import.meta.filename === process.argv[1]) process.exitCode = check('.');
