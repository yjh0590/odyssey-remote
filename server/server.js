const http = require('http');
const fs = require('fs');
const os = require('os');
const path = require('path');
const crypto = require('crypto');
const { execFile } = require('child_process');

const PORT = 3000;
const MONITOR_BIN = path.resolve(__dirname, '../bin/MonitorControl.exe');
const PC_BIN = path.resolve(__dirname, '../bin/PcControl.exe');
const PUBLIC_DIR = path.resolve(__dirname, 'public');
const PIN_FILE = path.resolve(__dirname, '.remote-pin');
const MAX_BODY_BYTES = 4096;
const SHUTDOWN_DELAY_SEC = 60;

// Samsung Odyssey G50D VCP 0x60 codes (verified on the real monitor):
// PC (DP) = 15 (0x0F)
// Nintendo Switch (HDMI) = 5 (0x05)
// Samsung ignores the MCCS-standard HDMI codes 0x11/0x12 it advertises;
// it switches on its own 0x05 / 0x06 instead.
const INPUT_CODES = {
  pc: 15,
  nintendo: 5
};

// Lowest contrast used to dim the Switch picture, so it never goes fully black
const SWITCH_CONTRAST_MIN = 5;

// Night mode levels per input, chosen by the user on the real monitor.
// On the Switch input DDC can lower the backlight but never set it above 2 (see brightness route).
// The one way back up is MCCS 0x04 "restore factory luminance" (factory backlight = 50), so turning
// night mode off there restores factory luminance first, then puts contrast back.
const NIGHT_LEVELS = {
  pc: { brightness: 0, contrast: 0 },
  nintendo: { brightness: 2, contrast: 0 }
};
const SWITCH_BACKLIGHT_DDC_MAX = 2;

