// The 3D view: the table, the objects, the camera and what is under the pointer. It knows nothing of
// the server beyond where a mesh is fetched from.
import * as THREE from './vendor/three.module.js';
import { OrbitControls } from './vendor/OrbitControls.js';
import { readShape, OUTLINE_TRIANGLES } from './shape.js';

// The app reckons light in the colours as they are written, not in linear light, so this does too.
THREE.ColorManagement.enabled = false;

const BACKGROUND = 0xb8bcc2;
// LightSettings.Standard, until the server says how the app's light is set.
const LIGHT = { ambient: 0.11, key: 0.9, fill: 0.32, shadow: 0.5, shine: 0.25, fixedInScene: false, turn: -16.7, height: 23.3 };
// A frame that comes this long after it was asked for is one the graphics card cannot keep up with.
const SLOW = 40;

export class View {
  constructor(canvas, fetchMesh) {
    this.canvas = canvas;
    this.fetchMesh = fetchMesh;
    this.objects = new Map();   // id -> { state, mesh, hidden and shown edges }
    this.shapes = new Map();    // mesh name -> promise of a shape
    this.changed = () => {};
    this.arrived = () => {};    // a shape has come, and with it a size
    this.plate = null;          // how big the bed is, where the table is one and not endless
    this.look = { axes: true, distances: false, grid: true, shadows: true, reflections: false, wireframe: false, xray: false, outline: false, overhangs: false, ortho: false };

    this.renderer = new THREE.WebGLRenderer({ canvas, antialias: true, powerPreference: 'high-performance' });
    this.renderer.outputColorSpace = THREE.LinearSRGBColorSpace;
    // For the outline of a part being split, which has to stop at the plane as the part does.
    this.renderer.localClippingEnabled = true;
    this.sharp = Math.min(window.devicePixelRatio, 2);
    this.renderer.setPixelRatio(this.sharp);
    this.renderer.shadowMap.enabled = true;
    this.renderer.shadowMap.type = THREE.PCFShadowMap;
    // The light that casts it stays put, so it only has to be worked out again when a part moves.
    this.renderer.shadowMap.autoUpdate = false;

    this.scene = new THREE.Scene();
    this.scene.background = new THREE.Color(BACKGROUND);

    this.camera = new THREE.PerspectiveCamera(45, 1, 1, 20000);
    this.camera.up.set(0, 0, 1);
    this.camera.position.set(90, -120, 80);

    this.controls = new OrbitControls(this.camera, canvas);
    this.controls.zoomToCursor = true;
    this.controls.minDistance = 2;
    this.controls.maxDistance = 5000;
    this.controls.target.set(0, 0, 10);
    this.controls.addEventListener('change', () => this.draw());

    this.light = LIGHT;
    this.lamps = Object.fromEntries(['ambient', 'key', 'shine'].map(name => [name, { value: 0 }])
      .concat(['keyWay', 'fillWay', 'fillColour', 'upWay'].map(name => [name, { value: new THREE.Vector3() }])));

    // Only for the shadow on the table. The parts are lit by partMaterial.
    this.sun = new THREE.DirectionalLight(0xffffff, 0);
    this.sun.castShadow = true;
    this.sun.shadow.mapSize.set(2048, 2048);
    this.sun.shadow.bias = -0.0006;
    this.sun.shadow.normalBias = 0.3;
    this.scene.add(this.sun, this.sun.target);

    this.table = makeTable();
    this.shade = new THREE.Mesh(new THREE.PlaneGeometry(1, 1), new THREE.ShadowMaterial({ opacity: 0.22 }));
    this.shade.receiveShadow = true;
    this.shade.position.z = -0.02;
    this.labels = makeLabels();
    this.scene.add(this.table, this.shade, this.labels);
    this.layTable();

    this.preview = new THREE.Mesh(new THREE.BufferGeometry(),
      partMaterial(this.lamps, { side: THREE.DoubleSide }));
    this.preview.material.uniforms.colour.value.set(0x1d2f4d);
    this.preview.visible = false;
    this.scene.add(this.preview);

    this.plane = new THREE.Mesh(new THREE.PlaneGeometry(1, 1),
      new THREE.MeshBasicMaterial({ color: 0x3e7bd6, transparent: true, opacity: 0.28, side: THREE.DoubleSide, depthWrite: false }));
    this.plane.visible = false;
    this.scene.add(this.plane);

    this.raycaster = new THREE.Raycaster();
    new ResizeObserver(() => this.resize()).observe(canvas.parentElement);
    this.resize();
  }

