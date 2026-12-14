// The handles round the selection. Drawn over the view rather than in it, as the app does, so they
// stay one size on screen and are never hidden by the part they move.
import { THREE } from './scene.js';

const SVG = 'http://www.w3.org/2000/svg';
const COLOURS = { x: '#e85462', y: '#35c75a', z: '#3b9cf0' };
const AXES = ['x', 'y', 'z'];
const unit = axis => new THREE.Vector3(+(axis === 'x'), +(axis === 'y'), +(axis === 'z'));
// Z then Y then X on column vectors is the X, then Y, then Z the app turns its row vectors by.
const ORDER = 'ZYX';

const make = (name, attributes = {}, parent = null) => {
  const e = document.createElementNS(SVG, name);
  for (const [key, value] of Object.entries(attributes)) e.setAttribute(key, value);
  parent?.append(e);
  return e;
};

export class Gizmo {
  /** `ends` is told what moved and how when a handle is let go of, and `moves` as it goes. */
  constructor(view, svg, { moves, ends }) {
    Object.assign(this, { view, svg, moves, ends });
    this.mode = 'move';
    this.picks = [];
    this.compass = make('g', {}, svg);
    this.handles = make('g', {}, svg);
    this.readout = make('g', { visibility: 'hidden' }, svg);
    this.readoutBack = make('rect', { class: 'readout-back', rx: 3, height: 22 }, this.readout);
    this.readoutText = make('text', { class: 'readout', x: 8, y: 15 }, this.readout);
  }

  get busy() { return !!this.drag; }

  set(mode, picks, enabled) {
    if (this.drag) return;
    this.mode = mode;
    this.picks = enabled ? picks : [];
    this.redraw();
  }

  /** What is selected: its middle, half its size and which way it is turned. One part has its own box; several share the world's. */
  frame() {
    const objects = this.picks.map(id => this.view.objects.get(id)).filter(o => o?.shape && o.group.visible && !o.state.locked);
    if (!objects.length) return null;

    if (objects.length === 1 && this.mode === 'scale') {
      const [o] = objects;
      const turn = new THREE.Quaternion(), place = new THREE.Vector3(), scale = new THREE.Vector3();
      o.group.matrix.decompose(place, turn, scale);
      const box = o.shape.geometry.boundingBox;
      const centre = box.getCenter(new THREE.Vector3()).applyMatrix4(o.group.matrix);
      const half = box.getSize(new THREE.Vector3()).multiply(scale).multiplyScalar(0.5);
      return { objects, centre, turn, half: new THREE.Vector3(Math.abs(half.x), Math.abs(half.y), Math.abs(half.z)) };
    }

    const box = this.view.bounds(objects.map(o => o.state.id));
    return {
      objects, turn: new THREE.Quaternion(),
      centre: box.getCenter(new THREE.Vector3()), half: box.getSize(new THREE.Vector3()).multiplyScalar(0.5)
    };
  }

  redraw() {
    this.drawCompass();
    // The one being dragged has the pointer, and taking it out of the page would let go of it.
    if (this.drag) { this.drag.redraw(); return; }

    this.handles.replaceChildren();
    const frame = this.frame();
    if (!frame) return;
    if (this.mode === 'rotate') this.drawRings(frame);
    else this.drawArrows(frame);
  }

  grip(start) {
    const g = make('g', { class: 'grab' }, this.handles);
    g.addEventListener('pointerdown', e => {
      if (e.button !== 0) return;
      e.stopPropagation();
      e.preventDefault();
      g.setPointerCapture(e.pointerId);
      g.classList.add('held');
      for (const other of this.handles.children) if (other !== g) other.setAttribute('visibility', 'hidden');
      start(g);
    });
    const at = e => { const r = this.svg.getBoundingClientRect(); return new THREE.Vector2(e.clientX - r.left, e.clientY - r.top); };
    g.addEventListener('pointermove', e => this.drag?.move(at(e), e));
    const end = () => this.finish();
    g.addEventListener('pointerup', end);
    g.addEventListener('pointercancel', end);
    return g;
  }

