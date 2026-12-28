// The page in front of every other. It stands at whatever address was asked for, so signing in goes there.
import './lang.js';

const $ = id => document.getElementById(id);
const say = text => { $('login-say').textContent = text; $('login-say').hidden = !text; };

$('login-name').value = localStorage.getItem('name') ?? '';

$('login').onsubmit = async e => {
  e.preventDefault();
  const button = $('login').querySelector('button');
  button.disabled = true;
  say('');
  try {
    // In the body, not the address: an address is kept in the history and shown to whoever looks.
    const answer = await fetch('/api/login', { method: 'POST', body: $('login-password').value });
    if (answer.ok) {
      const name = $('login-name').value.trim();
      if (name) localStorage.setItem('name', name);
      location.reload();
      return;
    }
    say(await answer.text());
    $('login-password').select();
  } catch {
    say('3DFastCraft does not answer. Is it still running?');
  }
  button.disabled = false;
};
