// Reads the defaults of the weapons that register with ModularMagic_Core (the staff mods and the Blood Magic scythes) from the C# sources and
// the Unity prefabs, and writes them into the data block of index.html. Run it after a default changed:
//
//   node ModularMagic_Core/DpsTables/generate.mjs
//
// Nothing is guessed: a value that can not be found is reported as a warning and left out. See README.md for what is read from where.

import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const root = path.resolve(here, '..', '..');
const coreDir = path.join(root, 'ModularMagic_Core', 'ModularMagic_Core');
const htmlPath = path.join(here, 'index.html');

const MODS = [
    { key: 'Fire', label: 'Fire Staffs', dir: 'ModularMagic_FireStaffs' },
    { key: 'Ice', label: 'Ice Staffs', dir: 'ModularMagic_IceStaffs' },
    { key: 'Lightning', label: 'Lightning Staffs', dir: 'ModularMagic_LightningStaffs' },
    { key: 'Earth', label: 'Earth Staffs', dir: 'ModularMagic_EarthStaffs' },
    { key: 'BloodMagic', label: 'Blood Magic', dir: 'ModularMagic_BloodMagic' },
];

const warnings = [];
const warn = (file, message) => warnings.push(`${path.relative(root, file)}: ${message}`);

// ---------------------------------------------------------------------------------------------------------------------------- C# helpers

const read = file => fs.readFileSync(file, 'utf8').replace(/^﻿/, '');

function firstExisting(...candidates) {
    return candidates.find(c => fs.existsSync(c));
}

// Removes // and /* */ comments, keeps string literals intact
function stripComments(src) {
    let out = '';
    for (let i = 0; i < src.length; i++) {
        const c = src[i];
        if (c === '"' || (c === '$' && src[i + 1] === '"') || (c === '@' && src[i + 1] === '"')) {
            const end = skipString(src, i);
            out += src.slice(i, end);
            i = end - 1;
        } else if (c === '/' && src[i + 1] === '/') {
            while (i < src.length && src[i] !== '\n') i++;
            out += '\n';
        } else if (c === '/' && src[i + 1] === '*') {
            i = src.indexOf('*/', i + 2) + 1;
        } else {
            out += c;
        }
    }
    return out;
}

// Returns the index after the string literal that starts at i ("...", $"...", @"...")
function skipString(src, i) {
    let j = i;
    const verbatim = src[j] === '@';
    if (src[j] === '$' || src[j] === '@') j++;
    j++;
    while (j < src.length) {
        if (!verbatim && src[j] === '\\') { j += 2; continue; }
        if (src[j] === '"') {
            if (verbatim && src[j + 1] === '"') { j += 2; continue; }
            return j + 1;
        }
        j++;
    }
    return j;
}

// The text between the bracket at open and its matching closing bracket
function balanced(src, open) {
    const pairs = { '{': '}', '(': ')', '[': ']' };
    const close = pairs[src[open]];
    let depth = 0;
    for (let i = open; i < src.length; i++) {
        const c = src[i];
        if (c === '"' || (c === '$' && src[i + 1] === '"') || (c === '@' && src[i + 1] === '"')) { i = skipString(src, i) - 1; continue; }
        if (c === src[open]) depth++;
        else if (c === close && --depth === 0) return { inner: src.slice(open + 1, i), end: i + 1 };
    }
    throw new Error('Unbalanced bracket at ' + open);
}

// Splits on the top level commas, outside of strings and brackets
function splitTopLevel(text) {
    const parts = [];
    let depth = 0, start = 0;
    for (let i = 0; i < text.length; i++) {
        const c = text[i];
        if (c === '"' || (c === '$' && text[i + 1] === '"') || (c === '@' && text[i + 1] === '"')) { i = skipString(text, i) - 1; continue; }
        if ('({['.includes(c)) depth++;
        else if (')}]'.includes(c)) depth--;
        else if (c === ',' && depth === 0) { parts.push(text.slice(start, i)); start = i + 1; }
    }
    parts.push(text.slice(start));
    return parts.map(p => p.trim()).filter(p => p.length > 0);
}

