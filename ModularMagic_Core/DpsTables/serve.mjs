// A small local server that writes the values changed on the DPS page into the mods' config files, so the page can apply them from any
// browser. Start it, then use "Apply changes to the game config" on the page (opened as a file, or from the address below):
//
//   node ModularMagic_Core/DpsTables/serve.mjs ["<profile>\BepInEx\config"]
//
// Without a folder it uses the config folder of the Gale profile "Magic". It only listens on this PC (127.0.0.1), only edits the config
// files of the mods on the page, and only the entries the page sends. The game only picks up the changes after a restart, and changing a
// setting of that mod in-game before then overwrites them (BepInEx rewrites the whole file from memory when a setting changes).

import fs from 'node:fs';
import http from 'node:http';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const PORT = 5174;
const here = path.dirname(fileURLToPath(import.meta.url));
const htmlPath = path.join(here, 'index.html');
const configFolder = path.resolve(process.argv[2]
    || path.join(process.env.APPDATA || '', 'com.kesomannen.gale', 'valheim', 'profiles', 'Magic', 'BepInEx', 'config'));

// The config files the page may change: the configFile of every mod in the data block of index.html
function allowedFiles() {
    const html = fs.readFileSync(htmlPath, 'utf8');
    const json = html.split('id="dps-data">')[1]?.split('</script>')[0];
    const data = JSON.parse(json);
    return new Set(data.mods.map(m => m.configFile).filter(Boolean));
}

// Sets "key = value" in [section] of a BepInEx config file, keeps every other line and the line endings as they are
function setConfigEntry(text, section, key, value) {
    const newline = text.includes('\r\n') ? '\r\n' : '\n';
    const lines = text.split(/\r?\n/);
    let inSection = false;
    for (let i = 0; i < lines.length; i++) {
        const header = lines[i].match(/^\s*\[(.*)\]\s*$/);
        if (header) { inSection = header[1] === section; continue; }
        if (!inSection) continue;
        const entry = lines[i].match(/^(\s*)([^#=\s][^=]*?)(\s*=\s*)(.*)$/);
        if (entry && entry[2].trim() === key) {
            lines[i] = entry[1] + entry[2] + entry[3] + value;
            return { text: lines.join(newline), old: entry[4].trim(), found: true };
        }
    }
    return { text, found: false };
}

// Works out what the changes do to the files: the entries that change (old -> new), the ones that were not found, and the new file texts
function plan(changes) {
    const allowed = allowedFiles();
    const files = new Map(), lines = [], missing = [];
    for (const c of changes) {
        if (typeof c?.file !== 'string' || typeof c.section !== 'string' || typeof c.key !== 'string' || typeof c.value !== 'string')
            throw new Error('Invalid change');
        // Only a config file of the mods, by its plain name, and a value without a line break
        if (!allowed.has(c.file) || path.basename(c.file) !== c.file) throw new Error(`Not a config file of the mods: ${c.file}`);
        if (/[\r\n]/.test(c.value)) throw new Error(`Invalid value for ${c.key}`);

        if (!files.has(c.file)) {
            const full = path.join(configFolder, c.file);
            files.set(c.file, fs.existsSync(full) ? { full, text: fs.readFileSync(full, 'utf8'), changed: false } : null);
        }
        const file = files.get(c.file);
        if (!file) { missing.push(`${c.file} (not in the config folder)`); continue; }
        const result = setConfigEntry(file.text, c.section, c.key, c.value);
        if (!result.found) { missing.push(`${c.file}: [${c.section}] ${c.key}`); continue; }
        if (result.old !== c.value) { lines.push({ file: c.file, section: c.section, key: c.key, old: result.old, value: c.value }); file.changed = true; }
        file.text = result.text;
    }
    return { files, lines, missing: [...new Set(missing)] };
}

function send(res, status, body, type = 'application/json') {
    res.writeHead(status, {
        'Content-Type': type,
        // The page opened as a file has the origin "null". Other sites can not call the API: it needs the X-DPS-Page header, which a
        // cross-site request may only send after a preflight that only allows the file page and this server itself
        'Access-Control-Allow-Origin': 'null',
        'Access-Control-Allow-Headers': 'Content-Type, X-DPS-Page',
        'Access-Control-Allow-Methods': 'GET, POST',
    });
    res.end(typeof body === 'string' ? body : JSON.stringify(body));
}

function readBody(req) {
    return new Promise((resolve, reject) => {
        let body = '';
        req.on('data', chunk => { body += chunk; if (body.length > 1_000_000) reject(new Error('Too much data')); });
        req.on('end', () => { try { resolve(JSON.parse(body || '{}')); } catch { reject(new Error('Invalid JSON')); } });
        req.on('error', reject);
    });
}

const server = http.createServer(async (req, res) => {
    try {
        if (req.method === 'OPTIONS') return send(res, 204, '');
        if (req.method === 'GET' && (req.url === '/' || req.url === '/index.html'))
            return send(res, 200, fs.readFileSync(htmlPath, 'utf8'), 'text/html; charset=utf-8');

        if (req.url?.startsWith('/api/')) {
            if (req.headers['x-dps-page'] !== '1') return send(res, 403, { error: 'Only the DPS page can use this' });
            if (req.method === 'GET' && req.url === '/api/status')
                return send(res, 200, { configFolder, exists: fs.existsSync(configFolder) });

            if (req.method === 'POST' && (req.url === '/api/preview' || req.url === '/api/apply')) {
                const { changes } = await readBody(req);
                if (!Array.isArray(changes)) return send(res, 400, { error: 'No changes' });
                if (!fs.existsSync(configFolder)) return send(res, 400, { error: `The config folder does not exist: ${configFolder}` });
                const result = plan(changes);
                if (req.url === '/api/apply') {
                    for (const file of result.files.values()) if (file?.changed) fs.writeFileSync(file.full, file.text, 'utf8');
                    console.log(`Applied ${result.lines.length} change(s): ${result.lines.map(l => `[${l.section}] ${l.key} = ${l.value}`).join('; ') || 'none'}`);
                }
                return send(res, 200, { configFolder, lines: result.lines, missing: result.missing });
            }
        }
        send(res, 404, { error: 'Not found' });
    } catch (e) {
        send(res, 400, { error: e.message });
    }
});

server.listen(PORT, '127.0.0.1', () => {
    console.log(`DPS page server on http://127.0.0.1:${PORT}`);
    console.log(`Config folder: ${configFolder}${fs.existsSync(configFolder) ? '' : '  (does not exist!)'}`);
    console.log('Valheim picks up applied changes after a restart; changing a setting of that mod in-game before then overwrites them. Stop the server with Ctrl+C.');
});
