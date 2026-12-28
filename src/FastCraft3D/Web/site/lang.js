// The page in another language, by changing the words once they are on it and nowhere before: what the
// server sends and what the rest of these files write is English, as it is for a model over MCP. The app
// does the same with its windows - see Io/Phrases.cs, whose way of finding a phrase this repeats.

const HOLE = /\{(\d+)(:t)?\}/g, ENDS = /(?<=[.!?:])\s+(?=\S)/, JOINT = / (?=- )|(?=[,;.] )/g;
const ATTRIBUTES = ['title', 'aria-label', 'placeholder', 'alt'];

// What people named themselves is not the page's to translate.
const OWN = '.name, #people, #kept b, #scenes small, #versions b, #where button + button, [data-own], script, style, canvas, textarea';

const oneLine = text => text.replace(/\s+/g, ' ').trim();
const escaped = text => text.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');

class Phrases {
  constructor(phrases) {
    this.whole = new Map();
    this.shapes = [];
    this.found = new Map();
    for (const [english, said] of Object.entries(phrases)) {
      const key = oneLine(english), holes = [...key.matchAll(HOLE)];
      if (!said) continue;
      if (!holes.length) { this.whole.set(key, said); continue; }
      const last = holes.at(-1), named = new Set();
      let at = 0, pattern = '^';
      for (const hole of holes) {
        const name = `h${hole[1]}`;
        pattern += escaped(key.slice(at, hole.index)) + (named.has(name) ? `\\k<${name}>` : `(?<${name}>.*?)`);
        named.add(name);
        at = hole.index + hole[0].length;
      }
      this.shapes.push({ said, own: key.replace(HOLE, '').length, start: key.slice(0, holes[0].index), end: key.slice(last.index + last[0].length), pattern: `${pattern}${escaped(key.slice(at))}$` });
    }
    this.shapes.sort((a, b) => b.own - a.own);
  }

  of(english, meaning) { return this.find(english, meaning, 0) ?? english; }

  find(english, meaning, depth) {
    if (depth > 3 || !/\p{L}/u.test(english)) return null;
    const text = english.trim(), from = english.indexOf(text), key = oneLine(text);
    const back = words => english.slice(0, from) + words + english.slice(from + text.length);
    const meant = meaning && this.whole.get(`${key}|${meaning}`);
    if (meant) return back(meant);
    if (this.whole.has(key)) return back(this.whole.get(key));
    if (/^\p{Ll}/u.test(key)) {
      const listed = this.whole.get(key[0].toUpperCase() + key.slice(1));
      if (listed) return back(listed[0].toLowerCase() + listed.slice(1));
    }
    if (!this.found.has(text)) {
      if (this.found.size > 4000) this.found.clear();
      this.found.set(text, this.tail(text, depth, true) ?? this.shaped(key, depth, true) ?? this.pieces(text, depth) ?? this.shaped(key, depth, false));
    }
    const made = this.found.get(text);
    return made === null ? null : back(made);
  }

  shaped(text, depth, oneSentence, begins = '') {
    for (const shape of this.shapes) {
      if (!shape.start.startsWith(begins)) continue;
      if (!text.startsWith(shape.start) || !text.endsWith(shape.end)) continue;
      const match = text.match(shape.regex ??= new RegExp(shape.pattern, 's'));
      if (!match) continue;
      const holes = Object.values(match.groups);
      if (oneSentence && holes.some(h => ENDS.test(h))) continue;
      if (shape.own < 9 && holes.some(h => h.split(' ').length > 3 || h.includes(', '))) continue;
      return shape.said.replace(HOLE, (_, n, turn) => {
        const filled = match.groups[`h${n}`];
        return turn ? this.find(filled, null, depth + 1) ?? filled : filled;
      });
    }
    return null;
  }

  tail(text, depth, both) {
    let half = null;
    for (const at of text.matchAll(JOINT)) {
      const end = text.slice(at.index).trim(), said = this.whole.get(end) ?? this.shaped(end, depth + 1, true, end[0]);
      if (!said) continue;
      const head = text.slice(0, at.index), space = text[at.index] === ' ' ? ' ' : '', known = this.find(head, null, depth + 1);
      if (known !== null) return known + space + said;
      half ??= head + space + said;
    }
    return both ? null : half;
  }

