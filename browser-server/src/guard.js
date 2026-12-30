// Outbound filter. Chromium reaches the network only through this proxy, which
// resolves each name itself, refuses every address that is not public and
// connects to the address it checked, so a page can not reach the home network
// (nor get there by changing its DNS answer between check and use).
const http = require('http'), net = require('net'), dns = require('dns').promises, os = require('os');

const ads = new Set(require('./ads'));
function isAd(host) { for (let h = host.toLowerCase(); h.includes('.'); h = h.slice(h.indexOf('.') + 1)) if (ads.has(h)) return true; return false; }

const blocked = new net.BlockList();
for (const [a, n] of [['0.0.0.0', 8], ['10.0.0.0', 8], ['100.64.0.0', 10], ['127.0.0.0', 8], ['169.254.0.0', 16],
  ['172.16.0.0', 12], ['192.0.0.0', 24], ['192.0.2.0', 24], ['192.168.0.0', 16], ['198.18.0.0', 15],
  ['198.51.100.0', 24], ['203.0.113.0', 24], ['224.0.0.0', 4], ['240.0.0.0', 4]]) blocked.addSubnet(a, n, 'ipv4');
// IPv6: only global unicast (2000::/3) is allowed, minus the ranges that embed or tunnel IPv4.
for (const [a, n] of [['2001::', 32], ['2002::', 16], ['2001:db8::', 32]]) blocked.addSubnet(a, n, 'ipv6');
const global6 = new net.BlockList(); global6.addSubnet('2000::', 3, 'ipv6');

// Neighbours on the server's own subnets are refused even when their address is a
// public one (the usual case for IPv6 at home).
function isLocal(ip, family, interfaces) {
  const list = new net.BlockList();
  for (const i of Object.values(interfaces).flat()) {
    const [address, bits] = String(i.cidr || '').split('/');
    if (net.isIP(address) && +bits >= 8) list.addSubnet(address, +bits, net.isIP(address) === 4 ? 'ipv4' : 'ipv6');
  }
  return list.check(ip, family);
}

function isPublic(ip, interfaces = os.networkInterfaces()) {
  const v = net.isIP(ip);
  if (v && isLocal(ip, 'ipv' + v, interfaces)) return false;
  if (v === 4) return !blocked.check(ip, 'ipv4');
  if (v === 6) return global6.check(ip, 'ipv6') && !blocked.check(ip, 'ipv6');
  return false;
}

async function resolvePublic(host) {
  host = host.replace(/^\[|\]$/g, '');
  const all = net.isIP(host) ? [{ address: host }] : await dns.lookup(host, { all: true });
  // One private answer is enough to refuse the name.
  if (!all.length || !all.every(a => isPublic(a.address))) throw new Error('blocked address');
  return (all.find(a => net.isIP(a.address) === 4) || all[0]).address;
}

// `resolve` is a parameter only so that the tests can point the proxy at a local server.
function startGuard(ports = [80, 443, 8080, 8443], resolve = resolvePublic) {
  const opt = { ads: true }, ok = p => ports.includes(p);
  const srv = http.createServer(async (req, res) => {
    try {
      const u = new URL(req.url), port = +(u.port || 80);
      if (u.protocol !== 'http:' || !ok(port)) throw new Error('blocked port');
      if (opt.ads && isAd(u.hostname)) throw new Error('ad');
      const ip = await resolve(u.hostname);
      const headers = { ...req.headers }; delete headers['proxy-connection']; delete headers['proxy-authorization'];
      const up = http.request({ host: ip, port, method: req.method, path: u.pathname + u.search, headers, setHost: false },
        r => {
          // A status such as 099 is accepted by the parser and refused by writeHead: it must not end the process.
          try { res.writeHead(r.statusCode, r.headers); } catch (e) { r.destroy(); if (!res.headersSent) res.writeHead(502); return res.end(); }
          r.pipe(res);
        });
      up.on('error', () => { if (!res.headersSent) res.writeHead(502); res.end(); });
      res.on('close', () => up.destroy());
      req.pipe(up);
    } catch (e) { res.writeHead(403, { 'content-type': 'text/plain' }); res.end('MeuLab Browser: address not allowed'); }
  });
  srv.on('connect', async (req, sock, head) => {
    sock.on('error', () => {});
    try {
      const m = /^(.*):(\d+)$/.exec(req.url);
      if (!m || !ok(+m[2])) throw new Error('blocked port');
      if (opt.ads && isAd(m[1])) throw new Error('ad');
      const up = net.connect(+m[2], await resolve(m[1]), () => {
        sock.write('HTTP/1.1 200 OK\r\n\r\n'); if (head.length) up.write(head);
        up.pipe(sock); sock.pipe(up);
      });
      up.on('error', () => sock.destroy()); sock.on('close', () => up.destroy()); up.on('close', () => sock.destroy());
    } catch (e) { sock.end('HTTP/1.1 403 Forbidden\r\n\r\n'); }
  });
  return new Promise(r => srv.listen(0, '127.0.0.1', () => { srv.options = opt; r(srv); }));
}
module.exports = { startGuard, isAd, isPublic, resolvePublic };
