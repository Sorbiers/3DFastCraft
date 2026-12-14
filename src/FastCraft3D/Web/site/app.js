// The page round the view: what the server says is shown, and what is clicked is asked of the
// server. Nothing is worked out here that the server knows - this end only draws.
import { View, THREE } from './scene.js';
import { Gizmo, placing, matrixOf } from './gizmo.js';
import { ToolForm } from './panel.js';
import { SketchPad } from './sketch.js';
import { Projects, Library, titleOf, folderOf } from './pages.js';
import { $, element, icon } from './elements.js';

// `needs` is how many objects have to be selected, and `only` that it is not more than that.
const shape = name => ({ label: name, icon: name, run: 'insert', arg: name });
const tool = (label, iconName, run, needs = 1, more = {}) => ({ label, icon: iconName, run, needs, ...more });
const one = { only: true };
const LOOKS = { classic: {
  Insert: [{ label: 'Add', icon: 'Plus', act: () => $('file').click() }, tool('Custom', 'Custom', 'custom', 0),
    ...['Cube', 'Cylinder', 'Pyramid', 'Cone', 'Sphere', 'Hexagon', 'Wedge', 'Torus', 'Tetrahedron'].map(shape),
    tool('Text', 'Text3D', 'text', 0), tool('Sketch', 'SketchLine', 'sketch', 0), tool('Lithophane', 'Lithophane', 'lithophane', 0), { label: 'Library', icon: 'Library', act: () => library.show() }],
  Object: [tool('Duplicate', 'Duplicate', 'duplicate'), tool('Copy', 'Copy', 'copy'), tool('Cut', 'Cut', 'cut'),
    tool('Paste', 'Paste', 'paste', 0), tool('Delete', 'Delete', 'delete'), tool('Settle', 'DropToPlate', 'settle'),
    { label: 'Mirror', icon: 'Mirror', act: button => toggle('mirror', button), needs: 1 }, tool('Measure', 'Measure', 'measure', 0),
    tool('Edit part', 'Library', 'editpart', 1, { tip: 'The settings of a part made from the Library', when: o => o.made })],
  Edit: [tool('Simplify', 'Simplify', 'simplify'), tool('Split', 'Split', 'split'), tool('Smooth', 'Smooth', 'smooth'),
    tool('Emboss', 'Text', 'emboss', 1, one), tool('Extrude down', 'ExtrudeDown', 'extrude'),
    tool('Merge', 'Merge', 'boolean', 2, { arg: 'Union' }), tool('Intersect', 'Intersect', 'boolean', 2, { arg: 'Intersect' }),
    tool('Subtract', 'Subtract', 'subtract', 2), tool('Hollow', 'Hollow', 'hollow')],
  Tools: [tool('Split with connectors', 'SplitConnectors', 'splitconnect'), tool('Connect objects', 'Connect', 'connect', 2, one), tool('Hole', 'Hole', 'hole', 0), tool('Keyhole', 'WallMount', 'keyhole', 1, one), tool('Studs', 'Studs', 'studs', 1, one), tool('Round', 'Round', 'round'), tool('Twist', 'Twist', 'twist'),
    tool('Taper', 'Taper', 'taper'), tool('Bend', 'Bend', 'bend'), tool('Grow / Shrink', 'GrowShrink', 'grow'), tool('Trim', 'Trim', 'trim', 1, one),
    tool('Fill up', 'FillUp', 'fillup', 1, one), tool('Repeat', 'Repeat', 'repeat'), tool('Convex hull', 'Hull', 'hull'), tool('Voronoi', 'Voronoi', 'voronoi'),
    tool('Mold', 'Mould', 'mould', 1, one), tool('Kit sprue', 'KitSprue', 'sprue'), tool('Corner tabs', 'CornerTabs', 'cornertabs'),
    tool('Rebuild', 'Rebuild', 'rebuild', 0), tool('Repair', 'Repair', 'repair', 0), tool('Surface', 'SurfaceInfo', 'surface', 0), tool('Fit check', 'Measure', 'fitcheck', 2, one)],
  Align: [tool('Place on face', 'LayOnFace', 'lay', 1, one), tool('Best face down', 'BestFace', 'bestface', 1, one), tool('Drop down', 'DropDown', 'dropdown'),
    { label: 'Line up', icon: 'AlignMin', act: button => toggle('lineup', button), needs: 1 },
    tool('Align to', 'AlignCentre', 'alignto', 2, one), tool('Align to face', 'AlignToFace', 'alignface'),
    tool('Center face to face', 'CentreFaceToFace', 'centreface'), tool('Fit', 'FitBed', 'fitbed'), tool('Distribute', 'ArrangeBed', 'distribute', 2),
    tool('Set pivot', 'Pivot', 'pivot', 1, one), tool('Pivot to center', 'PivotCentre', 'pivotcentre', 1, one)],
  Paint: [{ label: 'Color', icon: 'Colour', act: () => pickColour(), needs: 1 }, tool('Texture', 'Texture', 'texture', 1, one), tool('Cladding', 'Masonry', 'cladding', 1, one)],
  View: [{ label: 'Center view', icon: 'ZoomFit', act: () => view.centre() },
    ...[['Top', 'ViewTop'], ['Front', 'ViewFront'], ['Right', 'ViewRight'], ['Isometric', 'ViewIso']].map(([label, i]) => ({ label, icon: i, act: () => view.lookFrom(label) })),
    { label: 'Shadows', icon: 'Shadow', look: 'shadows' },
    { label: 'Filament', icon: 'Colour', act: () => send('view', { filaments: !state.filaments }), on: () => state?.filaments },
    { label: 'Reflections', icon: 'Reflection', look: 'reflections' }, { label: 'Wireframe', icon: 'Wireframe', look: 'wireframe' },
    { label: 'Grid', icon: 'Grid', look: 'grid' }, { label: 'X-ray', icon: 'Xray', look: 'xray' }, { label: 'Outline', icon: 'Outline', look: 'outline' },
    { label: 'Overhangs', icon: 'Overhang', look: 'overhangs', tip: 'Marks what leans out more than 45 degrees, and would want support' }],
  Help: [{ label: 'Get started', icon: 'Help', act: button => toggle('keys', button) },
    { label: 'User guide', icon: 'Guide', act: () => window.open('https://3dfastcraft.com/#guides', '_blank', 'noopener') }]
} };
// Only looking, so they work whatever is in hand.
const always = [...LOOKS.classic.View, ...LOOKS.classic.Help];

