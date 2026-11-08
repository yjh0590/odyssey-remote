const http = require('http');
const fs = require('fs');
const os = require('os');
const path = require('path');
const { execFile } = require('child_process');

const PORT = 3000;
const BIN_PATH = path.resolve(__dirname, '../bin/MonitorControl.exe');
const PUBLIC_DIR = path.resolve(__dirname, 'public');
const MAX_BODY_BYTES = 4096;

// Samsung Odyssey G50D VCP 0x60 codes (verified on the real monitor):
// PC (DP) = 15 (0x0F)
// Nintendo Switch (HDMI) = 5 (0x05)
// Samsung ignores the MCCS-standard HDMI codes 0x11/0x12 it advertises;
// it switches on its own 0x05 / 0x06 instead.
const INPUT_CODES = {
  pc: 15,
  nintendo: 5
};

const MIME_TYPES = {
  '.html': 'text/html; charset=utf-8',
  '.css': 'text/css; charset=utf-8',
  '.js': 'text/javascript; charset=utf-8',
  '.json': 'application/json; charset=utf-8',
  '.png': 'image/png',
  '.svg': 'image/svg+xml',
  '.ico': 'image/x-icon'
};

function execMonitorControl(args) {
  return new Promise((resolve, reject) => {
    execFile(BIN_PATH, args, { timeout: 10000, windowsHide: true }, (error, stdout) => {
      try {
        // The CLI prints a JSON error even when it exits non-zero
        resolve(JSON.parse(stdout.trim()));
      } catch {
        reject(error || new Error(`Unexpected CLI output: ${stdout.trim()}`));
      }
    });
  });
}

// DDC/CI shares one I2C bus, so run CLI calls strictly one at a time.
let queue = Promise.resolve();
function runMonitorControl(args) {
  const job = queue.then(() => execMonitorControl(args));
  queue = job.catch(() => {});
  return job;
}

function readJson(req) {
  return new Promise((resolve, reject) => {
    let body = '';
    req.on('data', chunk => {
      body += chunk;
      if (body.length > MAX_BODY_BYTES) {
        reject(new HttpError(413, 'Body too large'));
        req.destroy();
      }
    });
    req.on('end', () => {
      let data;
      try {
        data = JSON.parse(body || '{}');
      } catch {
        return reject(new HttpError(400, 'Invalid JSON'));
      }
      if (data === null || typeof data !== 'object') return reject(new HttpError(400, 'Body must be a JSON object'));
      resolve(data);
    });
    req.on('error', reject);
  });
}

class HttpError extends Error {
  constructor(status, message) {
    super(message);
    this.status = status;
  }
}

function sendJson(res, status, obj) {
  res.writeHead(status, { 'Content-Type': 'application/json; charset=utf-8' });
  res.end(JSON.stringify(obj));
}

// CLI results carry an "error" field on failure
function sendResult(res, result) {
  sendJson(res, result.error ? 502 : 200, result);
}

function isIntInRange(v, min, max) {
  return Number.isInteger(v) && v >= min && v <= max;
}

let cycleTimer = null;