// input code -> { brightness, contrast } to restore. Kept in memory; after a restart "off" uses the defaults.
const nightSaved = new Map();
const NIGHT_RESTORE_DEFAULT = {
  pc: { brightness: 35, contrast: 40 },
  nintendo: { brightness: 50, contrast: 50 }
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

// ---------- PIN ----------

function loadPin() {
  if (process.env.REMOTE_PIN) return process.env.REMOTE_PIN;
  try {
    return fs.readFileSync(PIN_FILE, 'utf8').trim();
  } catch {
    const pin = String(crypto.randomInt(0, 1000000)).padStart(6, '0');
    fs.writeFileSync(PIN_FILE, pin + '\n');
    return pin;
  }
}

const PIN = loadPin();
const PIN_MAX_FAILS = 5;
const PIN_LOCK_MS = 30000;
let pinFails = 0;
let pinLockedUntil = 0;

function checkPin(req) {
  if (Date.now() < pinLockedUntil) throw new HttpError(429, 'Too many wrong PINs, try again in 30 seconds');
  const given = Buffer.from(String(req.headers['x-remote-pin'] || ''));
  const expected = Buffer.from(PIN);
  if (given.length === expected.length && crypto.timingSafeEqual(given, expected)) {
    pinFails = 0;
    return;
  }
  if (given.length > 0 && ++pinFails >= PIN_MAX_FAILS) {
    pinFails = 0;
    pinLockedUntil = Date.now() + PIN_LOCK_MS;
  }
  throw new HttpError(401, 'PIN required');
}

// ---------- CLI helpers ----------

function execJson(bin, args) {
  return new Promise((resolve, reject) => {
    execFile(bin, args, { timeout: 10000, windowsHide: true }, (error, stdout) => {
      try {
        // The CLIs print a JSON error even when they exit non-zero
        resolve(JSON.parse(stdout.trim()));
      } catch {
        reject(error || new Error(`Unexpected CLI output: ${stdout.trim()}`));
      }
    });
  });
}

// DDC/CI shares one I2C bus, so run monitor calls strictly one at a time.
let monitorQueue = Promise.resolve();
function runMonitor(args) {
  const job = monitorQueue.then(() => execJson(MONITOR_BIN, args));
  monitorQueue = job.catch(() => {});
  return job;
}

const sleep = ms => new Promise(resolve => setTimeout(resolve, ms));

function runPc(args) {
  return execJson(PC_BIN, args);
}

function runShutdown(args) {
  return new Promise(resolve => {
    execFile('shutdown.exe', args, { windowsHide: true }, error => resolve(error ? error.code : 0));
  });
}

// ---------- HTTP helpers ----------

class HttpError extends Error {
  constructor(status, message) {
    super(message);
    this.status = status;
  }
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

function oneOf(value, allowed, message) {
  if (!allowed.includes(value)) throw new HttpError(400, message);
  return value;
}

// ---------- Audio output ----------

// Only accept ids of devices that are actually connected right now
async function findAudioDevice(deviceId) {
  if (typeof deviceId !== 'string' || !deviceId) throw new HttpError(400, 'deviceId required');
  const list = await runPc(['audio-devices']);
  if (list.error) throw new HttpError(502, list.error);
  const device = list.devices.find(d => d.id === deviceId);
  if (!device) throw new HttpError(404, 'Audio device not connected');
  return device;
}

async function setAudioDevice(deviceId) {
  await findAudioDevice(deviceId);
  const result = await runPc(['audio-set', deviceId]);
  if (result.error) throw new HttpError(502, result.error);
  return result;
}

// ---------- API ----------

let cycleTimer = null;

const routes = {
  'GET /api/status': async () => {
    const [monitor, pc] = await Promise.all([
      runMonitor(['status']).catch(e => ({ error: e.message })),
      runPc(['status']).catch(e => ({ error: e.message }))
    ]);
    const night = !monitor.error && monitor.input ? nightSaved.has(monitor.input.current) : false;
    return { success: true, monitor, pc, night };
  },

  // One tap to the darkest usable level for the current input; tap again to restore
  'POST /api/night': async data => {
    if (typeof data.on !== 'boolean') throw new HttpError(400, 'Use {"on":true|false}');
    const status = await runMonitor(['status']);
    if (status.error) return status;

    const input = status.input.current;
    const isSwitch = input === INPUT_CODES.nintendo;

    const key = isSwitch ? 'nintendo' : 'pc';
    let target;
    if (data.on) {
      target = NIGHT_LEVELS[key];
      if (!nightSaved.has(input)) {
        const current = { brightness: status.brightness.current, contrast: status.contrast.current };
        // Already at night levels: remember the normal defaults instead, so "off" actually brightens
        const alreadyDark = current.brightness <= target.brightness && current.contrast <= target.contrast;
        nightSaved.set(input, alreadyDark ? NIGHT_RESTORE_DEFAULT[key] : current);
      }
    } else {
      target = nightSaved.get(input) || NIGHT_RESTORE_DEFAULT[key];
      nightSaved.delete(input);
    }

    // Disabled: right after using "restore-luminance" (MCCS 0x04) the monitor showed a blue NOVATEK
    // service screen and only offered 60 Hz to Windows. Until that is ruled out, the Switch backlight
    // is raised by hand in the monitor menu and the app says so.
    const raiseSwitchBacklight = isSwitch && !data.on && status.brightness.current <= SWITCH_BACKLIGHT_DDC_MAX;

    const contrast = await runMonitor(['set-contrast', String(target.contrast)]);
    if (contrast.error) return contrast;

    // Never send a raise to the Switch backlight: anything above 2 gets clamped to 2
    let backlightNeedsMenu = false;
    if (!isSwitch || data.on) {
      const backlight = await runMonitor(['set-brightness', String(target.brightness)]);
      if (backlight.error) return backlight;
    } else if (raiseSwitchBacklight) {
      backlightNeedsMenu = true;
    }

    return {
      success: true,
      night: data.on,
      // What the brightness slider shows for this input
      brightness: isSwitch ? target.contrast : target.brightness,
      backlightNeedsMenu
    };
  },

  // On the Switch (HDMI) input the G50D clamps DDC brightness writes to 0-2 (verified on hardware),
  // so there we dim with contrast instead. The PC (DP) input keeps real backlight control.
  'POST /api/brightness': async data => {
    const step = data.step === undefined ? 5 : data.step;
    const isStep = (data.action === 'up' || data.action === 'down') && isIntInRange(step, 1, 100);
    if (!isStep && !isIntInRange(data.value, 0, 100)) {
      throw new HttpError(400, 'Use {"action":"up"|"down","step":1-100} or {"value":0-100}');
    }

    const status = await runMonitor(['status']);
    if (status.error) return status;

    // Setting a level by hand ends night mode for this input; on the PC input that also
    // brings contrast back, since the slider there only moves the backlight
    const saved = nightSaved.get(status.input.current);
    nightSaved.delete(status.input.current);
    if (saved && status.input.current !== INPUT_CODES.nintendo) {
      await runMonitor(['set-contrast', String(saved.contrast)]);
    }

    if (status.input && status.input.current === INPUT_CODES.nintendo) {
      const max = status.contrast.max || 50;
      const current = status.contrast.current;
      const wanted = isStep ? current + (data.action === 'up' ? step : -step) : data.value;
      const target = Math.max(SWITCH_CONTRAST_MIN, Math.min(max, wanted));
      const result = await runMonitor(['set-contrast', String(target)]);
      if (result.error) return result;
      return { success: true, brightness: result.contrast, max, via: 'contrast' };
    }

    if (isStep) return runMonitor([`brightness-${data.action}`, String(step)]);
    return runMonitor(['set-brightness', String(data.value)]);
  },

  'POST /api/input': async data => {
    let code;
    if (Object.hasOwn(INPUT_CODES, String(data.target))) code = INPUT_CODES[data.target];
    else if (isIntInRange(data.code, 0, 255)) code = data.code;
    else throw new HttpError(400, 'Use {"target":"pc"|"nintendo"} or {"code":0-255}');
    return runMonitor(['set-input', String(code)]);
  },

  'POST /api/volume': async data => {
    const step = data.step === undefined ? 2 : data.step;
    if ((data.action === 'up' || data.action === 'down') && isIntInRange(step, 1, 100)) {
      return runPc([`volume-${data.action}`, String(step)]);
    }
    if (data.action === 'mute') return runPc(['mute', 'on']);
    if (data.action === 'unmute') return runPc(['mute', 'off']);
    if (data.action === 'toggle-mute') return runPc(['mute', 'toggle']);
    if (isIntInRange(data.value, 0, 100)) return runPc(['volume-set', String(data.value)]);
    throw new HttpError(400, 'Use {"action":"up"|"down"|"mute"|"unmute"|"toggle-mute"} or {"value":0-100}');
  },

  'POST /api/audio': async data => setAudioDevice(data.deviceId),

  'POST /api/media': async data => {
    const action = oneOf(data.action, ['play-pause', 'next', 'prev'], 'Use {"action":"play-pause"|"next"|"prev"}');
    return runPc(['media', action]);
  },

  'POST /api/power': async data => {
    const action = oneOf(data.action, ['lock', 'sleep', 'shutdown', 'cancel-shutdown'],
      'Use {"action":"lock"|"sleep"|"shutdown"|"cancel-shutdown"}');

    if (action === 'lock') return runPc(['lock']);

    if (action === 'sleep') {
      // Answer first: once the PC sleeps nobody is left to reply
      setTimeout(() => runPc(['sleep']).catch(e => console.error('[Power] Sleep failed:', e)), 800);
      return { success: true };
    }

    if (action === 'shutdown') {
      const code = await runShutdown(['/s', '/t', String(SHUTDOWN_DELAY_SEC)]);
      // 1190 = a shutdown is already scheduled
      if (code !== 0 && code !== 1190) return { error: `shutdown.exe failed (${code})` };
      return { success: true, delaySec: SHUTDOWN_DELAY_SEC };
    }

    // cancel-shutdown; 1116 = nothing was scheduled
    const code = await runShutdown(['/a']);
    if (code !== 0 && code !== 1116) return { error: `shutdown.exe failed (${code})` };
    return { success: true, wasScheduled: code === 0 };
  },

  // One-tap combos: switch the monitor input, then route PC sound as chosen on the remote
  //   audio: "mute" (game only) | "keep" | "device" (+ deviceId)
  'POST /api/scene': async data => {
    const name = oneOf(data.name, ['game', 'pc'], 'Use {"name":"game"|"pc"}');
    const audio = oneOf(data.audio === undefined ? 'keep' : data.audio,
      name === 'game' ? ['mute', 'keep', 'device'] : ['keep', 'device'],
      'Use {"audio":"mute"|"keep"|"device","deviceId":"..."}');
    if (audio === 'device') await findAudioDevice(data.deviceId); // validate before touching the monitor

    const input = await runMonitor(['set-input', String(name === 'game' ? INPUT_CODES.nintendo : INPUT_CODES.pc)]);
    if (input.error) return input;

    try {
      if (audio === 'device') await setAudioDevice(data.deviceId);
      // Game mode mutes only when asked; coming back to the PC always restores sound
      if (audio === 'mute') await runPc(['mute', 'on']);
      else if (audio === 'device' || name === 'pc') await runPc(['mute', 'off']);
    } catch (e) {
      return { success: true, input, audioError: e.message };
    }
    return { success: true, input };
  },

  // Safety test cycle: switch to Nintendo, wait, then switch back to PC
  'POST /api/test-cycle': async data => {
    const delaySec = data.delaySec === undefined ? 5 : data.delaySec;
    if (!isIntInRange(delaySec, 1, 60)) throw new HttpError(400, 'delaySec must be an integer 1-60');
    if (cycleTimer) throw new HttpError(409, 'A test cycle is already running');

    const result = await runMonitor(['set-input', String(INPUT_CODES.nintendo)]);
    if (result.error) return result;

    cycleTimer = setTimeout(async () => {
      try {
        console.log(`[Safety Cycle] Returning to PC (DP ${INPUT_CODES.pc})...`);
        const back = await runMonitor(['set-input', String(INPUT_CODES.pc)]);
        if (back.error) console.error('[Safety Cycle] Return to PC failed:', back.error);
        else console.log('[Safety Cycle] Successfully returned to PC!');
      } catch (e) {
        console.error('[Safety Cycle] Return to PC failed:', e);
      } finally {
        cycleTimer = null;
      }
    }, delaySec * 1000);

    return { success: true, delaySec };
  }
};

async function handleApi(req, res, pathname) {
  const route = routes[`${req.method} ${pathname}`];
  if (!route) throw new HttpError(404, 'API not found');
  checkPin(req);
  const data = req.method === 'POST' ? await readJson(req) : {};
  sendResult(res, await route(data));
}

// ---------- Static files ----------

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
  console.log(` PIN          : ${PIN}`);
  console.log(`=================================================`);
});
