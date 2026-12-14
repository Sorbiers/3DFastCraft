// The page round the view: what the server says is shown, and what is clicked is asked of the
// server. Nothing is worked out here that the server knows - this end only draws.
import { View, THREE } from './scene.js';
import { Gizmo, placing, matrixOf } from './gizmo.js';

const $ = id => document.getElementById(id);

// The app's own icons, from View/Icons.xaml.
const ICONS = {
  menu: 'M4,7 L20,7 M4,12 L20,12 M4,17 L20,17',
  plus: 'M12,5 L12,19 M5,12 L19,12',
  custom: 'M4,7 L12,3 L20,7 L20,17 L12,21 L4,17 Z M4,7 L12,11 L20,7 M12,11 L12,21 M8,5 L8,19 M16,5 L16,19 M4,12 L12,16 L20,12',
  cube: 'M4,7 L12,3 L20,7 L20,17 L12,21 L4,17 Z M4,7 L12,11 L20,7 M12,11 L12,21',
  cylinder: 'M5,6 A7,3 0 1 1 19,6 A7,3 0 1 1 5,6 M5,6 L5,18 A7,3 0 0 0 19,18 L19,6',
  pyramid: 'M12,3 L21,19 L3,19 Z M12,3 L12,19 M3,19 L12,15 L21,19',
  cone: 'M12,3 L20,19 A8,3 0 0 1 4,19 Z',
  sphere: 'M12,3 A9,9 0 1 1 11.9,3 Z M3,12 A9,4 0 0 0 21,12',
  hexagon: 'M8,4 L16,4 L20,12 L16,20 L8,20 L4,12 Z',
  wedge: 'M3,19 L21,19 L21,7 Z M3,19 L3,15 L21,4 L21,7',
  torus: 'M12,5 A10,7 0 1 1 11.9,5 Z M12,10 A4,2.5 0 1 1 11.9,10 Z',
  tetrahedron: 'M12,3 L21,19 L3,19 Z M12,3 L9,19 M9,19 L21,19',
  duplicate: 'M8,3 L20,3 L20,15 M4,7 L16,7 L16,21 L4,21 Z',
  copy: 'M4,4 L14,4 L14,14 L4,14 Z M9,9 L20,9 L20,20 L9,20 Z',
  cut: 'M6,3 L15,14 M18,3 L9,14 M10.5,17.5 A2.5,2.5 0 1 1 5.5,17.5 A2.5,2.5 0 1 1 10.5,17.5 M18.5,17.5 A2.5,2.5 0 1 1 13.5,17.5 A2.5,2.5 0 1 1 18.5,17.5',
  paste: 'M9,5 L6,5 L6,21 L18,21 L18,5 L15,5 M9,7 L15,7 L15,3 L9,3 Z',
  remove: 'M5,6 L19,6 M9,6 L9,3 L15,3 L15,6 M7,6 L8,21 L16,21 L17,6 M11,10 L11,17 M14,10 L14,17',
  settle: 'M12,3 L12,14 M8,10 L12,14 L16,10 M3,19 L21,19',
  mirror: 'M12,3 L12,21 M9,7 L4,12 L9,17 Z M15,7 L20,12 L15,17 Z',
  measure: 'M3,15 L15,3 L21,9 L9,21 Z M6,12 L8,14 M9,9 L12,12 M12,6 L15,9',
  simplify: 'M12,3 L21,19 L3,19 Z M7.5,11 L16.5,11 L12,19 Z',
  split: 'M4,4 L10,4 L10,20 L4,20 Z M14,4 L20,4 L20,20 L14,20 Z',
  smooth: 'M3,16 C7,4 11,4 12,12 C13,20 17,20 21,8',
  emboss: 'M4,6 L4,4 L20,4 L20,6 M12,4 L12,20 M9,20 L15,20',
  extrude: 'M6,3 L18,3 L18,9 L6,9 Z M6,9 L6,20 M18,9 L18,20 M3,20 L21,20',
  merge: 'M9,12 A6,6 0 1 1 8.9,12 Z M15,12 A6,6 0 1 1 14.9,12 Z M12,6.7 L12,17.3',
  intersect: 'M9,12 A6,6 0 1 1 8.9,12 Z M15,12 A6,6 0 1 1 14.9,12 Z M12,6.7 A6,6 0 0 0 12,17.3 A6,6 0 0 0 12,6.7',
  subtract: 'M9,12 A6,6 0 1 1 8.9,12 Z M15,12 A6,6 0 1 1 14.9,12 Z',
  hollow: 'M4,4 L20,4 L20,20 L4,20 Z M8,8 L16,8 L16,16 L8,16 Z',
  colour: 'M12,3 A9,9 0 1 0 12,21 A2,2 0 0 0 12,17 A2,2 0 0 1 12,13 L16,13 A5,5 0 0 0 12,3 Z M8,7.5 A1,1 0 1 1 7.9,7.5 Z M13,6.5 A1,1 0 1 1 12.9,6.5 Z M6.5,12 A1,1 0 1 1 6.4,12 Z',
  texture: 'M3,3 L21,3 L21,21 L3,21 Z M3,9 L9,3 M3,15 L15,3 M3,21 L21,3 M9,21 L21,9 M15,21 L21,15 M3,15 L9,21 M3,9 L15,21 M3,3 L21,21 M9,3 L21,15 M15,3 L21,9',
  centre: 'M4,9 L4,4 L9,4 M15,4 L20,4 L20,9 M20,15 L20,20 L15,20 M9,20 L4,20 L4,15 M9,9 L15,9 L15,15 L9,15 Z',
  shadows: 'M12,3 A6,6 0 1 1 11.9,3 Z M4,19 A8,2.2 0 1 1 20,19 A8,2.2 0 1 1 4,19',
  wireframe: 'M12,3 L20,7.5 L20,16.5 L12,21 L4,16.5 L4,7.5 Z M4,7.5 L12,12 L20,7.5 M12,12 L12,21 M4,16.5 L12,12 L20,16.5 M4,7.5 L20,16.5 M20,7.5 L4,16.5',
  grid: 'M3,3 L21,3 L21,21 L3,21 Z M9,3 L9,21 M15,3 L15,21 M3,9 L21,9 M3,15 L21,15',
  xray: 'M12,4 L12,20 M4,12 L20,12 M6.3,6.3 L17.7,17.7 M17.7,6.3 L6.3,17.7 M12,8.5 A3.5,3.5 0 1 1 11.9,8.5 Z',
  undo: 'M9,7 L4,12 L9,17 M4,12 L15,12 A5,5 0 0 1 15,22',
  redo: 'M15,7 L20,12 L15,17 M20,12 L9,12 A5,5 0 0 0 9,22',
  save: 'M4,4 L17,4 L20,7 L20,20 L4,20 Z M8,4 L8,10 L16,10 L16,4 M7,14 L17,14 M7,17 L17,17',
  open: 'M3,19 L3,5 L9,5 L11,8 L21,8 L21,19 Z',
  fresh: 'M6,3 L14,3 L19,8 L19,21 L6,21 Z M14,3 L14,8 L19,8',
  out: 'M12,14 L12,3 M8,7 L12,3 L16,7 M4,17 L4,20 L20,20 L20,17',
  group: 'M3,3 L15,3 L15,15 L3,15 Z M9,9 L21,9 L21,21 L9,21 Z',
  ungroup: 'M2,2 L10,2 L10,10 L2,10 Z M14,14 L22,14 L22,22 L14,22 Z',
  all: 'M3,3 L21,3 L21,21 L3,21 Z M8,8 L16,8 L16,16 L8,16 Z',
  none: 'M12,3 A9,9 0 1 1 11.9,3 Z',
  invert: 'M12,3 A9,9 0 1 1 11.9,3 Z M12,3 L12,21 M12,7 L17,4.5 M12,11 L20.2,6.9 M12,15 L21,10.5 M12,19 L19.5,15.2',
  move: 'M12,2 L12,22 M2,12 L22,12 M9,5 L12,2 L15,5 M9,19 L12,22 L15,19 M5,9 L2,12 L5,15 M19,9 L22,12 L19,15',
  rotate: 'M7,6 A8,8 0 1 0 14,4.3 M11,2 L7,6 L11,10',
  scale: 'M4,4 L20,4 L20,20 L4,20 Z',
  eye: 'M2,12 C6,5 18,5 22,12 C18,19 6,19 2,12 Z M12,9 A3,3 0 1 1 11.9,9 Z',
  lock: 'M6,11 L18,11 L18,21 L6,21 Z M8,11 L8,7 A4,4 0 0 1 16,7 L16,11'
};

