// The toast (F08): one short message at the bottom of the screen for a few seconds, and the same words for a screen reader.
// The page has the two elements (Views/Shared/_Toast.cshtml); on a page without them nothing happens.

const SHOWN_FOR_MS = 3500;
// Words that tell of a failure stay longer: they have to be read, not glimpsed.
const ERROR_SHOWN_FOR_MS = 8000;
let timer = 0;

// tone 'error' draws the red card and keeps it longer. A press on the toast takes it away at once.
export function showToast(text: string, tone: 'info' | 'error' = 'info'): void {
  const toast = document.getElementById('toast');
  const status = document.getElementById('toast-status');
  if (status) {
    // Emptied first, so the same words twice in a row are read again.
    status.textContent = '';
    window.setTimeout(() => { status.textContent = text; }, 50);
  }

  if (!toast) {
    return;
  }

  toast.textContent = text;
  toast.classList.toggle('toast--error', tone === 'error');
  toast.onclick = () => toast.hidePopover();
  toast.hidePopover();   // does nothing when it is not showing; shown again, it comes above whatever opened after it
  toast.showPopover();
  window.clearTimeout(timer);
  timer = window.setTimeout(() => toast.hidePopover(), tone === 'error' ? ERROR_SHOWN_FOR_MS : SHOWN_FOR_MS);
}