// The app's other layout: its own tabs, with the icons over the names. The same buttons, and a few that
// Classic keeps in its header and its menu. A bar stands between one group and the next.
const named = new Map(Object.values(LOOKS.classic).flat().map(item => [item.label, item]));
const also = [tool('Undo', 'Undo', 'undo', 0, { when: () => state.undo, whole: true }), tool('Redo', 'Redo', 'redo', 0, { when: () => state.redo, whole: true }),
  tool('In place', 'Duplicate', 'duplicate', 1, { arg: 'InPlace' }), ...['X', 'Y', 'Z'].map(axis => tool(`Mirror ${axis}`, 'Mirror', 'mirror', 1, { arg: axis })),
  { label: 'Import', icon: 'Import', act: () => $('file').click() }, { label: 'New', icon: 'New', act: () => begin(), page: true },
  { label: 'Projects', icon: 'Open', act: () => showProjects(), page: true }, { label: 'Save', icon: 'Save', act: () => send('save'), page: true, when: () => state.project, whole: true },
  { label: 'Download STL', icon: 'Export', act: () => download('stl'), page: true }, { label: 'Download 3MF', icon: 'Export', act: () => download('3mf'), page: true }];
for (const item of also) named.set(item.label, item);
named.set('Drop to plate', { ...named.get('Settle'), label: 'Drop to plate' });
named.set('Zoom to fit', { ...named.get('Center view'), label: 'Zoom to fit' });
named.set('Shortcuts', { ...named.get('Get started'), label: 'Shortcuts', icon: 'Keyboard' });
always.push(...also.filter(item => item.page), named.get('Zoom to fit'), named.get('Shortcuts'));

LOOKS.advanced = Object.fromEntries(Object.entries({
  Insert: 'Cube,Cylinder,Cone,Sphere,Pyramid,Wedge,Torus,Hexagon,Tetrahedron,|,Custom,Text,Sketch,Lithophane,|,Import,Library',
  Edit: 'Undo,Redo,|,Copy,Cut,Paste,Duplicate,In place,Delete,|,Set pivot,Pivot to center,|,Round,Twist,Taper,Bend,Simplify,Smooth,Grow / Shrink,Trim,Hollow,Fill up,|,Color,Edit part',
  Align: 'Drop to plate,Drop down,Place on face,Best face down,|,Align to,Align to face,Center face to face,Line up,|,Fit,Distribute,|,Mirror X,Mirror Y,Mirror Z',
  Tools: 'Subtract,Intersect,Merge,|,Split,Split with connectors,Connect objects,|,Hole,Keyhole,Studs,|,Repair,Rebuild,Repeat,Extrude down,Convex hull,Mold,Voronoi,Kit sprue,Corner tabs,|,Emboss,Texture,Cladding,|,Surface,Fit check,Measure',
  File: 'New,Projects,Save,|,Download STL,Download 3MF,|,Shortcuts,User guide',
  View: 'Zoom to fit,Top,Front,Right,Isometric,|,Wireframe,X-ray,Outline,Grid,Overhangs,|,Shadows,Reflections,Filament'
}).map(([name, items]) => [name, items.split(',').map(label => {
  if (label !== '|' && !named.has(label)) throw new Error(`No button called ${label}`);
  return label === '|' ? null : named.get(label);
})]));

