// What the builder tells the visitor after a change: a toast that shows for a few seconds, and the status line that screen
// readers hear. The elements and the toast's timer are private to this part.

export interface Say {
  showToast(text: string): void;
  hideToast(): void;
  announce(text: string): void;
  say(text: string): void;
}

export function createSay(): Say {
  const toast = document.getElementById('box-toast');
  const status = document.getElementById('box-status');
  let toastTimer = 0;

  // The same words, seen: the toast shows for a few seconds (screen readers hear the status instead).
  function showToast(text: string): void {
    if (!toast) {
      return;
    }

    toast.textContent = text;
    // Shown again each time, so it comes above a sheet that was opened after it.
    if (toast.matches(':popover-open')) {
      toast.hidePopover();
    }
    toast.showPopover();
    window.clearTimeout(toastTimer);
    toastTimer = window.setTimeout(() => {
      toast.hidePopover();
    }, 3500);
  }

  function hideToast(): void {
    window.clearTimeout(toastTimer);
    if (toast?.matches(':popover-open')) {
      toast.hidePopover();
    }
  }

  // The status line that screen readers hear, without the toast.
  function say(text: string): void {
    if (!status) {
      return;
    }

    // Emptied first, so the same words twice in a row are read again.
    status.textContent = '';
    window.setTimeout(() => {
      status.textContent = text;
    }, 50);
  }

  // The toast shows what changed on one line and what is left on the next ("\n"); a screen reader hears the two as sentences.
  function announce(text: string): void {
    showToast(text);
    say(text.replace(/\n/g, '. '));
  }

  return { showToast, hideToast, announce, say };
}