  pieces(text, depth) {
    if (text.includes('\n')) {
      const lines = text.split('\n'), said = lines.map(line => this.find(line, null, depth + 1));
      return said.every(s => s === null) ? null : lines.map((line, i) => said[i] ?? line).join('\n');
    }
    const items = text.split(', ');
    if (items.length > 1 && items.every(i => this.whole.has(i))) return items.map(i => this.whole.get(i)).join(', ');
    const ended = this.tail(text, depth, false);
    if (ended) return ended;
    const sentences = text.split(ENDS);
    if (sentences.length < 2 || sentences.length > 12) return null;
    const made = [];
    let any = false;
    for (let at = 0; at < sentences.length;) {
      let take = sentences.length - at, said = null;
      for (; take > 0; take--) {
        if (at === 0 && take === sentences.length) continue;
        const run = oneLine(sentences.slice(at, at + take).join(' '));
        said = this.whole.get(run) ?? this.shaped(run, depth + 1, false);
        if (said) break;
      }
      any ||= !!said;
      take = Math.max(take, 1);
      made.push(said ?? sentences.slice(at, at + take).join(' '));
      at += take;
    }
    return any ? made.join(' ') : null;
  }
}

let phrases = null;
let code = 'en';

/** What the page says for this English: for the search, and for the questions the browser asks in a box of its own. */
export const said = (english, meaning) => phrases?.of(english, meaning) ?? english;
export const language = () => code;

const meaningOf = element => element?.closest('[data-as]')?.dataset.as;
const kept = new WeakMap();

/** Changes a text to the language, or back, remembering the English: `at` is the text itself or the name of an attribute. */
function change(node, at, text, put) {
  if (!text) return;
  const owner = node.nodeType === Node.TEXT_NODE ? node.parentElement : node;
  if (!owner || owner.closest(OWN)) return;
  let known = kept.get(node);
  if (!known) kept.set(node, known = {});
  const english = known[at]?.shown === text ? known[at].english : text;
  const shown = said(english, meaningOf(owner));
  known[at] = { english, shown };
  if (shown !== text) put(shown);
}

function say(node) {
  if (node.nodeType === Node.TEXT_NODE) { change(node, 'text', node.data, text => { node.data = text; }); return; }
  if (node.nodeType !== Node.ELEMENT_NODE) return;
  for (const name of ATTRIBUTES) change(node, name, node.getAttribute(name), text => node.setAttribute(name, text));
  for (const child of node.childNodes) say(child);
}

const watch = new MutationObserver(changes => {
  for (const c of changes) {
    if (c.type === 'childList') c.addedNodes.forEach(say);
    else if (c.type === 'characterData') say(c.target);
    else change(c.target, c.attributeName, c.target.getAttribute(c.attributeName), text => c.target.setAttribute(c.attributeName, text));
  }
});

export async function speak(wanted) {
  let next = null;
  if (wanted !== 'en') {
    try {
      const answer = await fetch(`/api/language/${encodeURIComponent(wanted)}`);
      if (answer.ok) next = new Phrases((await answer.json()).phrases);
    } catch { /* English will do */ }
  }
  phrases = next;
  code = next ? wanted : 'en';
  const root = document.documentElement;
  root.lang = code;
  // Drawn by the style, where no text is to be found.
  root.style.setProperty('--said-on', JSON.stringify(said('On', 'switch')));
  root.style.setProperty('--said-off', JSON.stringify(said('Off', 'switch')));
  watch.disconnect();
  say(root);
  if (next) watch.observe(root, { subtree: true, childList: true, characterData: true, attributes: true, attributeFilter: ATTRIBUTES });
}

// The browser's own language to begin with, and whichever was chosen after that.
const wanted = () => localStorage.getItem('language') ?? navigator.language.split('-')[0];

for (const ask of ['confirm', 'prompt', 'alert']) {
  const plain = window[ask].bind(window);
  window[ask] = (text, ...more) => plain(said(text), ...more);
}

const list = document.getElementById('language');
if (list) {
  fetch('/api/languages').then(answer => answer.json()).then(all => {
    list.replaceChildren(...[{ code: 'en', name: 'English' }, ...all].map(l => Object.assign(document.createElement('option'), { value: l.code, textContent: l.name })));
    list.value = code;
    list.hidden = !all.length;
  }).catch(() => { list.hidden = true; });
  list.onchange = async () => {
    localStorage.setItem('language', list.value);
    await speak(list.value);
    window.dispatchEvent(new Event('languagechange'));
  };
}

const first = wanted();
if (first !== 'en') speak(first).then(() => { if (list) list.value = code; });
