#!/usr/bin/env python3
"""Files on the Lumia over USB (MTP), with the phone unlocked and not connected to the VM.
usage: lumia_mtp.py ls [path]           path starts with the storage: "SD/..." or "Phone/..."
       lumia_mtp.py find <text> [path]
       lumia_mtp.py get <path> <local file>
       lumia_mtp.py put <local file> <folder> [name]     folders are made; never replaces a file"""
import ctypes as C, struct, sys, os

L = C.CDLL('/opt/homebrew/lib/libusb-1.0.dylib')
P = C.c_void_p; B = C.c_uint8; H = C.c_uint16
class Ep(C.Structure): _fields_ = [('len', B), ('type', B), ('addr', B), ('attr', B), ('max', H), ('iv', B), ('r', B), ('s', B), ('x', P), ('xl', C.c_int)]
class Alt(C.Structure): _fields_ = [('len', B), ('type', B), ('num', B), ('alt', B), ('neps', B), ('cls', B), ('sub', B), ('proto', B), ('i', B), ('eps', C.POINTER(Ep)), ('x', P), ('xl', C.c_int)]
class Itf(C.Structure): _fields_ = [('alts', C.POINTER(Alt)), ('n', C.c_int)]
class Cfg(C.Structure): _fields_ = [('len', B), ('type', B), ('total', H), ('n', B), ('val', B), ('i', B), ('attr', B), ('pow', B), ('itfs', C.POINTER(Itf)), ('x', P), ('xl', C.c_int)]
class Dev(C.Structure): _fields_ = [('len', B), ('type', B), ('usb', H), ('cls', B), ('sub', B), ('proto', B), ('m0', B), ('vid', H), ('pid', H), ('bcd', H), ('a', B), ('b', B), ('c', B), ('n', B)]
L.libusb_get_device_list.argtypes = [P, C.POINTER(C.POINTER(P))]; L.libusb_get_device_list.restype = C.c_ssize_t
L.libusb_get_device_descriptor.argtypes = [P, C.POINTER(Dev)]
L.libusb_get_active_config_descriptor.argtypes = [P, C.POINTER(C.POINTER(Cfg))]
L.libusb_open.argtypes = [P, C.POINTER(P)]
L.libusb_claim_interface.argtypes = [P, C.c_int]; L.libusb_release_interface.argtypes = [P, C.c_int]
L.libusb_bulk_transfer.argtypes = [P, B, P, C.c_int, C.POINTER(C.c_int), C.c_uint]
L.libusb_error_name.restype = C.c_char_p

ctx = P(); L.libusb_init(C.byref(ctx))
lst = C.POINTER(P)(); n = L.libusb_get_device_list(ctx, C.byref(lst))
found = None
for k in range(n):
    d = Dev(); L.libusb_get_device_descriptor(lst[k], C.byref(d))
    if d.vid not in (0x0421, 0x045e): continue
    cfg = C.POINTER(Cfg)()
    if L.libusb_get_active_config_descriptor(lst[k], C.byref(cfg)): continue
    for i in range(cfg.contents.n):
        a = cfg.contents.itfs[i].alts[0]
        eps = [a.eps[j] for j in range(a.neps)]
        bulk = [e.addr for e in eps if e.attr & 3 == 2]
        if len(bulk) == 2 and len(eps) == 3 and not found: found = (lst[k], a.num, bulk)
if not found: sys.exit('Lumia sem interface de arquivos no USB (desbloqueie a tela dele)')
h = P(); r = L.libusb_open(found[0], C.byref(h))
if r: sys.exit('abrir: ' + L.libusb_error_name(r).decode())
r = L.libusb_claim_interface(h, found[1])
if r: sys.exit('interface ocupada: ' + L.libusb_error_name(r).decode())
IN = [e for e in found[2] if e & 0x80][0]; OUT = [e for e in found[2] if not e & 0x80][0]
tid = 0

def read(size=1 << 20):
    buf = C.create_string_buffer(size); got = C.c_int()
    r = L.libusb_bulk_transfer(h, IN, buf, size, C.byref(got), 15000)
    if r: sys.exit('leitura: ' + L.libusb_error_name(r).decode())
    return buf.raw[:got.value]

def op(code, *args):
    """One MTP operation; returns (response code, data)."""
    global tid
    p = struct.pack('<IHHI', 12 + 4 * len(args), 1, code, tid) + struct.pack('<%dI' % len(args), *args); tid += 1
    done = C.c_int(); r = L.libusb_bulk_transfer(h, OUT, p, len(p), C.byref(done), 5000)
    if r: sys.exit('envio: ' + L.libusb_error_name(r).decode())
    data = b''; b = read()
    if struct.unpack_from('<H', b, 4)[0] == 2:
        total = struct.unpack_from('<I', b)[0]
        while len(b) < total: b += read()
        data = b[12:total]; b = b[total:] or read()
        while not b: b = read()
    return struct.unpack_from('<H', b, 6)[0], data