  resize() {
    const { clientWidth: w, clientHeight: h } = this.canvas.parentElement;
    if (!w || !h) return;
    this.width = w;
    this.height = h;
    this.renderer.setSize(w, h, false);
    this.camera.aspect = w / h;
    // The app's camera is 45 degrees across, and this one is set by its height.
    this.camera.fov = THREE.MathUtils.radToDeg(2 * Math.atan(Math.tan(Math.PI / 8) / this.camera.aspect));
    this.aim();
    this.draw();
  }

  /**
   * Which way the view is thrown on the screen. Without perspective it is the same camera with a
   * flat matrix in it, as wide as it sees at what it looks at: the switch does not jump, coming
   * nearer still makes things bigger, and nothing that turns the view has to know.
   */
  aim() {
    const { camera } = this;
    if (!this.look.ortho) { camera.updateProjectionMatrix(); return; }
    const up = camera.position.distanceTo(this.controls.target) * Math.tan(THREE.MathUtils.degToRad(camera.fov) / 2);
    // From well behind the camera, or what stands before it would be cut away.
    camera.projectionMatrix.makeOrthographic(-up * camera.aspect, up * camera.aspect, up, -up, -10000, 20000);
    camera.projectionMatrixInverse.copy(camera.projectionMatrix).invert();
  }

  /** How far off a point is, as far as its size on the screen goes. */
  away(point) {
    return this.camera.position.distanceTo(this.look.ortho ? this.controls.target : point);
  }

  /** Asks for a frame. Nothing is drawn while nothing changes. */
  draw() {
    if (this.asked) return;
    this.asked = performance.now();
    requestAnimationFrame(() => {
      this.keepUp(performance.now() - this.asked);
      this.asked = 0;
      this.camera.updateMatrixWorld();
      this.aim();
      this.aimLamps();
      this.renderer.render(this.scene, this.camera);
      this.changed();
    });
  }

  /** Where frames come too slowly, the view is coarser while it moves, and sharp again once it rests. */
  keepUp(waited) {
    this.late = waited > SLOW && waited < 1000 ? (this.late ?? 0) + 1 : 0;
    if (this.late >= 4 && !this.coarse) {
      this.coarse = true;
      this.renderer.setPixelRatio(this.sharp / 2);
    }
    if (!this.coarse) return;
    clearTimeout(this.resting);
    this.resting = setTimeout(() => {
      this.coarse = false;
      this.late = 0;
      this.renderer.setPixelRatio(this.sharp);
      this.draw();
    }, 250);
  }

  /** As MainWindow.LightTheView and ApplyLight: the key light goes with the viewer unless it is fixed, the fill never does. */
  aimLamps() {
    const { light, lamps } = this;
    const turn = THREE.MathUtils.degToRad(light.turn), height = THREE.MathUtils.degToRad(light.height);
    const back = Math.cos(height) * Math.cos(turn), side = Math.cos(height) * Math.sin(turn), up = Math.sin(height);
    const toView = this.camera.matrixWorldInverse;
    if (light.fixedInScene) lamps.keyWay.value.set(side, -back, up).transformDirection(toView);
    else lamps.keyWay.value.set(side, up, back);
    lamps.fillWay.value.set(-0.55, -0.35, -0.75).transformDirection(toView);
    lamps.fillColour.value.set(0x4e, 0x52, 0x58).multiplyScalar(light.fill / 0.32 / 255);
    lamps.upWay.value.set(0, 0, 1).transformDirection(toView);
    lamps.ambient.value = light.ambient;
    lamps.key.value = light.key;
    lamps.shine.value = light.shine;
  }

  shape(name) {
    if (!this.shapes.has(name)) {
      this.shapes.set(name, this.fetchMesh(name).then(readShape).catch(error => {
        this.shapes.delete(name);
        throw error;
      }));
    }
    return this.shapes.get(name);
  }

