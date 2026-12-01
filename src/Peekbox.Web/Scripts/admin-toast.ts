// What a screen of the admin has to say after an action ("Đã lưu món hàng.") is shown as a toast, so the page does not move.
// The words come in a hidden element (Views/Shared/_AdminNotice.cshtml); an error wins over a success if both came.

import { showToast } from './lib/toast.js';

const notes = Array.from(document.querySelectorAll<HTMLElement>('[data-toast]'));
const error = notes.find((note) => note.dataset.toast === 'error');
const shown = error ?? notes[0];

if (shown?.textContent) {
  showToast(shown.textContent.trim(), error ? 'error' : 'info');
}

notes.forEach((note) => note.remove());
