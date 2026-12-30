// HTTPS + WebSocket front. Every route but /pair needs the token of a paired phone.
const https = require('https'), fs = require('fs'), path = require('path'), crypto = require('crypto'), { WebSocketServer } = require('ws');
const { certificate, pair, allowed, DATA } = require('./auth'), { startGuard } = require('./guard'), { Session, sweep } = require('./browser'), { pipeline } = require('stream');
const PORT = +(process.env.PORT || 8640), HOST = process.env.HOST || '0.0.0.0', IDLE = +(process.env.IDLE_MINUTES || 10) * 60000, MAX_UPLOAD = 100 << 20;

// A name for the uploaded file that stays inside its own folder and fits a filesystem.
function uploadName(raw) {
  let n = path.basename(String(raw || '')).replace(/[\x00-\x1f]/g, '_');
  while (Buffer.byteLength(n) > 200) n = n.slice(1); // Keeps the extension.
  return n === '' || n === '.' || n === '..' ? 'arquivo' : n;
}

// The parameters exist so that the tests can run the server without Chromium.
async function main({ port = PORT, host = HOST, Browser = Session } = {}) {
  const { cert, key, print } = certificate(), guard = await startGuard();
  const live = {}, starting = {};
  const session = async priv => {
    const k = priv ? 'private' : 'normal';
    if (live[k] && !live[k].dead) return live[k];
    return starting[k] = starting[k] || (async () => { const s = new Browser(DATA, guard, priv); try { await s.start(); return live[k] = s; } finally { delete starting[k]; } })();
  };
  const srv = https.createServer({ cert, key, minVersion: 'TLSv1.2' }, async (req, res) => {
    const end = (c, o) => { res.writeHead(c, { 'content-type': 'application/json', 'cache-control': 'no-store' }); res.end(JSON.stringify(o || {})); };
    try {
      const u = new URL(req.url, 'https://x');
      if (req.method === 'POST' && u.pathname === '/pair') {
        let b = ''; for await (const c of req) if ((b += c).length > 2000) return end(413);
        const m = JSON.parse(b), r = pair(m.proof, print, m.name); return r ? end(200, r) : end(403);
      }
      if (!allowed(req.headers.authorization)) return end(401);
      if (u.pathname === '/health') return end(200, { ok: true, version: require('../package.json').version });
      const s = live[u.searchParams.get('private') === '1' ? 'private' : 'normal'], f = s && s.files.get(u.pathname.slice(6));
      if (req.method === 'GET' && u.pathname.startsWith('/file/') && f) {
        const m = /^bytes=(\d+)-(\d*)$/.exec(req.headers.range || ''), a = m ? +m[1] : 0, z = m && m[2] ? Math.min(+m[2], f.size - 1) : f.size - 1;
        if (m && (a >= f.size || z < a)) { res.writeHead(416, { 'content-range': 'bytes */' + f.size }); return res.end(); }
        res.writeHead(m ? 206 : 200, { 'content-type': 'application/octet-stream', 'content-length': z - a + 1, 'accept-ranges': 'bytes', etag: '"' + u.pathname.slice(6) + '"', ...(m ? { 'content-range': `bytes ${a}-${z}/${f.size}` } : {}) });
        if (!f.size) return res.end();
        // pipeline also handles a file that vanished: a bare pipe would end the process.
        return pipeline(fs.createReadStream(f.p, { start: a, end: z }), res, () => {});
      }
      if (req.method === 'DELETE' && u.pathname.startsWith('/file/') && f) { fs.rmSync(f.p, { force: true }); s.files.delete(u.pathname.slice(6)); return end(200); }
      if (req.method === 'POST' && u.pathname === '/upload' && s) {
        const id = crypto.randomBytes(12).toString('hex'), dir = path.join(s.tmp, id), target = path.join(dir, uploadName(u.searchParams.get('name')));
        fs.mkdirSync(dir); let n = 0, out, done = false;
        try {
          out = await fs.promises.open(target, 'wx');
          for await (const c of req) { if ((n += c.length) > MAX_UPLOAD) return end(413); await out.write(c); }
          done = true;
        } finally { if (out) await out.close(); if (!done) fs.rmSync(dir, { recursive: true, force: true }); }
        s.uploads.set(id, target); return end(200, { id });
      }
      end(404);
    } catch (e) { if (!res.headersSent) end(400); else res.destroy(); }
  });
  const wss = new WebSocketServer({ noServer: true, maxPayload: 1 << 20, perMessageDeflate: false });
  srv.on('upgrade', (req, sock, head) => {
    sock.on('error', () => {}); // A reset here, before any token, must not end the process.
    if (!allowed(req.headers.authorization) || !req.url.startsWith('/ws')) return sock.end('HTTP/1.1 401 Unauthorized\r\n\r\n');
    wss.handleUpgrade(req, sock, head, async ws => {
      const priv = ws.priv = req.url.includes('private=1'), early = []; let s = null, chain = Promise.resolve();
      const run = raw => { let m; try { m = JSON.parse(raw); } catch (e) { return; }
        if (!m || typeof m !== 'object') return;
        // Pointer input keeps its order; acks, dialogs and stop must not wait behind a slow action.
        const job = () => s.message(m).catch(e => console.error('action', m.t, e.message.split('\n')[0].replace(/https?:\/\/\S+/g, '<url>')));
        if (['ack', 'dialog', 'stop', 'go', 'files'].includes(m.t)) job(); else chain = chain.then(job); };
      ws.on('message', raw => s ? run(raw) : early.push(raw));
      ws.on('close', () => { if (s && s.ws === ws) { s.detach(); s.last = Date.now(); if (priv) { s.stop(); delete live.private; } } });
      ws.on('error', () => {});
      ws.alive = true; ws.on('pong', () => { ws.alive = true; });
      try { s = await session(priv); } catch (e) { console.error('chromium', e.message.split('\n')[0]); return ws.close(1011, 'chromium'); }
      if (ws.readyState !== 1) { // Gone while Chromium was starting, so the close handler above did nothing.
        if (!priv) s.last = Date.now(); else if (![...wss.clients].some(o => o !== ws && o.priv)) { s.stop(); delete live.private; }
        return;
      }
      if (s.ws && s.ws !== ws) s.ws.close(4000, 'replaced');
      s.ws = ws; s.send = d => { if (ws.readyState === 1) ws.send(d); };
      s.say({ t: 'hello', tabs: [...s.tabs.keys()] }); early.forEach(run);
    });
  });
  const timer = setInterval(() => {
    for (const ws of wss.clients) { if (!ws.alive) ws.terminate(); else { ws.alive = false; ws.ping(); } }
    for (const k of Object.keys(live)) if (!live[k].send && Date.now() - (live[k].last || Date.now()) > IDLE) { live[k].stop(); delete live[k]; }
  }, 30000).unref();
  await new Promise(r => srv.listen(port, host, r));
  sweep(DATA); // After listen: a second copy on the same port fails before it can touch the data.
  const stop = async () => { clearInterval(timer); for (const ws of wss.clients) ws.terminate(); for (const s of Object.values(live)) await s.stop(); srv.closeAllConnections(); srv.close(); guard.close(); };
  return { srv, print, stop };
}
if (require.main === module) {
  main().then(({ stop }) => {
    console.log(`MeuLab Browser server on port ${PORT}`);
    const quit = async () => { await stop(); process.exit(0); };
    process.on('SIGTERM', quit); process.on('SIGINT', quit);
  }).catch(e => { console.error(e.message); process.exit(1); });
}
module.exports = { main, uploadName };