  /** Brings the view up to what the server says. Objects in `held` are being dragged here, and keep their place. */
  show(states, picks, people, held, light, only) {
    if (light) this.light = light;
    const here = new Set(states.map(s => s.id));
    for (const [id, o] of this.objects) {
      if (here.has(id)) continue;
      this.scene.remove(o.group);
      if (o.mirrored) this.scene.remove(o.mirrored);
      this.objects.delete(id);
    }

    const others = new Map();
    for (const person of people) for (const id of person.picks) others.set(id, person.colour);

    for (const state of states) {
      let o = this.objects.get(state.id);
      if (!o) {
        o = { group: new THREE.Group(), mesh: new THREE.Mesh(undefined, partMaterial(this.lamps, {
          // Set back a hair, or the outline along its own edges comes and goes.
          polygonOffset: true, polygonOffsetFactor: 1, polygonOffsetUnits: 1
        })) };
        o.group.matrixAutoUpdate = false;
        o.mesh.castShadow = true;
        o.mesh.userData.id = state.id;
        o.group.add(o.mesh);
        this.scene.add(o.group);
        this.objects.set(state.id, o);
      }

      const picked = picks.includes(state.id);
      o.picked = picked;
      o.edgeColour = picked ? '#ffffff' : others.get(state.id);
      o.state = state;
      // With a tool's panel open, the plate but for what it is about stands aside, as in the app.
      o.group.visible = only ? only.includes(state.id) : !state.hidden;
      const colour = o.mesh.material.uniforms.colour.value.set(state.colour);
      if (picked) chosen(colour, state.tris);
      this.surface(o.mesh.material);
      if (!held.has(state.id)) this.place(o, new THREE.Matrix4().fromArray(state.m));

      if (o.showing !== state.mesh) {
        o.showing = state.mesh;
        this.shape(state.mesh).then(shape => {
          if (o.showing !== state.mesh) return;
          o.shape = shape;
          o.mesh.geometry = shape.geometry;
          this.dress(o);
          this.reflect(o);
          this.lightUp();
          this.draw();
          this.arrived();
        }, () => { o.showing = null; });
      }
      this.dress(o);
      this.reflect(o);
    }

    // Kept while anything shows it, and the last few besides, so an undo has nothing to fetch.
    if (this.shapes.size > 60) {
      const used = new Set(states.map(s => s.mesh));
      for (const name of [...this.shapes.keys()].slice(0, this.shapes.size - 40)) {
        if (used.has(name)) continue;
        this.shapes.get(name).then(s => s.geometry.dispose(), () => {});
        this.shapes.delete(name);
      }
    }
    this.lightUp();
    this.draw();
  }

  /**
   * The outline: the part's own edges, where they are in sight. The hidden ones were drawn dashed
   * as well, which on a cube looked like the app and on a tiled roof was a tangle.
   */
  dress(o) {
    // Without perspective the edges are what tells one face from the next, so the app draws them too.
    const colour = o.edgeColour ?? (this.look.outline || this.look.ortho ? '#30363d' : null);
    const wanted = o.shape?.edges && colour;
    if (!wanted) {
      if (o.edges) o.edges.visible = false;
      return;
    }
    if (!o.edges) {
      o.edges = new THREE.LineSegments(o.shape.edges, new THREE.LineBasicMaterial());
      o.group.add(o.edges);
    }
    o.edges.geometry = o.shape.edges;
    o.edges.material.color.set(colour);
    o.edges.visible = true;
  }

  /** The part again, upside down in the table, and faint. */
  reflect(o) {
    if (!this.look.reflections || !o.shape) {
      if (o.mirrored) o.mirrored.visible = false;
      return;
    }
    if (!o.mirrored) {
      o.mirrored = new THREE.Mesh(undefined, partMaterial(this.lamps, { transparent: true }));
      o.mirrored.material.uniforms.solid.value = 0.2;
      o.mirrored.matrixAutoUpdate = false;
      o.mirrored.renderOrder = -1;
      this.scene.add(o.mirrored);
    }
    o.mirrored.geometry = o.shape.geometry;
    o.mirrored.visible = o.group.visible;
    o.mirrored.material.uniforms.colour.value.copy(o.mesh.material.uniforms.colour.value);
    this.place(o, o.group.matrix.clone());
  }

