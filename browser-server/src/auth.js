// Certificate, one-time pairing code and device tokens. Only hashes of the tokens are stored.
const fs = require('fs'), path = require('path'), crypto = require('crypto'), { execFileSync } = require('child_process');
const DATA = process.env.DATA_DIR || path.join(__dirname, '..', 'data');
const file = n => path.join(DATA, n);
const sha = s => crypto.createHash('sha256').update(s).digest('hex');
const mac = (k, s) => crypto.createHmac('sha256', k).update(s).digest('hex');
const same = (a, b) => { a = Buffer.from(String(a)); b = Buffer.from(String(b)); return a.length === b.length && crypto.timingSafeEqual(a, b); };
const read = (n, d) => { try { return JSON.parse(fs.readFileSync(file(n), 'utf8')); } catch (e) { return d; } };
const write = (n, v) => { fs.mkdirSync(DATA, { recursive: true, mode: 0o700 }); fs.writeFileSync(file(n) + '.tmp', JSON.stringify(v), { mode: 0o600 }); fs.renameSync(file(n) + '.tmp', file(n)); };

function certificate() {
  if (!fs.existsSync(file('cert.pem'))) {
    fs.mkdirSync(DATA, { recursive: true, mode: 0o700 });
    execFileSync('openssl', ['req', '-x509', '-newkey', 'ec', '-pkeyopt', 'ec_paramgen_curve:prime256v1', '-nodes', '-sha256',
      '-days', '3650', '-subj', '/CN=MeuLab Browser', '-keyout', file('key.pem'), '-out', file('cert.pem')], { stdio: 'ignore' });
    fs.chmodSync(file('key.pem'), 0o600);
  }
  const cert = fs.readFileSync(file('cert.pem')), key = fs.readFileSync(file('key.pem'));
  return { cert, key, print: new crypto.X509Certificate(cert).fingerprint256.replace(/:/g, '').toLowerCase() };
}
function newCode() {
  const abc = 'ABCDEFGHJKLMNPQRSTUVWXYZ23456789'; let c = '';
  for (let i = 0; i < 10; i++) c += abc[crypto.randomInt(abc.length)];
  write('pair.json', { code: c, until: Date.now() + 5 * 60000, tries: 0 });
  return c;
}
// Both sides prove they know the code over the fingerprint they see: a certificate
// swapped on the way gives different proofs and pairing stops.
function pair(proof, print, name) {
  const p = read('pair.json', null);
  if (!p || Date.now() > p.until || p.tries >= 5) return null;
  if (!same(proof, mac(p.code, 'client:' + print))) { p.tries++; write('pair.json', p); return null; }
  fs.rmSync(file('pair.json'), { force: true });
  const token = crypto.randomBytes(32).toString('hex'), devs = read('devices.json', []);
  devs.push({ hash: sha(token), name: String(name || 'Lumia').slice(0, 40), since: new Date().toISOString() });
  write('devices.json', devs);
  return { token, proof: mac(p.code, 'server:' + print) };
}
function allowed(header) {
  const m = /^Bearer ([0-9a-f]{64})$/.exec(header || '');
  return !!m && read('devices.json', []).some(d => same(d.hash, sha(m[1])));
}
module.exports = { certificate, newCode, pair, allowed, mac, DATA };
