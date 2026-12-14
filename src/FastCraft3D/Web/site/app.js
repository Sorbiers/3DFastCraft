// The page round the view: what the server says is shown, and what is clicked is asked of the
// server. Nothing is worked out here that the server knows - this end only draws.
import { View, THREE } from './scene.js';
import { Gizmo, placing, matrixOf, snapTravel } from './gizmo.js';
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
    tool('Text', 'Text3D', 'text', 0), tool('Sketch', 'SketchLine', 'sketch', 0), { label: 'Library', icon: 'Library', act: () => library.show() }],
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
  { label: 'Projects', icon: 'Open', act: () => showProjects(), page: true }, { label: 'Save', icon: 'Save', act: () => send('save'), page: true, when: () => state, whole: true },
  { label: 'Download STL', icon: 'Export', act: () => download('stl'), page: true }, { label: 'Download 3MF', icon: 'Export', act: () => download('3mf'), page: true },
  { label: 'Download OBJ', icon: 'Export', act: () => download('obj'), page: true },
  { label: 'Download selection', icon: 'Export', act: button => below(button, selectionFiles()), needs: 1, page: true }];
for (const item of also) named.set(item.label, item);
named.set('Drop to plate', { ...named.get('Settle'), label: 'Drop to plate' });
named.set('Zoom to fit', { ...named.get('Center view'), label: 'Zoom to fit' });
// The app's bed can be put away, axes and all. Classic's table only loses its squares.
named.set('Plate', { label: 'Plate', icon: 'Plate', look: 'grid', tip: 'The bed of the printer' });
named.set('Axes', { label: 'Axes', icon: 'Move', look: 'axes', tip: 'X in red and Y in green across the bed, paler on the minus side' });
named.set('Distances', { label: 'Distances', icon: 'Measure', look: 'distances', tip: 'Distances written along X and Y' });
named.set('Orthographic', { label: 'Orthographic', icon: 'ViewIso', look: 'ortho', tip: 'No perspective: parallel edges stay parallel and sizes read the same near and far' });
LOOKS.classic.View.splice(5, 0, named.get('Orthographic'));
always.push(named.get('Plate'), named.get('Axes'), named.get('Distances'), named.get('Orthographic'));
named.set('Shortcuts', { ...named.get('Get started'), label: 'Shortcuts', icon: 'Keyboard' });
always.push(...also.filter(item => item.page), named.get('Zoom to fit'), named.get('Shortcuts'));

