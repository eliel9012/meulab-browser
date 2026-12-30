// Tabs of one phone in an ordinary, current Chromium. Nothing here hides that it is automated.
const { chromium } = require('playwright-core'), fs = require('fs'), path = require('path'), crypto = require('crypto');
const { Encoder } = require('./frames'), inPage = require('./page');
const DESKTOP = 1100;

class Tab {
  constructor(owner, page) {
    this.owner = owner; this.page = page; this.id = ++owner.count; this.enc = new Encoder(); this.zoom = 1; this.loading = false; this.lastUse = Date.now();
    this.frame = null; this.busy = false; this.flying = 0; this.sent = new Map(); this.quality = 70; this.live = false;
  }
  async init() {
    const p = this.page, c = this.cdp = await p.context().newCDPSession(p);
    c.on('Page.screencastFrame', f => {
      c.send('Page.screencastFrameAck', { sessionId: f.sessionId }).catch(() => {});
      this.frame = { data: Buffer.from(f.data, 'base64'), scroll: f.metadata.scrollOffsetY }; this.pump();
    });
    p.on('framenavigated', f => { if (f === p.mainFrame()) { this.enc.reset(); this.zoom = 1; this.state(); this.recast(); } });
    p.on('load', () => { this.loading = false; this.state(); this.recast(); });
    p.on('request', r => { if (r.isNavigationRequest() && r.frame() === p.mainFrame()) { this.loading = true; this.state(); } });
    p.on('requestfailed', r => { if (r.isNavigationRequest() && r.frame() === p.mainFrame()) { this.loading = false; this.state(); } });
    p.on('response', r => { if (r.request().isNavigationRequest() && r.frame() === p.mainFrame() && r.headers()['cf-mitigated'] === 'challenge') this.say({ t: 'check' }); });
    p.on('dialog', d => { this.dialog = d; this.say({ t: 'dialog', kind: d.type(), text: d.message().slice(0, 1000), value: d.defaultValue() }); });
    p.on('filechooser', f => { this.chooser = f; this.say({ t: 'file', multiple: f.isMultiple() }); });
    p.on('download', d => this.owner.download(d));
    p.on('crash', () => this.say({ t: 'error', text: 'crash' }));
    p.on('close', () => this.owner.gone(this));
    await this.size();
  }
  say(o) { this.owner.say({ ...o, tab: this.id }); }
  async size() {
    const o = this.owner, w = o.desktop ? DESKTOP : o.w, h = Math.round(o.h * w / o.w); this.px = o.w * o.scale / w; this.w = w; this.h = h; this.enc.reset();
    await this.cdp.send('Emulation.setDeviceMetricsOverride', { width: w, height: h, deviceScaleFactor: this.px, mobile: !o.desktop });
    // "Mobile site", as in any browser: same engine and version, phone layout asked for.
    const v = o.ctx.browser() ? o.ctx.browser().version() : (o.version = o.version || (await this.cdp.send('Browser.getVersion')).product.split('/')[1]), major = v.split('.')[0];
    await this.cdp.send('Emulation.setUserAgentOverride', o.desktop ? { userAgent: '' } : {
      userAgent: `Mozilla/5.0 (Linux; Android 10; K) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/${major}.0.0.0 Mobile Safari/537.36`,
      userAgentMetadata: { brands: [{ brand: 'Chromium', version: major }], fullVersionList: [{ brand: 'Chromium', version: v }], platform: 'Android', platformVersion: '10', architecture: '', model: '', mobile: true } });
    if (this.live) await this.show();
  }
  async show() {
    this.live = true; this.lastUse = Date.now(); this.enc.reset(); this.flying = 0; this.sent.clear(); this.frame = null;
    await this.page.bringToFront().catch(() => {});
    await this.cdp.send('Page.stopScreencast').catch(() => {});
    await this.cdp.send('Page.startScreencast', { format: 'png', maxWidth: 4096, maxHeight: 4096, everyNthFrame: 1 });
    this.state();
  }
  async recast() {
    // A page in another process can start without the screencast, and then nothing is ever sent.
    if (!this.live) return;
    this.flying = 0; this.sent.clear();
    await this.cdp.send('Page.stopScreencast').catch(() => {});
    if (this.live) await this.cdp.send('Page.startScreencast', { format: 'png', maxWidth: 4096, maxHeight: 4096, everyNthFrame: 1 }).catch(() => {});
  }
  async hide() { this.live = false; await this.cdp.send('Page.stopScreencast').catch(() => {}); }
  async pump() {
    // At most two frames on the way: a slow link gets fewer frames, never a queue of old ones.
    if (this.busy || !this.live || !this.frame || this.flying >= 2) return;
    this.busy = true; const f = this.frame; this.frame = null;
    try {
      const out = await this.enc.encode(f.data, f.scroll * this.px * this.zoom, this.quality);
      if (out && this.live) { this.sent.set(this.enc.seq, Date.now()); this.flying++; this.owner.bytes(out); }
    } catch (e) { this.enc.reset(); }
    this.busy = false; if (this.frame) this.pump();
  }
  ack(seq) {
    const t = this.sent.get(seq); if (!t) return; this.sent.delete(seq); this.flying--;
    const ms = Date.now() - t; this.quality = Math.max(40, Math.min(85, this.quality + (ms > 350 ? -8 : ms < 140 ? 3 : 0))); this.pump();
  }
  async state() {
    const h = await this.cdp.send('Page.getNavigationHistory').catch(() => null); if (!h) return;
    const e = h.entries[h.currentIndex] || {};
    this.say({ t: 'state', url: e.url || '', title: e.title || '', back: h.currentIndex > 0, forward: h.currentIndex < h.entries.length - 1, loading: this.loading });
  }
  point(m) { return { x: m.x / this.owner.w * this.w, y: m.y / this.owner.h * this.h }; }
  async act(m) {
    const p = this.page, c = this.cdp; this.lastUse = Date.now();
    const mouse = (type, more) => c.send('Input.dispatchMouseEvent', { type, ...this.point(m), ...more });
    switch (m.t) {
      case 'go': {
        const u = new URL(m.url); if (!/^https?:$/.test(u.protocol)) throw new Error('scheme');
        this.loading = true; this.state();
        return p.goto(u.href, { waitUntil: 'commit', timeout: 45000 }).catch(e => { this.loading = false; this.state(); const k = /net::(ERR_\w+)|Timeout/.exec(e.message); if (k && k[1] !== 'ERR_ABORTED') this.say({ t: 'error', text: k[1] || 'timeout' }); });
      }
      case 'back': case 'forward': {
        const h = await c.send('Page.getNavigationHistory'), e = h.entries[h.currentIndex + (m.t === 'back' ? -1 : 1)];
        return e && c.send('Page.navigateToHistoryEntry', { entryId: e.id });
      }
      case 'reload': return c.send('Page.reload');
      case 'stop': this.loading = false; await c.send('Page.stopLoading'); return this.state();
      case 'tap': await mouse('mouseMoved'); await mouse('mousePressed', { button: 'left', clickCount: 1 }); return mouse('mouseReleased', { button: 'left', clickCount: 1 });
      case 'wheel': return mouse('mouseWheel', { deltaX: m.dx / this.owner.w * this.w / this.zoom, deltaY: m.dy / this.owner.w * this.w / this.zoom });
      case 'zoom': this.zoom = Math.max(1, Math.min(4, +m.value || 1)); this.enc.reset(); return c.send('Emulation.setPageScaleFactor', { pageScaleFactor: this.zoom });
      case 'hold': {
        const { x, y } = this.point(m), z = this.zoom;
        const r = await p.evaluate(([x, y]) => { const v = visualViewport; let e = document.elementFromPoint(x + (v ? v.offsetLeft : 0), y + (v ? v.offsetTop : 0)); const a = e && e.closest('a[href]'), i = e && e.closest('img'); return { href: a ? a.href : '', src: i ? i.currentSrc : '', text: a ? a.innerText.slice(0, 200) : e && e.innerText ? e.innerText.slice(0, 2000) : '' }; }, [x / z, y / z]);
        return this.say({ t: 'hold', ...r });
      }
      case 'text': // The phone's keyboard replaces the whole field, so autocorrect works there.
        await c.send('Input.dispatchKeyEvent', { type: 'rawKeyDown', key: 'a', code: 'KeyA', windowsVirtualKeyCode: 65, commands: ['selectAll'] });
        await c.send('Input.dispatchKeyEvent', { type: 'keyUp', key: 'a', code: 'KeyA', windowsVirtualKeyCode: 65 });
        if (m.value) await c.send('Input.insertText', { text: String(m.value) }); else await p.keyboard.press('Backspace');
        return m.enter && p.keyboard.press('Enter');
      case 'choose': for (const f of p.frames()) await f.evaluate(on => { const s = window.__meulabSelect; if (!s) return; window.__meulabSelect = null; [...s.options].forEach((o, i) => { o.selected = on.includes(i); }); s.dispatchEvent(new Event('input', { bubbles: true })); s.dispatchEvent(new Event('change', { bubbles: true })); }, m.on).catch(() => {}); return;
      case 'dialog': { const d = this.dialog; this.dialog = null; return d && (m.ok ? d.accept(m.value || '') : d.dismiss()); }
      case 'files': { const f = this.chooser; this.chooser = null; return f && f.setFiles((m.ids || []).map(i => this.owner.uploads.get(i)).filter(Boolean)); }
      case 'find': return this.say({ t: 'found', ok: await p.evaluate(([q, back]) => window.find(q, false, back, true), [String(m.q), !!m.back]) });
      case 'ack': return this.ack(m.seq);
    }
  }
}

