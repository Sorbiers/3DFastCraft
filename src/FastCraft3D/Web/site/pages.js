// The two pages that lie over the view: the folder of projects, and the Library.
import { $, element, icon } from './elements.js';
import { language, said } from './lang.js';

const titleOf = name => name.slice(name.lastIndexOf('/') + 1);
const folderOf = name => name.includes('/') ? name.slice(0, name.lastIndexOf('/')) : '';
const inFolder = (folder, title) => folder ? `${folder}/${title}` : title;
const path = name => name.split('/').map(encodeURIComponent).join('/');
const size = bytes => bytes > 1e6 ? `${(bytes / 1e6).toFixed(1)} MB` : `${Math.max(1, Math.round(bytes / 1e3))} KB`;

export class Projects {
  /** `open` goes to a scene by its id, `fail` says what is wrong in place of the page, and `here` is where this browser is. */
  constructor({ open, fail, here }) {
    Object.assign(this, { open, fail, here });
    setInterval(() => { if (!$('projects').hidden && !document.hidden) this.scenes(); }, 4000);
    $('new-project').onclick = () => this.start({ folder: this.folder });
    $('new-folder').onclick = () => this.makeFolder();
    $('back').onclick = () => { $('projects').hidden = true; };
  }

  /** The folder last looked in, which is where the next project goes. */
  get folder() { return sessionStorage.getItem('folder') ?? ''; }
  set folder(name) { sessionStorage.setItem('folder', name); }

  /** Starts a scene: `project` to open one, `model` to begin from a file there, or neither for a new one in `folder`. */
  async start(what) {
    const asked = new URLSearchParams(Object.entries(what).filter(([, value]) => value));
    const answer = await fetch(`/api/session?${asked}`, { method: 'POST' });
    if (!answer.ok) {
      const why = await answer.text() || 'The server did not open it.';
      if ($('projects').hidden) this.fail(why); else this.say(why);
      return why;
    }
    this.open((await answer.json()).id);
    return '';
  }

  say(text) {
    $('projects-say').textContent = text;
    $('projects-say').hidden = !text;
  }

  async show(canGoBack) {
    this.canGoBack = canGoBack ?? this.canGoBack;
    let answer = await fetch(`/api/projects?folder=${encodeURIComponent(this.folder)}`);
    if (answer.status === 404 && this.folder) {
      this.folder = '';
      answer = await fetch('/api/projects');
    }
    if (!answer.ok) { this.fail(await answer.text()); return; }
    const here = await answer.json();

    this.say('');
    $('back').hidden = !this.canGoBack;
    const steps = here.folder ? here.folder.split('/') : [];
    $('where').replaceChildren(...['Projects', ...steps].flatMap((name, i) => {
      const step = element('button', { type: 'button', textContent: name, disabled: i === steps.length, onclick: () => this.go(steps.slice(0, i).join('/')) });
      return i ? ['›', step] : [step];
    }));

    $('kept').replaceChildren(
      ...here.folders.map(name => this.card(name, 'folder', icon('Open'), titleOf(name), '', () => this.go(name))),
      ...here.projects.map(p => {
        const picture = element('img', { src: `/api/picture/${path(p.name)}?${Date.parse(p.saved)}`, alt: '', loading: 'lazy' });
        picture.onerror = () => picture.replaceWith(icon('Cube'));
        return this.card(p.name, 'project', picture, titleOf(p.name), p.open ? 'Open now' : when(p.saved), () => this.start({ project: p.name }));
      }),
      ...here.models.map(m => this.card(m.name, 'model', icon('Custom'), titleOf(m.name), `${size(m.size)}, ${when(m.saved)}`, () => this.start({ model: m.name }))));
    $('nothing').hidden = $('kept').children.length > 0;
    await this.scenes();
    $('projects').hidden = false;
    $('new-project').focus();
  }

  /** The scenes open now, whoever is in them, with the one this page is in marked. */
  async scenes() {
    let open = [];
    try {
      const answer = await fetch('/api/scenes');
      if (answer.ok) open = await answer.json();
    } catch { /* the page says so itself when the server is gone */ }
    const now = JSON.stringify([open, language()]);
    if (now === this.listed) return;
    this.listed = now;

    $('open-now').hidden = !open.length;
    $('scenes').replaceChildren(...open.map(scene => {
      const mine = scene.id === this.here().session;
      const about = [mine && said('You are in it'), said(scene.parts === 1 ? '1 part' : `${scene.parts} parts`), scene.people.join(', ') || said('nobody there')];
      return element('li', {}, element('button', { type: 'button', onclick: () => { if (mine) $('projects').hidden = true; else this.open(scene.id); } },
        icon(scene.window ? 'Plate' : 'Cube'), element('b', { textContent: scene.window ? 'The scene in the app’s window' : titleOf(scene.project) }),
        element('small', { textContent: about.filter(Boolean).join(' · ') })));
    }));
  }