  /**
   * What the cut will leave, on the parts themselves: what is kept as it is, closed where it is cut,
   * and the rest faint. With both halves kept, one is tinted.
   */
  cut(plane, ids) {
    let [lower, upper] = plane ? { Front: [0, 1], Back: [1, 0], Both: [1, 2] }[this.keep] ?? [1, 1] : [1, 1];
    // Discarded: Show draws nothing differently, and Hide leaves out what goes without a ghost of it.
    if (this.offcut === 'Shown' && (!lower || !upper)) [lower, upper] = [1, 1];
    for (const [id, o] of this.objects) {
      const mine = !!plane && ids.includes(id);
      const { uniforms } = o.mesh.material;
      uniforms.plane.value.set(...(plane ?? [0, 0, 1, 0]));
      uniforms.halves.value.set(mine ? lower : 1, mine ? upper : 1);
      uniforms.cutting.value = mine ? 1 : 0;
      // The far side of a part, seen through the cut, is what closes it - see partMaterial.
      const side = mine ? THREE.DoubleSide : THREE.FrontSide;
      if (o.mesh.material.side !== side) {
        o.mesh.material.side = side;
        o.mesh.material.needsUpdate = true;
      }

      // The outline of a selected part would draw the half that goes, whole, through the plane.
      if (o.edges) {
        const [x, y, z, w] = plane ?? [0, 0, 1, 0], way = !lower ? 1 : -1;
        o.edges.material.clippingPlanes = mine && (!lower || !upper) ? [new THREE.Plane(new THREE.Vector3(x, y, z).multiplyScalar(way), -w * way)] : null;
      }
      const gone = mine && (!lower || !upper) && this.offcut !== 'Hidden';
      if (gone && !o.ghost) {
        o.ghost = new THREE.Mesh(undefined, partMaterial(this.lamps, { transparent: true, depthWrite: false }));
        o.ghost.material.uniforms.solid.value = 0.22;
        o.ghost.material.uniforms.cutting.value = 1;
        o.group.add(o.ghost);
      }
      if (!o.ghost) continue;
      o.ghost.visible = gone;
      if (!gone || !o.shape) continue;
      o.ghost.geometry = o.shape.geometry;
      o.ghost.material.uniforms.plane.value.copy(uniforms.plane.value);
      o.ghost.material.uniforms.halves.value.set(1 - lower, 1 - upper);
      o.ghost.material.uniforms.colour.value.copy(uniforms.colour.value);
    }
  }

  /** The plane a split or an extrusion is cut along, as [x, y, z, how far], across what is selected. */
  showPlane(plane, ids, keep = this.keep, offcut = this.offcut) {
    this.keep = keep;
    this.offcut = offcut;
    this.cut(plane, ids);
    const box = this.bounds(ids);
    this.plane.visible = !!plane && !box.isEmpty();
    if (!this.plane.visible) return;
    const normal = new THREE.Vector3(...plane), centre = box.getCenter(new THREE.Vector3());
    const reach = box.getSize(new THREE.Vector3()).length() * 1.15;
    this.plane.position.copy(centre).addScaledVector(normal, plane[3] - centre.dot(normal));
    this.plane.quaternion.setFromUnitVectors(new THREE.Vector3(0, 0, 1), normal);
    this.plane.scale.set(reach, reach, 1);
    this.draw();
  }

  /** What a tool draws over the parts, as x, y, z to x, y, z and the next. */
  showLines(points) {
    const said = points ? points.length + ':' + points.slice(0, 12).join() + points.slice(-6).join() : '';
    if (said === this.linesSaid) return;
    this.linesSaid = said;
    if (!this.lines) {
      this.lines = new THREE.LineSegments(new THREE.BufferGeometry(), new THREE.LineBasicMaterial({ color: 0x163f80, depthTest: false, transparent: true }));
      this.lines.frustumCulled = false;
      this.lines.renderOrder = 5;
      this.scene.add(this.lines);
    }
    this.lines.visible = !!points;
    if (points) {
      this.lines.geometry.dispose();
      this.lines.geometry = new THREE.BufferGeometry().setAttribute('position', new THREE.BufferAttribute(new Float32Array(points), 3));
    }
    this.draw();
  }

  /** The corner or the edge nearest a point that was clicked, when it was meant: a click is never quite on one. */
  snap(hit, x, y) {
    const o = this.objects.get(hit.id);
    const edges = o?.shape?.edges?.attributes.position;
    if (!edges) return hit.point;
    const away = this.away(hit.point);
    const reach = 12 * 2 * away * Math.tan(THREE.MathUtils.degToRad(this.camera.fov) / 2) / this.height;
    const a = new THREE.Vector3(), b = new THREE.Vector3(), line = new THREE.Line3(a, b), near = new THREE.Vector3();
    let corner = null, edge = null, toCorner = reach, toEdge = reach * 0.6;
    for (let i = 0; i < edges.count; i += 2) {
      a.fromBufferAttribute(edges, i).applyMatrix4(o.group.matrix);
      b.fromBufferAttribute(edges, i + 1).applyMatrix4(o.group.matrix);
      for (const end of [a, b]) {
        const d = end.distanceTo(hit.point);
        if (d < toCorner) { toCorner = d; corner = end.clone(); }
      }
      if (corner) continue;
      line.closestPointToPoint(hit.point, true, near);
      const d = near.distanceTo(hit.point);
      if (d < toEdge) { toEdge = d; edge = near.clone(); }
    }
    return corner ?? edge ?? hit.point;
  }