class Session {
  constructor(dir, guard, priv) {
    Object.assign(this, { dir, proxy: 'http://127.0.0.1:' + guard.address().port, guard: guard.options, priv, tabs: new Map(), count: 0, w: 360, h: 566, scale: 2, desktop: false, send: null, files: new Map(), uploads: new Map() });
    this.tmp = path.join(dir, 'files-' + crypto.randomBytes(4).toString('hex'));
  }
  say(o) { if (this.send) this.send(JSON.stringify(o)); }
  bytes(b) { if (this.send) this.send(b); }
  async start() {
    fs.mkdirSync(this.tmp, { recursive: true, mode: 0o700 });
    this.profile = this.priv ? path.join(this.tmp, 'profile') : path.join(this.dir, 'profile');
    const c = this.ctx = await chromium.launchPersistentContext(this.profile, {
      headless: false, viewport: null, acceptDownloads: true, downloadsPath: this.tmp, chromiumSandbox: process.env.NO_SANDBOX !== '1',
      ...(process.env.CHROMIUM ? { executablePath: process.env.CHROMIUM } : { channel: 'chrome' }),
      proxy: { server: this.proxy, bypass: '<-loopback>' },
      args: ['--force-webrtc-ip-handling-policy=disable_non_proxied_udp', '--disable-smooth-scrolling', '--window-size=1280,1400', '--mute-audio', ...(process.env.CHROMIUM_ARGS || '').split(' ').filter(Boolean)]
    });
    await c.exposeBinding('meulabSay', ({ page }, s) => {
      const t = [...this.tabs.values()].find(t => t.page === page); let o; try { o = JSON.parse(s); } catch (e) { return; }
      if (t && t.live && ['focus', 'blur', 'select'].includes(o.t) && s.length < 90000) t.say(o);
    });
    await c.addInitScript(inPage);
    c.on('page', p => this.adopt(p)); c.on('close', () => { this.dead = true; });
    this.first = c.pages()[0];
  }
  async adopt(page) {
    if ([...this.tabs.values()].some(t => t.page === page)) return;
    const t = new Tab(this, page); this.tabs.set(t.id, t); t.ready = t.init();
    // A page can close while it is being set up; that must not become an unhandled rejection.
    try { await t.ready; } catch (e) { this.tabs.delete(t.id); return; }
    this.say({ t: 'tab', tab: t.id, opened: true }); return t;
  }
  async open() {
    if (this.first) { const p = this.first; this.first = null; return this.adopt(p); }
    const p = await this.ctx.newPage(); let t;
    for (let i = 0; !(t = [...this.tabs.values()].find(t => t.page === p)); i++) { if (i > 500) throw new Error('tab'); await new Promise(r => setTimeout(r, 10)); }
    await t.ready; return t;
  }
  gone(t) { this.tabs.delete(t.id); this.say({ t: 'closed', tab: t.id }); }
  async download(d) {
    // Everything here depends on the page, and the caller does not wait: nothing may escape.
    const id = crypto.randomBytes(12).toString('hex'); let name = 'arquivo';
    try {
      name = path.basename(d.suggestedFilename()).replace(/[\\/:*?"<>|\x00-\x1f]/g, '_').slice(0, 150) || name;
      let from = ''; try { from = new URL(d.url().replace(/^blob:/, '')).hostname; } catch (e) {} // "blob:null/..." is not a URL.
      this.say({ t: 'download', id, name, state: 'start', from });
      if (await d.failure()) return this.say({ t: 'download', id, name, state: 'failed' });
      const p = await d.path(), size = fs.statSync(p).size; this.files.set(id, { p, name, size });
      this.say({ t: 'download', id, name, size, state: 'ready' });
    } catch (e) { this.say({ t: 'download', id, name, state: 'failed' }); }
  }
  async message(m) {
    if (m.t === 'size') { this.w = clamp(m.w, 200, 1400); this.h = clamp(m.h, 200, 1400); this.scale = clamp(m.scale, 1, 3); this.desktop = !!m.desktop; this.guard.ads = m.ads !== false; for (const t of this.tabs.values()) await t.size(); return; }
    if (m.t === 'new') { const t = await this.open(); this.say({ t: 'opened', tab: t.id, ref: m.ref }); return; }
    if (m.t === 'list') return this.say({ t: 'list', tabs: [...this.tabs.keys()] });
    if (m.t === 'clear') { if (m.cookies) await this.ctx.clearCookies(); if (m.cache) for (const t of this.tabs.values()) { await t.cdp.send('Network.clearBrowserCache'); break; } return this.say({ t: 'cleared' }); }
    const t = this.tabs.get(m.tab); if (!t) return this.say({ t: 'closed', tab: m.tab });
    await t.ready;
    if (m.t === 'show') { for (const o of this.tabs.values()) if (o !== t && o.live) await o.hide(); return t.show(); }
    if (m.t === 'hide') return t.hide();
    if (m.t === 'close') return t.page.close();
    return t.act(m);
  }
  async detach() { this.send = null; for (const t of this.tabs.values()) if (t.live) await t.hide(); }
  async stop() { this.dead = true; await this.ctx.close().catch(() => {}); fs.rmSync(this.tmp, { recursive: true, force: true }); }
}
const clamp = (v, a, b) => Math.max(a, Math.min(b, +v || a));
// A server that was killed leaves private profiles and downloads behind, and Chromium's
// profile lock, which names the old host. Call only while no session is running.
function sweep(dir) {
  const rm = p => fs.rmSync(p, { recursive: true, force: true });
  let names = []; try { names = fs.readdirSync(dir); } catch (e) {}
  for (const n of names) if (/^files-[0-9a-f]{8}$/.test(n)) rm(path.join(dir, n));
  for (const n of ['SingletonLock', 'SingletonCookie', 'SingletonSocket']) rm(path.join(dir, 'profile', n));
}
module.exports = { Session, sweep };
