// A stand-in for the phone: same protocol, same screen, same drawing rules. Used by the live checks.
const WebSocket = require('ws'), sharp = require('sharp'), https = require('https');
class Phone {
  constructor(base, token, print) { Object.assign(this, { base, token, print, said: [], n: 0, bytesIn: 0, rects: 0, copies: 0 }); }
  open(priv) {
    return new Promise((ok, no) => {
      const ws = this.ws = new WebSocket(this.base.replace('https', 'wss') + '/ws' + (priv ? '?private=1' : ''), { rejectUnauthorized: false, headers: { authorization: 'Bearer ' + this.token } });
      ws.on('upgrade', r => { if (r.socket.getPeerCertificate().fingerprint256.replace(/:/g, '').toLowerCase() !== this.print) no(new Error('certificate')); });
      ws.on('open', ok); ws.on('error', no); let chain = Promise.resolve();
      ws.on('message', (d, bin) => { if (bin) chain = chain.then(() => this.frame(d)); else this.said.push(JSON.parse(d)); });
    });
  }
  send(o) { this.ws.send(JSON.stringify(o)); }
  async wait(f, ms = 20000) { const end = Date.now() + ms; for (;;) { const i = this.said.findIndex(f); if (i >= 0) return this.said.splice(i, 1)[0]; if (Date.now() > end) throw new Error('timeout ' + f); await sleep(20); } }
  async frame(d) {
    const w = d.readUInt16LE(6), h = d.readUInt16LE(8), dy = d.readInt16LE(10); this.n++; this.bytesIn += d.length; this.last = Date.now(); this.rects += d[1]; if (dy) this.copies++;
    if (!this.img || this.w !== w || this.h !== h) { this.w = w; this.h = h; this.img = Buffer.alloc(w * h * 3); }
    if (dy > 0) this.img.copy(this.img, 0, dy * w * 3); else if (dy < 0) this.img.copy(this.img, -dy * w * 3, 0, (h + dy) * w * 3);
    let o = 12;
    for (let i = 0; i < d[1]; i++) {
      const [x, y, rw, rh] = [0, 2, 4, 6].map(k => d.readUInt16LE(o + k)), len = d.readUInt32LE(o + 8); o += 12;
      const px = await sharp(d.subarray(o, o + len)).raw().toBuffer(); o += len;
      for (let j = 0; j < rh; j++) px.copy(this.img, ((y + j) * w + x) * 3, j * rw * 3, (j + 1) * rw * 3);
    }
    this.send({ t: 'ack', tab: this.tab, seq: d.readUInt32LE(2) });
  }
  async quiet(ms = 700, max = 12000) { const end = Date.now() + max; while (Date.now() < end && Date.now() - (this.last || 0) < ms) await sleep(50); }
  async newTab(size = { w: 360, h: 566, scale: 2 }) { this.send({ t: 'size', ...size }); this.send({ t: 'new' }); this.tab = (await this.wait(m => m.t === 'opened')).tab; this.send({ t: 'show', tab: this.tab }); }
  async go(url, max = 12000) { const t = Date.now(); this.said.length = 0; this.send({ t: 'go', tab: this.tab, url }); await this.wait(m => m.t === 'state' && m.loading); await this.wait(m => m.t === 'state' && !m.loading, max).catch(() => {}); const load = Date.now() - t; await this.quiet(900, 5000); return load; }
  act(t, o) { this.send({ t, tab: this.tab, ...o }); }
  shot(f) { return sharp(this.img, { raw: { width: this.w, height: this.h, channels: 3 } }).png().toFile(f); }
}
const sleep = ms => new Promise(r => setTimeout(r, ms));
function post(base, path, o) { return new Promise((r, no) => { const q = https.request(base + path, { method: 'POST', rejectUnauthorized: false }, s => { let b = ''; s.on('data', d => b += d); s.on('end', () => r({ code: s.statusCode, body: JSON.parse(b || '{}') })); }); q.on('error', no); q.end(JSON.stringify(o)); }); }
module.exports = { Phone, sleep, post };