LOOKS.advanced = Object.fromEntries(Object.entries({
  Insert: 'Cube,Cylinder,Cone,Sphere,Pyramid,Wedge,Torus,Hexagon,Tetrahedron,|,Custom,Text,Sketch,|,Import,Library',
  Edit: 'Undo,Redo,|,Copy,Cut,Paste,Duplicate,In place,Delete,|,Set pivot,Pivot to center,|,Round,Twist,Taper,Bend,Simplify,Smooth,Grow / Shrink,Trim,Hollow,Fill up,|,Color,Edit part',
  Align: 'Drop to plate,Drop down,Place on face,Best face down,|,Align to,Align to face,Center face to face,Line up,|,Fit,Distribute,|,Mirror X,Mirror Y,Mirror Z',
  Tools: 'Subtract,Intersect,Merge,|,Split,Split with connectors,Connect objects,|,Hole,Keyhole,Studs,|,Repair,Rebuild,Repeat,Extrude down,Convex hull,Mold,Voronoi,Kit sprue,Corner tabs,|,Emboss,Texture,Cladding,|,Surface,Fit check,Measure',
  File: 'New,Projects,Save,|,Download STL,Download 3MF,Download OBJ,Download selection,|,Shortcuts,User guide',
  View: 'Zoom to fit,Top,Front,Right,Isometric,|,Orthographic,Wireframe,X-ray,Outline,Plate,Axes,Distances,Overhangs,|,Shadows,Reflections,Filament'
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
  } else if (message.t === 'contact') {
    contact.hear(message);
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
function pick(id, add, alone = false) {
  const whole = alone ? null : state.objects.find(o => o.id === id)?.assembly ?? null;
  if (send('pick', { id, add, alone })) guess(id === null ? [] : whole ? partsOf(whole) : [id], add, whole);
}

/** By its heading in the list. */
function pickAssembly(id, add) {
  if (send('pick', { id: null, assembly: id, add })) guess(partsOf(id), add, id);
}

function guess(ids, add, whole) {
  if (!free()) return;
  const others = add ? state.picks.filter(p => !ids.includes(p)) : [];
  const release = add && ids.every(id => state.picks.includes(id));
  state.picks = release ? others : [...others, ...ids];
  state.whole = [...(add ? state.whole.filter(a => a !== whole) : []), ...(whole && !release ? [whole] : [])];
  showSoon();
}

/** The parts of an assembly that can be selected. */
const partsOf = assembly => state.objects.filter(o => o.assembly === assembly && !o.hidden && !o.locked).map(o => o.id);
/** The assembly picked as a whole with nothing beside it, which is then what is named and taken apart. */
const wholeOne = () => state.whole.length === 1 && state.picks.length === partsOf(state.whole[0]).length
  ? state.assemblies.find(a => a.id === state.whole[0]) : undefined;

let lastNotice = '';
function show() {
  view.setPlate(look === 'advanced' ? state.plate : null);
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

  const title = state.project ? titleOf(state.project) : state.window?.name ?? '';
  $('project').hidden = !title;
  if ($('project-name') !== document.activeElement) $('project-name').value = title;
  // A file of the window's own may be anywhere, and is the app's to move. Until there is one the name is free.
  $('project-name').readOnly = !!state.window?.filed;
  $('project').lastElementChild.textContent = state.window ? (state.saved ? 'Saved' : 'Not saved')
    : state.saved ? (state.objects.length ? 'Saved' : '') : 'Saving…';
  document.title = title ? `${title} - 3DFastCraft` : '3DFastCraft';
  // What to open again if the server is started anew. The window's scene is there without it.
  if (state.project) sessionStorage.setItem('project', state.project);
  else sessionStorage.removeItem('project');
  $('menu-selection').disabled = !state.picks.length;
  $('menu-save').title = state.project ? 'It is also saved by itself, a few seconds after a change'
    : state.window?.filed ? 'Saves the project open in the app’s window' : 'Saves the scene in the app’s window with the web projects';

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
  for (const b of boxes) if (b.letter) b.letter.textContent = (look === 'advanced' ? LETTERS[b.kind] : 'XYZ')[b.axis];
  form.allWide = look === 'advanced';
  showTabs();
  if (state) show(); else showRibbon();
}

/** The eye and the lock at the end of a row: an object's, or those of a whole assembly. */
function eyeAndLock(hidden, locked, set) {
  return [['hidden', hidden, 'Show', 'Hide', 'RowHidden', 'RowShown'], ['locked', locked, 'Unlock', 'Lock', 'RowLocked', 'RowUnlocked']].map(([what, on, undo, act, yes, no]) => {
    const button = element('button', { type: 'button', title: on ? undo : act }, icon(on ? yes : no));
    button.setAttribute('aria-pressed', on);
    button.onclick = e => { e.stopPropagation(); set({ [what]: !on }); };
    return button;
  });
}

/** Which assemblies are folded here. Each browser's own: one person's tidying is not everybody's. */
const folds = new Map();
const isOpen = a => folds.get(a.id) ?? a.open;

function assemblyRow(a) {
  const parts = state.objects.filter(o => o.assembly === a.id), open = isOpen(a);
  const fold = element('button', { type: 'button', className: 'fold', title: open ? 'Hide its parts in the list' : 'List its parts' }, icon(open ? 'FoldOpen' : 'FoldShut'));
  fold.onclick = e => { e.stopPropagation(); folds.set(a.id, !open); showObjects(); };
  const hidden = parts.every(o => o.hidden), locked = parts.every(o => o.locked);
  const row = element('li', { className: `head${hidden || locked ? ' off' : ''}` }, fold, element('span', { className: 'name', textContent: a.name }),
    element('small', { textContent: parts.length }), ...eyeAndLock(hidden, locked, change => send('assembly', { id: a.id, ...change })));
  row.setAttribute('aria-selected', state.whole.includes(a.id));
  row.onclick = e => pickAssembly(a.id, e.ctrlKey || e.metaKey || switches.sticky);
  row.oncontextmenu = e => {
    e.preventDefault();
    if (!free() || !partsOf(a.id).length) return;
    if (!state.whole.includes(a.id)) pickAssembly(a.id, false);
    openMenu(objectMenu(), e.clientX, e.clientY);
  };
  return row;
}

/** The list narrowed to a plate, a filament or both. This browser's alone; the view goes on showing everything. */
const filter = { plate: null, filament: null };
const isListed = o => (filter.plate === null || o.plate === filter.plate) && (filter.filament === null || o.filament === filter.filament);
function narrow(change) {
  Object.assign(filter, change);
  // What is added goes onto the plate that is listed, or it would be missing from the list it was added to.
  send('filter', { plate: filter.plate });
  show();
}

/** Each number in use, with how many parts have it. */
function inUse(what) {
  const counts = new Map();
  for (const o of state.objects) counts.set(o[what], (counts.get(o[what]) ?? 0) + 1);
  return [...counts].sort(([a], [b]) => a - b);
}
const spoolName = n => state.spools[n - 1]?.name ? `${n} - ${state.spools[n - 1].name}` : String(n);

function showObjects() {
  const narrowed = filter.plate !== null || filter.filament !== null;
  $('filter').hidden = !narrowed;
  $('filter').firstElementChild.textContent = [filter.plate === null ? '' : `Plate ${filter.plate}`, filter.filament === null ? '' : `Filament ${filter.filament}`]
    .filter(Boolean).join(', ') + ` - ${state.objects.filter(isListed).length} of ${state.objects.length}`;
  const others = state.people.filter(p => p.id !== me), headed = new Set();
  const rows = state.objects.filter(isListed).flatMap(o => {
    const a = state.assemblies.find(x => x.id === o.assembly);
    if (!a) return [o];
    if (headed.has(a.id)) return [];
    headed.add(a.id);
    return [a, ...(isOpen(a) ? state.objects.filter(m => m.assembly === a.id && isListed(m)) : [])];
  });
  $('objects').replaceChildren(...rows.map(o => {
    if (!o.mesh) return assemblyRow(o);
    const dot = element('span', { className: 'dot' });
    dot.style.background = o.colour;
    const row = element('li', { className: `${o.hidden || o.locked ? 'off' : ''}${o.assembly ? ' part' : ''}` }, dot, element('span', { className: 'name', textContent: o.name }),
      ...others.filter(p => p.picks.includes(o.id)).map(p => {
        const who = element('span', { className: 'who', title: `${p.name} has this selected` });
        who.style.background = p.colour;
        return who;
      }), ...eyeAndLock(o.hidden, o.locked, change => send('object', { id: o.id, ...change })));
    row.setAttribute('aria-selected', state.picks.includes(o.id));
    row.onclick = e => pick(o.id, e.ctrlKey || e.metaKey || switches.sticky, true);
    row.oncontextmenu = e => {
      e.preventDefault();
      if (!free() || o.hidden || o.locked) return;
      if (!state.picks.includes(o.id)) pick(o.id, false, true);
      openMenu(objectMenu(), e.clientX, e.clientY);
    };
    return row;
  }));
  $('lock-move').hidden = !rules();
  $('lock-move').setAttribute('aria-pressed', switches.lockMove);
  $('sticky').setAttribute('aria-pressed', switches.sticky);
  for (const b of $('selecting').children) b.disabled = !free() || state.picks.length < (+b.dataset.needs || 0);
  $('list-menu').disabled = !free() || !state.objects.length;
}

const tidy = n => String(Math.round(n * 1e4) / 1e4);
function sizeOf(o) {
  const box = view.objects.get(o.id)?.shape?.geometry.boundingBox;
  return box ? o.s.map((s, i) => Math.abs(s) * (box.max.getComponent(i) - box.min.getComponent(i))) : [0, 0, 0];
}

const NUMBERS = { move: ['Position (mm)', 'p'], scale: ['Size (mm)', null], rotate: ['Rotation (degrees)', 'r'] };
const LETTERS = { move: 'XYZ', scale: 'WDH', rotate: ['Roll', 'Pitch', 'Yaw'] };
const boxes = []; // { input, kind, axis, bar, letter }

/**
 * The switches of the bar under the view in Advanced, named and set out as the app has them. Each
 * browser's own, and kept. Classic has none of them, and goes by its own ways as it always did.
 */
const switches = { snap: 0, contact: false, bedMove: false, snapTurn: true, percent: false, uniform: false, oneSide: false, bedSize: true, each: false, lockMove: false, sticky: false,
  ...JSON.parse(localStorage.getItem('bar') ?? '{}') };
const rules = () => look === 'advanced' ? switches : null;
function turnSwitch(name, value) {
  switches[name] = value;
  localStorage.setItem('bar', JSON.stringify(switches));
  if (state) show();
}

function numberBox(kind, axis, className) {
  const input = element('input', { type: 'text', inputMode: 'decimal', autocomplete: 'off', className });
  input.setAttribute('aria-label', `${NUMBERS[kind][0]} ${'XYZ'[axis]}`);
  input.onkeydown = e => { if (e.key === 'Enter') input.blur(); };
  const bar = !!className;
  input.onchange = () => type(kind, axis, input, bar);
  boxes.push({ input, kind, axis, bar });
  return input;
}

const valuesOf = (o, kind) => kind === 'scale' ? sizeOf(o) : o[NUMBERS[kind][1]];

/** What a box in the bar says: of one part, or of several what they have in common or come to together. */
function barValue(kind, axis) {
  const chosen = picked(), each = !!rules()?.each, percent = kind === 'scale' && rules()?.percent;
  const own = o => percent ? Math.abs(o.s[axis]) * 100 : valuesOf(o, kind)[axis];
  if (chosen.length === 1) return own(chosen[0]);
  if (kind !== 'rotate' && !each) {
    const box = view.bounds(state.picks);
    if (box.isEmpty()) return null;
    if (percent) return 100;
    return (kind === 'move' ? box.getCenter(new THREE.Vector3()) : box.getSize(new THREE.Vector3())).getComponent(axis);
  }
  const all = chosen.map(own);
  return all.every(v => Math.abs(v - all[0]) < 1e-3) ? all[0] : null;
}

/** A number typed in the bar of Advanced, or for several at once: by the same rules as a drag. */
function typeInBar(kind, axis, n) {
  const chosen = picked().filter(o => !o.locked), objects = chosen.map(o => view.objects.get(o.id)).filter(o => o?.shape);
  if (!objects.length || objects.length < chosen.length) return;
  const each = objects.length > 1 && !!rules()?.each, name = 'xyz'[axis];
  const start = gizmo.grasp(objects), way = new THREE.Vector3().setComponent(axis, 1);

  if (kind === 'move') {
    const by = n - barValue(kind, axis);
    for (const s of start) {
      const matrix = s.matrix.clone();
      matrix.elements[12 + axis] = objects.length === 1 || each ? n : matrix.elements[12 + axis] + by;
      view.place(s.o, matrix);
    }
    if (rules()?.bedMove) gizmo.hold(start, !each);
  } else if (kind === 'rotate') {
    for (const { o } of start) {
      const r = [...o.state.r];
      r[axis] = n;
      view.place(o, matrixOf({ ...o.state, r }));
    }
  } else {
    const lots = objects.length === 1 || each ? start.map(s => [s]) : [start];
    for (const lot of lots) {
      const alone = lot.length === 1, o = lot[0].o.state;
      const now = alone ? sizeOf(o)[axis] : barValue('scale', axis) === null ? 0 : view.bounds(state.picks).getSize(new THREE.Vector3()).getComponent(axis);
      const ratio = !rules()?.percent ? n / now : alone ? n / 100 / Math.abs(o.s[axis]) : n / 100;
      if (!(now > 1e-4) || !Number.isFinite(ratio) || ratio <= 0) return;
      const along = alone ? way.clone().applyQuaternion(new THREE.Quaternion().setFromRotationMatrix(new THREE.Matrix4().extractRotation(lot[0].matrix))) : way;
      gizmo.resize(lot, name, along, { centre: view.bounds(state.picks).getCenter(new THREE.Vector3()), extent: now, ratio, uniform: !!rules()?.uniform, oneSide: false });
    }
    if (rules()?.bedSize) gizmo.hold(start, !each, true);
  }
  view.draw();
  const sent = send('move', { label: { move: 'Move', rotate: 'Rotate', scale: 'Resize' }[kind], items: objects.map(placing) });
  for (const o of chosen) held.set(o.id, sent);
}

function type(kind, axis, input, bar) {
  const [o] = picked(), n = parseFloat(input.value.replace(',', '.'));
  if (bar && (rules() || state.picks.length > 1)) {
    if (loose() && Number.isFinite(n) && (kind !== 'scale' || n > 0)) typeInBar(kind, axis, n);
    else showProperties();
    return;
  }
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

  const one = chosen.length === 1 ? chosen[0] : null, whole = wholeOne();
  const name = $('name');
  if (name !== document.activeElement) name.value = whole ? whole.name : one ? one.name : `${chosen.length} objects`;
  name.disabled = !one && !whole || !free();
  $('name-of').textContent = whole ? 'Assembly' : 'Name';
  $('assembly').hidden = !whole;
  for (const b of $('assembly').children) b.disabled = !free();
  $('to-axes').disabled = !free() || !isTurned();
  const shared = what => chosen.every(o => o[what] === chosen[0][what]) ? chosen[0][what] : null;
  const filament = shared('filament'), plate = shared('plate');
  const names = JSON.stringify(state.spools);
  if ($('filament').dataset.names !== names) {
    $('filament').dataset.names = names;
    $('filament').replaceChildren(element('option', { value: '', textContent: 'mixed', hidden: true }),
      ...state.spools.map((_, i) => element('option', { value: String(i + 1), textContent: spoolName(i + 1) })));
  }
  $('filament').value = filament ?? '';
  $('filament').disabled = $('plate').disabled = $('spools-button').disabled = !free();
  $('print').querySelector('.dot').style.background = filament === null ? 'none' : state.spools[filament - 1].colour;
  if ($('plate') !== document.activeElement) $('plate').value = plate ?? '';
  $('plate').placeholder = plate === null ? 'mixed' : '';

  for (const { input, kind, axis, bar } of boxes) {
    const several = bar && !one && (kind !== 'rotate' || !!rules()?.each), value = one || several ? (bar ? barValue(kind, axis) : valuesOf(one, kind)[axis]) : null;
    input.disabled = !one && !several || !!one?.locked || !loose() || kind === 'scale' && state.movable === 'turn';
    input.placeholder = several && value === null ? 'mixed' : '';
    if (input !== document.activeElement) input.value = value === null ? '' : tidy(value);
  }
  for (const b of $('manip').querySelectorAll('[data-switch]')) {
    if (b.type === 'radio') b.checked = String(switches[b.dataset.switch]) === b.value;
    else b.setAttribute('aria-pressed', switches[b.dataset.switch]);
  }
  $('each').hidden = !!one;
  for (const b of $('manip').querySelectorAll('[data-mode]')) {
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

/**
 * How far a drag may go before it meets something, which the server works out as the app does. What
 * is known of a way is used at once; for a new one the part waits where it is for the answer, so it
 * is never seen inside what it should have stopped at.
 */
const contact = {
  known: new Map(), asking: null, next: null, n: 0,
  /** Says through `go` what part of `by` can be gone. */
  limit(start, by, go) {
    const length = by.length();
    if (length < 1e-4) { this.next = null; go(1); return; }
    const way = by.clone().divideScalar(length), key = way.toArray().map(v => v.toFixed(2)).join();
    if (this.start !== start) { this.start = start; this.known.clear(); }
    if (this.known.has(key)) { this.next = null; go(Math.min(1, this.known.get(key) / length)); return; }
    this.next = { start, by: by.clone(), go };
    if (this.asking) return;
    this.asking = { n: ++this.n, key, start };
    send('contact', { ask: this.n, ids: start.map(s => s.o.state.id), way: way.toArray() });
  },
  hear({ ask, far }) {
    if (this.asking?.n !== ask) return;
    const { key, start } = this.asking;
    this.asking = null;
    if (start === this.start) this.known.set(key, far ?? Infinity);
    const { next } = this;
    this.next = null;
    // Let go of meanwhile, it stays where it was let go of.
    if (!next || next.start !== this.start || !gizmo.drag && press?.start !== next.start) return;
    this.limit(next.start, next.by, next.go);
    view.draw();
  }
};

let lastDrag = 0;
const gizmo = new Gizmo(view, $('overlay'), {
  rules,
  contact: (start, by, go) => contact.limit(start, by, go),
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
let press = null, right = null;

// In the capture phase, to be ahead of the camera's own listener: a press on a part is for the part.
canvas.addEventListener('pointerdown', e => {
  if (pad.active) { document.activeElement?.blur(); pad.down(e); return; }
  right = e.button === 2 && state ? { x: e.offsetX, y: e.offsetY } : null;
  if (e.button !== 0 || !state) { press = null; return; }
  document.activeElement?.blur();
  const hit = view.under(e.offsetX, e.offsetY);
  press = { x: e.offsetX, y: e.offsetY, hit, add: e.ctrlKey || e.metaKey, alone: e.altKey, sticky: switches.sticky, moved: false };
  const o = hit && state.objects.find(s => s.id === hit.id);
  press.body = !!o && !o.locked && !press.add && (free() || loose() && state.picks.includes(o.id) && !state.tool.picks);
  if (!press.body) return;

  view.controls.enabled = false;
  canvas.setPointerCapture(e.pointerId);
  // What a click is for is only known when it is let go of: one of several may be about to be dragged with the rest.
  press.many = state.picks.includes(hit.id) && (press.sticky || state.picks.length > 1);
  if (!state.picks.includes(hit.id)) pick(hit.id, press.sticky, press.alone);
}, true);

canvas.addEventListener('pointermove', e => {
  if (pad.active) { pad.move(e); return; }
  if (right && Math.hypot(e.offsetX - right.x, e.offsetY - right.y) >= 4) right = null;
  if (!press) return;
  if (!press.moved && Math.hypot(e.offsetX - press.x, e.offsetY - press.y) < 4) return;
  press.moved = true;
  if (!press.body) return;
  if (rules()?.lockMove && mode !== 'move') {
    if (!press.told) tell('Lock move is on. Choose Move in the bar below to drag a part, or use its handles.');
    press.told = true;
    return;
  }

  if (!press.start) {
    const ids = state.picks.includes(press.hit.id) ? state.picks : [press.hit.id];
    press.start = gizmo.grasp(ids.map(id => view.objects.get(id)).filter(o => o && !o.state.locked));
    press.plane = new THREE.Plane(new THREE.Vector3(0, 0, 1), -press.hit.point.z);
  }
  const at = view.ray(e.offsetX, e.offsetY).ray.intersectPlane(press.plane, new THREE.Vector3());
  if (!at || at.distanceTo(view.camera.position) > 4000) return;
  const by = at.sub(press.hit.point);
  const now = rules(), [x, y] = press.start[0].matrix.elements.slice(12, 14);
  if (now && e.shiftKey) by[Math.abs(by.x) >= Math.abs(by.y) ? 'y' : 'x'] = 0;
  if (now?.snap) by.set(snapTravel(x, by.x, now.snap), snapTravel(y, by.y, now.snap), 0);
  else by.set(Math.round(by.x * 10) / 10, Math.round(by.y * 10) / 10, 0);
  const { start } = press;
  const go = part => {
    gizmo.slide(start, by.clone().multiplyScalar(part));
    view.draw();
    gizmo.moves(start.map(s => s.o));
  };
  if (now?.contact) contact.limit(start, by, go);
  else go(1);
}, true);

const release = e => {
  if (pad.active) { pad.up(e); return; }
  if (e.button === 2) {
    // Here and not on the browser's own event for it, which some send as the button goes down,
    // when it is not known yet whether the view is about to be slid.
    if (right && e.type === 'pointerup') viewMenu(e);
    right = null;
    return;
  }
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
    if (!was.add && !was.sticky && state.picks.length) pick(null, false);
  } else if (!was.body || was.many) {
    pick(was.hit.id, was.add || was.sticky, was.alone);
  }
};
canvas.addEventListener('pointerup', release, true);
canvas.addEventListener('pointercancel', release, true);
$('view').addEventListener('contextmenu', e => e.preventDefault());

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

// --- What the right button offers: the app's own menus, but for what the web has not got ------

const isTurned = () => picked().some(o => o.r.some(angle => angle !== 0));
const entry = (name, text, act, can = true, key = '') => ({ name, text, act, can, key });
/** One that opens another menu in its place. */
const more = (name, text, entries, can = true) => ({ name, text, can, key: '›', act: () => openMenu(entries(), menuAt.x, menuAt.y) });
const menuAt = { x: 0, y: 0 };

/** Every number in use, the selection's own ticked, and the next one free. */
function numbers(what, most, label) {
  const used = inUse(what).map(([n]) => n), next = Math.min(Math.max(1, ...used) + 1, most), chosen = picked();
  return [...new Set([...used, next])].sort((a, b) => a - b).map(n => entry(chosen.every(o => o[what] === n) ? 'Check' : 'Blank',
    used.includes(n) ? label(n) : `${label(n)} - new`, () => run(what, String(n))));
}
const selectionFiles = () => ['stl', '3mf', 'obj'].map(kind => entry('Export', kind.toUpperCase(), () => download(kind, true)));
const below = (button, entries) => { const at = button.getBoundingClientRect(); openMenu(entries, at.left, at.bottom + 3); };

function objectMenu() {
  const chosen = picked(), whole = wholeOne();
  return [
    entry('Duplicate', 'Duplicate', () => run('duplicate'), true, 'Ctrl+D'), entry('Delete', 'Delete', () => run('delete'), true, 'Del'),
    entry('Text', 'Rename', () => { $('name').focus(); $('name').select(); }, chosen.length === 1 || !!whole), null,
    entry('RowHidden', 'Hide', () => run('hideselection'), true, 'H'), entry('RowShown', 'Show only this', () => run('showonly')),
    entry('RowLocked', 'Lock', () => run('lockselection'), true, 'L'), null,
    entry('Colour', 'Color…', pickColour), more('Plate', 'Plate', () => numbers('plate', 99, n => `Plate ${n}`)),
    more('Colour', 'Filament', () => numbers('filament', 16, n => `Filament ${spoolName(n)}`)), null,
    ...(whole ? [entry('Assembly', 'Reassemble', () => run('reassemble')), entry('Ungroup', 'Ungroup', () => run('ungroup'))]
      : [entry('Assembly', state.whole.length === 1 ? 'Add to the assembly' : 'Make assembly', () => run('assemble'))]),
    entry('Ungroup', 'Leave assembly', () => run('leaveassembly'), chosen.some(o => o.assembly)), null,
    entry('DropToPlate', 'Drop to plate', () => run('settle')), entry('ToAxes', 'Align to axes', () => run('toaxes'), isTurned()),
    entry('Repair', 'Repair', () => run('repair')), null, more('Export', 'Download selection', selectionFiles)];
}

const plateMenu = () => [
  entry('Paste', 'Paste', () => run('paste'), true, 'Ctrl+V'), entry('SelectAll', 'Select all', () => run('selectall'), state.objects.length > 0, 'Ctrl+A'),
  entry('RowShown', 'Show all', () => run('showall'), state.objects.some(o => o.hidden), 'Alt+H'), null,
  ...['Cube', 'Cylinder', 'Cone', 'Sphere', 'Pyramid', 'Wedge'].map(name => entry(name, name, () => run('insert', name)))];

function listMenu() {
  const any = state.objects.length > 0, chosen = state.picks.length > 0;
  const by = (what, label) => () => [entry(filter[what] === null ? 'Check' : 'Blank', 'All', () => narrow({ [what]: null })), null,
    ...inUse(what).map(([n, count]) => entry(filter[what] === n ? 'Check' : 'Blank', `${label(n)} (${count})`, () => narrow({ [what]: n })))];
  const narrowed = filter.plate !== null || filter.filament !== null;
  const fold = open => () => { for (const a of state.assemblies) folds.set(a.id, open); showObjects(); };
  return [
    more('Plate', 'Filter by plate', by('plate', n => `Plate ${n}`), any), more('Colour', 'Filter by filament', by('filament', n => `Filament ${spoolName(n)}`), any),
    entry('RowShown', 'Show only the listed objects', () => send('showlisted', filter), narrowed),
    entry('Blank', 'Clear the filter', () => narrow({ plate: null, filament: null }), narrowed), null,
    entry('RowShown', 'Show all', () => run('showall'), state.objects.some(o => o.hidden), 'Alt+H'),
    entry('RowHidden', 'Hide all', () => run('hideall'), state.objects.some(o => !o.hidden)),
    entry('RowHidden', 'Hide the selection', () => run('hideselection'), chosen, 'H'),
    entry('RowShown', 'Show only the selection', () => run('showonly'), chosen),
    entry('InvertSelection', 'Swap shown and hidden', () => run('swaphidden'), any), null,
    entry('RowLocked', 'Lock all', () => run('lockall'), state.objects.some(o => !o.locked)),
    entry('RowUnlocked', 'Unlock all', () => run('unlockall'), state.objects.some(o => o.locked), 'Alt+L'),
    entry('RowLocked', 'Lock the selection', () => run('lockselection'), chosen, 'L'),
    entry('InvertSelection', 'Swap locked and unlocked', () => run('swaplocked'), any),
    ...(state.assemblies.length ? [null, entry('FoldOpen', 'Expand all assemblies', fold(true)), entry('FoldShut', 'Collapse all assemblies', fold(false))] : [])];
}

/** The menu at a point, kept on the page. */
function openMenu(entries, x, y) {
  closePops();
  Object.assign(menuAt, { x, y });
  const pop = $('context');
  pop.replaceChildren(...entries.map(e => e
    ? element('button', { type: 'button', disabled: !e.can, onclick: () => { closePops(); e.act(); } }, icon(e.name), e.text, ...(e.key ? [element('small', { textContent: e.key })] : []))
    : element('hr')));
  pop.hidden = false;
  const size = pop.getBoundingClientRect();
  pop.style.left = `${Math.max(4, Math.min(x, innerWidth - size.width - 4))}px`;
  pop.style.top = `${Math.max(4, Math.min(y, innerHeight - size.height - 4))}px`;
}

/** A part that is not selected is selected first, so the menu is plainly about what it was opened on. */
function viewMenu(e) {
  if (!free()) return;
  const hit = view.under(e.offsetX, e.offsetY), o = hit && state.objects.find(s => s.id === hit.id);
  if (!o || o.locked) { openMenu(plateMenu(), e.clientX, e.clientY); return; }
  if (!state.picks.includes(o.id)) pick(o.id, false, e.altKey);
  openMenu(objectMenu(), e.clientX, e.clientY);
}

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

async function download(extension, selected = false) {
  const answer = await fetch(`/api/export/${session}/scene.${extension}${selected ? `?selected=${me}` : ''}`);
  if (!answer.ok) { tell(selected ? 'There is nothing selected to save.' : 'There is nothing on the plate to save.'); return; }
  const [only] = picked(), title = state.project ? titleOf(state.project) : state.window?.name;
  const name = selected && state.picks.length === 1 ? only.name : selected && wholeOne() ? wholeOne().name : title || '3dfastcraft';
  const url = URL.createObjectURL(await answer.blob());
  element('a', { href: url, download: `${name.replace(/[<>:"/\\|?*]/g, '_')}.${extension}` }).click();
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
  menuRow('Export', 'Download STL', () => download('stl')), menuRow('Export', 'Download 3MF', () => download('3mf')), menuRow('Export', 'Download OBJ', () => download('obj')),
  Object.assign(menuRow('Export', 'Download selection', () => openMenu(selectionFiles(), 8, 46)), { id: 'menu-selection' }));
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
$('name').onchange = () => {
  const [o] = picked(), whole = wholeOne();
  if (whole) send('assembly', { id: whole.id, name: $('name').value });
  else if (o) send('object', { id: o.id, name: $('name').value });
};
$('assembly').append(...[['Reassemble', 'reassemble', 'Puts every part back where it was when the assembly was made or last updated'],
  ['Update', 'updateassembly', 'Makes where the parts are now the place Reassemble puts them back to'],
  ['Ungroup', 'ungroup', 'Takes the assembly apart. Its parts stay where they are, on their own']].map(([label, cmd, title]) =>
  element('button', { type: 'button', className: 'plain', textContent: label, title, onclick: () => run(cmd) })));
$('filter').lastElementChild.onclick = () => narrow({ plate: null, filament: null });
$('filament').onchange = () => run('filament', $('filament').value);
$('plate').onchange = () => { const n = Math.round(+$('plate').value); if (n >= 1 && n <= 99) run('plate', String(n)); else showProperties(); };
$('plate').onkeydown = e => { if (e.key === 'Enter') $('plate').blur(); };
$('spools-button').setAttribute('aria-expanded', 'false');
$('spools-button').onclick = () => {
  if (!$('spools').hidden) { closePops(); return; }
  $('spools').querySelector('div').replaceChildren(...state.spools.map((s, i) => element('label', {}, element('b', { textContent: i + 1 }),
    Object.assign(element('input', { type: 'color', value: s.colour }), { ariaLabel: `Color of filament ${i + 1}` }),
    Object.assign(element('input', { type: 'text', value: s.name, maxLength: 40, autocomplete: 'off' }), { ariaLabel: `Name of filament ${i + 1}` }))));
  closePops();
  const at = $('spools-button').getBoundingClientRect(), pop = $('spools');
  pop.hidden = false;
  $('spools-button').setAttribute('aria-expanded', 'true');
  const size = pop.getBoundingClientRect();
  pop.style.left = `${Math.max(4, Math.min(at.right, innerWidth - 8) - size.width)}px`;
  pop.style.top = `${Math.max(4, Math.min(at.bottom + 4, innerHeight - size.height - 4))}px`;
};
$('spools').onsubmit = e => {
  e.preventDefault();
  send('spools', { slots: [...$('spools').querySelectorAll('label')].map(row => ({ colour: row.children[1].value, name: row.children[2].value })) });
  closePops();
};
$('list-menu').append(icon('More'));
$('list-menu').onclick = () => {
  if ($('list-menu').getAttribute('aria-expanded') === 'true') { closePops(); return; }
  const at = $('list-menu').getBoundingClientRect();
  openMenu(listMenu(), at.right - 236, at.bottom + 3);
  $('list-menu').setAttribute('aria-expanded', 'true');
};
$('context').addEventListener('contextmenu', e => e.preventDefault());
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

$('selecting').append(...[['Assembly', 'Assembly', 'assemble', 1], ['Group', 'Group', 'group', 2], ['Ungroup', 'Ungroup', 'ungroup', 1], ['Select all', 'SelectAll', 'selectall', 0],
  ['Deselect', 'DeselectAll', 'deselect', 1], ['Invert', 'InvertSelection', 'invert', 0]].map(([label, name, cmd, needs]) => {
  const b = element('button', { type: 'button', onclick: () => run(cmd) }, icon(name), label);
  b.dataset.needs = needs;
  return b;
}));
$('selecting').children[2].after(element('button', { id: 'lock-move', type: 'button',
  title: 'Lock move - on: a part is moved by dragging it only while Move is chosen in the bar under the view. In Rotate and Resize, dragging a part does nothing; its rings and handles still work.',
  onclick: () => turnSwitch('lockMove', !switches.lockMove) }, icon('LockMove'), 'Lock move'));
$('selecting').append(element('button', { id: 'sticky', type: 'button', title: 'Sticky selection - on: clicking an object adds or removes just that object, leaving the rest selected',
  onclick: () => turnSwitch('sticky', !switches.sticky) }, icon('Sticky'), 'Sticky'));

$('numbers').append(...Object.keys(NUMBERS).flatMap(kind => [element('h2', { textContent: NUMBERS[kind][0] }),
  element('div', { className: 'row' }, ...[0, 1, 2].flatMap(axis => ['XYZ'[axis], numberBox(kind, axis, '')]))]));

$('manip').append(...[['move', 'Move'], ['rotate', 'Rotate'], ['scale', 'Resize']].map(([name, title]) => {
  const b = element('button', { type: 'button', title, onclick: () => { mode = name; show(); } }, icon({ move: 'Move', rotate: 'Rotate', scale: 'Scale' }[name]));
  b.dataset.mode = name;
  return b;
}), element('i', { className: 'extra' }), ...Object.keys(NUMBERS).flatMap(kind => [0, 1, 2].map(axis => {
  const letter = element('b', { textContent: 'XYZ'[axis] });
  const label = element('label', { className: `of-${'xyz'[axis]}` }, letter, numberBox(kind, axis, 'xyz'[axis]));
  boxes.at(-1).letter = letter;
  label.dataset.for = kind;
  return label;
})), ...Object.keys(NUMBERS).map(kind => {
  const unit = element('span', { textContent: kind === 'rotate' ? 'deg' : 'mm' });
  unit.dataset.for = kind;
  return unit;
}), ...(() => {
  const toggle = (name, iconName, title) => {
    const b = element('button', { type: 'button', className: 'extra', title, onclick: () => turnSwitch(name, !switches[name]) }, icon(iconName));
    b.dataset.switch = name;
    return b;
  };
  const choice = (name, value, label, title = '') => {
    const b = element('input', { type: 'radio', name: `bar-${name}`, value: String(value), onchange: () => turnSwitch(name, value) });
    b.dataset.switch = name;
    return element('label', { className: 'extra', title }, b, label);
  };
  const set = (kind, ...parts) => {
    const e = element('div', { className: 'set' }, ...parts);
    e.dataset.for = kind;
    return e;
  };
  return [
    set('move', element('span', { className: 'extra', textContent: 'Snap' }), choice('snap', 0, 'off'), choice('snap', 1, '1', 'Snap moves to whole millimeters'),
      choice('snap', 5, '5', 'Snap moves to 5 mm'), element('span', { className: 'extra', textContent: 'mm' }),
      toggle('contact', 'Contact', 'Stop where the object meets another rather than passing through it (C)'),
      toggle('bedMove', 'KeepOnBed', 'Keep on plate: nothing is moved below the plate. Off: parts go wherever they are put, into the plate too.')),
    set('rotate', toggle('snapTurn', 'SnapTurn', 'Snap rotation to 15 degree steps. Shift does the opposite.'),
      element('button', { id: 'to-axes', type: 'button', title: 'Align to axes: sets the angles to zero without moving the part, so the arrows line up with the table again',
        onclick: () => run('toaxes') }, icon('ToAxes'))),
    set('scale', choice('percent', false, 'mm', 'Resize in lengths'), choice('percent', true, '%', 'Resize in per cent of the size it came in at'),
      toggle('uniform', 'Proportions', 'Keep proportions while resizing. Hold Ctrl while dragging a handle to do the opposite.'),
      toggle('oneSide', 'OneSide', 'Grow one way only, holding the opposite face still (O). Hold Alt while dragging a handle to do the opposite.'),
      toggle('bedSize', 'KeepOnBed', 'Keep on plate: nothing is resized below the plate - a part that would grow into it is lifted out.')),
    Object.assign(toggle('each', 'Each', 'Each: move, turn and resize every selected object on its own, around its own center. Off: the selection moves as one.'), { id: 'each' })];
})());

document.addEventListener('keydown', e => {
  if (e.key === 'Escape') {
    if (document.querySelector('.pop:not([hidden])')) closePops();
    else if (library.isOpen) library.close();
    else if (state?.tool && !state.busy) run('cancel');
    return;
  }
  if (e.target.closest('input, select') || library.isOpen || !$('projects').hidden) return;
  // By the place of the key where the layout has no Latin letters: with a Russian one on, Ctrl+Z came as another letter and did nothing.
  const key = /^Key[A-Z]$/.test(e.code) && !/^[a-z]$/i.test(e.key) ? e.code[3].toLowerCase() : e.key.toLowerCase();
  if (pad.active && !e.ctrlKey && !e.metaKey) {
    if (key === 'enter') pad.ask('close');
    else if (key === 'backspace') pad.ask('undo');
    else return;
    e.preventDefault();
    return;
  }
  if (rules() && !e.ctrlKey && !e.metaKey && !e.altKey && state?.picks.length && 'mrsco'.includes(key) && key.length === 1) {
    // The app's own keys for the bar.
    if (key === 'c') turnSwitch('contact', !switches.contact);
    else if (key === 'o') turnSwitch('oneSide', !switches.oneSide);
    else if (loose()) { mode = { m: 'move', r: 'rotate', s: 'scale' }[key]; show(); }
    e.preventDefault();
    return;
  }
  if (key === 'delete') run('delete');
  else if ((key === 'h' || key === 'l') && !e.ctrlKey && !e.metaKey) {
    if (!free()) return;
    if (e.altKey) { if (state.objects.some(o => key === 'h' ? o.hidden : o.locked)) run(key === 'h' ? 'showall' : 'unlockall'); }
    else if (state.picks.length) run(key === 'h' ? 'hideselection' : 'lockselection');
  }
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