  place(o, matrix) {
    o.group.matrix.copy(matrix);
    if (o.mirrored) {
      o.mirrored.matrix.makeScale(1, 1, -1).multiply(matrix);
      o.mirrored.matrixWorldNeedsUpdate = true;
    }
    o.group.matrixWorldNeedsUpdate = true;
    this.renderer.shadowMap.needsUpdate = true;
  }

  drag(items) {
    for (const { id, m } of items) {
      const o = this.objects.get(id);
      if (o) this.place(o, new THREE.Matrix4().fromArray(m));
    }
    this.draw();
  }

  async showPreview(name) {
    if (this.previewing === name) return;
    this.previewing = name;
    if (!name) {
      this.preview.visible = false;
      this.draw();
      return;
    }
    const shape = await this.shape(name);
    if (this.previewing !== name) return;
    this.preview.geometry = shape.geometry;
    this.preview.visible = true;
    this.draw();
  }

  setLook(change) {
    Object.assign(this.look, change);
    this.aim();
    this.layTable();
    for (const o of this.objects.values()) {
      this.surface(o.mesh.material);
      o.mesh.material.needsUpdate = true;
      this.reflect(o);
      this.dress(o);
    }
    this.draw();
  }

  /** Custom's Show the triangles: every edge drawn while it is ticked, whatever this browser has Wireframe at. */
  setTriangles(on) {
    if (!!this.triangles === on) return;
    this.triangles = on;
    this.setLook({});
  }

  /** The bed, as wide and deep as it is, or with null the endless table of Classic. */
  setPlate(plate) {
    if (String(plate) === String(this.plate)) return;
    this.plate = plate;
    this.layTable();
    this.lightUp();
    this.draw();
  }

  layTable() {
    const { plate, look, table, labels } = this;
    const { uniforms } = table.material;
    const [w, d] = plate ?? [0, 0];
    uniforms.reach.value.set(w / 2, d / 2);
    uniforms.squares.value = look.grid ? 1 : 0;
    uniforms.axes.value = plate && look.axes ? 1 : 0;
    uniforms.sharp.value = this.sharp;
    uniforms.light.value.set(plate ? 0xd3d7dd : 0xbcc1c8);
    uniforms.dark.value.set(plate ? 0xbdc2c9 : 0xafb4bc);
    // Without its board the endless table is still a floor. A bed put away is gone.
    table.visible = !plate || look.grid || look.axes;
    this.shade.visible = look.shadows && (!plate || look.grid);
    labels.visible = plate ? look.distances : look.grid;
    for (const label of labels.children) {
      const { x, y } = label.userData;
      // On the bed only the way that is plus, and beside the lines rather than on them.
      label.visible = !plate || x >= 0 && y >= 0 && x <= w / 2 && y <= d / 2;
      label.position.set(x - (plate && y ? 16 : 0), y - (plate && x ? 6 : 0), 0);
    }
  }

  surface(material) {
    const { wireframe, xray } = this.look;
    material.wireframe = wireframe || !!this.triangles;
    material.transparent = xray;
    material.depthWrite = !xray;
    material.uniforms.solid.value = xray ? 0.45 : 1;
    material.uniforms.marks.value = this.look.overhangs ? 1 : 0;
  }

  /** The box round some objects, in world millimetres, by the corners of their own boxes. */
  bounds(ids) {
    const all = new THREE.Box3();
    for (const id of ids) {
      const o = this.objects.get(id);
      if (o?.shape) all.union(o.shape.geometry.boundingBox.clone().applyMatrix4(o.group.matrix));
    }
    return all;
  }

  /** How low a part reaches, by its own corners: the box of one that is turned goes lower than it does. */
  lowest(o) {
    if (!o.shape) return 0;
    const at = o.shape.geometry.attributes.position.array, e = o.group.matrix.elements;
    let low = Infinity;
    for (let i = 0; i < at.length; i += 3) low = Math.min(low, e[2] * at[i] + e[6] * at[i + 1] + e[10] * at[i + 2]);
    return low + e[14];
  }