let look = localStorage.getItem('look') in LOOKS ? localStorage.getItem('look') : 'classic';
let TABS = LOOKS[look];

let socket, session, leaving = false, me = null, state = null, tab = 'Insert', mode = 'move', count = 0, tries = 0;
const held = new Map(); // object id -> the request that placed it here, until the server has dealt with it

// --- The server ------------------------------------------------------------------------

function send(c, more = {}) {
  if (socket?.readyState !== WebSocket.OPEN) return 0;
  socket.send(JSON.stringify({ c, n: ++count, ...more }));
  return count;
}

/** What was asked last, to ask again once a file it wanted has been sent. */
let asked = null;
const ask = (c, more) => { asked = () => send(c, more); return asked(); };
const run = (cmd, arg) => ask('run', arg ? { cmd, arg } : { cmd });

async function fetchMesh(name) {
  const answer = await fetch(`/api/mesh/${session}/${name}`);
  if (!answer.ok) throw new Error(`mesh ${answer.status}`);
  return answer.arrayBuffer();
}

function stopped(text) {
  $('gone').hidden = false;
  $('gone').firstElementChild.textContent = text;
}

async function start() {
  session = new URLSearchParams(location.search).get('s');
  // What the app signed this browser in with is used up, and no use in the address bar.
  history.replaceState(null, '', session ? `/?s=${session}` : '/');
  if (session) connect();
  else await projects.show(false);
}

function connect() {
  socket = new WebSocket(`${location.protocol === 'https:' ? 'wss' : 'ws'}://${location.host}/api/live/${session}`);
  let opened = false;
  socket.onopen = () => { opened = true; tries = 0; $('gone').hidden = true; held.clear(); };
  socket.onmessage = e => hear(JSON.parse(e.data));
  socket.onclose = e => {
    if (leaving) return;
    if (e.reason) { stopped(e.reason); return; }
    stopped('Connection lost. Trying again…');
    setTimeout(again, opened ? 500 : Math.min(8000, 1000 * ++tries));
  };
}

/**
 * Connects again. A server started anew knows nothing of this scene, but the project is in its
 * folder, so it is opened from there and the work goes on.
 */
async function again() {
  let answer;
  try { answer = await fetch(`/api/scene/${session}`); } catch { connect(); return; }
  if (answer.ok) { connect(); return; }
  // Started again with another password: the page that asks for it comes at this same address.
  if (answer.status === 401) { location.reload(); return; }
  if (answer.status !== 404) { stopped(await answer.text()); return; }
  const name = sessionStorage.getItem('project');
  if (!name || await projects.start({ project: name })) location.href = '/';
}

// A page gone back from is kept by the browser as it was, connection and all, and the scene went on
// counting somebody who had left.
addEventListener('pagehide', () => { leaving = true; socket?.close(); });
addEventListener('pageshow', e => { if (e.persisted) location.reload(); });

function hear(message) {
  if (message.t === 'hello') {
    me = message.me;
    showSwatches(message.swatches);
    showLinks(message.links);
    library.parts = message.library ?? [];
    const name = localStorage.getItem('name');
    if (name) send('name', { name });
  } else if (message.t === 'state') {
    state = message;
    for (const [id, n] of held) if (n && state.done >= n) held.delete(id);
    show();
  } else if (message.t === 'drag') {
    view.drag(message.items.filter(i => !held.has(i.id)));
  } else if (message.t === 'sketch') {
    if (state?.sketch) pad.show(message.sketch);
  } else if (message.t === 'files') {
    // Still within the click that led to it, or the browser would not open its chooser.
    $('offer').accept = message.accept;
    $('offer').multiple = message.several;
    $('offer').click();
  } else if (message.t === 'notice') {
    tell(message.text);
  }
}

let silence;
function tell(text) {
  $('notice').textContent = text;
  $('notice').hidden = false;
  clearTimeout(silence);
  silence = setTimeout(() => { $('notice').hidden = true; }, 6000);
}

// --- Showing what it says --------------------------------------------------------------------

const view = new View($('canvas'), fetchMesh);
const form = new ToolForm($('tool'), $('panel'), { run, set: (id, value) => ask('field', { id, value }) });
const projects = new Projects({ open: id => { location.href = `/?s=${id}`; }, fail: stopped, here: () => ({ session, client: me, project: state?.project }) });
const library = new Library(id => run('library', id));
const picked = () => state.objects.filter(o => state.picks.includes(o.id));
/** Free to start something: nothing running, and no tool open here or at anybody else's. */
const free = () => state && !state.busy && !state.tool && !state.held;
/** Free to take hold of what is selected: nothing in hand, or a panel open that lets go of what it shows. */
const loose = () => free() || !!state?.movable && !state.busy;