  finish() {
    const drag = this.drag;
    if (!drag) return;
    this.drag = null;
    this.readout.setAttribute('visibility', 'hidden');
    if (drag.moved) this.ends(drag.label, drag.start.map(s => s.o));
    this.redraw();
  }

  begin(label, frame, move, redraw) {
    const start = frame.objects.map(o => ({ o, matrix: o.group.matrix.clone() }));
    this.drag = {
      label, start, moved: false, redraw: redraw ?? (() => {}),
      move: (at, e) => {
        this.drag.moved = true;
        move(at, e, start);
        this.view.draw();
        this.moves(start.map(s => s.o));
      }
    };
  }

  say(at, text) {
    this.readoutText.textContent = text;
    this.readout.setAttribute('visibility', 'visible');
    this.readoutBack.setAttribute('width', this.readoutText.getComputedTextLength() + 16);
    this.readout.setAttribute('transform', `translate(${at.x + 18}, ${at.y - 30})`);
  }

  drawArrows(frame) {
    const { view } = this;
    const { centre, half, turn } = frame;
    const single = frame.objects.length === 1;

    for (const axis of AXES) {
      // Several parts stretched along one way would each have to shear, so they only scale as one.
      if (this.mode === 'scale' && !single) continue;

      for (const side of [1, -1]) {
        const way = unit(axis).applyQuaternion(turn).multiplyScalar(side);
        const anchor = centre.clone().addScaledVector(way, half[axis]);
        const from = view.project(anchor), to = view.project(anchor.clone().add(way));
        if (!from || !to) continue;

        const along = to.sub(from);
        const pixels = along.length();
        // Looking straight along it, a drag has nowhere to go.
        if (pixels * view.camera.position.distanceTo(anchor) < 0.15 * view.height) continue;
        along.divideScalar(pixels);

        // Clear of the part's outline on screen, not only of the face: seen from above the arrow
        // for a side wall lay across the top.
        const clear = now => {
          let out = 0;
          const middle = view.project(now.centre.clone().addScaledVector(way, now.half[axis]));
          if (!middle) return null;
          for (const x of [-1, 1]) for (const y of [-1, 1]) for (const z of [-1, 1]) {
            const corner = view.project(now.centre.clone().add(new THREE.Vector3(x * now.half.x, y * now.half.y, z * now.half.z).applyQuaternion(turn)));
            if (corner) out = Math.max(out, corner.sub(middle).dot(along));
          }
          return middle.addScaledVector(along, out + 28);
        };
        const at = clear(frame);
        if (!at) continue;
        const g = this.grip(() => this.begin(this.mode === 'move' ? 'Move' : 'Resize', frame, (p, e, start) => {
          let by = p.clone().sub(grab).dot(along) / pixels;
          const step = e.ctrlKey ? 1 : e.altKey ? 0.001 : 0.1;
          by = Math.round(by / step) * step;
          if (this.mode === 'move') this.slide(start, way.clone().multiplyScalar(by));
          else by = this.stretch(start[0], axis, way, anchor, half[axis] * 2, by);
          this.say(p, this.mode === 'move' ? `${(by * side).toFixed(1)} mm` : `${by.toFixed(1)} mm`);
        }, () => {
          const now = this.frame();
          const p = now && clear(now);
          if (p) place(p);
        }));
        const place = p => g.setAttribute('transform',
          `translate(${p.x}, ${p.y}) rotate(${THREE.MathUtils.radToDeg(Math.atan2(along.y, along.x))})`);
        place(at);

        let grab = at;
        g.addEventListener('pointerdown', e => {
          const r = this.svg.getBoundingClientRect();
          grab = new THREE.Vector2(e.clientX - r.left, e.clientY - r.top);
        }, true);
        make('rect', { x: -24, y: -12, width: 48, height: 24, fill: 'transparent' }, g);
        make('path', { class: 'arrow', fill: COLOURS[axis], d: 'M-20,0 L-10,-7 L-10,-2.5 L10,-2.5 L10,-7 L20,0 L10,7 L10,2.5 L-10,2.5 L-10,7 Z' }, g);
      }
    }

    if (this.mode !== 'scale') return;
    this.drawFrame(frame);
    for (const x of [-1, 1]) for (const y of [-1, 1]) for (const z of [-1, 1]) {
      const reach = new THREE.Vector3(x * half.x, y * half.y, z * half.z).applyQuaternion(turn);
      const corner = centre.clone().add(reach), fixed = centre.clone().sub(reach);
      const at = view.project(corner), other = view.project(fixed);
      if (!at || !other) continue;

      const across = at.clone().sub(other);
      const g = this.grip(() => this.begin('Resize', frame, (p, e, start) => {
        const factor = Math.max(0.01, p.clone().sub(other).dot(across) / across.lengthSq());
        for (const { o, matrix } of start) {
          this.view.place(o, new THREE.Matrix4().makeTranslation(fixed)
            .multiply(new THREE.Matrix4().makeScale(factor, factor, factor))
            .multiply(new THREE.Matrix4().makeTranslation(fixed.clone().negate()))
            .multiply(matrix));
        }
        this.say(p, `${(factor * 100).toFixed(0)}%`);
        g.setAttribute('transform', `translate(${other.x + across.x * factor}, ${other.y + across.y * factor})`);
      }));
      g.setAttribute('transform', `translate(${at.x}, ${at.y})`);
      make('rect', { x: -11, y: -11, width: 22, height: 22, fill: 'transparent' }, g);
      make('rect', { class: 'box', x: -4.5, y: -4.5, width: 9, height: 9 }, g);
    }
  }

