import { Terminal } from '@xterm/xterm';
import { FitAddon } from '@xterm/addon-fit';
import '@xterm/xterm/css/xterm.css';

interface TerminalThemePayload {
  isDark: boolean;
  background: string;
  foreground: string;
  cursor: string;
  selectionBackground: string;
  fontFamily: string;
}

type HostTerminalMessage =
  | { type: 'output'; data: string }
  | { type: 'clear' }
  | { type: 'focus' }
  | { type: 'fit' }
  | { type: 'theme'; theme: TerminalThemePayload }
  | { type: 'requestSelection' };

function postToHost(payload: unknown): void {
  window.chrome?.webview?.postMessage(payload);
}

function applyRootStyles(bg: string): void {
  document.documentElement.style.height = '100%';
  document.documentElement.style.margin = '0';
  document.documentElement.style.padding = '0';
  document.documentElement.style.background = bg;

  document.body.style.height = '100%';
  document.body.style.margin = '0';
  document.body.style.padding = '0';
  document.body.style.overflow = 'hidden';
  document.body.style.background = bg;
}

const root = document.getElementById('terminal-root');
if (root) {
  applyRootStyles('#1e1e1e');
  root.style.width = '100%';
  root.style.height = '100%';
  root.style.boxSizing = 'border-box';
  root.style.padding = '6px 6px 6px 10px';
  root.style.overflow = 'hidden';

  const term = new Terminal({
    cursorBlink: true,
    cursorStyle: 'bar',
    fontSize: 12.5,
    lineHeight: 1.25,
    scrollback: 5000,
    convertEol: false,
    allowProposedApi: false,
    fontFamily: '"Cascadia Mono", "Consolas", "Microsoft YaHei UI", monospace',
    theme: {
      background: '#1e1e1e',
      foreground: '#e5e7eb',
      cursor: '#38bdf8',
      selectionBackground: 'rgba(56, 189, 248, 0.28)'
    }
  });

  const fitAddon = new FitAddon();
  term.loadAddon(fitAddon);
  term.open(root);

  let lastCols = 0;
  let lastRows = 0;
  let fitTimer: number | null = null;

  const doFit = (forceNotify = false): void => {
    try {
      fitAddon.fit();
      const cols = Math.max(20, term.cols);
      const rows = Math.max(5, term.rows);
      if (forceNotify || cols !== lastCols || rows !== lastRows) {
        lastCols = cols;
        lastRows = rows;
        postToHost({ type: 'resize', cols, rows });
      }
    } catch {
      // 容器暂不可见时忽略 fit 异常
    }
  };

  const scheduleFit = (): void => {
    if (fitTimer !== null) {
      window.clearTimeout(fitTimer);
    }
    fitTimer = window.setTimeout(() => {
      fitTimer = null;
      doFit(false);
    }, 50);
  };

  // 支持 Ctrl+C（有选区时复制，无选区时向终端发送 SIGINT）和 Ctrl+V 粘贴
  term.attachCustomKeyEventHandler((ev: KeyboardEvent) => {
    if (ev.type !== 'keydown') return true;
    if (ev.ctrlKey && !ev.altKey && (ev.key === 'c' || ev.key === 'C')) {
      if (ev.shiftKey || term.hasSelection()) {
        const sel = term.getSelection();
        if (sel) {
          navigator.clipboard?.writeText(sel).catch(() => {});
          term.clearSelection();
          return false;
        }
      }
    }
    if (ev.ctrlKey && !ev.altKey && (ev.key === 'v' || ev.key === 'V')) {
      navigator.clipboard?.readText().then((text) => {
        if (text) {
          postToHost({ type: 'input', data: text });
        }
      }).catch(() => {});
      return false;
    }
    return true;
  });

  // 右键：有选区则复制，无选区则粘贴
  root.addEventListener('contextmenu', (e) => {
    e.preventDefault();
    const sel = term.getSelection();
    if (sel) {
      navigator.clipboard?.writeText(sel).catch(() => {});
      term.clearSelection();
    } else {
      navigator.clipboard?.readText().then((text) => {
        if (text) {
          postToHost({ type: 'input', data: text });
        }
      }).catch(() => {});
    }
  });

  term.onData((data) => {
    postToHost({ type: 'input', data });
  });

  const resizeObserver = new ResizeObserver(() => {
    scheduleFit();
  });
  resizeObserver.observe(root);

  window.chrome?.webview?.addEventListener('message', (event: MessageEvent) => {
    const raw = event.data;
    const msg = (typeof raw === 'string' ? JSON.parse(raw) : raw) as HostTerminalMessage;
    if (!msg || !msg.type) return;

    switch (msg.type) {
      case 'output':
        if (msg.data) {
          term.write(msg.data);
        }
        break;
      case 'clear':
        term.clear();
        break;
      case 'focus':
        term.focus();
        break;
      case 'fit':
        doFit(true);
        break;
      case 'requestSelection':
        postToHost({ type: 'selectionResult', text: term.getSelection() || '' });
        break;
      case 'theme':
        if (msg.theme) {
          applyRootStyles(msg.theme.background);
          term.options.fontFamily = msg.theme.fontFamily || '"Cascadia Mono", "Consolas", monospace';
          term.options.theme = msg.theme.isDark
            ? {
                background: msg.theme.background,
                foreground: msg.theme.foreground,
                cursor: msg.theme.cursor,
                selectionBackground: msg.theme.selectionBackground,
                black: '#1f2937',
                red: '#f87171',
                green: '#4ade80',
                yellow: '#fbbf24',
                blue: '#60a5fa',
                magenta: '#c084fc',
                cyan: '#22d3ee',
                white: '#e5e7eb',
                brightBlack: '#6b7280',
                brightRed: '#fca5a5',
                brightGreen: '#86efac',
                brightYellow: '#fde047',
                brightBlue: '#93c5fd',
                brightMagenta: '#d8b4fe',
                brightCyan: '#67e8f9',
                brightWhite: '#f9fafb'
              }
            : {
                background: msg.theme.background,
                foreground: msg.theme.foreground,
                cursor: msg.theme.cursor,
                selectionBackground: msg.theme.selectionBackground,
                black: '#111827',
                red: '#dc2626',
                green: '#15803d',
                yellow: '#b45309',
                blue: '#2563eb',
                magenta: '#7c3aed',
                cyan: '#0e7490',
                white: '#6b7280',
                brightBlack: '#4b5563',
                brightRed: '#ef4444',
                brightGreen: '#16a34a',
                brightYellow: '#d97706',
                brightBlue: '#3b82f6',
                brightMagenta: '#9333ea',
                brightCyan: '#0891b2',
                brightWhite: '#111827'
              };
        }
        break;
    }
  });

  window.setTimeout(() => {
    doFit(false);
    postToHost({
      type: 'ready',
      cols: Math.max(20, term.cols),
      rows: Math.max(5, term.rows)
    });
    term.focus();
  }, 30);
}
