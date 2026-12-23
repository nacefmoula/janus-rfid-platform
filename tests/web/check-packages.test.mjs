import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { mkdirSync, mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { afterEach, beforeEach, test } from 'node:test';
import { fileURLToPath } from 'node:url';
import { check, missingPackages, thisHost } from '../../src/Janus.Web/scripts/check-packages.mjs';

const alpine = { platform: 'linux', arch: 'x64', libc: 'musl' };
const script = fileURLToPath(new URL('../../src/Janus.Web/scripts/check-packages.mjs', import.meta.url));
let directory;

const lock = (packages) => writeFileSync(join(directory, 'package-lock.json'), JSON.stringify({ packages: { '': {}, ...packages } }));
const install = (path) => {
  mkdirSync(join(directory, path), { recursive: true });
  writeFileSync(join(directory, path, 'package.json'), '{}');
};

beforeEach(() => { directory = mkdtempSync(join(tmpdir(), 'janus-packages-')); });
afterEach(() => rmSync(directory, { recursive: true, force: true }));

test('nomme le paquet natif que npm a sauté après une coupure', () => {
  lock({ 'node_modules/outil-musl': { os: ['linux'], cpu: ['x64'], libc: ['musl'] }, 'node_modules/outil': {} });
  const messages = [];

  assert.equal(check(directory, alpine, (m) => messages.push(m)), 1);
  assert.deepEqual(messages, ["Paquets manquants après l'installation : node_modules/outil-musl"]);

  install('node_modules/outil-musl');
  assert.equal(check(directory, alpine, (m) => messages.push(m)), 0);
  assert.equal(messages.length, 1);
});

test('ignore les paquets prévus pour un autre système', () => {
  lock({
    'node_modules/pour-windows': { os: ['win32'], cpu: ['x64'] },
    'node_modules/pour-arm': { os: ['linux'], cpu: ['arm64'] },
    'node_modules/pour-glibc': { os: ['linux'], cpu: ['x64'], libc: ['glibc'] },
    'node_modules/pour-wasm': { cpu: ['wasm32'] },
  });

  assert.deepEqual(missingPackages(directory, alpine), []);
  assert.deepEqual(missingPackages(directory, { ...alpine, libc: 'glibc' }), ['node_modules/pour-glibc']);
  assert.deepEqual(missingPackages(directory, { ...alpine, arch: 'arm64' }), ['node_modules/pour-arm']);
});

test('fait échouer la commande utilisée par la construction de l’image', () => {
  const { platform, arch } = thisHost();
  lock({ 'node_modules/natif': { os: [platform], cpu: [arch] } });
  const run = () => spawnSync(process.execPath, [script], { cwd: directory, encoding: 'utf8' });

  const incomplete = run();
  assert.equal(incomplete.status, 1);
  assert.match(incomplete.stderr, /node_modules\/natif/);

  install('node_modules/natif');
  assert.equal(run().status, 0);
});