  /** The box the corners belong to, dashed, as the app draws it while resizing. */
  drawFrame({ centre, half, turn }) {
    const at = [0, 1, 2, 3, 4, 5, 6, 7].map(i => this.view.project(new THREE.Vector3(
      (i & 1 ? 1 : -1) * half.x, (i & 2 ? 1 : -1) * half.y, (i & 4 ? 1 : -1) * half.z).applyQuaternion(turn).add(centre)));
    if (at.some(p => !p)) return;
    let d = '';
    for (let i = 0; i < 8; i++)
      for (const bit of [1, 2, 4])
        if (!(i & bit)) d += `M${at[i].x.toFixed(1)},${at[i].y.toFixed(1)} L${at[i | bit].x.toFixed(1)},${at[i | bit].y.toFixed(1)} `;
    make('path', { class: 'frame', d }, this.handles);
  }

  slide(start, by) {
    for (const { o, matrix } of start) this.view.place(o, new THREE.Matrix4().makeTranslation(by).multiply(matrix));
  }

  /** One way only, the far face staying where it is. */
  stretch({ o, matrix }, axis, way, anchor, size, by) {
    const now = Math.max(0.1, size + by);
    const fixed = anchor.clone().addScaledVector(way, -size);
    const turn = new THREE.Quaternion(), place = new THREE.Vector3(), scale = new THREE.Vector3();
    matrix.decompose(place, turn, scale);
    const local = fixed.clone().applyMatrix4(matrix.clone().invert());
    scale[axis] *= now / size;
    place.copy(fixed).sub(local.multiply(scale).applyQuaternion(turn));
    this.view.place(o, new THREE.Matrix4().compose(place, turn, scale));
    return now;
  }