async function handleApi(req, res, pathname) {
  if (pathname === '/api/status' && req.method === 'GET') {
    return sendResult(res, await runMonitorControl(['status']));
  }

  if (pathname === '/api/brightness' && req.method === 'POST') {
    const data = await readJson(req);
    const step = data.step === undefined ? 5 : data.step;
    if ((data.action === 'up' || data.action === 'down') && isIntInRange(step, 1, 100)) {
      return sendResult(res, await runMonitorControl([`brightness-${data.action}`, String(step)]));
    }
    if (isIntInRange(data.value, 0, 100)) {
      return sendResult(res, await runMonitorControl(['set-brightness', String(data.value)]));
    }
    throw new HttpError(400, 'Use {"action":"up"|"down","step":1-100} or {"value":0-100}');
  }

  if (pathname === '/api/input' && req.method === 'POST') {
    const data = await readJson(req);
    let code;
    if (Object.hasOwn(INPUT_CODES, String(data.target))) code = INPUT_CODES[data.target];
    else if (isIntInRange(data.code, 0, 255)) code = data.code;
    else throw new HttpError(400, 'Use {"target":"pc"|"nintendo"} or {"code":0-255}');
    return sendResult(res, await runMonitorControl(['set-input', String(code)]));
  }

  // Safety test cycle: switch to Nintendo, wait, then switch back to PC
  if (pathname === '/api/test-cycle' && req.method === 'POST') {
    const data = await readJson(req);
    const delaySec = data.delaySec === undefined ? 5 : data.delaySec;
    if (!isIntInRange(delaySec, 1, 60)) throw new HttpError(400, 'delaySec must be an integer 1-60');
    if (cycleTimer) throw new HttpError(409, 'A test cycle is already running');

    const result = await runMonitorControl(['set-input', String(INPUT_CODES.nintendo)]);
    if (result.error) return sendResult(res, result);

    cycleTimer = setTimeout(async () => {
      try {
        console.log(`[Safety Cycle] Returning to PC (DP ${INPUT_CODES.pc})...`);
        const back = await runMonitorControl(['set-input', String(INPUT_CODES.pc)]);
        if (back.error) console.error('[Safety Cycle] Return to PC failed:', back.error);
        else console.log('[Safety Cycle] Successfully returned to PC!');
      } catch (e) {
        console.error('[Safety Cycle] Return to PC failed:', e);
      } finally {
        cycleTimer = null;
      }
    }, delaySec * 1000);

    return sendJson(res, 200, {
      success: true,
      message: `Switched to Nintendo. Will automatically switch back to PC in ${delaySec} seconds.`
    });
  }

  throw new HttpError(404, 'API not found');
}

function serveStatic(res, pathname) {
  const filePath = path.join(PUBLIC_DIR, pathname === '/' ? 'index.html' : pathname);
  if (!filePath.startsWith(PUBLIC_DIR + path.sep)) {
    res.writeHead(403);
    res.end('Forbidden');
    return;
  }

  fs.readFile(filePath, (err, content) => {
    if (err) {
      res.writeHead(err.code === 'ENOENT' ? 404 : 500);
      res.end(err.code === 'ENOENT' ? 'Not Found' : 'Server Error');
      return;
    }
    const ext = path.extname(filePath).toLowerCase();
    res.writeHead(200, { 'Content-Type': MIME_TYPES[ext] || 'application/octet-stream' });
    res.end(content);
  });
}

const server = http.createServer(async (req, res) => {
  const { pathname } = new URL(req.url, 'http://localhost');

  if (!pathname.startsWith('/api/')) {
    serveStatic(res, pathname);
    return;
  }

  // Log control actions (not the 3s status polling)
  if (req.method === 'POST') {
    res.on('finish', () => console.log(`[${new Date().toLocaleTimeString()}] ${req.method} ${pathname} -> ${res.statusCode}`));
  }

  try {
    await handleApi(req, res, pathname);
  } catch (e) {
    if (!res.headersSent) sendJson(res, e.status || 500, { error: e.message });
  }
});

function lanAddresses() {
  return Object.values(os.networkInterfaces())
    .flat()
    .filter(a => a && a.family === 'IPv4' && !a.internal)
    .map(a => a.address);
}

server.listen(PORT, '0.0.0.0', () => {
  console.log(`=================================================`);
  console.log(` Odyssey G50D Wireless Remote Server Running!`);
  console.log(` Local PC URL : http://localhost:${PORT}`);
  const ips = lanAddresses();
  if (ips.length === 0) console.log(' iPhone URL   : (no LAN IPv4 address found)');
  for (const ip of ips) console.log(` iPhone URL   : http://${ip}:${PORT}`);
  console.log(`=================================================`);
});
