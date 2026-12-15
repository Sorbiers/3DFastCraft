// The handles round the selection. Drawn over the view rather than in it, as the app does, so they
// stay one size on screen and are never hidden by the part they move.
import { THREE } from './scene.js';

const SVG = 'http://www.w3.org/2000/svg';
const COLOURS = { x: '#e85462', y: '#35c75a', z: '#3b9cf0' };
const AXES = ['x', 'y', 'z'];
const unit = axis => new THREE.Vector3(+(axis === 'x'), +(axis === 'y'), +(axis === 'z'));
// Z then Y then X on column vectors is the X, then Y, then Z the app turns its row vectors by.
const ORDER = 'ZYX';

/** Where something at `start` comes to when it lands on the grid: the travel, not the place. */
export const snapTravel = (start, travel, step) => step > 0 ? Math.round((start + travel) / step) * step - start : travel;

const apart = matrix => {
  const p = new THREE.Vector3(), q = new THREE.Quaternion(), s = new THREE.Vector3();
  matrix.decompose(p, q, s);
  return { p, q, s };
};

/** Which of a part's own ways lies nearest one of the world's: a part turned can only be stretched along its own. */
function ownAxis(turn, way) {
  const near = AXES.map(axis => Math.abs(unit(axis).applyQuaternion(turn).dot(way)));
  return AXES[near.indexOf(Math.max(...near))];
}

const make = (name, attributes = {}, parent = null) => {
  const e = document.createElementNS(SVG, name);
  for (const [key, value] of Object.entries(attributes)) e.setAttribute(key, value);
  parent?.append(e);
  return e;
};

export class Gizmo {
  /** `ends` is told what moved and how when a handle is let go of, and `moves` as it goes; `slides`, where a cutting plane is, and `turns`, how far further it has been tilted. */
  constructor(view, svg, { moves, ends, slides, turns, rules, contact }) {
    Object.assign(this, { view, svg, moves, ends, slides, turns, rules, contact });
    this.tapes = make('g', {}, svg);
    this.dots = make('g', {}, svg);
    /** Balls on the parts: a pivot, the middle of a face read. Each `at` is a point, or says where one is now. */
    this.marks = [];
    /** Where the pointer is on a part while measuring, and whether the tape runs to it from the last point. */
    this.hover = null;
    this.tapeOpen = false;
    /** As the app's bar under the view has it while splitting: slide the plane, or turn it. */
    this.planeMode = 'move';
    this.plane = null;
    this.runs = null;
    this.mode = 'move';
    this.picks = [];
    this.compass = make('g', {}, svg);
    this.handles = make('g', {}, svg);
    this.readout = make('g', { visibility: 'hidden' }, svg);
    this.readoutBack = make('rect', { class: 'readout-back', rx: 3, height: 22 }, this.readout);
    this.readoutText = make('text', { class: 'readout', x: 8, y: 15 }, this.readout);
  }

  get busy() { return !!this.drag; }
  get sliding() { return !!this.drag?.plane; }

  set(mode, picks, enabled, plane, runs) {
    this.runs = runs;
    // Tilted, the plane is the server's to say; slid, it is where the pointer has it.
    if (this.drag?.tilts) this.plane = plane && [...plane];
    if (this.drag) return;
    this.plane = plane && [...plane];
    this.about = picks;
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
    this.drawTapes();
    this.drawDots();
    // The one being dragged has the pointer, and taking it out of the page would let go of it.
    if (this.drag) { this.drag.redraw(); return; }

    this.handles.replaceChildren();
    if (this.plane) { this.drawPlane(); return; }
    const frame = this.frame();
    if (!frame) return;
    if (this.mode === 'rotate') this.drawRings(frame);
    else this.drawArrows(frame);
  }