  /** The shadow has to be sharp round the parts and reach all of them, so the sun follows the plate. */
  lightUp() {
    const box = this.bounds([...this.objects.keys()]);
    const centre = box.isEmpty() ? new THREE.Vector3() : box.getCenter(new THREE.Vector3());
    const reach = Math.max(60, box.isEmpty() ? 0 : box.getSize(new THREE.Vector3()).length() * 0.75);
    this.sun.target.position.copy(centre);
    this.sun.position.copy(centre).add(new THREE.Vector3(-0.45, -0.75, 1.2).setLength(reach * 3));
    Object.assign(this.sun.shadow.camera, { left: -reach, right: reach, top: reach, bottom: -reach, near: reach, far: reach * 6 });
    this.sun.shadow.camera.updateProjectionMatrix();
    this.renderer.shadowMap.needsUpdate = true;

    if (this.plate) {
      // Nothing falls on the floor beside a bed: there is none.
      this.shade.scale.set(this.plate[0], this.plate[1], 1);
      this.shade.position.set(0, 0, this.shade.position.z);
      return;
    }
    // No bigger than the shadow can be: across the whole view it cost more than the parts did.
    this.shade.scale.set(reach * 8, reach * 8, 1);
    this.shade.position.set(centre.x, centre.y, this.shade.position.z);
  }

  centre() {
    const shown = [...this.objects].filter(([, o]) => o.group.visible).map(([id]) => id);
    const box = this.bounds(shown);
    const ball = box.isEmpty() ? new THREE.Sphere(new THREE.Vector3(0, 0, 10), 40) : box.getBoundingSphere(new THREE.Sphere());
    const across = THREE.MathUtils.degToRad(Math.min(this.camera.fov, 45));
    const back = this.camera.position.clone().sub(this.controls.target).setLength(ball.radius / Math.sin(across / 2) * 1.25);
    this.controls.target.copy(ball.center);
    this.camera.position.copy(ball.center).add(back);
    this.controls.update();
    this.draw();
  }

  /** From one of the sides, at the distance there is now. */
  lookFrom(side) {
    const way = { Top: [0, -0.0001, 1], Front: [0, -1, 0], Right: [1, 0, 0], Isometric: [1, -1, 0.8] }[side];
    const away = this.camera.position.distanceTo(this.controls.target);
    this.camera.position.copy(this.controls.target).add(new THREE.Vector3(...way).setLength(away));
    this.controls.update();
    this.centre();
  }

  ray(x, y) {
    const at = new THREE.Vector2(x / this.width * 2 - 1, 1 - y / this.height * 2);
    if (this.look.ortho) {
      // Every line of sight goes the same way, and begins beside the camera.
      this.camera.updateMatrixWorld();
      this.raycaster.set(new THREE.Vector3(at.x, at.y, -1).unproject(this.camera), this.camera.getWorldDirection(new THREE.Vector3()));
    } else this.raycaster.setFromCamera(at, this.camera);
    return this.raycaster;
  }

  /** The object under a point of the view: which, where, and which way the face there looks. */
  under(x, y) {
    const meshes = [...this.objects.values()].filter(o => o.group.visible && o.shape).map(o => o.mesh);
    this.scene.updateMatrixWorld();
    const hit = this.ray(x, y).intersectObjects(meshes, false)[0];
    if (!hit) return null;
    const turn = new THREE.Matrix3().getNormalMatrix(hit.object.matrixWorld);
    return { id: hit.object.userData.id, point: hit.point, normal: hit.face.normal.clone().applyMatrix3(turn).normalize() };
  }

  /** Where a point in the world is on the view, in pixels. Null behind the camera. */
  project(point) {
    const p = point.clone().applyMatrix4(this.camera.matrixWorldInverse);
    if (!this.look.ortho && p.z > -this.camera.near) return null;
    p.applyMatrix4(this.camera.projectionMatrix);
    return new THREE.Vector2((p.x + 1) / 2 * this.width, (1 - p.y) / 2 * this.height);
  }
}

/**
 * A part's colour while it is selected, as SelectionColour and SceneRenderer.MaterialFor have it in
 * the app: lifted where there is an outline to go with it, and deepened where it is too dense for one.
 */
function chosen(colour, tris) {
  const { r, g, b } = colour;
  if (tris <= OUTLINE_TRIANGLES) {
    colour.setRGB(Math.min(1, r + 0.22), Math.min(1, g + 0.22), Math.min(1, b + 0.22));
    return;
  }
  const grey = 0.299 * r + 0.587 * g + 0.114 * b;
  const towards = 0.4 * (1 - Math.min(1, (Math.max(r, g, b) - Math.min(r, g, b)) * 4));
  const [x, y, z] = [[r, 0.243], [g, 0.482], [b, 0.839]].map(([c, accent]) => {
    const deeper = grey + (c - grey) * 1.8;
    return Math.min(1, Math.max(0, deeper + (accent - deeper) * towards));
  });
  colour.setRGB(x, y, z);
}