/** Several shapes arriving together are shown together. */
let showing = false;
function showSoon() {
  if (showing) return;
  showing = true;
  requestAnimationFrame(() => { showing = false; show(); });
}

/**
 * Selects here at once, and tells the server, which has the last word: it knows what is grouped with
 * what. Waiting for it made every click on a heavy scene look as if it had been missed.
 */
function pick(id, add) {
  if (!send('pick', { id, add })) return;
  if (!free()) return;
  const others = add ? state.picks.filter(p => p !== id) : [];
  state.picks = id === null || add && state.picks.includes(id) ? others : [...others, id];
  showSoon();
}

let lastNotice = '';
function show() {
  view.show(state.objects, state.picks, state.people.filter(p => p.id !== me), held, state.light, state.only);
  view.showPreview(state.preview);
  if (state.movable === 'turn' && mode === 'scale') mode = 'move';
  if (!gizmo.sliding) view.showPlane(state.plane, state.picks, state.keep);
  gizmo.set(mode, state.picks, loose(), state.plane, state.tapes);
  view.showLines(state.lines);
  pad.show(state.sketch ?? null);

  $('undo').disabled = !free() || !state.undo;
  $('redo').disabled = !free() || !state.redo;
  $('undo').title = state.undo ? `Undo ${state.undo} (Ctrl+Z)` : 'Nothing to undo';
  $('redo').title = state.redo ? `Redo ${state.redo} (Ctrl+Y)` : 'Nothing to redo';

  form.show(state.tool, !!state.busy);
  showRibbon();
  $('lists').hidden = !$('panel').hidden;
  showObjects();
  showProperties();
  showPeople();

  $('project').hidden = !state.project;
  if (state.project) {
    sessionStorage.setItem('project', state.project);
    if ($('project-name') !== document.activeElement) $('project-name').value = titleOf(state.project);
    $('project').lastElementChild.textContent = state.saved ? (state.objects.length ? 'Saved' : '') : 'Saving…';
    document.title = `${titleOf(state.project)} - 3DFastCraft`;
  }
  $('menu-save').disabled = !state.project;
  $('menu-save').title = state.project ? 'It is also saved by itself, a few seconds after a change' : 'This is the scene in the app’s window: save it there';

  const busy = $('busy');
  busy.hidden = !state.busy;
  if (state.busy) {
    busy.children[0].textContent = state.busy.title || 'Working';
    busy.children[1].textContent = state.busy.stage || '';
    if (state.busy.fraction === null) busy.children[2].removeAttribute('value');
    else busy.children[2].value = state.busy.fraction;
    busy.children[3].hidden = !state.busy.stop;
  }

  if (state.notice && state.notice !== lastNotice) tell(state.notice);
  lastNotice = state.notice;
  $('status').textContent = state.status;
  $('held').hidden = !state.held;
  $('held').textContent = state.held ?? '';
  const chosen = picked();
  const triangles = chosen.reduce((sum, o) => sum + o.tris, 0).toLocaleString('en-US');
  $('summary').textContent = chosen.length === 1 ? `${chosen[0].name} - ${sizeOf(chosen[0]).map(n => tidy(n)).join(' x ')} mm - ${triangles} triangles`
    : chosen.length ? `${chosen.length} objects selected - ${triangles} triangles` : `${state.objects.length} object(s) on the plate`;
}

let ribbonShown;
function showRibbon() {
  const ribbon = $('ribbon'), shown = `${look} ${tab}`;
  if (ribbonShown !== shown) {
    ribbonShown = shown;
    for (const b of $('tabs').children) b.setAttribute('aria-selected', b.textContent === tab);
    ribbon.replaceChildren(...TABS[tab].map(item => {
      if (!item) return element('i', { className: 'rule' });
      const button = element('button', { type: 'button' }, icon(item.icon), element('span', { textContent: item.label }));
      button.onclick = () => item.run ? run(item.run, item.arg)
        : item.look ? (view.setLook({ [item.look]: !view.look[item.look] }), showRibbon()) : item.act(button);
      return button;
    }));
  }
  const chosen = state ? state.picks.length : 0;
  TABS[tab].forEach((item, i) => {
    if (!item) return;
    const button = ribbon.children[i];
    button.disabled = !always.includes(item) && !free()
      || (item.needs ?? 0) > chosen || item.only && chosen !== item.needs
      || item.when && (!state || (item.whole ? !item.when() : !picked().some(item.when)));
    button.title = item.tip ?? item.label;
    if (item.look) button.setAttribute('aria-pressed', view.look[item.look]);
    if (item.on) button.setAttribute('aria-pressed', !!item.on());
  });
  ribbon.hidden = !!state?.tool && !$('tool').hidden;
}

function showTabs() {
  $('tabs').replaceChildren(...Object.keys(TABS).map(name => {
    const b = element('button', { type: 'button', textContent: name, onclick: () => { tab = name; showRibbon(); } });
    b.setAttribute('role', 'tab');
    return b;
  }));
}

