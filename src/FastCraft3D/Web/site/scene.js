// The 3D view: the table, the objects, the camera and what is under the pointer. It knows nothing of
// the server beyond where a mesh is fetched from.
import * as THREE from './vendor/three.module.js';
import { OrbitControls } from './vendor/OrbitControls.js';
import { toCreasedNormals } from './vendor/BufferGeometryUtils.js';

const BACKGROUND = 0xb8bcc2;
const CREASE = THREE.MathUtils.degToRad(30);
// Finding edges and creases is slow in script, and past this many triangles they are only noise.
const FINE_TRIANGLES = 60000;

export class View {
  constructor(canvas, fetchMesh) {
    this.canvas = canvas;
    this.fetchMesh = fetchMesh;
    this.objects = new Map();   // id -> { state, mesh, hidden and shown edges }
    this.shapes = new Map();    // mesh name -> promise of a shape
    this.changed = () => {};
    this.arrived = () => {};    // a shape has come, and with it a size
    this.look = { grid: true, shadows: true, wireframe: false, xray: false };

    this.renderer = new THREE.WebGLRenderer({ canvas, antialias: true });
    this.renderer.setPixelRatio(Math.min(window.devicePixelRatio, 2));
    this.renderer.shadowMap.enabled = true;
    this.renderer.shadowMap.type = THREE.PCFShadowMap;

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

    this.scene.add(new THREE.HemisphereLight(0xffffff, 0x8a94a3, 1.9));
    this.sun = new THREE.DirectionalLight(0xffffff, 2.1);
    this.sun.castShadow = true;
    this.sun.shadow.mapSize.set(2048, 2048);
    this.sun.shadow.bias = -0.0006;
    this.sun.shadow.normalBias = 0.3;
    this.scene.add(this.sun, this.sun.target);

    this.table = makeTable();
    this.shade = new THREE.Mesh(new THREE.PlaneGeometry(4000, 4000), new THREE.ShadowMaterial({ opacity: 0.22 }));
    this.shade.receiveShadow = true;
    this.shade.position.z = -0.02;
    this.labels = makeLabels();
    this.scene.add(this.table, this.shade, this.labels);

    this.preview = new THREE.Mesh(new THREE.BufferGeometry(),
      new THREE.MeshStandardMaterial({ color: 0x1d2f4d, roughness: 0.8, flatShading: true, side: THREE.DoubleSide }));
    this.preview.visible = false;
    this.scene.add(this.preview);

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
    this.camera.updateProjectionMatrix();
    this.draw();
  }