const icon = name => {
  const svg = document.createElementNS('http://www.w3.org/2000/svg', 'svg');
  svg.setAttribute('viewBox', '0 0 24 24');
  svg.setAttribute('class', 'icon');
  const path = document.createElementNS('http://www.w3.org/2000/svg', 'path');
  path.setAttribute('d', ICONS[name]);
  svg.append(path);
  return svg;
};

const element = (tag, properties = {}, ...children) => {
  const e = Object.assign(document.createElement(tag), properties);
  e.append(...children);
  return e;
};

// `needs` is how many objects have to be selected. A button with neither `run` nor `act` is one
// 3D Builder had and this preview has not got yet: shown, so the layout can be judged whole.
const shape = name => ({ label: name, icon: name.toLowerCase(), run: 'insert', arg: name });
const TABS = {
  Insert: [{ label: 'Add', icon: 'plus', act: () => $('file').click() }, { label: 'Custom', icon: 'custom' },
    ...['Cube', 'Cylinder', 'Pyramid', 'Cone', 'Sphere', 'Hexagon', 'Wedge', 'Torus', 'Tetrahedron'].map(shape)],
  Object: [{ label: 'Duplicate', icon: 'duplicate', run: 'duplicate', needs: 1 }, { label: 'Copy', icon: 'copy' },
    { label: 'Cut', icon: 'cut' }, { label: 'Paste', icon: 'paste' }, { label: 'Delete', icon: 'remove', run: 'delete', needs: 1 },
    { label: 'Settle', icon: 'settle', run: 'settle', needs: 1 },
    { label: 'Mirror', icon: 'mirror', act: button => toggle('mirror', button), needs: 1 }, { label: 'Measure', icon: 'measure' }],
  Edit: [{ label: 'Simplify', icon: 'simplify' }, { label: 'Split', icon: 'split' }, { label: 'Smooth', icon: 'smooth' },
    { label: 'Emboss', icon: 'emboss' }, { label: 'Extrude down', icon: 'extrude' },
    { label: 'Merge', icon: 'merge', run: 'union', needs: 2 }, { label: 'Intersect', icon: 'intersect', run: 'intersect', needs: 2 },
    { label: 'Subtract', icon: 'subtract', run: 'subtract', needs: 2 }, { label: 'Hollow', icon: 'hollow' }],
  Paint: [{ label: 'Texture', icon: 'texture', run: 'texture', needs: 1, only: true }],
  View: [{ label: 'Center view', icon: 'centre', act: () => view.centre() },
    { label: 'Shadows', icon: 'shadows', look: 'shadows' }, { label: 'Wireframe', icon: 'wireframe', look: 'wireframe' },
    { label: 'Grid', icon: 'grid', look: 'grid' }, { label: 'X-ray', icon: 'xray', look: 'xray' }]
};