/** Classic or Advanced: the same tools laid out two ways. Each browser's own, and kept. */
function setLook(name) {
  look = name;
  TABS = LOOKS[look];
  if (!(tab in TABS)) tab = 'Insert';
  localStorage.setItem('look', look);
  document.body.dataset.look = look;
  $('look').value = look;
  form.allWide = look === 'advanced';
  showTabs();
  if (state) show(); else showRibbon();
}

function eyeIcon() {
  const eye = icon('Cube');
  eye.firstChild.setAttribute('d', 'M2,12 C6,5 18,5 22,12 C18,19 6,19 2,12 Z M12,9 A3,3 0 1 1 11.9,9 Z');
  return eye;
}

function showObjects() {
  const others = state.people.filter(p => p.id !== me);
  $('objects').replaceChildren(...state.objects.map(o => {
    const dot = element('span', { className: 'dot' });
    dot.style.background = o.colour;
    const eye = element('button', { type: 'button', title: o.hidden ? 'Show' : 'Hide' }, eyeIcon());
    const lock = element('button', { type: 'button', title: o.locked ? 'Unlock' : 'Lock' }, icon('LockMove'));
    eye.setAttribute('aria-pressed', o.hidden);
    lock.setAttribute('aria-pressed', o.locked);
    eye.onclick = e => { e.stopPropagation(); send('object', { id: o.id, hidden: !o.hidden }); };
    lock.onclick = e => { e.stopPropagation(); send('object', { id: o.id, locked: !o.locked }); };
    const row = element('li', { className: o.hidden || o.locked ? 'off' : '' }, dot, element('span', { className: 'name', textContent: o.name }),
      ...others.filter(p => p.picks.includes(o.id)).map(p => {
        const who = element('span', { className: 'who', title: `${p.name} has this selected` });
        who.style.background = p.colour;
        return who;
      }), eye, lock);
    row.setAttribute('aria-selected', state.picks.includes(o.id));
    row.onclick = e => pick(o.id, e.ctrlKey || e.metaKey);
    return row;
  }));
  for (const b of $('selecting').children) b.disabled = !free() || state.picks.length < (+b.dataset.needs || 0);
}

const tidy = n => String(Math.round(n * 1e4) / 1e4);
function sizeOf(o) {
  const box = view.objects.get(o.id)?.shape?.geometry.boundingBox;
  return box ? o.s.map((s, i) => Math.abs(s) * (box.max.getComponent(i) - box.min.getComponent(i))) : [0, 0, 0];
}

const NUMBERS = { move: ['Position (mm)', 'p'], scale: ['Size (mm)', null], rotate: ['Rotation (degrees)', 'r'] };
const boxes = []; // { input, kind, axis }

function numberBox(kind, axis, className) {
  const input = element('input', { type: 'text', inputMode: 'decimal', autocomplete: 'off', className });
  input.setAttribute('aria-label', `${NUMBERS[kind][0]} ${'XYZ'[axis]}`);
  input.onkeydown = e => { if (e.key === 'Enter') input.blur(); };
  input.onchange = () => type(kind, axis, input);
  boxes.push({ input, kind, axis });
  return input;
}

const valuesOf = (o, kind) => kind === 'scale' ? sizeOf(o) : o[NUMBERS[kind][1]];

function type(kind, axis, input) {
  const [o] = picked(), n = parseFloat(input.value.replace(',', '.'));
  if (!loose() || !o || o.locked || !Number.isFinite(n) || (kind === 'scale' && n <= 0)) { showProperties(); return; }

  const now = { id: o.id, p: [...o.p], r: [...o.r], s: [...o.s] };
  if (kind === 'scale') now.s[axis] *= n / (sizeOf(o)[axis] || 1);
  else now[NUMBERS[kind][1]][axis] = n;
  view.drag([{ id: o.id, m: matrixOf(now).toArray() }]);
  held.set(o.id, send('move', { label: { move: 'Move', rotate: 'Rotate', scale: 'Resize' }[kind], items: [now] }));
}

function showProperties() {
  const chosen = picked();
  $('properties').hidden = $('manip').hidden = !chosen.length || !!state.tool && !state.movable;
  if (!chosen.length) return;

  const one = chosen.length === 1 ? chosen[0] : null;
  const name = $('name');
  if (name !== document.activeElement) name.value = one ? one.name : `${chosen.length} objects`;
  name.disabled = !one || !free();
  for (const { input, kind, axis } of boxes) {
    input.disabled = !one || one.locked || !loose() || kind === 'scale' && state.movable === 'turn';
    if (input !== document.activeElement) input.value = one ? tidy(valuesOf(one, kind)[axis]) : '';
  }
  for (const b of $('manip').querySelectorAll('button')) {
    b.setAttribute('aria-pressed', b.dataset.mode === mode);
    b.disabled = b.dataset.mode === 'scale' && state.movable === 'turn';
  }
  for (const g of $('manip').querySelectorAll('[data-for]')) g.hidden = g.dataset.for !== mode;
  for (const b of $('swatches').children) b.disabled = !free();
}