  drawRings(frame) {
    const { view } = this;
    const radius = frame.half.length() * 1.1;
    for (const axis of AXES) {
      const normal = unit(axis);
      const u = unit(axis === 'x' ? 'y' : 'x'), v = new THREE.Vector3().crossVectors(normal, u);
      let path = '';
      for (let i = 0; i <= 72; i++) {
        const a = i / 72 * Math.PI * 2;
        const p = view.project(frame.centre.clone().addScaledVector(u, Math.cos(a) * radius).addScaledVector(v, Math.sin(a) * radius));
        if (!p) { path = ''; break; }
        path += `${i ? 'L' : 'M'}${p.x.toFixed(1)},${p.y.toFixed(1)}`;
      }
      if (!path) continue;

      const plane = new THREE.Plane().setFromNormalAndCoplanarPoint(normal, frame.centre);
      const angle = p => {
        const hit = view.ray(p.x, p.y).ray.intersectPlane(plane, new THREE.Vector3());
        if (!hit) return null;
        hit.sub(frame.centre);
        return Math.atan2(hit.dot(v), hit.dot(u));
      };
      let from = null;
      const g = this.grip(() => this.begin('Rotate', frame, (p, e, start) => {
        const now = angle(p);
        if (now === null || from === null) return;
        let degrees = THREE.MathUtils.radToDeg(now - from);
        degrees = ((degrees + 540) % 360) - 180;
        const step = e.shiftKey ? 15 : 1;
        degrees = Math.round(degrees / step) * step;
        const turn = new THREE.Matrix4().makeRotationAxis(normal, THREE.MathUtils.degToRad(degrees));
        for (const { o, matrix } of start) {
          this.view.place(o, new THREE.Matrix4().makeTranslation(frame.centre).multiply(turn)
            .multiply(new THREE.Matrix4().makeTranslation(frame.centre.clone().negate())).multiply(matrix));
        }
        this.say(p, `${degrees.toFixed(0)}°`);
      }));
      g.addEventListener('pointerdown', e => {
        const r = this.svg.getBoundingClientRect();
        from = angle(new THREE.Vector2(e.clientX - r.left, e.clientY - r.top));
      }, true);
      make('path', { class: 'ring-reach', d: path }, g);
      make('path', { class: 'ring', stroke: COLOURS[axis], d: path }, g);
    }
  }

  drawCompass() {
    const turn = this.view.camera.quaternion.clone().invert();
    const at = { x: 52, y: this.view.height - 52 };
    const arms = AXES.map(axis => ({ axis, way: unit(axis).applyQuaternion(turn) })).sort((a, b) => a.way.z - b.way.z);
    this.compass.replaceChildren();
    for (const { axis, way } of arms) {
      const x = at.x + way.x * 30, y = at.y - way.y * 30;
      make('line', { x1: at.x, y1: at.y, x2: x, y2: y, stroke: COLOURS[axis], 'stroke-width': 3, 'stroke-linecap': 'round' }, this.compass);
      const letter = make('text', { x: at.x + way.x * 42, y: at.y - way.y * 42 + 4, 'text-anchor': 'middle', fill: '#5a5f66' }, this.compass);
      letter.textContent = axis.toUpperCase();
    }
  }
}

/** Where an object has been dragged to, in the numbers the server keeps: millimetres, degrees and factors. */
export function placing(o) {
  const p = new THREE.Vector3(), q = new THREE.Quaternion(), s = new THREE.Vector3();
  o.group.matrix.decompose(p, q, s);
  const e = new THREE.Euler().setFromQuaternion(q, ORDER);
  const degrees = [e.x, e.y, e.z].map(a => Math.round(THREE.MathUtils.radToDeg(a) * 1e4) / 1e4);
  const place = [p.x, p.y, p.z].map(n => Math.round(n * 1e4) / 1e4);
  return { id: o.state.id, p: place, r: degrees, s: [s.x, s.y, s.z] };
}

/** The same for numbers typed rather than dragged. */
export function matrixOf({ p, r, s }) {
  const e = new THREE.Euler(...r.map(THREE.MathUtils.degToRad), ORDER);
  return new THREE.Matrix4().compose(new THREE.Vector3(...p), new THREE.Quaternion().setFromEuler(e), new THREE.Vector3(...s));
}