  go(folder) {
    this.folder = folder;
    this.show();
  }

  card(name, kind, picture, title, about, act) {
    const remove = element('button', { type: 'button', className: 'bin', title: 'Delete' }, icon('Delete'));
    remove.setAttribute('aria-label', `Delete ${title}`);
    remove.onclick = () => this.remove(name, kind, title);
    return element('li', { className: kind }, element('button', { type: 'button', onclick: act },
      element('span', { className: 'picture' }, picture), element('b', { textContent: title }), element('small', { textContent: about })), remove);
  }

  async makeFolder() {
    const title = window.prompt('Name of the new folder');
    if (!title) return;
    const answer = await fetch(`/api/folder?name=${encodeURIComponent(inFolder(this.folder, title.trim()))}`, { method: 'POST' });
    if (answer.ok) this.show(); else this.say(await answer.text());
  }

  async remove(name, kind, title) {
    const what = kind === 'folder' ? `the folder "${title}" and everything in it` : `"${title}"`;
    if (!window.confirm(`Delete ${what}?\n\nIt goes to the recycle bin of the computer the projects are kept on.`)) return;
    const { client, project } = this.here();
    const answer = await fetch(`/api/delete?kind=${kind}&client=${client ?? ''}&name=${encodeURIComponent(name)}`, { method: 'POST' });
    if (!answer.ok) { this.say(await answer.text()); return; }

    // The scene this page was in went with it, so there is nothing to go back to.
    if (project && (kind === 'project' && project === name || kind === 'folder' && project.startsWith(name + '/'))) {
      sessionStorage.removeItem('project');
      location.href = '/';
    } else this.show();
  }
}

const when = date => new Date(date).toLocaleString([], { dateStyle: 'medium', timeStyle: 'short' });

export class Library {
  constructor(choose) {
    this.choose = choose;
    this.parts = [];
    $('library-close').onclick = () => this.close();
    $('library-search').oninput = () => this.list();
    $('library-search').onkeydown = e => {
      if (e.key === 'Enter') $('library-list').querySelector('button')?.click();
    };
  }

  get isOpen() { return !$('library').hidden; }
  close() { $('library').hidden = true; }

  show() {
    $('library-search').value = '';
    this.list();
    $('library').hidden = false;
    $('library-search').focus();
  }

  list() {
    const words = $('library-search').value.toLowerCase().split(/\s+/).filter(Boolean);
    const found = this.parts.filter(p => words.every(w => `${p.title} ${p.category} ${p.about} ${said(p.title)} ${said(p.category)} ${said(p.about)}`.toLowerCase().includes(w)));
    const groups = new Map();
    for (const part of found) groups.set(part.category, [...(groups.get(part.category) ?? []), part]);
    $('library-list').replaceChildren(...[...groups].flatMap(([category, parts]) => [
      element('h2', { textContent: category }),
      element('ul', { className: 'cards' }, ...parts.map(part => {
        const picture = element('img', { src: `/api/library/${encodeURIComponent(part.id)}`, alt: '', loading: 'lazy' });
        picture.onerror = () => picture.replaceWith(icon('Cube'));
        return element('li', {}, element('button', { type: 'button', title: part.about, onclick: () => { this.close(); this.choose(part.id); } },
          element('span', { className: 'picture' }, picture), element('b', { textContent: part.title })));
      }))]));
    if (!found.length) $('library-list').textContent = 'Nothing in the Library matches that.';
  }
}

/** The ready-made shapes: a picture and a name for each, and the way on to the Library. */
export class Shapes {
  constructor(choose, toLibrary) {
    this.choose = choose;
    this.all = [];
    $('shapes-close').onclick = () => this.close();
    $('shapes-library').onclick = () => { this.close(); toLibrary(); };
  }

  get isOpen() { return !$('shapes').hidden; }
  close() { $('shapes').hidden = true; }

  show() {
    $('shapes-list').replaceChildren(...this.all.map(shape => {
      const picture = element('img', { src: `/api/shape/${encodeURIComponent(shape.id)}`, alt: '', loading: 'lazy' });
      picture.onerror = () => picture.replaceWith(icon('Shape'));
      return element('li', {}, element('button', { type: 'button', title: shape.about, onclick: () => { this.close(); this.choose(shape.id); } },
        element('span', { className: 'picture' }, picture), element('b', { textContent: shape.title })));
    }));
    $('shapes').hidden = false;
    $('shapes-close').focus();
  }
}

export { titleOf, folderOf };