function showPeople() {
  $('people').replaceChildren(...(state.people.length < 2 ? [] : state.people.map(p => {
    const who = element('span', { title: p.id === me ? `${p.name} (you)` : p.name, textContent: p.name.replace('Guest ', '').slice(0, 2).toUpperCase() });
    who.style.background = p.colour;
    return who;
  })));
  if ($('my-name') !== document.activeElement) $('my-name').value = state.people.find(p => p.id === me)?.name ?? '';
}

function showSwatches(swatches) {
  $('swatches').replaceChildren(...swatches.map(s => {
    const b = element('button', { type: 'button', title: s.name, onclick: () => run('colour', s.colour) });
    b.style.background = s.colour;
    return b;
  }));
}

function showLinks(links) {
  $('links').replaceChildren(...links.map(link => {
    const box = element('input', { readOnly: true, value: link, onfocus: () => box.select() });
    const copy = element('button', { type: 'button', textContent: 'Copy' });
    copy.onclick = async () => {
      // The clipboard is only given to pages over https, which one on the local network is not.
      if (navigator.clipboard) await navigator.clipboard.writeText(link);
      else { box.focus(); box.select(); document.execCommand('copy'); }
      copy.textContent = 'Copied';
      setTimeout(() => { copy.textContent = 'Copy'; }, 1500);
    };
    return element('div', {}, box, copy);
  }));
}

// --- The handles and the pointer --------------------------------------------------------------

let lastDrag = 0;
const gizmo = new Gizmo(view, $('overlay'), {
  moves: objects => {
    for (const o of objects) held.set(o.state.id, 0);
    if (performance.now() - lastDrag < 40) return;
    lastDrag = performance.now();
    send('drag', { items: objects.map(o => ({ id: o.state.id, m: o.group.matrix.toArray() })) });
  },
  ends: (label, objects) => {
    const n = send('move', { label, items: objects.map(placing) });
    for (const o of objects) held.set(o.state.id, n);
  },
  slides: (offset, done) => {
    if (!done && performance.now() - lastDrag < 60) return;
    lastDrag = performance.now();
    send('field', { id: 'offset', value: String(offset) });
  },
  turns: (axis, degrees) => send('field', { id: 'turn', value: `${axis.toUpperCase()} ${degrees}` })
});
const pad = new SketchPad(view, $('canvas'), $('overlay'), (op, more = {}) => send('sketch', { op, ...more }));
view.changed = () => { gizmo.redraw(); pad.draw(); };

// Sizes are only known once the shapes are here. The first lot of them is what there is to look at.
let looked = false;
view.arrived = () => {
  showSoon();
  if (looked || state.objects.some(o => !view.objects.get(o.id)?.shape)) return;
  looked = true;
  if (state.objects.length > 1) view.centre();
};

const canvas = $('canvas');
let press = null;

// In the capture phase, to be ahead of the camera's own listener: a press on a part is for the part.
canvas.addEventListener('pointerdown', e => {
  if (pad.active) { document.activeElement?.blur(); pad.down(e); return; }
  if (e.button !== 0 || !state) { press = null; return; }
  document.activeElement?.blur();
  const hit = view.under(e.offsetX, e.offsetY);
  press = { x: e.offsetX, y: e.offsetY, hit, add: e.ctrlKey || e.metaKey, moved: false };
  const o = hit && state.objects.find(s => s.id === hit.id);
  press.body = !!o && !o.locked && !press.add && (free() || loose() && state.picks.includes(o.id) && !state.tool.picks);
  if (!press.body) return;

  view.controls.enabled = false;
  canvas.setPointerCapture(e.pointerId);
  press.many = state.picks.includes(hit.id) && state.picks.length > 1;
  if (!state.picks.includes(hit.id)) pick(hit.id, false);
}, true);

canvas.addEventListener('pointermove', e => {
  if (pad.active) { pad.move(e); return; }
  if (!press) return;
  if (!press.moved && Math.hypot(e.offsetX - press.x, e.offsetY - press.y) < 4) return;
  press.moved = true;
  if (!press.body) return;

  if (!press.start) {
    const ids = state.picks.includes(press.hit.id) ? state.picks : [press.hit.id];
    press.start = ids.map(id => view.objects.get(id)).filter(o => o && !o.state.locked).map(o => ({ o, matrix: o.group.matrix.clone() }));
    press.plane = new THREE.Plane(new THREE.Vector3(0, 0, 1), -press.hit.point.z);
  }
  const at = view.ray(e.offsetX, e.offsetY).ray.intersectPlane(press.plane, new THREE.Vector3());
  if (!at || at.distanceTo(view.camera.position) > 4000) return;
  const by = at.sub(press.hit.point);
  by.set(Math.round(by.x * 10) / 10, Math.round(by.y * 10) / 10, 0);
  gizmo.slide(press.start, by);
  view.draw();
  gizmo.moves(press.start.map(s => s.o));
}, true);

