// Social Splat Mobile gateway: serves the app and performs real Second Life XML-RPC login.
const express = require('express');
const crypto = require('crypto');
const { XMLParser } = require('fast-xml-parser');
const http = require('http');
const { WebSocketServer } = require('ws');
const { Circuit } = require('./sl');
const sessions = new Map();
const app = express();
app.use(express.json());
app.use(express.static('public'));

const GRIDS = {
  agni: 'https://login.agni.lindenlab.com/cgi-bin/login.cgi',
  aditi: 'https://login.aditi.lindenlab.com/cgi-bin/login.cgi',
};
const esc = s => String(s).replace(/&/g,'&amp;').replace(/</g,'&lt;').replace(/>/g,'&gt;');
const str = (k,v)=>`<member><name>${k}</name><value><string>${esc(v)}</string></value></member>`;
const int = (k,v)=>`<member><name>${k}</name><value><int>${v}</int></value></member>`;
const bool = (k,v)=>`<member><name>${k}</name><value><boolean>${v?1:0}</boolean></value></member>`;
const arr = (k,a)=>`<member><name>${k}</name><value><array><data>${a.map(x=>`<value><string>${x}</string></value>`).join('')}</data></array></value></member>`;

function toJS(v) {
  if (v == null) return v;
  if (v.struct) { const m = [].concat(v.struct.member || []); return Object.fromEntries(m.map(x=>[x.name,toJS(x.value)])); }
  if (v.array) return [].concat(v.array.data?.value ?? []).map(toJS);
  for (const t of ['string','int','i4','double','boolean']) if (t in v) return v[t];
  return typeof v === 'object' ? '' : v;
}

app.post('/api/login', async (req, res) => {
  try {
    let { first, last, password, grid = 'agni', start = 'last' } = req.body || {};
    if (!first || !password) return res.status(400).json({ error: 'Missing name or password' });
    if (!last) { const p = String(first).split(/[ .]/); first = p[0]; last = p[1] || 'Resident'; }
    const hashed = '$1$' + crypto.createHash('md5').update(password.slice(0, 16)).digest('hex');
    const body = `<?xml version="1.0"?><methodCall><methodName>login_to_simulator</methodName><params><param><value><struct>
      ${str('first',first)}${str('last',last)}${str('passwd',hashed)}${str('start',start)}
      ${str('channel','Social Splat Mobile')}${str('version','1.0.0.1')}${str('platform','Lin')}
      ${str('mac',crypto.createHash('md5').update(first+last).digest('hex'))}
      ${str('id0',crypto.createHash('md5').update('ssm'+first+last).digest('hex'))}
      ${int('last_exec_event',0)}${bool('agree_to_tos',true)}${bool('read_critical',true)}
      ${arr('options',['inventory-root','buddy-list','login-flags','global-textures','max-agent-groups'])}
    </struct></value></param></params></methodCall>`;
    const r = await fetch(GRIDS[grid] || GRIDS.agni, { method: 'POST', headers: { 'Content-Type': 'text/xml' }, body });
    const xml = new XMLParser({ ignoreAttributes: true, parseTagValue: false }).parse(await r.text());
    const out = toJS(xml.methodResponse.params.param.value);
    if (out.login !== 'true') return res.status(401).json({ error: out.message || 'Login failed', reason: out.reason });
    const token = crypto.randomUUID();
    const [ip, port] = [out.sim_ip, +out.sim_port];
    sessions.set(token, { ip, port, agent_id: out.agent_id, session_id: out.session_id, circuit_code: +out.circuit_code });
    setTimeout(() => sessions.delete(token), 120000);
    res.json({
      token, name: `${out.first_name} ${out.last_name}`.replace(/"/g,''),
      agent_id: out.agent_id, session_id: out.session_id,
      region: out.start_location, sim: `${out.sim_ip}:${out.sim_port}`,
      seed_capability: out.seed_capability, message: out.message,
      home: out.home, look_at: out.look_at,
    });
  } catch (e) { res.status(502).json({ error: 'Grid unreachable: ' + e.message }); }
});

app.get('/api/oembed', async (req, res) => {
  try {
    const u = String(req.query.url || '');
    let target;
    if (/open\.spotify\.com/.test(u)) target = 'https://open.spotify.com/oembed?url=' + encodeURIComponent(u);
    else if (/soundcloud\.com/.test(u)) target = 'https://soundcloud.com/oembed?format=json&url=' + encodeURIComponent(u);
    else return res.status(400).json({ error: 'Use a Spotify or SoundCloud link' });
    const r = await fetch(target); res.status(r.status).json(await r.json());
  } catch (e) { res.status(502).json({ error: e.message }); }
});
app.get('/api/config', (q, r) => r.json({ socialSplatUrl: process.env.SOCIAL_SPLAT_URL || '' }));
const server = http.createServer(app);
const wss = new WebSocketServer({ server, path: '/ws' });
wss.on('connection', (ws, req) => {
  const token = new URL(req.url, 'http://x').searchParams.get('token');
  const s = sessions.get(token); sessions.delete(token);
  if (!s) return ws.close();
  const c = new Circuit(s, m => ws.readyState === 1 && ws.send(JSON.stringify(m)));
  ws.on('message', raw => { try { const m = JSON.parse(raw); if (m.t === 'chat' && m.text) c.chat(String(m.text).slice(0, 1000)); } catch {} });
  ws.on('close', () => c.close());
  c.start();
});
server.listen(process.env.PORT || 8080, '0.0.0.0', () => console.log('Social Splat Mobile on :8080'));