  /** The measurements: each stretch with how long it is. */
  drawTapes() {
    this.tapes.replaceChildren();
    for (const run of this.runs ?? []) {
      const points = run.map(p => new THREE.Vector3(...p)), seen = points.map(p => this.view.project(p));
      for (let i = 1; i < points.length; i++) {
        const [a, b] = [seen[i - 1], seen[i]];
        if (!a || !b) continue;
        make('line', { class: 'tape', x1: a.x, y1: a.y, x2: b.x, y2: b.y }, this.tapes);
        const said = make('g', { transform: `translate(${(a.x + b.x) / 2 + 10}, ${(a.y + b.y) / 2 - 24})` }, this.tapes);
        const back = make('rect', { class: 'readout-back', rx: 3, height: 22 }, said);
        const text = make('text', { class: 'readout', x: 8, y: 15 }, said);
        text.textContent = `${points[i].distanceTo(points[i - 1]).toFixed(2)} mm`;
        back.setAttribute('width', text.getComputedTextLength() + 16);
      }
      for (const p of seen) if (p) make('circle', { class: 'tape-end', cx: p.x, cy: p.y, r: 4 }, this.tapes);
    }
    // Where a click would put the next point, and how far that is from the last.
    const near = this.hover && this.view.project(this.hover);
    if (!near) return;
    const last = this.tapeOpen && this.runs?.at(-1)?.at(-1);
    const from = last && new THREE.Vector3(...last), seenFrom = from && this.view.project(from);
    if (seenFrom) {
      make('line', { class: 'tape aim', x1: seenFrom.x, y1: seenFrom.y, x2: near.x, y2: near.y }, this.tapes);
      const said = make('g', { transform: `translate(${near.x + 12}, ${near.y + 8})` }, this.tapes);
      const back = make('rect', { class: 'readout-back', rx: 3, height: 22 }, said);
      const text = make('text', { class: 'readout', x: 8, y: 15 }, said);
      text.textContent = `${this.hover.distanceTo(from).toFixed(2)} mm`;
      back.setAttribute('width', text.getComputedTextLength() + 16);
    }
    make('circle', { class: 'tape-hover', cx: near.x, cy: near.y, r: 5 }, this.tapes);
  }

  drawDots() {
    this.dots.replaceChildren();
    for (const { at, kind } of this.marks) {
      const p = this.view.project(typeof at === 'function' ? at() : new THREE.Vector3(...at));
      if (p) make('circle', { class: `dot ${kind}`, cx: p.x, cy: p.y, r: kind === 'anchor' ? 6 : 7 }, this.dots);
    }
  }

  /** Two arrows along the way a cutting plane faces, to slide it by. */
  drawPlane() {
    const { view } = this;
    const normal = new THREE.Vector3(...this.plane);
    const at = () => view.plane.position.clone();
    if (!view.plane.visible) return;
    const box = view.bounds(this.about);
    if (this.planeMode !== 'move')
      this.drawRings({ centre: at(), half: box.getSize(new THREE.Vector3()).multiplyScalar(0.4) },
        // Turned about the way it faces, a plane cuts where it did.
        axis => Math.abs(normal.dot(unit(axis))) < 0.999);
    if (this.planeMode === 'turn') return;

    const from = view.project(at()), to = view.project(at().add(normal));
    if (!from || !to) return;
    const along = to.sub(from), pixels = along.length();
    if (pixels * view.away(at()) < 0.15 * view.height) return;
    along.divideScalar(pixels);

    for (const side of [1, -1]) {
      let grab, start;
      const place = () => {
        const p = view.project(at());
        if (p) g.setAttribute('transform', `translate(${p.x + along.x * 34 * side}, ${p.y + along.y * 34 * side}) rotate(${THREE.MathUtils.radToDeg(Math.atan2(along.y, along.x))})`);
      };
      const g = this.grip(() => {
        start = this.plane[3];
        this.drag = {
          plane: true, redraw: place,
          move: (p, e) => {
            const step = e.ctrlKey ? 1 : 0.1;
            this.plane[3] = Math.round((start + p.clone().sub(grab).dot(along) / pixels) / step) * step;
            view.showPlane(this.plane, this.about);
            this.say(p, `${this.plane[3].toFixed(1)} mm`);
            this.slides(this.plane[3], false);
          }
        };
      });
      g.addEventListener('pointerdown', e => {
        const r = this.svg.getBoundingClientRect();
        grab = new THREE.Vector2(e.clientX - r.left, e.clientY - r.top);
      }, true);
      make('rect', { x: -24, y: -12, width: 48, height: 24, fill: 'transparent' }, g);
      make('path', { class: 'arrow', fill: '#3e7bd6', d: side > 0 ? 'M-8,-2.5 L8,-2.5 L8,-8 L20,0 L8,8 L8,2.5 L-8,2.5 Z' : 'M8,-2.5 L-8,-2.5 L-8,-8 L-20,0 L-8,8 L-8,2.5 L8,2.5 Z' }, g);
      place();
    }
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
    if (drag.plane) this.slides(this.plane[3], true);
    else if (drag.tilts) drag.flush();
    else if (drag.moved) this.ends(drag.label, drag.start.map(s => s.o));
    this.redraw();
  }