const release = e => {
  if (pad.active) { pad.up(e); return; }
  const was = press;
  press = null;
  view.controls.enabled = true;
  if (!was || e.type === 'pointercancel' && !was.start) return;
  if (was.start) { gizmo.ends('Move', was.start.map(s => s.o)); return; }
  if (was.moved) return;

  if (state.tool) {
    // With a panel open the server knows whether a click means anything to it.
    if (!was.hit || !state.tool.picks && state.tool.id !== 'panel') return;
    const at = state.tool.picks === 'point' && !was.add ? view.snap(was.hit, was.x, was.y) : was.hit.point;
    send('face', { id: was.hit.id, point: at.toArray(), normal: was.hit.normal.toArray() });
  } else if (!was.hit) {
    if (!was.add && state.picks.length) pick(null, false);
  } else if (!was.body || was.many) {
    pick(was.hit.id, was.add);
  }
};
canvas.addEventListener('pointerup', release, true);
canvas.addEventListener('pointercancel', release, true);
canvas.addEventListener('contextmenu', e => e.preventDefault());

// --- The page ---------------------------------------------------------------------------------

function toggle(id, button) {
  const pop = $(id), opening = pop.hidden;
  closePops();
  if (!opening) return;
  pop.hidden = false;
  button.setAttribute('aria-expanded', 'true');
  if (['mirror', 'lineup', 'keys'].includes(id)) {
    const at = button.getBoundingClientRect();
    pop.style.left = `${at.left}px`;
    pop.style.top = `${at.bottom + 4}px`;
  }
}
function closePops() {
  for (const pop of document.querySelectorAll('.pop')) pop.hidden = true;
  for (const b of document.querySelectorAll('[aria-expanded]')) b.setAttribute('aria-expanded', 'false');
}
document.addEventListener('pointerdown', e => {
  if (!e.target.closest('.pop, [aria-expanded="true"]')) closePops();
}, true);

const begin = () => projects.start({ folder: projects.folder });
function showProjects() {
  if (state?.project) projects.folder = folderOf(state.project);
  projects.show(true);
}

/** The browser's own color chooser, which closes over a click anywhere and says only what was settled on. */
function pickColour() {
  $('colour').value = picked()[0].colour;
  $('colour').click();
}

const menuRow = (name, text, act) => element('button', { type: 'button', disabled: !act, title: act ? '' : `${text} is in the app, and not in the web preview yet`,
  onclick: () => { closePops(); act(); } }, icon(name), text);

async function download(extension) {
  const answer = await fetch(`/api/export/${session}/scene.${extension}`);
  if (!answer.ok) { tell('There is nothing on the plate to save.'); return; }
  const url = URL.createObjectURL(await answer.blob());
  element('a', { href: url, download: `3dfastcraft.${extension}` }).click();
  setTimeout(() => URL.revokeObjectURL(url), 10000);
}

async function add(files) {
  for (const file of files) {
    const answer = await fetch(`/api/import/${session}?client=${me}&name=${encodeURIComponent(file.name)}`, { method: 'POST', body: file });
    if (!answer.ok) tell(`${file.name}: ${await answer.text() || 'could not be added.'}`);
  }
}

$('menu-button').append(icon('Menu'));
$('menu-button').onclick = () => toggle('menu', $('menu-button'));
$('menu').append(
  menuRow('New', 'New project', begin), menuRow('Open', 'Projects', showProjects),
  Object.assign(menuRow('Save', 'Save', () => send('save')), { id: 'menu-save' }), element('hr'),
  menuRow('Plus', 'Add a file', () => $('file').click()),
  menuRow('Export', 'Download STL', () => download('stl')), menuRow('Export', 'Download 3MF', () => download('3mf')));
$('mirror').append(...['X', 'Y', 'Z'].map(axis => element('button', { type: 'button', textContent: `Mirror ${axis}`, onclick: () => { closePops(); run('mirror', axis); } })));
$('lineup').append(...[['X', 'Left', 'Right'], ['Y', 'Front', 'Back'], ['Z', 'Bottom', 'Top']].map(([axis, low, high]) => element('div', { className: 'line' },
  element('b', { textContent: axis }), ...[[low, 'Minimum'], ['Center', 'Centre'], [high, 'Maximum'], ['Spread', 'Distribute']].map(([label, how]) =>
    element('button', { type: 'button', className: 'plain', textContent: label, onclick: () => { closePops(); run('align', `${axis}:${how}`); } })))),
  element('p', { textContent: 'Everything lines up with what was selected last. One object on its own lines up on the bed. Spread takes three or more.' }));