  /** Asks for a frame. Nothing is drawn while nothing changes. */
  draw() {
    if (this.asked) return;
    this.asked = true;
    requestAnimationFrame(() => {
      this.asked = false;
      this.camera.updateMatrixWorld();
      this.renderer.render(this.scene, this.camera);
      this.changed();
    });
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
  show(states, picks, people, held) {
    const here = new Set(states.map(s => s.id));
    for (const [id, o] of this.objects) {
      if (here.has(id)) continue;
      this.scene.remove(o.group);
      this.objects.delete(id);
    }

    const others = new Map();
    for (const person of people) for (const id of person.picks) others.set(id, person.colour);

    for (const state of states) {
      let o = this.objects.get(state.id);
      if (!o) {
        o = { group: new THREE.Group(), mesh: new THREE.Mesh(undefined, new THREE.MeshStandardMaterial({
          // Set back a hair, or the outline along its own edges comes and goes.
          roughness: 0.75, polygonOffset: true, polygonOffsetFactor: 1, polygonOffsetUnits: 1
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
      o.group.visible = !state.hidden;
      o.mesh.material.color.set(state.colour);
      if (picked) lift(o.mesh.material.color);
      o.mesh.material.wireframe = this.look.wireframe;
      o.mesh.material.transparent = this.look.xray;
      o.mesh.material.opacity = this.look.xray ? 0.45 : 1;
      o.mesh.material.depthWrite = !this.look.xray;
      if (!held.has(state.id)) this.place(o, new THREE.Matrix4().fromArray(state.m));

      if (o.showing !== state.mesh) {
        o.showing = state.mesh;
        this.shape(state.mesh).then(shape => {
          if (o.showing !== state.mesh) return;
          o.shape = shape;
          o.mesh.geometry = shape.geometry;
          this.dress(o);
          this.lightUp();
          this.draw();
          this.arrived();
        }, () => { o.showing = null; });
      }
      this.dress(o);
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
    const wanted = o.shape?.edges && o.edgeColour;
    if (!wanted) {
      if (o.edges) o.edges.visible = false;
      return;
    }
    if (!o.edges) {
      o.edges = new THREE.LineSegments(o.shape.edges, new THREE.LineBasicMaterial());
      o.group.add(o.edges);
    }
    o.edges.geometry = o.shape.edges;
    o.edges.material.color.set(o.edgeColour);
    o.edges.visible = true;
  }

  place(o, matrix) {
    o.group.matrix.copy(matrix);
    o.group.matrixWorldNeedsUpdate = true;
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
    this.table.material.uniforms.squares.value = this.look.grid ? 1 : 0;
    this.labels.visible = this.look.grid;
    this.shade.visible = this.look.shadows;
    for (const o of this.objects.values()) {
      const m = o.mesh.material;
      m.wireframe = this.look.wireframe;
      m.transparent = this.look.xray;
      m.opacity = this.look.xray ? 0.45 : 1;
      m.depthWrite = !this.look.xray;
      m.needsUpdate = true;
    }
    this.draw();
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

  /** The shadow has to be sharp round the parts and reach all of them, so the sun follows the plate. */
  lightUp() {
    const box = this.bounds([...this.objects.keys()]);
    const centre = box.isEmpty() ? new THREE.Vector3() : box.getCenter(new THREE.Vector3());
    const reach = Math.max(60, box.isEmpty() ? 0 : box.getSize(new THREE.Vector3()).length() * 0.75);
    this.sun.target.position.copy(centre);
    this.sun.position.copy(centre).add(new THREE.Vector3(-0.45, -0.75, 1.2).setLength(reach * 3));
    Object.assign(this.sun.shadow.camera, { left: -reach, right: reach, top: reach, bottom: -reach, near: reach, far: reach * 6 });
    this.sun.shadow.camera.updateProjectionMatrix();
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

  ray(x, y) {
    this.raycaster.setFromCamera(new THREE.Vector2(x / this.width * 2 - 1, 1 - y / this.height * 2), this.camera);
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
    if (p.z > -this.camera.near) return null;
    p.applyMatrix4(this.camera.projectionMatrix);
    return new THREE.Vector2((p.x + 1) / 2 * this.width, (1 - p.y) / 2 * this.height);
  }
}

/** Selected parts keep their colour and are lifted a little. Less than in the app, whose light is softer: a grey roof went white. */
function lift(colour) {
  const seen = colour.getRGB({}, THREE.SRGBColorSpace);
  colour.setRGB(Math.min(1, seen.r + 0.1), Math.min(1, seen.g + 0.1), Math.min(1, seen.b + 0.1), THREE.SRGBColorSpace);
}

function readShape(buffer) {
  const [corners, count] = new Uint32Array(buffer, 0, 2);
  const indexed = new THREE.BufferGeometry();
  indexed.setAttribute('position', new THREE.BufferAttribute(new Float32Array(buffer, 8, corners * 3), 3));
  indexed.setIndex(new THREE.BufferAttribute(new Uint32Array(buffer, 8 + corners * 12, count), 1));

  const fine = count / 3 <= FINE_TRIANGLES;
  let geometry = indexed;
  if (fine) geometry = toCreasedNormals(indexed, CREASE);
  else {
    // Flat: each triangle with corners and a normal of its own.
    geometry = indexed.toNonIndexed();
    geometry.computeVertexNormals();
  }
  geometry.computeBoundingBox();
  geometry.computeBoundingSphere();

  let edges = null;
  if (fine) {
    edges = new THREE.EdgesGeometry(indexed, 25);
  }
  return { geometry, edges };
}

/** A checked table without an edge, ten millimetres to a square, fading out before the squares turn to noise. */
function makeTable() {
  const material = new THREE.ShaderMaterial({
    side: THREE.DoubleSide,
    transparent: true,
    depthWrite: false,
    uniforms: {
      squares: { value: 1 },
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
      uniform float squares;
      uniform vec3 light, dark, far;
      varying vec3 at;
      void main() {
        vec2 cell = at.xy / 10.0;
        vec2 blur = max(fwidth(cell), vec2(0.0001));
        vec2 wave = clamp((abs(fract(cell * 0.5) - 0.5) - 0.25) * 2.0 / blur, -0.5, 0.5);
        float check = 0.5 - 2.0 * wave.x * wave.y;
        float fine = 1.0 - smoothstep(0.25, 0.9, max(blur.x, blur.y));
        vec3 colour = mix(mix(dark, light, 0.5), mix(dark, light, check), fine * squares);
        float gone = smoothstep(300.0, 1600.0, distance(at, cameraPosition));
        gl_FragColor = vec4(mix(colour, far, gone), gl_FrontFacing ? 1.0 : 0.35);
        #include <colorspace_fragment>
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
    const pen = canvas.getContext('2d');
    pen.font = '44px "Segoe UI", Ubuntu, sans-serif';
    pen.textAlign = 'center';
    pen.textBaseline = 'middle';
    pen.fillStyle = '#4a5058';
    pen.fillText(text, 128, 34);
    const texture = new THREE.CanvasTexture(canvas);
    texture.colorSpace = THREE.SRGBColorSpace;
    texture.anisotropy = 8;
    const label = new THREE.Mesh(new THREE.PlaneGeometry(28, 7),
      new THREE.MeshBasicMaterial({ map: texture, transparent: true, depthWrite: false, opacity: 0.85 }));
    label.position.set(x, y, 0);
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