// A C# literal as a JS value: numbers (1f, 0.5f, 20), strings, booleans. Anything else stays an expression string
function literal(expr) {
    expr = expr.trim();
    let m;
    if ((m = expr.match(/^\(\w+\)\s*(.+)$/))) expr = m[1].trim();
    if ((m = expr.match(/^-?\d+(\.\d+)?[fFdDmM]?$/))) return parseFloat(expr);
    if (expr === 'true' || expr === 'false') return expr === 'true';
    if (expr === 'null') return null;
    if ((m = expr.match(/^\$?"(.*)"$/s))) return m[1].replace(/\\"/g, '"');
    return { expr };
}

// The object initialiser { key = value, ... } that starts at or after index
function initializer(src, from) {
    const open = src.indexOf('{', from);
    const { inner, end } = balanced(src, open);
    const values = {};
    for (const part of splitTopLevel(inner)) {
        const m = part.match(/^(\w+)\s*=\s*([\s\S]+)$/);
        if (m) values[m[1]] = literal(m[2]);
    }
    return { values, end };
}

// The last identifier of an expression like ModularMagic_FireStaffs.Instance.prefabs.staffFire1Prefab
const lastIdent = expr => (expr.match(/(\w+)\s*$/) || [])[1];

// The public fields with a default value of a C# class: public float eitrMultiplier = 0.1f;
function fieldDefaults(src) {
    const values = {};
    for (const m of src.matchAll(/public\s+[\w?<>]+\s+(\w+)\s*=\s*([^;]+);/g)) values[m[1]] = literal(m[2]);
    return values;
}

// public static string staff1Name = "Staff of Sparks";
function stringConstants(src) {
    const values = {};
    for (const m of src.matchAll(/(?:public|private|internal)\s+(?:static\s+)?(?:readonly\s+)?string\s+(\w+)\s*=\s*\$?"([^"]*)"\s*;/g)) values[m[1]] = m[2];
    return values;
}

// ----------------------------------------------------------------------------------------------------------------------- prefab helpers

function walk(dir, out = []) {
    for (const entry of fs.readdirSync(dir, { withFileTypes: true })) {
        if (entry.name === 'Library' || entry.name === 'Temp' || entry.name === 'Logs') continue;
        const full = path.join(dir, entry.name);
        if (entry.isDirectory()) walk(full, out);
        else if (entry.name.endsWith('.prefab')) out.push(full);
    }
    return out;
}

// The children of a YAML block: the lines right below the key, one indent deeper. Nested blocks are returned as objects
function yamlBlock(lines, keyIndex) {
    const indent = lines[keyIndex].search(/\S/);
    const result = {};
    let childIndent = -1;
    for (let i = keyIndex + 1; i < lines.length; i++) {
        const line = lines[i];
        if (!line.trim()) continue;
        const lineIndent = line.search(/\S/);
        if (lineIndent <= indent) break;
        if (childIndent < 0) childIndent = lineIndent;
        if (lineIndent !== childIndent) continue;
        const m = line.trim().match(/^([\w]+):\s*(.*)$/);
        if (!m) continue;
        if (m[2] === '') result[m[1]] = yamlBlock(lines, i);
        else result[m[1]] = isNaN(Number(m[2])) ? m[2] : Number(m[2]);
    }
    return result;
}

const DAMAGE_KEYS = ['general', 'blunt', 'slash', 'pierce', 'chop', 'pickaxe', 'fire', 'frost', 'lightning', 'poison', 'spirit'];

function damageTypes(block) {
    const out = {};
    for (const key of DAMAGE_KEYS) out[key] = Number(block?.[key === 'general' ? 'm_damage' : 'm_' + key] ?? 0);
    return out;
}

// The item data of a weapon prefab: its damage, damage per level, skill, max quality and main attack
function readItemPrefab(file) {
    const lines = read(file).split(/\r?\n/);
    const sharedIndex = lines.findIndex(l => /^\s+m_shared:\s*$/.test(l));
    if (sharedIndex < 0) { warn(file, 'no m_shared block, the item data is not read'); return null; }
    const shared = yamlBlock(lines, sharedIndex);
    const attack = shared.m_attack || {};
    // The projectile is a reference to another prefab: {fileID: ..., guid: ..., type: 3}, which may continue on the next line
    const attackIndex = lines.findIndex((l, i) => i > sharedIndex && /^\s+m_attack:\s*$/.test(l));
    const projectileLine = attackIndex >= 0 ? lines.slice(attackIndex).findIndex(l => /^\s+m_attackProjectile:/.test(l)) : -1;
    const projectileRef = projectileLine >= 0 ? lines.slice(attackIndex + projectileLine, attackIndex + projectileLine + 2).join(' ') : '';
    const projectileGuid = (projectileRef.match(/guid:\s*([0-9a-f]{32})/) || [])[1] || null;
    return {
        damages: damageTypes(shared.m_damages),
        damagesPerLevel: damageTypes(shared.m_damagesPerLevel),
        skillType: shared.m_skillType,
        maxQuality: shared.m_maxQuality,
        attack: {
            attackType: attack.m_attackType,
            animation: attack.m_attackAnimation || '',
            chainLevels: attack.m_attackChainLevels ?? 0,
            projectiles: attack.m_projectiles ?? 1,
            projectileBursts: attack.m_projectileBursts ?? 1,
            burstInterval: attack.m_burstInterval ?? 0,
            attackEitr: attack.m_attackEitr ?? 0,
            attackStamina: attack.m_attackStamina ?? 0,
            damageMultiplier: attack.m_damageMultiplier ?? 1,
            projectileVelocity: attack.m_projectileVel ?? null,
            projectileGuid,
        },
    };
}

// The gravity of a projectile prefab (Projectile.m_gravity, the projectile has no drag in these mods)
function readProjectileGravity(file) {
    const m = read(file).match(/^\s{2}m_gravity:\s*([-\d.]+)/m);
    if (!m) { warn(file, 'no m_gravity, the projectile is counted as flying straight'); return 0; }
    return parseFloat(m[1]);
}

// ------------------------------------------------------------------------------------------------------------------------------- Core

function readRuneIds() {
    const src = read(path.join(coreDir, 'types', 'RuneId.cs'));
    const ids = {};
    for (const m of src.matchAll(/public\s+const\s+string\s+(\w+)\s*=\s*"([^"]+)"/g)) ids[m[1]] = m[2];
    return ids;
}

function readRunes(runeIds) {
    const runes = [];
    const dataDir = path.join(coreDir, 'data');
    for (const fileName of fs.readdirSync(dataDir).filter(f => /^Rune\w+Data\.cs$/.test(f) && f !== 'RuneData.cs')) {
        const file = path.join(dataDir, fileName);
        const src = stripComments(read(file));
        const vars = new Set([...src.matchAll(/RuneEntryOptions\s+(\w+)\s*=\s*new\s+RuneEntryOptions\(\)/g)].map(m => m[1]));
        for (const v of vars) {
            const get = (field, re) => (src.match(new RegExp(`\\b${v}\\.${field}\\s*=\\s*${re}\\s*;`)) || [])[1];
            const idConst = get('id', 'RuneId\\.(\\w+)');
            const tiers = get('tiers', 'new\\s+int\\[\\]\\s*\\{([^}]*)\\}');
            const type = get('type', 'ImbuementType\\.(\\w+)');
            if (!idConst || !tiers || !type) { warn(file, `rune ${v} is missing its id, tiers or type`); continue; }
            runes.push({
                id: runeIds[idConst] ?? idConst,
                name: (get('name', '"([^"]+)"') || idConst).replace(/^Rune:\s*/, ''),
                type,
                value: get('value', '"([^"]*)"') ?? '',
                tiers: tiers.split(',').map(t => parseInt(t.trim(), 10)),
            });
        }
    }
    return runes;
}

// The defaults of the option classes of Core, the values a mod does not set
function readOptionDefaults() {
    const dir = path.join(coreDir, 'models', 'options');
    return {
        staff: fieldDefaults(read(path.join(dir, 'StaffConfigOptions.cs'))),
        imbuement: fieldDefaults(read(path.join(dir, 'ImbuementConfigOptions.cs'))),
        mainAttack: fieldDefaults(read(path.join(dir, 'MainAttackConfigOptions.cs'))),
        secondary: fieldDefaults(read(path.join(dir, 'SecondaryAttackConfigOptions.cs'))),
    };
}

// The entries of ImbuementConfig: their default (a literal or an option of ImbuementConfigOptions) and the option that decides whether
// the entry is bound
function readImbuementEntries() {
    const file = path.join(coreDir, 'configs', 'ImbuementConfig.cs');
    const src = stripComments(read(file));
    const entries = [];
    for (const m of src.matchAll(/(\w+)\s*=\s*config\.Bind\(new\s+ConfigDefinition\(sectionName,\s*"([^"]+)"\),\s*([^,]+),/g)) {
        // The condition of the if statement around the bind, if there is one
        const before = src.slice(0, m.index);
        const ifMatch = [...before.matchAll(/if\s*\(options\.(\w+)(\s*!=\s*null)?\)\s*\{/g)].pop();
        let condition = null;
        if (ifMatch) {
            const block = balanced(src, ifMatch.index + ifMatch[0].length - 1);
            if (block.end > m.index) condition = { option: ifMatch[1], notNull: !!ifMatch[2] };
        }
        const def = m[3].trim();
        const option = (def.match(/options\.(\w+)/) || [])[1];
        // A ConfigEntry<int> is written as a whole number
        const int = new RegExp(`ConfigEntry<int>\\s+${m[1]}\\b`).test(src);
        entries.push({ field: m[1], label: m[2], option, literal: option ? null : literal(def), condition, int });
    }
    if (entries.length === 0) warn(file, 'no config entries found');
    return entries;
}

// ------------------------------------------------------------------------------------------------------------------------------- mods

function readMod(mod, runeIds, optionDefaults, imbuementEntries) {
    const base = path.join(root, mod.dir, mod.dir);
    const mainFile = path.join(base, mod.dir + '.cs');
    const configFile = firstExisting(path.join(base, 'configs', 'PluginConfig.cs'), path.join(base, 'Configs', 'PluginConfig.cs'));
    const localeFile = firstExisting(path.join(base, 'localization', 'LocaleEnglish.cs'), path.join(base, 'Locale', 'LocaleEnglish.cs'));
    const helperFile = firstExisting(path.join(base, 'helpers', mod.key + 'ImbuementHelper.cs'), path.join(base, 'Helpers', mod.key + 'ImbuementHelper.cs'));
    const unityDir = fs.readdirSync(path.join(root, mod.dir)).map(d => path.join(root, mod.dir, d, 'Assets')).find(d => /Unity/i.test(d) && fs.existsSync(d));

    const main = stripComments(read(mainFile));
    const config = stripComments(read(configFile));
    const helper = helperFile ? stripComments(read(helperFile)) : '';
    const strings = stringConstants(config);

    // Prefab variable -> asset name, and asset name -> prefab file
    const assets = {};
    for (const m of main.matchAll(/prefabs\.(\w+)\s*=\s*\w+\.LoadAsset<GameObject>\("([^"]+)"\)/g)) assets[m[1]] = m[2];
    const prefabFiles = {};
    // Prefab guid -> prefab file, from the .meta files, to follow the reference of an attack to its projectile
    const prefabsByGuid = {};
    if (unityDir) {
        for (const f of walk(unityDir)) {
            prefabFiles[path.basename(f, '.prefab')] ??= f;
            const meta = f + '.meta';
            if (fs.existsSync(meta)) {
                const guid = (read(meta).match(/^guid:\s*([0-9a-f]{32})/m) || [])[1];
                if (guid) prefabsByGuid[guid] = f;
            }
        }
    } else {
        warn(mainFile, 'no Unity project with an Assets folder found, the prefab values are not read');
    }

    // The definition
    const defStart = main.search(/new\s+StaffDefinition\(\)/);
    const definition = defStart >= 0 ? initializer(main, defStart).values : {};
    if (defStart < 0) warn(mainFile, 'no new StaffDefinition() found');
    const physicalDamageType = typeof definition.physicalDamageType === 'string' ? definition.physicalDamageType : null;

    // The allowed runes: an AllowedRunes array in the helper, or a runes list in the main file (Blood Magic)
    let allowed = [];
    const arrayMatch = helper.match(/AllowedRunes\s*=\s*(?:new\s+string\[\]\s*)?\{([^}]*)\}/);
    if (arrayMatch) allowed = [...arrayMatch[1].matchAll(/RuneId\.(\w+)/g)].map(m => m[1]);
    else {
        const listMatch = main.match(/List<string>\s+runes\s*=\s*new\s+List<string>\(\)\s*\{([^}]*)\}/);
        if (listMatch) {
            allowed = [...listMatch[1].matchAll(/RuneId\.(\w+)/g)].map(m => m[1]);
            for (const m of main.matchAll(/runes\.Add\(RuneId\.(\w+)\)/g)) allowed.push(m[1]);
        }
    }
    if (allowed.length === 0) warn(helperFile || mainFile, 'no allowed runes found');
    allowed = allowed.map(c => runeIds[c] ?? c);

    // The texts of the runes for this mod
    const runeNames = {};
    if (localeFile) for (const m of read(localeFile).matchAll(/AddRune\(\s*texts,\s*RuneId\.(\w+),\s*"([^"]+)"/g)) runeNames[runeIds[m[1]] ?? m[1]] = m[2].replace(/^Rune:\s*/, '');

    // Main attack animation runes (Greatsword)
    const mainAttackAnimations = {};
    for (const m of main.matchAll(/AddMainAttackAnimation\(\s*"(\w+)",\s*"(\w+)",\s*(\d+)/g)) mainAttackAnimations[m[1]] = { animation: m[2], chainLevels: parseInt(m[3], 10) };

    // Damage conversions, by the prefab variable they are set on
    const conversions = {};
    for (const m of main.matchAll(/SetDamageConversion\(\s*prefabs\.(\w+),\s*(true|false),/g)) {
        const call = balanced(main, main.indexOf('(', m.index));
        conversions[m[1]] = { keepOthers: m[2] === 'true', rules: parseRules(call.inner) };
    }

    // The imbuement config: the mod's ImbuementConfigOptions on top of the defaults, then the entries that are bound
    const imbOptionsStart = config.search(/new\s+ImbuementConfigOptions\(\)/);
    const imbOptions = { ...optionDefaults.imbuement, ...(imbOptionsStart >= 0 ? initializer(config, imbOptionsStart).values : {}) };
    const imbuement = {};
    for (const e of imbuementEntries) {
        if (e.condition) {
            const v = imbOptions[e.condition.option];
            if (e.condition.notNull ? v == null : !v) continue;
        }
        const value = e.option ? imbOptions[e.option] : e.literal;
        if (typeof value !== 'number') { warn(configFile, `imbuement entry ${e.field} has no number default`); continue; }
        imbuement[e.field] = { label: e.label, value, int: e.int };
    }

    // The option blocks of the config: staffs, cone and secondary attacks
    const staffOptions = {};
    for (const m of config.matchAll(/new\s+(?:\w*StaffConfigOptions)\(([^)]*)\)\s*\{/g)) {
        const args = splitTopLevel(m[1]);
        const { values, end } = initializer(config, m.index + m[0].length - 1);
        const configVar = (config.slice(end).match(/^\s*;\s*(\w+)\.GenerateConfig/) || [])[1];
        staffOptions[configVar || lastIdent(args[0])] = { prefabVar: lastIdent(args[0]), name: strings[args[1]] ?? literal(args[1]), values };
    }

    let cone = null;
    const coneMatch = config.match(/new\s+MainAttackConfigOptions\(([^)]*)\)\s*\{/);
    if (coneMatch) {
        const args = splitTopLevel(coneMatch[1]);
        const values = { ...optionDefaults.mainAttack, ...initializer(config, coneMatch.index + coneMatch[0].length - 1).values };
        const aoeVar = lastIdent(args[1]);
        const coneName = strings[args[2]];
        cone = {
            eitrMultiplier: values.eitrMultiplier, burstInterval: values.burstInterval, damageMultiplier: values.damageMultiplier,
            conversion: conversions[aoeVar] || null,
            // MainAttackConfigOptions: the section is the name without apostrophes
            section: coneName ? coneName.replace(/'/g, '') : null,
        };
        if (!coneName) warn(configFile, 'the name of the cone config was not found, it can not be applied to the game config');
        if (!definition.coneAttack) cone = null;
    }

    const secondaryOptions = {};
    for (const m of config.matchAll(/new\s+SecondaryAttackConfigOptions\(([^)]*)\)\s*\{/g)) {
        const args = splitTopLevel(m[1]);
        const values = { ...optionDefaults.secondary, ...initializer(config, m.index + m[0].length - 1).values };
        secondaryOptions[lastIdent(args[0])] = { secondPrefabVar: lastIdent(args[1]), type: lastIdent(args[2]), name: strings[args[3]] ?? lastIdent(args[3]), values };
    }

    // How the Rain projectiles get their damage (OnProjectileSpawned in the helper): the damage types copied from the staff, and the
    // conversion of the staff damage before that, if any
    let rainDamage = null;
    const spawned = helper.match(/OnProjectileSpawned\([^)]*\)\s*\{/);
    if (spawned) {
        const body = balanced(helper, spawned.index + spawned[0].length - 1).inner;
        const types = [...body.matchAll(/projectile\.m_damage\.m_(\w+)\s*=\s*(\w+)\.m_\w+/g)];
        const convertCall = body.match(/DamageHelper\.Convert\(\s*\w+,\s*(\w+)\)/);
        let rules = null;
        if (convertCall) {
            const arr = helper.match(new RegExp(`${convertCall[1]}\\s*=\\s*\\{([\\s\\S]*?)\\};`));
            rules = arr ? parseRules(arr[1]) : null;
            if (!arr) warn(helperFile, `conversion ${convertCall[1]} not found`);
        }
        rainDamage = { types: types.map(t => t[1]), conversion: rules ? { keepOthers: true, rules } : null };
    }

    // The secondary attacks of the definition
    const secondaries = {};
    for (const m of main.matchAll(/AddSecondaryAttack\(\s*"(\w+)",\s*([^,]+),\s*([^,)]+)(?:,\s*([^)]+))?\)/g)) {
        const wrapperVar = lastIdent(m[2]);
        const options = secondaryOptions[wrapperVar];
        if (!options) { warn(configFile, `no SecondaryAttackConfigOptions for ${m[1]} (${wrapperVar})`); continue; }
        const v = options.values;
        const entry = {
            name: options.name, type: options.type,
            cooldown: v.cooldown, useEitr: v.useEitr, eitrMultiplier: v.eitrMultiplier ?? null,
            damageMultiplier: v.damageMultiplier ?? null,
            count: v.minToSpawn != null ? ((v.minToSpawn + (v.maxToSpawn ?? v.minToSpawn)) / 2) : 1,
            conversion: conversions[options.secondPrefabVar] || null,
            // SecondaryAttackConfigOptions: the section is the name without apostrophes. Which entries exist depends on the options
            section: typeof options.name === 'string' ? options.name.replace(/'/g, '') : null,
            boundDamageMultiplier: v.damageMultiplier != null,
            boundSpawnCount: v.minToSpawn != null,
        };
        if (m[1] === 'Rain' && rainDamage) { entry.damageTypes = rainDamage.types; entry.conversion = rainDamage.conversion; }
        secondaries[m[1]] = entry;
    }

    // The extra config entries of Blood Magic (apparitions, Nova explosion, Soul Reaper, exhaustion): name = Config.Bind(..., "Label"), default.
    // The section is a string, a local string variable ("section") or the section of the secondary attack options bound in the same method
    const extras = {};
    for (const m of config.matchAll(/(\w+)\s*=\s*Config\.Bind\(new\s+ConfigDefinition\(([^,]+),\s*"([^"]+)"\),\s*(-?[\d.]+)[fF]?\s*,/g)) {
        const sectionExpr = m[2].trim();
        const before = config.slice(0, m.index);
        let section = null;
        const asLiteral = literal(sectionExpr);
        if (typeof asLiteral === 'string') section = asLiteral;
        else if (sectionExpr === 'options.sectionName') {
            const optionsMatch = [...before.matchAll(/new\s+SecondaryAttackConfigOptions\(([^)]*)\)/g)].pop();
            const nameArg = optionsMatch && splitTopLevel(optionsMatch[1])[3];
            section = nameArg ? (strings[nameArg] ?? null) : null;
        } else {
            const local = [...before.matchAll(new RegExp(`string\\s+${sectionExpr}\\s*=\\s*"([^"]+)"`, 'g'))].pop();
            section = local ? local[1] : null;
        }
        const isInt = new RegExp(`ConfigEntry<int>\\s+${m[1]}\\b`).test(config);
        extras[m[1]] = { section: section?.replace(/'/g, '') ?? null, label: m[3], value: parseFloat(m[4]), int: isInt };
        if (!section) warn(configFile, `the section of ${m[1]} was not found, it can not be applied to the game config`);
    }

    // Where each editable value of the page is in the game config: path -> [{ section, key, int }] (a value can set more than one entry)
    const configTargets = {};
    const addTarget = (path, section, key, int = false) => (configTargets[path] ||= []).push({ section, key, int });

    // The weapons, in the order of AddStaff
    const weapons = [];
    for (const m of main.matchAll(/\.AddStaff\(\s*prefabs\.(\w+),\s*PluginConfig\.(\w+),\s*(\d+),\s*(\d+)\)/g)) {
        const [, prefabVar, configVar, slots, tier] = m;
        const options = staffOptions[configVar];
        if (!options) { warn(configFile, `no StaffConfigOptions for ${configVar}`); continue; }
        const asset = assets[prefabVar];
        const prefabFile = asset && prefabFiles[asset];
        if (!asset) warn(mainFile, `no LoadAsset for prefabs.${prefabVar}`);
        else if (!prefabFile) warn(mainFile, `prefab ${asset}.prefab not found in the Unity project`);
        const prefab = prefabFile ? readItemPrefab(prefabFile) : null;
        // A projectile weapon flies its projectile with the gravity of that prefab
        let projectileGravity = null;
        if (prefab && prefab.attack.attackType === 2) {
            const projectileFile = prefab.attack.projectileGuid && prefabsByGuid[prefab.attack.projectileGuid];
            if (projectileFile) projectileGravity = readProjectileGravity(projectileFile);
            else warn(prefabFile, `the projectile of the attack (guid ${prefab.attack.projectileGuid}) was not found, its gravity is not read`);
        }
        weapons.push({
            id: asset || prefabVar,
            name: typeof options.name === 'string' ? options.name : configVar,
            configVar, slots: parseInt(slots, 10), tier: parseInt(tier, 10),
            stats: { ...weaponStats(options.values, prefab, configFile, configVar), projectileGravity },
            apparitionMultiplier: extras[`${configVar}ApparitionDamageMultiplier`]?.value ?? null,
        });

        // The game config entries of the weapon's editable values, only for the options the mod binds (StaffConfig.GenerateConfig).
        // The paths are the paths of the editable values on the page (FIELDS in index.html)
        const id = asset || prefabVar;
        const section = typeof options.name === 'string' ? options.name.replace(/'/g, '') : null;
        const has = key => typeof options.values[key] === 'number';
        if (section) {
            for (const t of DAMAGE_KEYS) {
                const cap = t.charAt(0).toUpperCase() + t.slice(1);
                if (has('damage' + cap)) addTarget(`${mod.key}/${id}/damages/${t}`, section, `Attack damage ${t}`);
                if (has('damage' + cap + 'PerLevel')) addTarget(`${mod.key}/${id}/perLevel/${t}`, section, `Attack damage ${t} per level`);
            }
            if (has('useEitr')) addTarget(`${mod.key}/${id}/eitr`, section, 'Attack eitr cost', true);
            if (has('attackStamina')) addTarget(`${mod.key}/${id}/stamina`, section, 'Attack stamina cost', true);
            if (has('projectileBurst')) addTarget(`${mod.key}/${id}/burstInterval`, section, 'Projectile burst');
            if (has('projectileVelocity')) addTarget(`${mod.key}/${id}/projectileVelocity`, section, 'Projectile velocity');
        }
        const apparition = extras[`${configVar}ApparitionDamageMultiplier`];
        if (apparition?.section) addTarget(`${mod.key}/${id}/apparitionMultiplier`, apparition.section, apparition.label, apparition.int);
    }
    if (weapons.length === 0) warn(mainFile, 'no AddStaff calls found');

    // The rune values, the cone, the secondary attacks and the Soul Reaper entries
    for (const [field, e] of Object.entries(imbuement)) addTarget(`${mod.key}/imbuement/${field}`, imbOptions.sectionName, e.label, e.int);
    if (cone?.section) {
        addTarget(`${mod.key}/cone/damageMultiplier`, cone.section, 'Damage multiplier');
        addTarget(`${mod.key}/cone/burstInterval`, cone.section, 'Burst interval');
        addTarget(`${mod.key}/cone/eitrMultiplier`, cone.section, 'Eitr cost multiplier');
    }
    for (const [rune, s] of Object.entries(secondaries)) {
        if (!s.section) continue;
        addTarget(`${mod.key}/secondary/${rune}/cooldown`, s.section, 'Secondary attack cooldown');
        if (s.eitrMultiplier != null) addTarget(`${mod.key}/secondary/${rune}/eitrMultiplier`, s.section, 'Eitr cost multiplier');
        else addTarget(`${mod.key}/secondary/${rune}/useEitr`, s.section, 'Secondary attack eitr cost', true);
        if (s.boundDamageMultiplier) addTarget(`${mod.key}/secondary/${rune}/damageMultiplier`, s.section, 'Damage multiplier');
        if (s.boundSpawnCount) {
            addTarget(`${mod.key}/secondary/${rune}/count`, s.section, 'Minimum to spawn', true);
            addTarget(`${mod.key}/secondary/${rune}/count`, s.section, 'Maximum to spawn', true);
        }
    }
    if (mod.key === 'BloodMagic') {
        for (const name of ['maxApparitions', 'maxApparitionsPerQuality', 'exhaustionPerApparition', 'exhaustionMax', 'novaDamageMultiplier']) {
            const e = extras[name];
            if (e?.section) addTarget(`${mod.key}/soulReaper/${name}`, e.section, e.label, e.int);
        }
    }

    const pluginGuid = (main.match(/PluginGUID\s*=\s*"([^"]+)"/) || [])[1];
    if (!pluginGuid) warn(mainFile, 'no PluginGUID found, the config file name is not known');

    const bm = name => extras[name]?.value ?? null;
    return {
        key: mod.key, label: mod.label,
        // The game config file of the mod (BepInEx names it after the plugin GUID) and where each editable value is in it
        configFile: pluginGuid ? `${pluginGuid}.cfg` : null,
        configTargets,
        physicalDamageType, allowedRunes: allowed, runeNames, mainAttackAnimations, cone, secondaries, imbuement,
        soulReaper: mod.key === 'BloodMagic' ? {
            maxApparitions: bm('maxApparitions'), maxApparitionsPerQuality: bm('maxApparitionsPerQuality'),
            exhaustionPerApparition: bm('exhaustionPerApparition'), exhaustionMax: bm('exhaustionMax'),
            novaDamageMultiplier: bm('novaDamageMultiplier'),
        } : null,
        weapons,
    };
}

function parseRules(text) {
    return [...text.matchAll(/new\s+DamageConversionRule\(\s*DamageKind\.(\w+),\s*DamageKind\.(\w+)(?:,\s*([\d.]+)[fF]?)?(?:,\s*(true|false))?\s*\)/g)]
        .map(m => ({ from: m[1].charAt(0).toLowerCase() + m[1].slice(1), to: m[2].toLowerCase(), ratio: m[3] ? parseFloat(m[3]) : 1, copy: m[4] === 'true' }));
}

// The stats of a weapon: the config value where the mod gives one (it replaces the prefab value), otherwise the prefab value
function weaponStats(options, prefab, configFile, configVar) {
    const damages = {}, perLevel = {};
    for (const key of DAMAGE_KEYS) {
        const cap = key.charAt(0).toUpperCase() + key.slice(1);
        const configValue = options['damage' + cap];
        const configPerLevel = options['damage' + cap + 'PerLevel'];
        damages[key] = typeof configValue === 'number' ? configValue : (prefab?.damages[key] ?? 0);
        perLevel[key] = typeof configPerLevel === 'number' ? configPerLevel : (prefab?.damagesPerLevel[key] ?? 0);
    }
    const pick = (configKey, prefabValue, label) => {
        if (typeof options[configKey] === 'number') return options[configKey];
        if (prefabValue == null) warn(configFile, `${configVar}: no ${label} in the config or the prefab`);
        return prefabValue ?? 0;
    };
    const attack = prefab?.attack ?? {};
    return {
        damages, perLevel,
        maxQuality: pick('maxQuality', prefab?.maxQuality, 'max quality'),
        eitr: pick('useEitr', attack.attackEitr, 'eitr cost'),
        stamina: pick('attackStamina', attack.attackStamina, 'stamina cost'),
        burstInterval: pick('projectileBurst', attack.burstInterval, 'burst interval'),
        skillType: prefab?.skillType ?? null,
        attackType: attack.attackType ?? null,
        animation: attack.animation ?? '',
        chainLevels: attack.chainLevels ?? 0,
        projectiles: attack.projectiles ?? 1,
        projectileBursts: attack.projectileBursts ?? 1,
        damageMultiplier: attack.damageMultiplier ?? 1,
        // Only a projectile attack has a speed, the config value replaces the one of the prefab
        projectileVelocity: attack.attackType === 2 ? pick('projectileVelocity', attack.projectileVelocity, 'projectile velocity') : null,
    };
}

// ------------------------------------------------------------------------------------------------------------------------------- main

const runeIds = readRuneIds();
const runes = readRunes(runeIds);
const optionDefaults = readOptionDefaults();
const imbuementEntries = readImbuementEntries();
const mods = MODS.map(mod => readMod(mod, runeIds, optionDefaults, imbuementEntries));

// The time of an attack that is not timed by bursts, per animation. The game code does not hold the length of the animations, so they
// were measured in-game (2026-11-15, without the Attack Speed rune) by logging the start and the end of every attack: the time between
// two attacks is the time the attack runs, there is no extra delay. staff_fireball is the average of its two alternating casts (0.86 s
// and 0.78 s), a melee animation is the time of its whole chain (battleaxe_attack 1.46 + 0.78 + 1.12 s, greatsword 0.82 + 0.68 + 1.54 s)
const MEASURED_SECONDS = { staff_fireball: 0.82, battleaxe_attack: 3.36, greatsword: 3.04 };
const animations = {};
const animationTime = name => {
    if (!(name in MEASURED_SECONDS)) warnings.push(`generate.mjs: no measured time for the animation '${name}', it uses a placeholder of 1 s`);
    return MEASURED_SECONDS[name] ?? 1.0;
};
for (const mod of mods) {
    for (const w of mod.weapons) if (w.stats.projectileBursts <= 1 && w.stats.animation && !(w.stats.animation in animations)) animations[w.stats.animation] = animationTime(w.stats.animation);
    for (const a of Object.values(mod.mainAttackAnimations)) if (!(a.animation in animations)) animations[a.animation] = animationTime(a.animation);
}

// The damage over time of the game. The durations and intervals are values of the game's status effect assets, not of its code, so they
// were read from the assets in-game (2026-11-15). The fixed step is Unity's default: the game does not set it in code
const STATUS_EFFECTS = {
    fixedStep: 0.02,
    burning: { ttl: 5, interval: 1 },
    spirit: { ttl: 3, interval: 0.5 },
    poison: { interval: 1, baseTTL: 1, ttlPerDamage: 1, ttlPower: 0.5 },
};

// How many times the page replays each bar with random skill rolls, the results are averaged
const REPLAYS = 50;

const data = { generated: new Date().toISOString(), runes, mods, animations, statusEffects: STATUS_EFFECTS, replays: REPLAYS, warnings };
const json = JSON.stringify(data, null, 1).replace(/</g, '\\u003c');

const html = read(htmlPath);
const begin = '<!-- DATA:BEGIN -->', end = '<!-- DATA:END -->';
const b = html.indexOf(begin), e = html.indexOf(end);
if (b < 0 || e < b) throw new Error(`index.html has no ${begin} ... ${end} block`);
fs.writeFileSync(htmlPath, html.slice(0, b + begin.length) + `\n<script type="application/json" id="dps-data">\n${json}\n</script>\n` + html.slice(e));

const weaponCount = mods.reduce((n, m) => n + m.weapons.length, 0);
console.log(`Wrote ${weaponCount} weapons from ${mods.length} mods and ${runes.length} runes into ${path.relative(root, htmlPath)}`);
for (const mod of mods) console.log(`  ${mod.label}: ${mod.weapons.map(w => w.name).join(', ')}`);
if (warnings.length) {
    console.warn(`\n${warnings.length} warning(s):`);
    for (const w of warnings) console.warn('  ' + w);
} else {
    console.log('No warnings');
}