/**
 * The app's own shading: what comes from everywhere, a key light over the viewer's shoulder and a
 * faint one from below. three.js has materials of its own, but they reckon light differently, and
 * the same paint came out another colour in the browser than in the window beside it. This one is
 * also a good deal less work for a weak graphics card.
 */
function partMaterial(light, more = {}) {
  return new THREE.ShaderMaterial({
    uniforms: {
      colour: { value: new THREE.Color() }, solid: { value: 1 },
      // See View.cut. `halves` is what to do below the plane and above it: 0 leave out, 1 draw, 2 draw tinted.
      plane: { value: new THREE.Vector4(0, 0, 1, 0) }, halves: { value: new THREE.Vector2(1, 1) }, cutting: { value: 0 },
      // Whether to mark what leans out too far to print by itself.
      marks: { value: 0 },
      ...light
    },
    vertexShader: `
      varying vec3 at, facing, where;
      void main() {
        where = (modelMatrix * vec4(position, 1.0)).xyz;
        vec4 seen = modelViewMatrix * vec4(position, 1.0);
        at = seen.xyz;
        facing = normalMatrix * normal;
        gl_Position = projectionMatrix * seen;
      }`,
    fragmentShader: `
      uniform vec3 colour, keyWay, fillWay, fillColour;
      uniform float solid, ambient, key, shine, cutting, marks;
      uniform vec3 upWay;
      uniform vec4 plane;
      uniform vec2 halves;
      varying vec3 at, facing, where;
      vec3 lamp(vec3 way, vec3 bright, vec3 n, vec3 eye) {
        float square = dot(n, way);
        if (square <= 0.0) return vec3(0.0);
        return bright * (colour * square + shine * pow(max(dot(n, normalize(way + eye)), 0.0), 24.0));
      }
      void main() {
        float above = dot(where, plane.xyz) - plane.w;
        if (cutting > 0.5) {
          float part = above > 0.0 ? halves.y : halves.x;
          if (part < 0.5) discard;
          // The inside of a closed part, seen where it is cut open, fills the cut exactly. In one
          // flat color it looks like the face that will be there.
          if (!gl_FrontFacing && solid > 0.9) {
            gl_FragColor = vec4(mix(colour, vec3(0.24, 0.48, 0.84), 0.55), 1.0);
            return;
          }
        }
        vec3 n = normalize(facing) * (gl_FrontFacing ? 1.0 : -1.0);
        vec3 eye = normalize(-at);
        vec3 lit = colour * ambient + lamp(keyWay, vec3(key), n, eye) + lamp(fillWay, fillColour, n, eye);
        // What stands on the table needs no support, however flat.
        if (marks > 0.5 && dot(n, upWay) < -0.71 && where.z > 0.05) lit = mix(lit, vec3(0.9, 0.16, 0.14), 0.75);
        if (cutting > 0.5) {
          if (above > 0.0 && halves.y > 1.5) lit = mix(lit, vec3(0.98, 0.62, 0.2), 0.35);
          lit = mix(vec3(0.1, 0.25, 0.55), lit, smoothstep(0.8, 1.8, abs(above) / max(fwidth(above), 0.00001)));
        }
        gl_FragColor = vec4(lit, solid);
      }`,
    ...more
  });
}

/**
 * A checked table, ten millimetres to a square: without an edge, fading out before the squares turn
 * to noise, or with `reach` the bed itself - see-through, outlined, with X and Y across it, each
 * paler on the minus side. The lines are drawn in here because WebGL's own are a pixel wide at most.
 */
