// One test for each security fix. No Chromium: the server gets a stand-in session.
const test = require('node:test'), assert = require('node:assert'), fs = require('fs'), os = require('os'), path = require('path'), http = require('http'), https = require('https'), net = require('net');
process.env.DATA_DIR = fs.mkdtempSync(path.join(os.tmpdir(), 'mbs-'));
const WebSocket = require('ws');
const { isPublic, startGuard } = require('../src/guard'), auth = require('../src/auth'), { Session, sweep } = require('../src/browser'), { main, uploadName } = require('../src/server');
const sleep = ms => new Promise(r => setTimeout(r, ms));

test('a public address on the server\'s own subnet is refused', () => {
  const lan = { eth0: [{ cidr: '2a00:1:2:3::10/64' }, { cidr: '8.8.4.10/24' }], tun: [{ cidr: '0.0.0.0/0' }] };
  assert.equal(isPublic('2a00:1:2:3::1', lan), false);
  assert.equal(isPublic('8.8.4.1', lan), false);
  assert.equal(isPublic('2a00:1:2:4::1', lan), true);
  assert.equal(isPublic('1.1.1.1', lan), true);
});

test('a bad upstream status does not end the proxy', async () => {
  const up = net.createServer(s => { s.on('error', () => {}); s.once('data', () => s.end('HTTP/1.1 099 x\r\ncontent-length: 0\r\n\r\n')); });
  await new Promise(r => up.listen(0, '127.0.0.1', r));
  const g = await startGuard([up.address().port], async () => '127.0.0.1');
  const code = await new Promise((ok, no) => http.get({ port: g.address().port, path: `http://site.test:${up.address().port}/`, agent: false }, x => { x.resume(); ok(x.statusCode); }).on('error', no));
  assert.equal(code, 502);
  g.close(); up.close();
});

test('a download from an opaque blob or a dead browser is reported, never thrown', async () => {
  const said = [], s = new Session(process.env.DATA_DIR, { address: () => ({ port: 1 }) }, false);
  s.send = m => said.push(JSON.parse(m));
  await s.download({ suggestedFilename: () => 'a.txt', url: () => 'blob:null/123', failure: async () => { throw new Error('closed'); } });
  assert.deepEqual(said.map(m => m.state), ['start', 'failed']);
  assert.equal(said[0].from, '');
});

test('a page that dies during setup does not reject', async () => {
  const s = new Session(process.env.DATA_DIR, { address: () => ({ port: 1 }) }, false);
  await s.adopt({ context: () => ({ newCDPSession: async () => { throw new Error('closed'); } }) });
  assert.equal(s.tabs.size, 0);
});

test('leftovers of a killed server are removed', () => {
  const d = fs.mkdtempSync(path.join(os.tmpdir(), 'mbw-'));
  fs.mkdirSync(path.join(d, 'files-0123abcd', 'profile'), { recursive: true });
  fs.mkdirSync(path.join(d, 'profile'));
  fs.symlinkSync('oldhost-123', path.join(d, 'profile', 'SingletonLock'));
  fs.writeFileSync(path.join(d, 'devices.json'), '[]');
  sweep(d);
  assert.deepEqual(fs.readdirSync(d).sort(), ['devices.json', 'profile']);
  assert.deepEqual(fs.readdirSync(path.join(d, 'profile')), []);
});

test('upload names can not leave their folder', () => {
  for (const n of ['..', '.', '', '/', 'a/..', null]) assert.equal(uploadName(n), 'arquivo', String(n));
  assert.equal(uploadName('../../x.txt'), 'x.txt');
  assert.ok(Buffer.byteLength(uploadName('é'.repeat(400) + '.pdf')) <= 200);
  assert.ok(uploadName('a'.repeat(400) + '.pdf').endsWith('.pdf'));
});

test('server: hostile requests and early disconnects', async t => {
  const made = [];
  class Fake {
    constructor(dir, guard, priv) { this.priv = priv; this.tmp = fs.mkdtempSync(path.join(dir, 'fake-')); this.tabs = new Map(); this.files = new Map(); this.uploads = new Map(); this.got = []; made.push(this); }
    async start() { await sleep(300); }
    say(o) { if (this.send) this.send(JSON.stringify(o)); }
    async message(m) { this.got.push(m); }
    async detach() { this.send = null; }
    async stop() { this.stopped = true; }
  }
  const { srv, print, stop } = await main({ port: 0, host: '127.0.0.1', Browser: Fake });
  t.after(stop);
  const port = srv.address().port, code = auth.newCode(), { token } = auth.pair(auth.mac(code, 'client:' + print), print, 'test');
  const open = q => new WebSocket(`wss://127.0.0.1:${port}/ws${q || ''}`, { rejectUnauthorized: false, headers: { authorization: 'Bearer ' + token } });
  const call = (method, p, body, headers) => new Promise((ok, no) => {
    const r = https.request({ host: '127.0.0.1', port, method, path: p, rejectUnauthorized: false, agent: false, headers: { authorization: 'Bearer ' + token, ...headers } }, s => { let b = ''; s.on('data', d => b += d); s.on('end', () => ok({ code: s.statusCode, body: b })); });
    r.on('error', no); r.end(body);
  });

  // A private session whose phone left while the browser was starting is stopped.
  const early = open('?private=1'); await new Promise(r => early.on('open', r)); early.close();
  await sleep(600);
  assert.equal(made[0].priv, true); assert.equal(made[0].stopped, true);

  // JSON that is not an object is ignored instead of crashing the process.
  const ws = open(), hello = new Promise(r => ws.once('message', r)); await hello;
  ws.send('null'); ws.send('1'); ws.send('{"t":"list"}'); await sleep(200);
  const s = made[1]; assert.deepEqual(s.got, [{ t: 'list' }]);

  for (const name of ['..', '.', 'a'.repeat(400)]) assert.equal((await call('POST', '/upload?name=' + name, 'x')).code, 200, name.slice(0, 5));
  for (const p of s.uploads.values()) assert.ok(p.startsWith(s.tmp + path.sep) && fs.statSync(p).isFile());

  s.files.set('gone', { p: path.join(s.tmp, 'nope'), size: 4 });
  await call('GET', '/file/gone').catch(() => {});
  fs.writeFileSync(path.join(s.tmp, 'empty'), ''); s.files.set('empty', { p: path.join(s.tmp, 'empty'), size: 0 });
  assert.equal((await call('GET', '/file/empty')).code, 200);
  s.files.set('four', { p: path.join(s.tmp, 'four'), size: 4 }); fs.writeFileSync(path.join(s.tmp, 'four'), 'abcd');
  assert.equal((await call('GET', '/file/four', null, { range: 'bytes=3-1' })).code, 416);
  assert.equal((await call('GET', '/file/four', null, { range: 'bytes=1-2' })).body, 'bc');
  assert.equal((await call('GET', '/health')).code, 200);
  ws.close();
});

test('the seccomp helper only appends to the profile', () => {
  const { patch } = require('../seccomp-chromium'), base = { defaultAction: 'SCMP_ACT_ERRNO', syscalls: [{ names: ['read'], action: 'SCMP_ACT_ALLOW' }] };
  const p = patch(base);
  assert.equal(p.defaultAction, 'SCMP_ACT_ERRNO'); assert.deepEqual(p.syscalls[0], base.syscalls[0]); assert.equal(base.syscalls.length, 1);
  assert.deepEqual(p.syscalls[1].names, ['clone', 'unshare', 'setns', 'chroot']);
  assert.throws(() => patch({}));
});
