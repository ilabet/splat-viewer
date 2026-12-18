// Minimal Second Life UDP circuit: handshake, chat, nearby avatars, keepalive.
const dgram = require('dgram');
const crypto = require('crypto');
const uuidB = u => Buffer.from(u.replace(/-/g, ''), 'hex');
const uuidS = b => { const h = b.toString('hex'); return `${h.slice(0,8)}-${h.slice(8,12)}-${h.slice(12,16)}-${h.slice(16,20)}-${h.slice(20)}`; };

function zeroDecode(b) {
  const out = []; for (let i = 0; i < b.length; i++) {
    if (b[i] === 0) { let n = b[++i] || 0; while (n--) out.push(0); } else out.push(b[i]);
  } return Buffer.from(out);
}
const u32 = n => { const b = Buffer.alloc(4); b.writeUInt32LE(n >>> 0); return b; };
const f32 = n => { const b = Buffer.alloc(4); b.writeFloatLE(n); return b; };
const MSG = { // [frequency, number]
  UseCircuitCode: ['L', 3], CompleteAgentMovement: ['L', 249], AgentUpdate: ['H', 4],
  ChatFromViewer: ['L', 80], RegionHandshakeReply: ['L', 149], CompletePingCheck: ['H', 2],
  LogoutRequest: ['L', 252], PacketAck: ['F', 0xFB],
};
function idBytes([f, n]) {
  if (f === 'H') return Buffer.from([n]);
  if (f === 'M') return Buffer.from([0xFF, n]);
  if (f === 'L') return Buffer.from([0xFF, 0xFF, n >> 8, n & 255]);
  return Buffer.from([0xFF, 0xFF, 0xFF, n]);
}

class Circuit {
  constructor({ ip, port, agent_id, session_id, circuit_code }, emit) {
    Object.assign(this, { ip, port, agent_id, session_id, circuit_code, emit });
    this.seq = 0; this.sock = dgram.createSocket('udp4'); this.pendingAcks = [];
    this.sock.on('message', m => this.onPacket(m));
    this.sock.on('error', e => emit({ t: 'error', text: e.message }));
  }
  send(name, body, reliable = false) {
    const flags = reliable ? 0x40 : 0; const h = Buffer.alloc(6);
    h[0] = flags; h.writeUInt32BE(++this.seq, 1);
    this.sock.send(Buffer.concat([h, idBytes(MSG[name]), body]), this.port, this.ip);
  }
  start() {
    const ucc = Buffer.concat([u32(this.circuit_code), uuidB(this.session_id), uuidB(this.agent_id)]);
    for (let i = 0; i < 3; i++) setTimeout(() => this.send('UseCircuitCode', ucc, true), i * 800);
    setTimeout(() => this.send('CompleteAgentMovement', Buffer.concat([uuidB(this.agent_id), uuidB(this.session_id), u32(this.circuit_code)]), true), 400);
    this.timer = setInterval(() => this.agentUpdate(), 1000);
    this.ackTimer = setInterval(() => this.flushAcks(), 500);
    this.emit({ t: 'status', text: 'Connecting to simulator…' });
  }
  agentUpdate() {
    const q = Buffer.concat([f32(0), f32(0), f32(0)]);
    const v = (x, y, z) => Buffer.concat([f32(x), f32(y), f32(z)]);
    this.send('AgentUpdate', Buffer.concat([uuidB(this.agent_id), uuidB(this.session_id), q, q, Buffer.from([0]),
      v(128, 128, 30), v(1, 0, 0), v(0, 1, 0), v(0, 0, 1), f32(64), u32(0), Buffer.from([0])]));
  }
  flushAcks() {
    if (!this.pendingAcks.length) return;
    const a = this.pendingAcks.splice(0, 255);
    this.send('PacketAck', Buffer.concat([Buffer.from([a.length]), ...a.map(u32)]));
  }
  chat(text, channel = 0) {
    const m = Buffer.from(text + '\0', 'utf8'); const len = Buffer.alloc(2); len.writeUInt16LE(m.length);
    const ch = Buffer.alloc(4); ch.writeInt32LE(channel);
    this.send('ChatFromViewer', Buffer.concat([uuidB(this.agent_id), uuidB(this.session_id), len, m, Buffer.from([1]), ch]), true);
  }
  onPacket(buf) {
    const flags = buf[0]; const seq = buf.readUInt32BE(1); let p = 6 + buf[5];
    let end = buf.length;
    if (flags & 0x10) end -= 1 + buf[end - 1] * 4;
    let body = buf.subarray(p, end);
    if (flags & 0x80) body = zeroDecode(body);
    if (flags & 0x40) this.pendingAcks.push(seq);
    let id, o;
    if (body[0] !== 0xFF) { id = 'H' + body[0]; o = 1; }
    else if (body[1] !== 0xFF) { id = 'M' + body[1]; o = 2; }
    else if (body[2] !== 0xFF) { id = 'L' + body.readUInt16BE(2); o = 4; }
    else { id = 'F' + body[3]; o = 4; }
    const d = body.subarray(o);
    try { this.handle(id, d); } catch (e) { /* malformed packet: ignore */ }
  }
  handle(id, d) {
    if (id === 'H1') this.send('CompletePingCheck', Buffer.from([d[0]]));
    else if (id === 'L148') { // RegionHandshake
      this.send('RegionHandshakeReply', Buffer.concat([uuidB(this.agent_id), uuidB(this.session_id), u32(0)]), true);
      this.emit({ t: 'status', text: 'In world' });
    } else if (id === 'L139') { // ChatFromSimulator
      let p = 0; const nl = d[p++]; const from = d.subarray(p, p + nl - 1).toString('utf8'); p += nl;
      const src = uuidS(d.subarray(p, p + 16)); p += 32; const stype = d[p++]; const ctype = d[p++]; p += 1 + 12;
      const ml = d.readUInt16LE(p); p += 2; const msg = d.subarray(p, p + ml - 1).toString('utf8');
      if (ctype <= 3 && msg) this.emit({ t: 'chat', from, text: msg, self: src === this.agent_id, kind: stype });
    } else if (id === 'M6') { // CoarseLocationUpdate
      let p = 0; const n = d[p++]; const locs = []; for (let i = 0; i < n; i++, p += 3) locs.push([d[p], d[p + 1], d[p + 2] * 4]);
      const you = d.readInt16LE(p); p += 4; const m = d[p++]; const ids = [];
      for (let i = 0; i < m; i++, p += 16) ids.push(uuidS(d.subarray(p, p + 16)));
      this.emit({ t: 'avatars', list: ids.map((id, i) => ({ id, x: locs[i]?.[0], y: locs[i]?.[1], z: locs[i]?.[2], you: i === you })) });
    }
  }
  close() {
    try { this.send('LogoutRequest', Buffer.concat([uuidB(this.agent_id), uuidB(this.session_id)]), true); } catch {}
    clearInterval(this.timer); clearInterval(this.ackTimer);
    setTimeout(() => { try { this.sock.close(); } catch {} }, 500);
  }
}
module.exports = { Circuit };
