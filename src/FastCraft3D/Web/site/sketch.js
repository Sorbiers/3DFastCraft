// Drawing outlines on the table. What a click makes of the outline is the server's business, as with
// every other tool: this end says where the pointer is and shows what comes back.
import { THREE } from './scene.js';

const SVG = 'http://www.w3.org/2000/svg';
const make = (name, attributes, parent) => {
  const e = document.createElementNS(SVG, name);
  for (const [key, value] of Object.entries(attributes)) e.setAttribute(key, value);
  parent.append(e);
  return e;
};
const TABLE = new THREE.Plane(new THREE.Vector3(0, 0, 1), 0);

export class SketchPad {
  constructor(view, canvas, svg, ask) {
    Object.assign(this, { view, canvas, ask });
    this.layer = make('g', { class: 'sketch' }, svg);
    this.now = null;
    this.asked = 0;
  }

  get active() { return !!this.now; }

  /** What the server says the sketch is, or null when nobody here is drawing. */
  show(now) {
    const { camera, controls } = this.view;
    if (now && !this.now) {
      // From straight above, where a click lands where it looks to, and back again afterwards.
      this.before = { at: camera.position.clone(), target: controls.target.clone() };
      controls.target.set(0, 0, 0);
      camera.position.set(0, -0.01, Math.max(160, 130 / Math.tan(THREE.MathUtils.degToRad(camera.fov / 2))));
      controls.enableRotate = false;
      controls.update();
    } else if (!now && this.now && this.before) {
      camera.position.copy(this.before.at);
      controls.target.copy(this.before.target);
      controls.enableRotate = true;
      controls.update();
      this.before = null;
    }
    this.now = now;
    this.draw();
  }

  /** Where a place on the view is on the table, in millimetres. */
  at(e) {
    const p = this.view.ray(e.offsetX, e.offsetY).ray.intersectPlane(TABLE, new THREE.Vector3());
    return p && [p.x, p.y];
  }

  seen([x, y]) { return this.view.project(new THREE.Vector3(x, y, 0)); }

  near(e, point, reach = 10) {
    const p = point && this.seen(point);
    return !!p && Math.hypot(p.x - e.offsetX, p.y - e.offsetY) <= reach;
  }

  down(e) {
    const at = this.at(e);
    this.press = { button: e.button, x: e.offsetX, y: e.offsetY };
    if (e.button !== 0 || !at) return;

    // The left button draws here and never turns the view.
    this.view.controls.enabled = false;
    this.canvas.setPointerCapture(e.pointerId);
    if (this.now.tool === 'Freehand') {
      this.press.stroke = true;
      this.ask('begin', { at });
      return;
    }
    const grabbed = this.now.handles.find(h => this.near(e, [h[2], h[3]]));
    if (grabbed) this.press.handle = grabbed;
    else this.ask('place', { at, first: this.onFirst(e) });
  }

  onFirst(e) { return this.now.chain.length > 1 && this.near(e, this.now.chain[0]); }

  move(e) {
    const at = this.at(e);
    if (!at) return;
    const { press } = this;
    if (press && Math.hypot(e.offsetX - press.x, e.offsetY - press.y) > 4) press.moved = true;

    // A stroke is all of its points; anything else only wants the last.
    if (!press?.stroke && performance.now() - this.asked < 35) {
      clearTimeout(this.late);
      this.late = setTimeout(() => { if (this.active) this.ask('move', { at }); }, 40);
      return;
    }
    clearTimeout(this.late);
    this.asked = performance.now();
    if (press?.handle && press.moved) this.ask('drag', { loop: press.handle[0], index: press.handle[1], at });
    else this.ask('move', { at });
  }

  up(e) {
    const { press } = this;
    this.press = null;
    this.view.controls.enabled = true;
    if (!press) return;
    if (press.button === 2) {
      // The right button slides the view; only pressed and let go, it ends the line.
      if (!press.moved) this.ask('end');
      return;
    }
    if (press.stroke) this.ask('finish');
    else if (press.handle) {
      const [loop, index, x, y] = press.handle, at = this.at(e);
      if (press.moved) {
        if (at) this.ask('drag', { loop, index, at });
        this.ask('settle', { loop, index, at: [x, y] });
      } else if (at) this.ask('place', { at, first: this.onFirst(e) });
    }
  }

  draw() {
    this.layer.replaceChildren();
    const { now } = this;
    if (!now) return;

    const line = (points, attributes) => {
      const seen = points.map(p => this.seen(p));
      if (seen.length < 2 || seen.some(p => !p)) return;
      make('path', { d: 'M' + seen.map(p => `${p.x.toFixed(1)},${p.y.toFixed(1)}`).join('L') + (attributes.closed ? 'Z' : ''), ...attributes }, this.layer);
    };
    line([[-1000, 0], [1000, 0]], { class: 'axis-x' });
    line([[0, -1000], [0, 1000]], { class: 'axis-y' });
    // Every triangle in one path, or the browser would show the seams between them.
    const corners = (now.surface ?? []).map(p => this.seen(p));
    if (corners.length && corners.every(p => p)) make('path', { class: 'surface', fill: now.surfaceColour, d: corners.map((p, i) =>
      `${i % 3 ? 'L' : 'M'}${p.x.toFixed(1)},${p.y.toFixed(1)}${i % 3 === 2 ? 'Z' : ''}`).join('') }, this.layer);
    for (const [x1, y1, x2, y2] of now.face ?? []) line([[x1, y1], [x2, y2]], { class: 'face' });
    for (const loop of now.loops) line(loop, { class: 'outline', closed: 1 });
    line(now.chain, { class: 'drawing' });
    for (const [x1, y1, x2, y2] of now.pending) line([[x1, y1], [x2, y2]], { class: 'pending' });

    for (const [, , x, y] of now.handles) this.dot([x, y], 4, 'corner');
    if (now.chain.length) this.dot(now.chain[0], 6, 'first');
    for (const { from, to, text } of now.lengths) {
      const a = this.seen(from), b = this.seen(to);
      if (!a || !b) continue;
      const tag = make('g', { transform: `translate(${(a.x + b.x) / 2 + 10}, ${(a.y + b.y) / 2 - 26})` }, this.layer);
      const back = make('rect', { class: 'readout-back', rx: 3, height: 22 }, tag);
      const said = make('text', { class: 'readout', x: 8, y: 15 }, tag);
      said.textContent = text;
      back.setAttribute('width', said.getComputedTextLength() + 16);
    }
    if (now.cursor) this.dot(now.cursor, 3, 'cursor');
  }

  dot(point, r, name) {
    const p = this.seen(point);
    if (p) make('circle', { class: name, cx: p.x, cy: p.y, r }, this.layer);
  }
}