def send(code, args, header, chunks):
    """An operation with data going to the phone. chunks: iterable of bytes; header: its total length."""
    global tid
    t = tid; tid += 1
    def out(b):
        done = C.c_int(); r = L.libusb_bulk_transfer(h, OUT, b, len(b), C.byref(done), 60000)
        if r: sys.exit('envio: ' + L.libusb_error_name(r).decode())
    out(struct.pack('<IHHI', 12 + 4 * len(args), 1, code, t) + struct.pack('<%dI' % len(args), *args))
    buf = struct.pack('<IHHI', 12 + header, 2, code, t); last = 0
    for c in chunks:
        buf += c
        cut = len(buf) // 65536 * 65536
        if cut: out(buf[:cut]); last = cut; buf = buf[cut:]
    if buf: out(buf); last = len(buf)
    if last % 512 == 0: out(b'')
    b = read()
    while not b: b = read()
    n = (len(b) - 12) // 4
    return struct.unpack_from('<H', b, 6)[0], struct.unpack_from('<%dI' % n, b, 12)

def ints(d): return struct.unpack_from('<%dI' % struct.unpack_from('<I', d)[0], d, 4) if len(d) >= 4 else ()
def info(o):
    d = op(0x1008, o)[1]; c = d[52]
    return d[53:53 + 2 * c].decode('utf-16le').rstrip('\0'), struct.unpack_from('<H', d, 4)[0] == 0x3001, struct.unpack_from('<I', d, 8)[0]
def stores():
    r = {}
    for s in ints(op(0x1004)[1]):
        d = op(0x1005, s)[1]; c = d[26]; label = d[27:27 + 2 * c].decode('utf-16le').rstrip('\0')
        r[s] = 'SD' if struct.unpack_from('<H', d)[0] == 4 or 'sd' in label.lower() else 'Phone'
    return r
def kids(store, parent):
    for o in ints(op(0x1007, store, 0, parent)[1]): yield (o,) + info(o)
def walk(path, make=False):
    parts = [p for p in path.split('/') if p]
    store = next((s for s, n in stores().items() if n.lower() == parts[0].lower()), None)
    if store is None: sys.exit('armazenamento não encontrado: ' + parts[0])
    at = 0xFFFFFFFF
    for p in parts[1:]:
        o = next((k[0] for k in kids(store, at) if k[1].lower() == p.lower()), None)
        if o is None:
            if not make: return store, None
            o = put_info(store, at, p, 0, 0x3001)
        at = o
    return store, at
def put_info(store, parent, name, size, fmt):
    n = name.encode('utf-16le') + b'\0\0'
    d = struct.pack('<IHHIHIIIIIIIHII', store, fmt, 0, size, 0, 0, 0, 0, 0, 0, 0, 0 if parent == 0xFFFFFFFF else parent, 1 if fmt == 0x3001 else 0, 0, 0)
    d += bytes([len(n) // 2]) + n + b'\0\0\0'
    rc, a = send(0x100C, (store, parent), len(d), [d])
    if rc != 0x2001: sys.exit('o telefone recusou ' + name + ': ' + hex(rc))
    return a[2]

def main(a):
    if a[0] == 'ls':
        if len(a) == 1: print(*stores().values()); return
        s, o = walk(a[1])
        if o is None: sys.exit('não existe: ' + a[1])
        for k in sorted(kids(s, o), key=lambda k: (not k[2], k[1].lower())): print(('%s/' % k[1]) if k[2] else '%s  %d' % (k[1], k[3]))
    elif a[0] == 'find':
        def deep(s, o, p, n):
            for k in kids(s, o):
                if a[1].lower() in k[1].lower(): print(p + '/' + k[1], k[3])
                if k[2] and n: deep(s, k[0], p + '/' + k[1], n - 1)
        for p in a[2:] or stores().values(): s, o = walk(p); deep(s, o, p, 5)
    elif a[0] == 'get':
        s, o = walk(a[1])
        if o is None: sys.exit('não existe: ' + a[1])
        open(a[2], 'wb').write(op(0x1009, o)[1])
    elif a[0] == 'put':
        name = a[3] if len(a) > 3 else os.path.basename(a[1]); size = os.path.getsize(a[1])
        s, o = walk(a[2], True)
        if any(k[1].lower() == name.lower() for k in kids(s, o)): sys.exit('já existe no telefone: ' + name)
        put_info(s, o, name, size, 0x3000)
        with open(a[1], 'rb') as f: rc, _ = send(0x100D, (), size, iter(lambda: f.read(1 << 20), b''))
        print(name, 'ok' if rc == 0x2001 else 'falhou ' + hex(rc))
    else: sys.exit(__doc__)

if __name__ == '__main__':
    if len(sys.argv) < 2: sys.exit(__doc__)
    op(0x1002, 1)
    try: main(sys.argv[1:])
    finally: op(0x1003); L.libusb_release_interface(h, found[1])