let socket, session, me = null, state = null, tab = 'Insert', mode = 'move', count = 0, tries = 0;
const held = new Map(); // object id -> the request that placed it here, until the server has dealt with it

// --- The server ------------------------------------------------------------------------

function send(c, more = {}) {
  if (socket?.readyState !== WebSocket.OPEN) return 0;
  socket.send(JSON.stringify({ c, n: ++count, ...more }));
  return count;
}
const run = (cmd, arg) => send('run', arg ? { cmd, arg } : { cmd });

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
  // The key is in a cookie by now, and the address bar is no place to leave it.
  history.replaceState(null, '', session ? `/?s=${session}` : '/');
  if (session) connect();
  else await showProjects();
}

/** Opens a project by its name, or a new one, and goes to it. */
async function openProject(name) {
  const answer = await fetch('/api/session' + (name ? `?project=${encodeURIComponent(name)}` : ''), { method: 'POST' });
  if (!answer.ok) return await answer.text() || 'The server did not open it.';
  location.href = `/?s=${(await answer.json()).id}`;
  return '';
}

async function showProjects() {
  const answer = await fetch('/api/projects');
  if (!answer.ok) { stopped(await answer.text()); return; }
  const kept = await answer.json();

  $('back').hidden = !state;
  $('kept').replaceChildren(...kept.map(p => {
    const picture = element('img', { src: `/api/picture/${encodeURIComponent(p.name)}?${Date.parse(p.saved)}`, alt: '', loading: 'lazy' });
    picture.onerror = () => { picture.style.visibility = 'hidden'; };
    const when = new Date(p.saved).toLocaleString([], { dateStyle: 'medium', timeStyle: 'short' });
    return element('li', {}, element('button', {
      type: 'button',
      onclick: async () => { const why = await openProject(p.name); if (why) { $('projects').hidden = true; stopped(why); } }
    }, picture, element('b', { textContent: p.name }), element('small', { textContent: p.open ? 'Open now' : when })));
  }));
  $('projects').hidden = false;
  $('new-project').focus();
}