function makeTable() {
  const material = new THREE.ShaderMaterial({
    side: THREE.DoubleSide,
    transparent: true,
    depthWrite: false,
    uniforms: {
      squares: { value: 1 },
      reach: { value: new THREE.Vector2() },
      axes: { value: 0 },
      sharp: { value: 1 },
      light: { value: new THREE.Color(0xbcc1c8) },
      dark: { value: new THREE.Color(0xafb4bc) },
      far: { value: new THREE.Color(BACKGROUND) }
    },
    vertexShader: `
      varying vec3 at;
      void main() {
        vec4 world = modelMatrix * vec4(position, 1.0);
        at = world.xyz;
        gl_Position = projectionMatrix * viewMatrix * world;
      }`,
    fragmentShader: `
      uniform float squares, axes, sharp;
      uniform vec2 reach;
      uniform vec3 light, dark, far;
      varying vec3 at;
      float line(float away, float step, float wide) {
        return 1.0 - smoothstep(wide * 0.5 - 0.5, wide * 0.5 + 0.5, abs(away) / max(step, 0.00001));
      }
      void main() {
        bool bed = reach.x > 0.0;
        vec2 step = fwidth(at.xy);
        if (bed && (abs(at.x) > reach.x || abs(at.y) > reach.y)) discard;
        vec2 cell = (at.xy + reach) / 10.0;
        vec2 blur = max(fwidth(cell), vec2(0.0001));
        vec2 wave = clamp((abs(fract(cell * 0.5) - 0.5) - 0.25) * 2.0 / blur, -0.5, 0.5);
        float check = 0.5 - 2.0 * wave.x * wave.y;
        float fine = 1.0 - smoothstep(0.25, 0.9, max(blur.x, blur.y));
        vec3 colour = mix(mix(dark, light, 0.5), mix(dark, light, check), fine * squares);
        if (bed) {
          vec4 shown = vec4(mix(mix(dark, light, 0.5), colour, fine), 0.55 * squares);
          vec2 rim = reach - abs(at.xy);
          float edge = max(line(rim.x, step.x, 2.4 * sharp), line(rim.y, step.y, 2.4 * sharp)) * squares;
          shown = mix(shown, vec4(0.533, 0.549, 0.573, 1.0), edge);
          vec3 red = vec3(0.91, 0.329, 0.384), green = vec3(0.208, 0.78, 0.353), pale = vec3(0.902, 0.91, 0.925);
          shown = mix(shown, vec4(at.x < 0.0 ? mix(red, pale, 0.5) : red, 1.0), axes * line(at.y, step.y, (at.x < 0.0 ? 1.4 : 1.8) * sharp));
          shown = mix(shown, vec4(at.y < 0.0 ? mix(green, pale, 0.5) : green, 1.0), axes * line(at.x, step.x, (at.y < 0.0 ? 1.4 : 1.8) * sharp));
          gl_FragColor = shown;
          return;
        }
        float gone = smoothstep(300.0, 1600.0, distance(at, cameraPosition));
        gl_FragColor = vec4(mix(colour, far, gone), gl_FrontFacing ? 1.0 : 0.35);
      }`
  });
  const table = new THREE.Mesh(new THREE.PlaneGeometry(20000, 20000), material);
  table.position.z = -0.05;
  table.renderOrder = -2;
  return table;
}

/** Distances lying on the table along X and Y, every fifty millimetres. */
function makeLabels() {
  const labels = new THREE.Group();
  const add = (text, x, y) => {
    const canvas = document.createElement('canvas');
    canvas.width = 256;
    canvas.height = 64;
    const pen = canvas.getContext('2d', { willReadFrequently: true });
    pen.font = '44px "Segoe UI", Ubuntu, sans-serif';
    pen.textAlign = 'center';
    pen.textBaseline = 'middle';
    pen.fillText(text, 128, 34);
    // Read back and handed over as plain numbers, and only how solid each spot is. Given the canvas
    // itself, one graphics driver on Linux put a piece of somebody else's memory under the writing.
    const { data } = pen.getImageData(0, 0, 256, 64), solid = new Uint8Array(data.length);
    for (let i = 0; i < data.length; i += 4) solid.fill(data[i + 3], i, i + 4);
    const texture = new THREE.DataTexture(solid, 256, 64);
    texture.flipY = true;
    texture.generateMipmaps = true;
    texture.magFilter = THREE.LinearFilter;
    texture.minFilter = THREE.LinearMipmapLinearFilter;
    texture.anisotropy = 8;
    texture.needsUpdate = true;
    const label = new THREE.Mesh(new THREE.PlaneGeometry(28, 7),
      new THREE.MeshBasicMaterial({ color: 0x4a5058, alphaMap: texture, transparent: true, depthWrite: false, opacity: 0.85 }));
    label.position.set(x, y, 0);
    label.userData = { x, y };
    label.renderOrder = -1;
    labels.add(label);
  };
  for (let k = 1; k <= 6; k++) {
    for (const side of [-1, 1]) {
      add(`${side * k * 50} mm`, side * k * 50, 0);
      add(`${side * k * 50} mm`, 0, side * k * 50);
    }
  }
  return labels;
}

export { THREE };
