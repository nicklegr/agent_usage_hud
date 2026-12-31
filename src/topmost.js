const koffi = require('koffi');

const user32 = koffi.load('user32.dll');
const dwm = koffi.load('dwmapi.dll');
const getWindow = user32.func('uintptr_t __stdcall GetWindow(uintptr_t hwnd, uint cmd)');
const getStyle = user32.func('int __stdcall GetWindowLongW(uintptr_t hwnd, int index)');
const redrawWindow = user32.func('int __stdcall RedrawWindow(uintptr_t hwnd, uintptr_t rect, uintptr_t region, uint flags)');
const isVisible = user32.func('int __stdcall IsWindowVisible(uintptr_t hwnd)');
const isMinimized = user32.func('int __stdcall IsIconic(uintptr_t hwnd)');
const getRect = user32.func('int __stdcall GetWindowRect(uintptr_t hwnd, _Out_ int *rect)');
const getAttribute = dwm.func('int __stdcall DwmGetWindowAttribute(uintptr_t hwnd, uint attr, _Out_ int *value, uint size)');
const setWindowPos = user32.func('int __stdcall SetWindowPos(uintptr_t hwnd, intptr_t after, int x, int y, int w, int h, uint flags)');

const RDW_INVALIDATE = 0x0001;
const RDW_UPDATENOW = 0x0100;
const RDW_FRAME = 0x0400;
const GWL_EXSTYLE = -20;
const WS_EX_TOPMOST = 0x0008;
const GW_HWNDPREV = 3;
const DWMWA_CLOAKED = 14;
const HWND_TOPMOST = -1;
const SWP_NOSIZE = 0x0001;
const SWP_NOMOVE = 0x0002;
const SWP_NOACTIVATE = 0x0010;

function windowHandle(win) {
  const handle = win.getNativeWindowHandle();
  return handle.length === 8 ? Number(handle.readBigUInt64LE()) : handle.readUInt32LE();
}

function redrawFrame(win) {
  // Closing another window can leave a native caption over the transparent HUD.
  return redrawWindow(windowHandle(win), 0, 0, RDW_INVALIDATE | RDW_FRAME | RDW_UPDATENOW);
}

function isShown(hwnd) {
  if (!isVisible(hwnd) || isMinimized(hwnd)) return false;
  const cloaked = [0];
  return getAttribute(hwnd, DWMWA_CLOAKED, cloaked, 4) === 0 && !cloaked[0];
}

function coveredByNormalWindow(hwnd) {
  const bounds = new Int32Array(4);
  if (!getRect(hwnd, bounds)) return false;
  const other = new Int32Array(4);
  // Bound the walk in case the Z order changes while we traverse it.
  let above = getWindow(hwnd, GW_HWNDPREV);
  for (let count = 0; above && count < 256; count++) {
    if (!(getStyle(above, GWL_EXSTYLE) & WS_EX_TOPMOST) && isShown(above) &&
        getRect(above, other) && other[0] < other[2] && other[1] < other[3] &&
        other[0] < bounds[2] && other[2] > bounds[0] &&
        other[1] < bounds[3] && other[3] > bounds[1]) {
      return true;
    }
    above = getWindow(above, GW_HWNDPREV);
  }
  return false;
}

function watchTopmost(win, configStore) {
  const hwnd = windowHandle(win);
  const timer = setInterval(() => {
    if (!configStore.get().alwaysOnTop || win.isDestroyed() || !isShown(hwnd)) return;
    // WS_EX_TOPMOST can remain set even when ordinary windows are above the HUD.
    if (!(getStyle(hwnd, GWL_EXSTYLE) & WS_EX_TOPMOST) || coveredByNormalWindow(hwnd)) {
      setWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOSIZE | SWP_NOMOVE | SWP_NOACTIVATE);
    }
  }, 1000);
  win.once('closed', () => clearInterval(timer));
}

module.exports = { watchTopmost, redrawFrame };
