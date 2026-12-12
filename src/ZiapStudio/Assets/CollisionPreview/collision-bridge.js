/* Read-only source bridge. Declared geometry and native runtime captures stay distinct. */
(function (root, factory) {
    const api = factory();
    if (typeof module === 'object' && module.exports) module.exports = api;
    root.ZiapCollisionBridge = api;
})(globalThis, function () {
    'use strict';
    const finite = value => Number.isFinite(Number(value));
    const leaf = name => name.replace(/\\/g, '/').split('/').pop();
    function decode(value) {
        if (typeof value === 'string') { try { return decode(JSON.parse(value)); } catch { return value; } }
        if (Array.isArray(value)) return value.map(decode);
        if (value && typeof value === 'object') return Object.fromEntries(Object.entries(value).map(([k, v]) => [k, decode(v)]));
        return value;
    }
    function registration(plugins, name) { return plugins.find(p => p.active && leaf(p.name) === name); }
    function setting(plugin, key, fallback) { return plugin && key in plugin.parameters ? decode(plugin.parameters[key]) : fallback; }
    function csv(text) {
        if (typeof text !== 'string') return null;
        const values = text.trim().split(',');
        if (!['c', 'circle', 'b', 'box'].includes(values[0])) return null;
        const circle = ['c', 'circle'].includes(values[0]);
        if (values.length !== (circle ? 4 : 5) || !values.slice(1).every(v => v.trim() && finite(v))) return null;
        const config = { type: circle ? 'c' : 'b', dx: +values[1], dy: +values[2] };
        if (circle) config.radius = +values[3]; else { config.width = +values[3]; config.height = +values[4]; }
        return validConfig(config) ? config : null;
    }
    function parameterConfig(value) {
        if (!value || typeof value !== 'object') return null;
        const config = Object.fromEntries(Object.entries(value).map(([k, v]) => [k.split(':')[0], v]));
        return validConfig(config) ? config : null;
    }
    function validConfig(c) {
        return c && ['c', 'circle', 'b', 'box'].includes(c.type) && finite(c.dx ?? 0) && finite(c.dy ?? 0) &&
            (['c', 'circle'].includes(c.type) ? finite(c.radius) && +c.radius > 0 : finite(c.width) && +c.width > 0 && finite(c.height) && +c.height > 0);
    }
    function shape(config, x, y, tw, th) {
        if (!validConfig(config)) return null;
        const fx = (x + .5) * tw, fy = (y + 1) * th;
        return ['c', 'circle'].includes(config.type)
            ? { type: 'circle', x: fx + +(config.dx || 0), y: fy - th / 2 + +(config.dy || 0), radius: +config.radius }
            : { type: 'box', x: fx - +config.width / 2 + +(config.dx || 0), y: fy - +config.height + +(config.dy || 0), width: +config.width, height: +config.height };
    }
    function contains(s, x, y) {
        return s && (s.type === 'circle' ? Math.hypot(x - s.x, y - s.y) <= s.radius : x >= s.x && y >= s.y && x <= s.x + s.width && y <= s.y + s.height);
    }
    const comments = page => (page?.list || []).flatMap((c, i) => [108, 408].includes(c?.code) ? [{ text: String(c.parameters?.[0] || ''), index: i }] : []);
    function comment(page, code) {
        const line = comments(page).find(c => c.text.includes(code));
        return line ? { value: line.text.split(':')[1]?.trim() || '', raw: line.text, index: line.index } : null;
    }
    function meta(note, key) { return String(note || '').match(new RegExp('<' + key + ':([^>]+)>'))?.[1]; }
    function yepConfig(event, page, tw, th) {
        const result = { up: 0, down: 0, left: 0, right: 0 };
        const apply = text => { for (const [direction, name] of [['up', '(?:Height|Up)'], ['down', 'Down'], ['left', 'Left'], ['right', 'Right']]) {
            const m = String(text).match(new RegExp('<Hitbox ' + name + ': (\\d+)>', 'i')); if (m) result[direction] = +m[1];
        } };
        apply(event.note); comments(page).forEach(c => apply(c.text));
        if (!Object.values(result).some(v => v > 0)) return null;
        return { type: 'b', width: (result.left + result.right + 1) * tw,
            height: (result.up + result.down + 1) * th, dx: (result.right - result.left) * tw / 2, dy: result.down * th, extensions: result };
    }
    function firstDecision(stack, flags, bit) {
        for (const item of stack) {
            const flag = flags[item.tileId] || 0;
            if (flag & 16) continue;
            if ((flag & bit) === 0) return { ...item, flag, pass: true };
            if ((flag & bit) === bit) return { ...item, flag, pass: false };
        }
        return { pass: false, flag: null, tileId: null, source: 'Nessun tile determinante' };
    }
    function build({ mapId, map, gameMap, plugins, actor, actorPosition, actorProfiles = {}, tilesetCollisions = null, skill, enhancer = { collisions: [], layers: [] } }) {
        const tw = gameMap.tileWidth(), th = gameMap.tileHeight(), flags = gameMap.tilesetFlags();
        const grid = registration(plugins, 'Alpha_ABSZ_Ext_GridFreeMovement');
        const abs = registration(plugins, 'Alpha_ABSZ');
        const yep = registration(plugins, 'YEP_EventHitboxResize');
        const yepBridge = grid && yep && registration(plugins, 'ZDP_YEPHitbox_GridFreeCompat');
        const mapEnhancer = registration(plugins, 'PKD_MapEnhancer');
        const fusionBridge = registration(plugins,'ZDP_FusionCollisions');
        const records = [], cells = [], diagnostics = [], groups = new Map();
        const pixelResolver=globalThis.FHD?.FusionCollisions;
        if(tilesetCollisions){if(!pixelResolver)throw Error('Resolver Pixel-Free non disponibile.');pixelResolver.validateTilesets(tilesetCollisions);
            if(tilesetCollisions.tileSize!==tw||tw!==th)throw Error('Misura tile Pixel-Free diversa dalla mappa.');
            for(const[id,set]of Object.entries(tilesetCollisions.tilesets))if(globalThis.$dataTilesets?.[id]&&JSON.stringify(set.sourceNames)!==JSON.stringify(globalThis.$dataTilesets[id].tilesetNames))throw Error('Fogli del tileset '+id+' cambiati: riallinea Pixel-Free.');}
        const pixelProtected=new Set((map.events||[]).filter(e=>e&&(/<FusionPuzzle\s*:/i.test(e.note||'')||(e.pages||[]).some(p=>p.image?.tileId>0||(p.list||[]).some(c=>[108,408].includes(c.code)&&/<FusionPuzzle\s*:/i.test(c.parameters?.[0]||''))))).map(e=>`${e.x},${e.y}`));
        const mapPath = `data/Map${String(mapId).padStart(3, '0')}.json`;
        const defaults = {
            movement: parameterConfig(setting(grid, 'eventDefaultColliderConfig:struct', { type: 'c', dx: 0, dy: 4, radius: 14 })),
            interaction: parameterConfig(setting(grid, 'eventDefaultInteractionColliderConfig:struct', { type: 'c', dx: 0, dy: 8, radius: 30 })),
            actor: parameterConfig(setting(grid, 'actorDefaultColliderConfig:struct', { type: 'c', dx: 0, dy: 12, radius: 10 })),
            enemyHit: parameterConfig(setting(abs, 'enemyDefaultHitBoxConfig:struct', { type: 'b', dx: 0, dy: -4, width: 36, height: 42 })),
            actorHit: parameterConfig(setting(abs, 'actorDefaultHitBoxConfig:struct', { type: 'b', dx: 0, dy: -4, width: 36, height: 42 })),
        };
        const pluginSource = (p, key) => ({ file: 'js/plugins.js', pointer: `/$plugins/${p?.order ?? '?'}/parameters/${key}`, plugin: p?.name || '', raw: p?.parameters?.[key] || '', kind: 'parameter' });
        const restrictMovementRegions = setting(grid, 'noMovementPassRegionIds:intA', []);
        const restrictMovementTerrain = setting(grid, 'noMovementPassTerrainTags:intA', []);
        const restrictProjectileRegions = setting(abs, 'noProjectilesPassRegionIds:intA', []);
        const restrictProjectileTerrain = setting(abs, 'noProjectilesPassTerrainTags:intA', []);
        const restrictVisionRegions = setting(abs, 'enemies_noPassVision:intA', []);
        const restrictVisionTerrain = setting(abs, 'enemies_noPassVision2:intA', []);
        const skillList = name => {
            const value = String(skill?.note || '').match(new RegExp('^\\s*' + name + '\\s*:\\s*(.+)$', 'm'))?.[1];
            if (!value) return [];
            const decoded = decode(value);
            const values = Array.isArray(decoded) ? decoded : String(decoded).split(',').map(s => s.trim());
            if (!values.every(finite)) { diagnostics.push(`Abilità #${skill.id}: ${name} dinamico o non interpretabile.`); return []; }
            return values.map(Number);
        };
        const skillRegions = skillList('noPassRegions'), skillTerrains = skillList('noPassTerrains');
        function addCellGroup(channel, key, title, source, cell) {
            const id = channel + ':' + key;
            if (!groups.has(id)) { const record = { id, channel, title, source, certainty: 'configuration', active: true, cells: [], shape: null }; groups.set(id, record); records.push(record); }
            groups.get(id).cells.push({ x: cell.x, y: cell.y });
        }
        function stackAt(x, y) {
            const reference = tileId => globalThis.FHD?.FusionMaps?.reference(tileId) || {tileId,localTileId:tileId,tilesetId:gameMap.tilesetId()};
            const tileEvents = gameMap.tileEventsXy(x, y).map(ev => ({ ...reference(ev.tileId()), source: 'eventTile', eventId: ev.eventId(), pageIndex: ev._pageIndex,
                file: mapPath, pointer: `/events/${ev.eventId()}/pages/${ev._pageIndex}/image/tileId` }));
            return tileEvents.concat([3, 2, 1, 0].map(layer => ({ ...reference(gameMap.tileId(x, y, layer)), source: 'mapLayer', layer,
                file: mapPath, pointer: `/data/${(layer * map.height + y) * map.width + x}` })));
        }
        for (let y = 0; y < map.height; y++) for (let x = 0; x < map.width; x++) {
            const stack = stackAt(x, y), decisions = [1, 2, 4, 8].map(bit => firstDecision(stack, flags, bit));
            const pixel=tilesetCollisions?pixelResolver.resolveTileCell(tilesetCollisions,stack,flags,pixelProtected.has(`${x},${y}`)):null;
            const nativeMask = decisions.reduce((n, d, i) => n | (d.pass ? 0 : (1 << i)), 0);
            const region = gameMap.regionId(x, y), terrain = gameMap.terrainTag(x, y);
            const cell = { x, y, nativeMask, region, terrain, gridBlocked: false, projectile: false, vision: false };
            if (nativeMask) {
                const d = decisions.find(d => !d.pass);
                addCellGroup('native', `${d.tileId}:${d.source}:${d.eventId ?? ''}`, `Tile ${d.localTileId ?? '?'} · tileset #${d.tilesetId ?? gameMap.tilesetId()}${d.eventId ? ' · evento #' + d.eventId : ''}`,
                    { file: 'data/Tilesets.json', pointer: `/${d.tilesetId ?? gameMap.tilesetId()}/flags/${d.localTileId ?? d.tileId}`, mapFile: mapPath, kind: d.source, raw: d.flag }, cell);
            }
            if (grid && abs) {
                const regionBlock = restrictMovementRegions.includes(region), terrainBlock = restrictMovementTerrain.includes(terrain);
                cell.gridBlocked = regionBlock || terrainBlock || !(fusionBridge?[1,2,4,8]:[2,4,6,8]).every(bit => firstDecision(stack, flags, bit).pass);
                if(pixel?.customMovement)cell.gridBlocked=regionBlock||terrainBlock||pixel.movementMask!==0;
                if (cell.gridBlocked) addCellGroup('grid', regionBlock ? `region:${region}` : terrainBlock ? `terrain:${terrain}` : 'passage',
                    regionBlock ? `Regione ${region} vietata al movimento` : terrainBlock ? `Terrain ${terrain} vietato al movimento` : 'Terreno generato da Grid Free',
                    regionBlock || terrainBlock ? pluginSource(grid, regionBlock ? 'noMovementPassRegionIds:intA' : 'noMovementPassTerrainTags:intA') :
                        { file: fusionBridge?.sourcePath||grid.sourcePath, kind: 'derived', raw: `checkPassage: maschere ${fusionBridge?'1,2,4,8 (bridge Fusion)':'2,4,6,8'} → cella piena`, mapFile: mapPath }, cell);
            }
            if(pixel&&fusionBridge)for(const r of pixel.shapes){
                const channel=({movement:'grid',projectiles:'projectile',vision:'vision'})[r.channel];
                records.push({id:`tileset:${x}:${y}:${r.layer}:${r.channel}:${r.index}`,channel,title:`Pixel-Free · tileset #${r.tilesetId} · tile ${r.tileId}`,
                    shape:{...r.shape,x:r.shape.x+x*tw,y:r.shape.y+y*th},groundCell:{x,y},active:true,certainty:'configuration',
                    source:{file:'data/fusion/tileset-collisions.json',pointer:`/tilesets/${r.tilesetId}/tiles/${r.tileId}/${r.channel}/shapes/${r.index}`,kind:'tileset',raw:r.shape},reason:'Geometria condivisa del tileset; gli altri strati e vincoli conservano il proprio contributo.'});
            }
            if (abs) {
                const projectileGlobal = restrictProjectileRegions.includes(region) || restrictProjectileTerrain.includes(terrain);
                const projectileSkill = skillRegions.includes(region) || skillTerrains.includes(terrain);
                cell.projectile = projectileGlobal || projectileSkill;
                if (projectileGlobal) addCellGroup('projectile', 'global', 'Ostacoli proiettili · parametri Alpha ABS', pluginSource(abs, restrictProjectileRegions.includes(region) ? 'noProjectilesPassRegionIds:intA' : 'noProjectilesPassTerrainTags:intA'), cell);
                if (projectileSkill) addCellGroup('projectile', `skill:${skill.id}`, `Ostacoli dell'abilità #${skill.id} · ${skill.name}`,
                    { file: 'data/Skills.json', pointer: `/${skill.id}/note`, kind: 'skill', raw: skill.note }, cell);
                cell.vision = restrictVisionRegions.includes(region) || restrictVisionTerrain.includes(terrain);
                if (cell.vision) addCellGroup('vision', restrictVisionRegions.includes(region) ? `region:${region}` : `terrain:${terrain}`, 'Ostacoli visione · parametri Alpha ABS',
                    pluginSource(abs, restrictVisionRegions.includes(region) ? 'enemies_noPassVision:intA' : 'enemies_noPassVision2:intA'), cell);
            }
            cells.push(cell);
        }
        function addShape(id, channel, title, config, owner, source, active = true, reason = '') {
            const s = config ? shape(config, owner.x, owner.y, tw, th) : null;
            records.push({ id, channel, title, config, shape: s, owner, source, active, reason, certainty: 'configuration' });
        }
        const events = [];
        for (const event of gameMap.events()) {
            const raw = event.event(), page = event.page(), pi = event._pageIndex;
            const owner = { eventId: event.eventId(), pageIndex: pi, x: event.x, y: event.y };
            const evTitle = `#${owner.eventId} · ${raw.name || 'Evento'}`;
            const source = (c, kind = 'comment') => ({ file: mapPath, pointer: `/events/${owner.eventId}/pages/${pi}/list/${c.index}/parameters/0`, raw: c.raw, kind });
            const isAbs = !!abs && comments(page).some(c => /<ABS:\s*\d+/i.test(c.text));
            const runnable = page?.list?.some(c => ![0, 108, 408].includes(c.code));
            events.push({ id: owner.eventId, name: raw.name, pageIndex: pi, pages: raw.pages.map((p, index) => ({ index, conditions: p.conditions, priorityType: p.priorityType, through: p.through, trigger: p.trigger })), x: event.x, y: event.y, isAbs });
            if (!page) continue;
            const physical = comment(page, 'aCollider'), interaction = comment(page, 'aInteractionArea');
            const expanded = yepBridge && !isAbs ? yepConfig(raw, page, tw, th) : null;
            const yepSource = { file: mapPath, pointer: `/events/${owner.eventId}/note`, kind: 'yep', raw: [raw.note, ...comments(page).map(c => c.text)].filter(t => /Hitbox /i.test(t)).join('\n'), plugin: yepBridge?.name };
            if ((!grid || !abs) && page.priorityType === 1) {
                const nativeExpanded = yep ? yepConfig(raw, page, tw, th) : null;
                addShape(`event:${owner.eventId}:native-body`, nativeExpanded ? 'yep' : 'body', evTitle,
                    nativeExpanded || { type: 'b', width: tw, height: th, dx: 0, dy: 0 }, owner,
                    nativeExpanded ? yepSource : { file: mapPath, pointer: `/events/${owner.eventId}/pages/${pi}`, kind: 'native-event', raw: { priorityType: page.priorityType, through: page.through } },
                    !page.through, page.through ? 'Through attivo' : 'Occupazione nativa MZ');
            }
            if (grid && abs) {
                const canDefault = isAbs ? setting(grid, 'enemiesShouldHaveDefaultCollider:bool', false) : page.priorityType === 1;
                if (physical) {
                    const c = physical.value === 'none' ? null : csv(physical.value);
                    addShape(`event:${owner.eventId}:body`, 'body', evTitle, c, owner, source(physical), !!c && !page.through, physical.value === 'none' ? 'Dichiarato none' : !c ? 'Formato nativo non valido' : page.through ? 'Through attivo' : '');
                } else if (expanded && page.priorityType === 1) addShape(`event:${owner.eventId}:body`, 'yep', evTitle, expanded, owner, yepSource, !page.through, page.through ? 'Through attivo' : '');
                else if (canDefault) addShape(`event:${owner.eventId}:body`, 'body', evTitle, defaults.movement, owner, pluginSource(grid, 'eventDefaultColliderConfig:struct'), !page.through, page.through ? 'Through attivo' : '');
                else if (isAbs) addShape(`event:${owner.eventId}:body`, 'body', evTitle, null, owner, pluginSource(grid, 'enemiesShouldHaveDefaultCollider:bool'), false, 'Nessun corpo fisico automatico per i battler ABS');
                if (interaction) {
                    const c = interaction.value === 'none' ? null : csv(interaction.value);
                    addShape(`event:${owner.eventId}:interaction`, 'interaction', evTitle, c, owner, source(interaction), !!c, interaction.value === 'none' ? 'Dichiarato none' : !c ? 'Formato nativo non valido' : '');
                } else if (expanded && page.trigger < 3 && runnable) addShape(`event:${owner.eventId}:interaction`, 'interaction', evTitle + ' · YEP', expanded, owner, yepSource);
                else if (!isAbs && page.trigger < 3 && runnable) addShape(`event:${owner.eventId}:interaction`, 'interaction', evTitle, defaults.interaction, owner, pluginSource(grid, 'eventDefaultInteractionColliderConfig:struct'));
            }
            if (abs) {
                const hit = comments(page).filter(c => c.text.includes('aHitbox'));
                if (hit.length) for (const [index, c] of hit.entries()) {
                    const value = c.text.split(':')[1]?.trim();
                    const config = csv(value || '');
                    addShape(`event:${owner.eventId}:hit:${index}`, 'hurtbox', evTitle, config, owner, source({ ...c, raw: c.text }), !!config, value === 'none' ? 'Dichiarato none' : !config ? 'Formato nativo non valido' : '');
                }
                else if (isAbs && page.priorityType === 1) addShape(`event:${owner.eventId}:hit:0`, 'hurtbox', evTitle, defaults.enemyHit, owner, pluginSource(abs, 'enemyDefaultHitBoxConfig:struct'));
                for (const c of comments(page).filter(c => /blockProjectiles|vectorBlock/.test(c.text))) addShape(`event:${owner.eventId}:projectile-rule:${c.index}`, 'projectile', evTitle + ' · filtro evento', null, owner, source({ ...c, raw: c.text }), false, 'Filtro sul contatto: richiede una hitbox candidata');
            }
        }
        if (actor) {
            const owner = { actorId: actor.id, x: actorPosition.x, y: actorPosition.y };
            if (!grid || !abs) addShape(`actor:${actor.id}:native-body`, 'player', `Attore #${actor.id} · occupazione MZ`,
                { type: 'b', width: tw, height: th, dx: 0, dy: 0 }, owner,
                { file: 'js/rmmz_objects.js', kind: 'native', raw: 'canPass: casella di destinazione, passaggio di origine/arrivo, eventi e veicoli' });
            for (const [channel, tag, plugin, key, fallback] of [['player', 'aCollider', grid, 'actorDefaultColliderConfig:struct', defaults.actor], ['hurtbox', 'aHitbox', abs, 'actorDefaultHitBoxConfig:struct', defaults.actorHit]]) {
                if (!plugin || !abs) continue;
                const custom = tag === 'aCollider' && actorProfiles?.[actor.id]?.body;
                const value = meta(actor.note, tag), config = custom || (value ? csv(value) : fallback);
                addShape(`actor:${actor.id}:${tag}`, channel, `Attore #${actor.id} · ${actor.name}`, config, owner,
                    custom ? {file:'.ziap/collisions.draft.json',pointer:`/actors/${actor.id}/body`,kind:'actor-profile',raw:custom} : value ? { file: 'data/Actors.json', pointer: `/${actor.id}/note`, kind: 'actor', raw: `<${tag}:${value}>` } : pluginSource(plugin, key), !!config, !custom && value === 'none' ? 'Dichiarato none' : !config ? 'Configurazione non valida' : '');
            }
        }
        if (mapEnhancer) for (const [i, c] of (enhancer.collisions || []).entries()) if (+c.mapId === mapId) {
            const layer = (enhancer.layers || []).find(l => +l.mapId === mapId && +l.layerIndex === +c.layerIndex);
            const condition = String(layer?.condition || '').trim();
            records.push({ id: `enhancer:${i}`, channel: 'enhancer', title: `MapEnhancer · layer ${c.layerIndex}`, active: condition ? null : true,
                certainty: condition ? 'unresolved' : 'configuration', reason: condition ? 'Condizione script non eseguita: ' + condition : 'Influenza isPassable MZ; il terreno Grid Free non la include automaticamente',
                shape: { type: 'box', x: c.position.x * tw, y: c.position.y * th, width: tw, height: th },
                source: { file: 'data/PKD_MapEnhancer/CollisionsDatabase.json', pointer: `/${i}`, raw: c, kind: 'enhancer' } });
        }
        if (grid && abs && !fusionBridge) diagnostics.push('Grid Free senza bridge Fusion: il terreno usa le maschere 2,4,6,8; i bordi direzionali MZ possono dare un risultato diverso.');
        if (mapEnhancer) diagnostics.push(fusionBridge?'Il bridge Fusion include nel movimento Grid Free le celle MapEnhancer dei layer visibili. Le condizioni script richiedono una verifica runtime.':'Le celle MapEnhancer sono mostrate separatamente: non sono automaticamente ostacoli del movimento Grid Free.');
        if (yep && grid && !yepBridge) diagnostics.push('Hitbox YEP attive senza il bridge Grid Free: le estensioni native non equivalgono a corpi SAT.');
        if ((map.events || []).some(e => e?.pages?.some(p => p.list?.some(c => [355, 655, 357, 205, 111].includes(c.code))))) diagnostics.push('Eventi, script, comandi plugin e rotte non sono eseguiti. Le posizioni e le collisioni dinamiche richiedono una cattura dal gioco.');
        return { mapId, width: map.width, height: map.height, tw, th, tilesetId: gameMap.tilesetId(), records, cells, events, diagnostics,
            inspectCell(x, y) { const cell = cells[y * map.width + x]; return cell ? { ...cell, stack: stackAt(x, y).map(s => ({ ...s, flag: flags[s.tileId] || 0 })),
                decisions: [1, 2, 4, 8].map(bit => ({ bit, ...firstDecision(stackAt(x, y), flags, bit) })) } : null; } };
    }
    function captureRuntime(env = globalThis) {
        if (!env.$gameMap || !env.$dataMap) throw new Error('Apri una mappa nel gioco prima della cattura.');
        const tw = env.$gameMap.tileWidth(), th = env.$gameMap.tileHeight(), records = [];
        function record(collider, id, channel, owner) {
            if (!collider) return;
            const circle = collider.isCircle();
            const localId=collider._ziapCollisionId;
            records.push({ id, channel, title: localId ? `Collisione locale · ${localId}` : owner.eventId ? `Evento #${owner.eventId}` : channel==='grid'?'Terreno movimento':channel==='projectile'?'Terreno proiettili':'Giocatore', owner, active: true, certainty: 'runtime',
                shape: circle ? { type: 'circle', x: collider.x() * tw + tw / 2, y: collider.y() * th + th, radius: collider.config.radius * tw } :
                    { type: 'box', x: collider.x() * tw + tw / 2, y: collider.y() * th + th, width: collider.config.width * tw, height: collider.config.height * th },
                source: { kind: 'runtime', file: localId?'data/fusion/collisions.json':'Runtime completo', raw: { config: collider.config, dx: collider.dx, dy: collider.dy, ...(localId?{shapeId:localId}: {}) }, pointer: id } });
        }
        const actors = [env.$gamePlayer, ...env.$gameMap.events()].filter(Boolean);
        for (const character of actors) {
            const owner = { ...(character === env.$gamePlayer ? { actorId: env.$gameParty?.leader?.()?.actorId?.() } : { eventId: character.eventId(), pageIndex: character._pageIndex }), x: character._realX, y: character._realY };
            const id = owner.eventId ? 'event:' + owner.eventId : 'player';
            record(env.AACharCollider?.getFor(character), id + ':body', character === env.$gamePlayer ? 'player' : 'body', owner);
            if (character !== env.$gamePlayer && character.isThrough?.() && records.at(-1)?.id === id + ':body') {
                records.at(-1).active = false; records.at(-1).reason = 'Through attivo: escluso dagli ostacoli dinamici';
            }
            if (owner.eventId) record(env.AACharInteractionArea?.getFor(character), id + ':interaction', 'interaction', owner);
            for (const [i, c] of (env.AAHitBox?.getFor(character) || []).entries()) record(c, id + ':hit:' + i, 'hurtbox', owner);
        }
        for (const [i, c] of (env.AAMapCollisionsManager?.getTilemapColliders() || []).entries()) record(c, 'terrain:' + i, 'grid', {});
        for (const [i, c] of (env.AAMapProjectilesCollisionsManager?.getTilemapCollidersForProjectiles() || []).entries()) record(c, 'projectile-terrain:' + i, 'projectile', {});
        const published = env.FHD?.FusionCollisions && env.$dataFusionCollisions?.maps?.[env.$gameMap.mapId()]?.variants?.[env.$gameMap.tilesetId()];
        for (const [i, s] of (published?.shapes || []).entries()) if (s.channels.includes('vision')) records.push({
            id:'local-vision:'+s.id,channel:'vision',title:s.label||s.id,owner:{},active:true,certainty:'runtime',
            shape:s.shape.type==='circle'?{...s.shape}:{...s.shape,type:'box'},
            source:{kind:'runtime',file:'data/fusion/collisions.json',pointer:`/maps/${env.$gameMap.mapId()}/variants/${env.$gameMap.tilesetId()}/shapes/${i}`,raw:s}
        });
        const sourceHashes = {};
        try {
            const nodeRequire = env.require || (typeof require === 'function' ? require : null);
            if (nodeRequire) {
                const fs = nodeRequire('node:fs'), crypto = nodeRequire('node:crypto'), path = nodeRequire('node:path');
                const mapFile = `data/Map${String(env.$gameMap.mapId()).padStart(3, '0')}.json`;
                const runtimeRoot = [env.nw?.App?.startPath, nodeRequire('node:process').cwd()].find(dir => dir && fs.existsSync(path.join(dir, mapFile)));
                for (const file of [mapFile, 'js/plugins.js', ...(env.FHD?.FusionCollisions ? ['data/fusion/collisions.json'] : [])]) {
                    const target = env.location?.protocol === 'file:' ? new URL(file, env.location.href) : runtimeRoot ? path.join(runtimeRoot, file) : null;
                    if (target) sourceHashes[file] = crypto.createHash('sha256').update(fs.readFileSync(target)).digest('hex').toUpperCase();
                }
            }
        } catch { /* A capture can still be inspected when the runtime has no filesystem access. */ }
        return { schema: 'ziap.collision-snapshot/v1', mapId: env.$gameMap.mapId(), width: env.$gameMap.width(), height: env.$gameMap.height(), tw, th,
            tilesetId: env.$gameMap.tilesetId(), capturedAt: new Date().toISOString(), sourceHashes, records };
    }
    function validateSnapshot(value, mapId, map, expectedHashes = {}) {
        if (value?.schema !== 'ziap.collision-snapshot/v1' || value.mapId !== mapId || value.width !== map.width || value.height !== map.height ||
            !Number.isFinite(value.tw) || !Number.isFinite(value.th) || value.tw <= 0 || value.th <= 0 || !Array.isArray(value.records) || value.records.length > 200000) throw new Error('Cattura non compatibile con questa mappa.');
        const ids = new Set();
        for (const [file, hash] of Object.entries(value.sourceHashes || {})) if (expectedHashes[file] && String(hash).toUpperCase() !== expectedHashes[file].toUpperCase())
            throw new Error('La sorgente della cattura è diversa dal progetto: ' + file);
        for (const r of value.records) {
            const s = r.shape;
            if (typeof r.id !== 'string' || !r.id || ids.has(r.id) || !['native', 'grid', 'body', 'yep', 'interaction', 'hurtbox', 'projectile', 'vision', 'enhancer', 'player'].includes(r.channel) || !s ||
                !Number.isFinite(s.x) || !Number.isFinite(s.y) || !(s.type === 'circle' ? Number.isFinite(s.radius) && s.radius > 0 : s.type === 'box' && Number.isFinite(s.width) && Number.isFinite(s.height) && s.width > 0 && s.height > 0)) throw new Error('Geometrie non valide nella cattura.');
            ids.add(r.id);
        }
        return value;
    }
    function actorBodyConfig(actor,plugins){
        return csv(meta(actor?.note,'aCollider')||'')||parameterConfig(setting(registration(plugins,'Alpha_ABSZ_Ext_GridFreeMovement'),'actorDefaultColliderConfig:struct',{}))||{type:'c',radius:10,dx:0,dy:12};
    }
    return { build, csv, shape, contains, decode, registration, yepConfig, firstDecision, captureRuntime, validateSnapshot, actorBodyConfig };
});