  /** Objects as they are before they are changed: where, and how far each reaches. */
  grasp(objects) {
    return objects.map(o => ({ o, matrix: o.group.matrix.clone(), size: this.view.bounds([o.state.id]).getSize(new THREE.Vector3()), low: this.view.lowest(o) }));
  }

  /**
   * Holds what has changed to the bed: what has gone below it comes back up to stand on it. With
   * `settle`, what stood on it before still does after, as when a size is typed.
   */
  hold(start, together, settle = false) {
    const lift = (low, was) => settle && Math.abs(was) < 0.01 ? -low : Math.max(0, -low);
    const raise = ({ o }, by) => { if (Math.abs(by) > 1e-5) this.view.place(o, new THREE.Matrix4().makeTranslation(0, 0, by).multiply(o.group.matrix)); };
    if (!together) { for (const s of start) raise(s, lift(this.view.lowest(s.o), s.low)); return; }
    const by = lift(Math.min(...start.map(s => this.view.lowest(s.o))), Math.min(...start.map(s => s.low)));
    for (const s of start) raise(s, by);
  }

  /**
   * Resized along one way to `ratio` of what it was, as GizmoController.DragScale: about where the
   * part is held, or with One way only from the far face; several as one, or each on its own.
   */
  resize(start, axis, way, { centre, extent, ratio, uniform, oneSide }) {
    const several = start.length > 1, asOne = several && !this.rules().each;
    const far = centre.clone().addScaledVector(way, -extent / 2), still = oneSide ? far : centre;
    for (const { o, matrix, size } of start) {
      const { p, q, s } = apart(matrix), was = p.clone();
      if (uniform) s.multiplyScalar(ratio);
      else s[asOne ? ownAxis(q, way) : axis] *= ratio;
      if (asOne && uniform) p.sub(still).multiplyScalar(ratio).add(still);
      else if (asOne) p.addScaledVector(way, was.sub(still).dot(way) * (ratio - 1));
      else if (oneSide && !several) p.addScaledVector(way, was.sub(far).dot(way) * (ratio - 1));
      else if (oneSide) p.addScaledVector(way, Math.abs(size.dot(new THREE.Vector3(Math.abs(way.x), Math.abs(way.y), Math.abs(way.z)))) / 2 * (ratio - 1));
      this.view.place(o, new THREE.Matrix4().compose(p, q, s));
    }
  }

