const test = require('node:test'), assert = require('node:assert'), fs = require('fs'), os = require('os'), path = require('path');
process.env.DATA_DIR = fs.mkdtempSync(path.join(os.tmpdir(), 'mb-'));
const { isPublic, isAd, resolvePublic, startGuard } = require('../src/guard'), auth = require('../src/auth'), { Encoder } = require('../src/frames'), sharp = require('sharp'), http = require('http');
test('private addresses are refused', async () => {
  for (const a of ['127.0.0.1', '10.1.2.3', '192.168.100.1', '172.31.0.1', '169.254.169.254', '100.64.0.1', '0.0.0.0', '224.0.0.1', '::1', '::ffff:192.168.0.1', 'fe80::1', 'fd00::1', '64:ff9b::c0a8:1', '2002:c0a8:1::', 'x']) assert.equal(isPublic(a), false, a);
  for (const a of ['1.1.1.1', '172.32.0.1', '2606:4700::1111']) assert.equal(isPublic(a), true, a);
  await assert.rejects(resolvePublic('localhost')); await assert.rejects(resolvePublic('[::1]'));
});
test('the proxy blocks loopback', async () => {
  const g = await startGuard();
  const code = await new Promise(r => http.get({ port: g.address().port, path: 'http://127.0.0.1:8080/' }, x => { x.resume(); r(x.statusCode); }));
  const con = await new Promise(r => http.request({ port: g.address().port, method: 'CONNECT', path: '192.168.100.1:443' }).on('connect', x => r(x.statusCode)).end());
  g.close(); assert.equal(code, 403); assert.equal(con, 403);
});
test('pairing: right code once, wrong certificate never', () => {
  const code = auth.newCode();
  assert.equal(auth.pair(auth.mac(code, 'client:other'), 'print', 'L'), null);
  const r = auth.pair(auth.mac(code, 'client:print'), 'print', 'L');
  assert.equal(r.proof, auth.mac(code, 'server:print')); assert.ok(auth.allowed('Bearer ' + r.token)); assert.ok(!auth.allowed('Bearer ' + '0'.repeat(64)));
  assert.equal(auth.pair(auth.mac(code, 'client:print'), 'print', 'L'), null);
  assert.ok(!fs.readFileSync(path.join(auth.DATA, 'devices.json'), 'utf8').includes(r.token));
});
test('five wrong tries end the code', () => {
  const code = auth.newCode(); for (let i = 0; i < 5; i++) auth.pair('x', 'print');
  assert.equal(auth.pair(auth.mac(code, 'client:print'), 'print'), null);
});
test('frames: full, nothing, small change, scroll', async () => {
  const W = 144, H = 192, e = new Encoder(), img = f => { const b = Buffer.alloc(W * H * 3); for (let y = 0; y < H; y++) for (let x = 0; x < W; x++) b.fill(f(x, y) & 255, (y * W + x) * 3, (y * W + x) * 3 + 3); return sharp(b, { raw: { width: W, height: H, channels: 3 } }).png().toBuffer(); };
  const a = await e.encode(await img((x, y) => y), 0, 80); assert.deepEqual([a[0], a[1], a.readUInt16LE(6), a.readUInt16LE(8)], [1, 1, W, H]);
  assert.equal(await e.encode(await img((x, y) => y), 0, 80), null);
  const c = await e.encode(await img((x, y) => x === 50 && y === 50 ? 255 : y), 0, 80); assert.deepEqual([c[1], c.readUInt16LE(12), c.readUInt16LE(14), c.readUInt16LE(16), c.readUInt16LE(18)], [1, 48, 48, 48, 48]);
  await e.encode(await img((x, y) => y), 0, 80);
  const d = await e.encode(await img((x, y) => y + 20), 20, 80); assert.equal(d.readInt16LE(10), 20); assert.equal(d[1], 1); assert.equal(d.readUInt16LE(14), 144);
  assert.equal(d.readUInt32LE(20) + 24, d.length);
});
test('ad hosts', () => { assert.ok(isAd('x.g.doubleclick.net')); assert.ok(!isAd('notdoubleclick.net')); assert.ok(!isAd('www.google.com')); assert.ok(!isAd('challenges.cloudflare.com')); });
