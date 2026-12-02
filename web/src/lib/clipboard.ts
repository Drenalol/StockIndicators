/**
 * Put text on the clipboard from anywhere the app happens to be opened.
 *
 * `navigator.clipboard` exists only in a secure context, and a self-hosted instance is most often
 * opened as `http://<LAN address>:8080`, which is not one: there the API is simply missing, not
 * failing. The hidden-textarea path is what those installations have, so every copy affordance in
 * the app goes through here rather than reaching for the API directly.
 */
export async function copyText(value: string): Promise<boolean> {
  if (navigator.clipboard?.writeText) {
    try {
      await navigator.clipboard.writeText(value);
      return true;
    } catch {
      // A browser that has the API but refuses it (an unfocused document, a denied permission) is
      // in the same position as one that never had it.
    }
  }

  try {
    const area = document.createElement('textarea');
    area.value = value;
    // Read-only, so mobile browsers do not open a keyboard for a field nobody is meant to type in.
    area.readOnly = true;
    // Off-screen rather than display: none - an element that is not rendered cannot be selected.
    area.style.position = 'fixed';
    area.style.top = '0';
    area.style.left = '-9999px';
    document.body.appendChild(area);
    area.select();
    area.setSelectionRange(0, value.length);
    const copied = document.execCommand('copy');
    area.remove();
    return copied;
  } catch {
    return false;
  }
}
