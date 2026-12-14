// Turns a mesh as the server sends it into what is drawn: corners with normals, and the edges to
// outline it by. Both want to know which faces meet at a corner, so they are worked out together
// and in plain arrays. three.js has a function for each, and on a tiled roof they took longer than
// everything else about opening it.
import * as THREE from './vendor/three.module.js';

const CREASE = Math.cos(THREE.MathUtils.degToRad(30));
const EDGE = Math.cos(THREE.MathUtils.degToRad(25));
// The app's own limit: past it an outline is only noise, and a part is marked by its colour.
export const OUTLINE_TRIANGLES = 200000;

/** For each corner, the first one in the same place. The server's meshes are not always joined up. */
function weld(at, corners) {
  let size = 16;
  while (size < corners * 2) size *= 2;
  const slots = new Int32Array(size).fill(-1), same = new Int32Array(corners);
  const near = new Int32Array(corners * 3);
  for (let i = 0; i < near.length; i++) near[i] = Math.round(at[i] * 10000);

  for (let v = 0; v < corners; v++) {
    const x = near[v * 3], y = near[v * 3 + 1], z = near[v * 3 + 2];
    let h = Math.imul(x, 73856093) ^ Math.imul(y, 19349663) ^ Math.imul(z, 83492791);
    h = (h ^ (h >>> 15)) & (size - 1);
    for (;;) {
      const u = slots[h];
      if (u < 0) { slots[h] = v; same[v] = v; break; }
      if (near[u * 3] === x && near[u * 3 + 1] === y && near[u * 3 + 2] === z) { same[v] = u; break; }
      h = (h + 1) & (size - 1);
    }
  }
  return same;
}

export function readShape(buffer) {
  const [corners, count] = new Uint32Array(buffer, 0, 2);
  const at = new Float32Array(buffer, 8, corners * 3);
  const index = new Uint32Array(buffer, 8 + corners * 12, count);
  const faces = count / 3;
  const same = weld(at, corners);

  // Each face's normal, as long as twice its area, so that a sliver has little say in a curve.
  const across = new Float32Array(count), long = new Float32Array(faces);
  const first = new Int32Array(corners + 1);
  for (let f = 0; f < faces; f++) {
    const a = index[f * 3] * 3, b = index[f * 3 + 1] * 3, c = index[f * 3 + 2] * 3;
    const ux = at[b] - at[a], uy = at[b + 1] - at[a + 1], uz = at[b + 2] - at[a + 2];
    const vx = at[c] - at[a], vy = at[c + 1] - at[a + 1], vz = at[c + 2] - at[a + 2];
    const x = uy * vz - uz * vy, y = uz * vx - ux * vz, z = ux * vy - uy * vx;
    across[f * 3] = x; across[f * 3 + 1] = y; across[f * 3 + 2] = z;
    long[f] = Math.hypot(x, y, z) || 1e-20;
    for (let k = 0; k < 3; k++) first[same[index[f * 3 + k]] + 1]++;
  }

  // The faces round each corner, one after another in one array.
  for (let v = 0; v < corners; v++) first[v + 1] += first[v];
  const round = new Int32Array(count), filled = first.slice(0, corners);
  for (let i = 0; i < count; i++) round[filled[same[index[i]]]++] = (i / 3) | 0;

  const alike = (f, g) => (across[f * 3] * across[g * 3] + across[f * 3 + 1] * across[g * 3 + 1]
    + across[f * 3 + 2] * across[g * 3 + 2]) / (long[f] * long[g]);

  // A corner is drawn once for each normal it needs: once on a curve, three times on a cube.
  const place = new Float32Array(count * 3), normal = new Float32Array(count * 3);
  const drawn = new Uint32Array(count), latest = new Int32Array(corners).fill(-1), earlier = new Int32Array(count);
  let made = 0;
  for (let i = 0; i < count; i++) {
    const f = (i / 3) | 0, v = same[index[i]];
    let x = 0, y = 0, z = 0;
    // The middle of a disc has a face for every step round it, and they are all flat.
    const many = first[v + 1] - first[v] > 400;
    for (let k = many ? first[v + 1] : first[v]; k < first[v + 1]; k++) {
      const g = round[k];
      if (g !== f && alike(f, g) < CREASE) continue;
      x += across[g * 3]; y += across[g * 3 + 1]; z += across[g * 3 + 2];
    }
    if (many) { x = across[f * 3]; y = across[f * 3 + 1]; z = across[f * 3 + 2]; }
    const size = Math.hypot(x, y, z) || 1;
    x /= size; y /= size; z /= size;

    let n = latest[v];
    while (n >= 0 && x * normal[n * 3] + y * normal[n * 3 + 1] + z * normal[n * 3 + 2] < 0.9999) n = earlier[n];
    if (n < 0) {
      n = made++;
      earlier[n] = latest[v];
      latest[v] = n;
      place[n * 3] = at[v * 3]; place[n * 3 + 1] = at[v * 3 + 1]; place[n * 3 + 2] = at[v * 3 + 2];
      normal[n * 3] = x; normal[n * 3 + 1] = y; normal[n * 3 + 2] = z;
    }
    drawn[i] = n;
  }

  const geometry = new THREE.BufferGeometry();
  geometry.setAttribute('position', new THREE.BufferAttribute(place.slice(0, made * 3), 3));
  geometry.setAttribute('normal', new THREE.BufferAttribute(normal.slice(0, made * 3), 3));
  geometry.setIndex(new THREE.BufferAttribute(drawn, 1));
  geometry.computeBoundingBox();
  geometry.computeBoundingSphere();
  if (faces > OUTLINE_TRIANGLES) return { geometry, edges: null };

  const lines = [];
  for (let f = 0; f < faces; f++) {
    for (let k = 0; k < 3; k++) {
      const a = same[index[f * 3 + k]], b = same[index[f * 3 + (k + 1) % 3]];
      if (a === b) continue;
      let other = -1;
      for (let n = first[a]; n < first[a + 1] && other < 0; n++) {
        const g = round[n];
        if (g !== f && (same[index[g * 3]] === b || same[index[g * 3 + 1]] === b || same[index[g * 3 + 2]] === b)) other = g;
      }
      // Each is met from both its faces, and drawn from the first.
      if (other >= 0 && (other < f || alike(f, other) > EDGE)) continue;
      lines.push(at[a * 3], at[a * 3 + 1], at[a * 3 + 2], at[b * 3], at[b * 3 + 1], at[b * 3 + 2]);
    }
  }
  const edges = new THREE.BufferGeometry();
  edges.setAttribute('position', new THREE.BufferAttribute(new Float32Array(lines), 3));
  return { geometry, edges };
}