  begin(label, frame, move, redraw) {
    const start = this.grasp(frame.objects);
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
      const rules = this.rules();
      // Classic has no way to say whether several are stretched as one or each, so they only scale by the corners.
      if (this.mode === 'scale' && !single && !rules) continue;

      for (const side of [1, -1]) {
        const way = unit(axis).applyQuaternion(turn).multiplyScalar(side);
        const anchor = centre.clone().addScaledVector(way, half[axis]);
        // A face the part is held by cannot move: without One way only, its arrow would do nothing.
        if (rules && this.mode === 'scale' && single && !rules.oneSide
          && Math.abs(anchor.clone().sub(apart(frame.objects[0].group.matrix).p).dot(way)) < 0.02) continue;
        const from = view.project(anchor), to = view.project(anchor.clone().add(way));
        if (!from || !to) continue;

        const along = to.sub(from);
        const pixels = along.length();
        // Looking straight along it, a drag has nowhere to go.
        if (pixels * view.away(anchor) < 0.15 * view.height) continue;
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
          if (rules && this.mode === 'move') {
            by = side * snapTravel(apart(start[0].matrix).p[axis], by * side, rules.snap || 0.1);
            const go = now => {
              this.slide(start, way.clone().multiplyScalar(now));
              if (rules.bedMove) this.hold(start, true);
              this.say(p, `${(now * side).toFixed(1)} mm${now < by - 1e-4 ? ' - stopped' : ''}`);
            };
            if (rules.contact) this.contact(start, way.clone().multiplyScalar(by), part => go(by * part));
            else go(by);
            return;
          }
          if (rules) {
            const uniform = rules.uniform !== e.ctrlKey, oneSide = rules.oneSide !== e.altKey, extent = half[axis] * 2;
            let ratio = Math.max(0.01, (extent + by * (oneSide ? 1 : 2)) / extent);
            if (e.shiftKey) ratio = Math.max(1, Math.round(extent * ratio)) / extent;
            this.resize(start, axis, way, { centre, extent, ratio, uniform, oneSide });
            if (rules.bedSize) this.hold(start, single || !rules.each);
            this.say(p, `${(extent * ratio).toFixed(1)} mm`);
            return;
          }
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
        const rules = this.rules();
        if (rules) {
          const still = rules.oneSide !== e.altKey ? fixed : centre, from = view.project(still);
          if (!from) return;
          const line = at.clone().sub(from), ratio = Math.max(0.02, 1 + p.clone().sub(at).dot(line) / Math.max(line.lengthSq(), 4));
          for (const { o, matrix } of start) {
            const { p: place, q, s } = apart(matrix);
            view.place(o, new THREE.Matrix4().compose(place.sub(still).multiplyScalar(ratio).add(still), q, s.multiplyScalar(ratio)));
          }
          if (rules.bedSize) this.hold(start, true);
          this.say(p, `${(ratio * 100).toFixed(0)}%`);
          g.setAttribute('transform', `translate(${from.x + line.x * ratio}, ${from.y + line.y * ratio})`);
          return;
        }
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

  /** The rings round what is selected, or round a cutting plane when `tilts` says which of them turn it. */
  drawRings(frame, tilts = null) {
    const { view } = this;
    const radius = frame.half.length() * 1.1;
    for (const axis of AXES) {
      if (tilts && !tilts(axis)) continue;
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
      const turned = (p, e) => {
        const now = angle(p);
        if (now === null || from === null) return null;
        const degrees = (THREE.MathUtils.radToDeg(now - from) + 540) % 360 - 180;
        const step = !!this.rules()?.snapTurn !== e.shiftKey ? 15 : 1;
        return Math.round(degrees / step) * step;
      };
      const tilt = () => {
        let sent = 0, now = 0, last = 0;
        const flush = () => {
          if (now !== sent) this.turns(axis, now - sent);
          sent = now;
          last = performance.now();
        };
        this.drag = {
          tilts: true, flush, redraw: () => {},
          move: (p, e) => {
            now = turned(p, e) ?? now;
            this.say(p, `${now.toFixed(0)}°`);
            if (performance.now() - last > 60) flush();
          }
        };
      };
      const g = this.grip(() => tilts ? tilt() : this.begin('Rotate', frame, (p, e, start) => {
        const degrees = turned(p, e);
        if (degrees === null) return;
        const turn = new THREE.Matrix4().makeRotationAxis(normal, THREE.MathUtils.degToRad(degrees));
        // One part, or each on its own, turns about its pivot. Several as one swing round the middle of the lot.
        const own = start.length === 1 || this.rules()?.each;
        for (const { o, matrix } of start) {
          const about = own ? apart(matrix).p : frame.centre;
          this.view.place(o, new THREE.Matrix4().makeTranslation(about).multiply(turn)
            .multiply(new THREE.Matrix4().makeTranslation(about.clone().negate())).multiply(matrix));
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