$('colour').onchange = () => run('colour', $('colour').value);
$('invite-button').setAttribute('aria-expanded', 'false');
$('invite-button').onclick = () => toggle('invite', $('invite-button'));
$('new-scene').onclick = begin;
$('project-name').onchange = () => send('project', { name: $('project-name').value });
$('project-name').onkeydown = e => { if (e.key === 'Enter') $('project-name').blur(); };
$('undo').append(icon('Undo'));
$('undo').onclick = () => run('undo');
$('redo').append(icon('Redo'));
$('redo').onclick = () => run('redo');
$('busy').lastElementChild.onclick = () => run('abort');
$('my-name').onchange = () => { localStorage.setItem('name', $('my-name').value); send('name', { name: $('my-name').value }); };
$('name').onchange = () => { const [o] = picked(); if (o) send('object', { id: o.id, name: $('name').value }); };
$('name').onkeydown = e => { if (e.key === 'Enter') $('name').blur(); };
$('file').onchange = () => { add([...$('file').files]); $('file').value = ''; };

$('look').onchange = () => setLook($('look').value);
$('offer').onchange = async () => {
  const files = [...$('offer').files], again = asked;
  $('offer').value = '';
  for (const file of files) {
    const answer = await fetch(`/api/offer/${session}?name=${encodeURIComponent(file.name)}`, { method: 'POST', body: file });
    if (!answer.ok) { tell(`${file.name}: ${await answer.text() || 'could not be used.'}`); return; }
  }
  if (files.length) again?.();
};

$('selecting').append(...[['Group', 'Group', 'group', 2], ['Ungroup', 'Ungroup', 'ungroup', 1], ['Select all', 'SelectAll', 'selectall', 0],
  ['Deselect', 'DeselectAll', 'deselect', 1], ['Invert', 'InvertSelection', 'invert', 0]].map(([label, name, cmd, needs]) => {
  const b = element('button', { type: 'button', onclick: () => run(cmd) }, icon(name), label);
  b.dataset.needs = needs;
  return b;
}));

$('numbers').append(...Object.keys(NUMBERS).flatMap(kind => [element('h2', { textContent: NUMBERS[kind][0] }),
  element('div', { className: 'row' }, ...[0, 1, 2].flatMap(axis => ['XYZ'[axis], numberBox(kind, axis, '')]))]));

$('manip').append(...[['move', 'Move'], ['rotate', 'Rotate'], ['scale', 'Resize']].map(([name, title]) => {
  const b = element('button', { type: 'button', title, onclick: () => { mode = name; show(); } }, icon({ move: 'Move', rotate: 'Rotate', scale: 'Scale' }[name]));
  b.dataset.mode = name;
  return b;
}), ...Object.keys(NUMBERS).flatMap(kind => [0, 1, 2].map(axis => {
  const label = element('label', {}, 'XYZ'[axis], numberBox(kind, axis, 'xyz'[axis]));
  label.dataset.for = kind;
  return label;
})), ...Object.keys(NUMBERS).map(kind => {
  const unit = element('span', { textContent: kind === 'rotate' ? 'deg' : 'mm' });
  unit.dataset.for = kind;
  return unit;
}));

document.addEventListener('keydown', e => {
  if (e.key === 'Escape') {
    if (document.querySelector('.pop:not([hidden])')) closePops();
    else if (library.isOpen) library.close();
    else if (state?.tool && !state.busy) run('cancel');
    return;
  }
  if (e.target.closest('input, select') || library.isOpen || !$('projects').hidden) return;
  const key = e.key.toLowerCase();
  if (pad.active && !e.ctrlKey && !e.metaKey) {
    if (key === 'enter') pad.ask('close');
    else if (key === 'backspace') pad.ask('undo');
    else return;
    e.preventDefault();
    return;
  }
  if (key === 'delete') run('delete');
  else if (!(e.ctrlKey || e.metaKey)) return;
  else if (key === 'z' && pad.active) pad.ask('undo');
  else if (key === 'z') run(e.shiftKey ? 'redo' : 'undo');
  else if (key === 'y') run('redo');
  else if (key === 'a') run('selectall');
  else if (key === 'd') run('duplicate');
  else if (key === 'c') run('copy');
  else if (key === 'x') run('cut');
  else if (key === 'v') run('paste');
  else if (key === 's') send('save');
  else return;
  e.preventDefault();
});

let over = 0;
document.addEventListener('dragenter', e => { e.preventDefault(); over++; $('drop').hidden = false; });
document.addEventListener('dragleave', () => { if (--over <= 0) { over = 0; $('drop').hidden = true; } });
document.addEventListener('dragover', e => e.preventDefault());
document.addEventListener('drop', e => { e.preventDefault(); over = 0; $('drop').hidden = true; add([...e.dataTransfer.files]); });

setLook(look);
start();