function connect() {
  socket = new WebSocket(`${location.protocol === 'https:' ? 'wss' : 'ws'}://${location.host}/api/live/${session}`);
  let opened = false;
  socket.onopen = () => { opened = true; tries = 0; $('gone').hidden = true; held.clear(); };
  socket.onmessage = e => hear(JSON.parse(e.data));
  socket.onclose = e => {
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
  if (answer.status !== 404) { stopped(await answer.text()); return; }
  const name = sessionStorage.getItem('project');
  if (!name || await openProject(name)) location.href = '/';
}

function hear(message) {
  if (message.t === 'hello') {
    me = message.me;
    showSwatches(message.swatches);
    showLinks(message.links);
    const name = localStorage.getItem('name');
    if (name) send('name', { name });
  } else if (message.t === 'state') {
    state = message;
    for (const [id, n] of held) if (n && state.done >= n) held.delete(id);
    show();
  } else if (message.t === 'drag') {
    view.drag(message.items.filter(i => !held.has(i.id)));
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
const picked = () => state.objects.filter(o => state.picks.includes(o.id));
/** Free to start something: nothing running, and no tool open here or at anybody else's. */
const free = () => state && !state.busy && !state.tool && !state.held;

let lastNotice = '';
function show() {
  view.show(state.objects, state.picks, state.people.filter(p => p.id !== me), held);
  view.showPreview(state.preview);
  gizmo.set(mode, state.picks, free());

  $('undo').disabled = !free() || !state.undo;
  $('redo').disabled = !free() || !state.redo;
  $('undo').title = state.undo ? `Undo ${state.undo} (Ctrl+Z)` : 'Nothing to undo';
  $('redo').title = state.redo ? `Redo ${state.redo} (Ctrl+Y)` : 'Nothing to redo';

  showRibbon();
  showTool();
  showObjects();
  showProperties();
  showPeople();

  $('project').hidden = !state.project;
  if (state.project) {
    sessionStorage.setItem('project', state.project);
    if ($('project-name') !== document.activeElement) $('project-name').value = state.project;
    $('project').lastElementChild.textContent = state.saved ? (state.objects.length ? 'Saved' : '') : 'Saving…';
    document.title = `${state.project} - 3DFastCraft`;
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

let ribbonTab;
function showRibbon() {
  const ribbon = $('ribbon');
  if (ribbonTab !== tab) {
    ribbonTab = tab;
    for (const b of $('tabs').children) b.setAttribute('aria-selected', b.textContent === tab);
    ribbon.replaceChildren(...TABS[tab].map(item => {
      const button = element('button', { type: 'button' }, icon(item.icon), item.label);
      button.onclick = () => item.run ? run(item.run, item.arg)
        : item.look ? (view.setLook({ [item.look]: !view.look[item.look] }), showRibbon()) : item.act(button);
      return button;
    }));
  }
  [...ribbon.children].forEach((button, i) => {
    const item = TABS[tab][i];
    const here = item.run || item.act || item.look;
    const chosen = state ? state.picks.length : 0;
    button.disabled = !here || (tab !== 'View' && !free())
      || (item.needs ?? 0) > chosen || (item.only && chosen !== item.needs);
    button.title = here ? item.label : `${item.label} is in the app, and not in the web preview yet`;
    if (item.look) button.setAttribute('aria-pressed', view.look[item.look]);
  });
  ribbon.hidden = !!state?.tool;
}

// Drawn from the server's description alone: nothing here knows what a texture is.
let toolShape = '';
function showTool() {
  const form = $('tool'), tool = state.tool;
  form.hidden = !tool;
  if (!tool) { toolShape = ''; return; }

  const wanted = tool.id + tool.fields.map(f => f.id).join();
  if (wanted !== toolShape) {
    toolShape = wanted;
    form.replaceChildren(
      element('button', { type: 'button', textContent: 'Cancel', onclick: () => run('cancel') }),
      element('button', { type: 'submit', textContent: tool.apply }),
      ...tool.fields.map(field => {
        let input;
        if (field.kind === 'choice') {
          input = element('select', {}, ...field.choices.map(c => element('option', { value: c.id, textContent: c.label })));
        } else if (field.kind === 'check') input = element('input', { type: 'checkbox' });
        else input = element('input', { type: 'text', inputMode: 'decimal', autocomplete: 'off' });
        input.name = field.id;
        input.onchange = () => send('field', {
          id: field.id, value: field.kind === 'check' ? String(input.checked) : input.value.trim().replace(',', '.')
        });
        const unit = { length: 'mm', angle: 'deg' }[field.kind];
        return element('label', {}, ...(field.kind === 'check' ? [input, field.label] : [field.label, input]),
          ...(unit ? [element('small', { textContent: unit })] : []));
      }),
      element('p'));
  }
  for (const field of tool.fields) {
    const input = form.elements[field.id];
    if (field.kind === 'check') input.checked = field.value;
    else if (input !== document.activeElement || field.kind === 'choice') input.value = field.kind === 'choice' ? field.value : tidy(field.value);
    input.disabled = !!state.busy;
  }
  form.querySelector('[type=submit]').disabled = !tool.ready || !!state.busy;
  form.lastElementChild.textContent = tool.summary;
}

function showObjects() {
  const others = state.people.filter(p => p.id !== me);
  $('objects').replaceChildren(...state.objects.map(o => {
    const dot = element('span', { className: 'dot' });
    dot.style.background = o.colour;
    const eye = element('button', { type: 'button', title: o.hidden ? 'Show' : 'Hide' }, icon('eye'));
    const lock = element('button', { type: 'button', title: o.locked ? 'Unlock' : 'Lock' }, icon('lock'));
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
    row.onclick = e => send('pick', { id: o.id, add: e.ctrlKey || e.metaKey });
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
  if (!free() || !o || o.locked || !Number.isFinite(n) || (kind === 'scale' && n <= 0)) { showProperties(); return; }

  const now = { id: o.id, p: [...o.p], r: [...o.r], s: [...o.s] };
  if (kind === 'scale') now.s[axis] *= n / (sizeOf(o)[axis] || 1);
  else now[NUMBERS[kind][1]][axis] = n;
  view.drag([{ id: o.id, m: matrixOf(now).toArray() }]);
  held.set(o.id, send('move', { label: { move: 'Move', rotate: 'Rotate', scale: 'Resize' }[kind], items: [now] }));
}

function showProperties() {
  const chosen = picked();
  $('properties').hidden = $('manip').hidden = !chosen.length || !!state.tool;
  if (!chosen.length) return;

  const one = chosen.length === 1 ? chosen[0] : null;
  const name = $('name');
  if (name !== document.activeElement) name.value = one ? one.name : `${chosen.length} objects`;
  name.disabled = !one || !free();
  for (const { input, kind, axis } of boxes) {
    input.disabled = !one || one.locked || !free();
    if (input !== document.activeElement) input.value = one ? tidy(valuesOf(one, kind)[axis]) : '';
  }
  for (const b of $('manip').querySelectorAll('button')) b.setAttribute('aria-pressed', b.dataset.mode === mode);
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
  }
});
view.changed = () => gizmo.redraw();

// Sizes are only known once the shapes are here. The first lot of them is what there is to look at.
let looked = false;
view.arrived = () => {
  show();
  if (looked || state.objects.some(o => !view.objects.get(o.id)?.shape)) return;
  looked = true;
  if (state.objects.length > 1) view.centre();
};

const canvas = $('canvas');
let press = null;

// In the capture phase, to be ahead of the camera's own listener: a press on a part is for the part.
canvas.addEventListener('pointerdown', e => {
  if (e.button !== 0 || !state) { press = null; return; }
  document.activeElement?.blur();
  const hit = view.under(e.offsetX, e.offsetY);
  press = { x: e.offsetX, y: e.offsetY, hit, add: e.ctrlKey || e.metaKey, moved: false };
  const o = hit && state.objects.find(s => s.id === hit.id);
  press.body = !!o && !o.locked && free() && !press.add;
  if (!press.body) return;

  view.controls.enabled = false;
  canvas.setPointerCapture(e.pointerId);
  if (!state.picks.includes(hit.id)) send('pick', { id: hit.id });
  press.many = state.picks.includes(hit.id) && state.picks.length > 1;
}, true);

canvas.addEventListener('pointermove', e => {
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
  const was = press;
  press = null;
  view.controls.enabled = true;
  if (!was || e.type === 'pointercancel' && !was.start) return;
  if (was.start) { gizmo.ends('Move', was.start.map(s => s.o)); return; }
  if (was.moved) return;

  if (state.tool?.picksFace) {
    if (was.hit) send('face', { id: was.hit.id, point: was.hit.point.toArray(), normal: was.hit.normal.toArray() });
  } else if (!was.hit) {
    if (!was.add && state.picks.length) send('pick', { id: null });
  } else if (!was.body || was.many) {
    send('pick', { id: was.hit.id, add: was.add });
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
  if (id === 'mirror') {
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

async function begin() {
  const why = await openProject(null);
  if (why) { $('projects').hidden = true; stopped(why); }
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

$('menu-button').append(icon('menu'));
$('menu-button').onclick = () => toggle('menu', $('menu-button'));
$('menu').append(
  menuRow('fresh', 'New project', begin), menuRow('open', 'Projects', showProjects),
  Object.assign(menuRow('save', 'Save', () => send('save')), { id: 'menu-save' }), element('hr'),
  menuRow('plus', 'Add a file', () => $('file').click()),
  menuRow('out', 'Download STL', () => download('stl')), menuRow('out', 'Download 3MF', () => download('3mf')));
$('mirror').append(...['X', 'Y', 'Z'].map(axis => element('button', { type: 'button', textContent: `Mirror ${axis}`, onclick: () => { closePops(); run('mirror', axis); } })));
$('invite-button').setAttribute('aria-expanded', 'false');
$('invite-button').onclick = () => toggle('invite', $('invite-button'));
$('new-scene').onclick = begin;
$('new-project').onclick = begin;
$('back').onclick = () => { $('projects').hidden = true; };
$('project-name').onchange = () => send('project', { name: $('project-name').value });
$('project-name').onkeydown = e => { if (e.key === 'Enter') $('project-name').blur(); };
$('undo').append(icon('undo'));
$('undo').onclick = () => run('undo');
$('redo').append(icon('redo'));
$('redo').onclick = () => run('redo');
$('busy').lastElementChild.onclick = () => run('abort');
$('tool').onsubmit = e => { e.preventDefault(); document.activeElement?.blur(); run('apply'); };
$('my-name').onchange = () => { localStorage.setItem('name', $('my-name').value); send('name', { name: $('my-name').value }); };
$('name').onchange = () => { const [o] = picked(); if (o) send('object', { id: o.id, name: $('name').value }); };
$('name').onkeydown = e => { if (e.key === 'Enter') $('name').blur(); };
$('file').onchange = () => { add([...$('file').files]); $('file').value = ''; };

$('tabs').append(...Object.keys(TABS).map(name => {
  const b = element('button', { type: 'button', textContent: name, onclick: () => { tab = name; showRibbon(); } });
  b.setAttribute('role', 'tab');
  return b;
}));

$('selecting').append(...[['Group', 'group', 'group', 2], ['Ungroup', 'ungroup', 'ungroup', 1], ['Select all', 'all', 'selectall', 0],
  ['Deselect', 'none', 'deselect', 1], ['Invert', 'invert', 'invert', 0]].map(([label, name, cmd, needs]) => {
  const b = element('button', { type: 'button', onclick: () => run(cmd) }, icon(name), label);
  b.dataset.needs = needs;
  return b;
}));

$('numbers').append(...Object.keys(NUMBERS).flatMap(kind => [element('h2', { textContent: NUMBERS[kind][0] }),
  element('div', { className: 'row' }, ...[0, 1, 2].flatMap(axis => ['XYZ'[axis], numberBox(kind, axis, '')]))]));

$('manip').append(...[['move', 'Move'], ['rotate', 'Rotate'], ['scale', 'Resize']].map(([name, title]) => {
  const b = element('button', { type: 'button', title, onclick: () => { mode = name; show(); } }, icon(name));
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
    else if (state?.tool && !state.busy) run('cancel');
    return;
  }
  if (e.target.closest('input, select')) return;
  const key = e.key.toLowerCase();
  if (key === 'delete') run('delete');
  else if (!(e.ctrlKey || e.metaKey)) return;
  else if (key === 'z') run(e.shiftKey ? 'redo' : 'undo');
  else if (key === 'y') run('redo');
  else if (key === 'a') run('selectall');
  else if (key === 'd') run('duplicate');
  else if (key === 's') send('save');
  else return;
  e.preventDefault();
});

let over = 0;
document.addEventListener('dragenter', e => { e.preventDefault(); over++; $('drop').hidden = false; });
document.addEventListener('dragleave', () => { if (--over <= 0) { over = 0; $('drop').hidden = true; } });
document.addEventListener('dragover', e => e.preventDefault());
document.addEventListener('drop', e => { e.preventDefault(); over = 0; $('drop').hidden = true; add([...e.dataTransfer.files]); });

showRibbon();
start();
