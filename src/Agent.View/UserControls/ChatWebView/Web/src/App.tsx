import React, { useCallback, useEffect, useRef, useState } from 'react';
import { ChatItem, HostMessage, ThemeTokens } from './types';
import { MessageItem } from './components/MessageItem';

function applyTheme(theme: ThemeTokens) {
  const root = document.documentElement;
  root.setAttribute('data-theme', theme.isDark ? 'dark' : 'light');
  root.style.setProperty('--bg-canvas', theme.bgCanvas);
  root.style.setProperty('--bg-surface', theme.bgSurface);
  root.style.setProperty('--bg-secondary', theme.bgSecondary);
  root.style.setProperty('--text-primary', theme.textPrimary);
  root.style.setProperty('--text-secondary', theme.textSecondary);
  root.style.setProperty('--text-muted', theme.textMuted);
  root.style.setProperty('--accent', theme.accent);
  root.style.setProperty('--accent-soft', theme.accentSoft);
  root.style.setProperty('--accent-border', theme.accentBorder);
  root.style.setProperty('--accent-text', theme.accentText);
  root.style.setProperty('--border', theme.border);
  root.style.setProperty('--border-default', theme.borderDefault);
  root.style.setProperty('--user-bg', theme.userBg);
  root.style.setProperty('--user-border', theme.userBorder);
  root.style.setProperty('--code-bg', theme.codeBg);
  root.style.setProperty('--code-header', theme.codeHeader);
  root.style.setProperty('--code-border', theme.codeBorder);
  root.style.setProperty('--inline-code-bg', theme.inlineCodeBg);
  root.style.setProperty('--inline-code-text', theme.inlineCodeText);
  root.style.setProperty('--success', theme.success);
  root.style.setProperty('--warning', theme.warning);
  root.style.setProperty('--danger', theme.danger);
  root.style.setProperty('--font-base', theme.fontBase);
  root.style.setProperty('--font-mono', theme.fontMono);
  root.style.setProperty('--radius-sm', theme.radiusSm);
  root.style.setProperty('--radius-md', theme.radiusMd);
}

interface PendingDelta {
  id: string;
  field: 'content' | 'reasoning';
  text: string;
}

export const App: React.FC = () => {
  const [items, setItems] = useState<ChatItem[]>([]);
  const [modelName, setModelName] = useState('未选择模型');
  const scrollRef = useRef<HTMLDivElement | null>(null);
  const autoScrollRef = useRef(true);
  const activeSessionIdRef = useRef<string>('');
  const pendingDeltasRef = useRef<Map<string, PendingDelta>>(new Map());
  const rafRef = useRef<number | null>(null);

  const scrollToBottomIfNeeded = useCallback(() => {
    const el = scrollRef.current;
    if (!el || !autoScrollRef.current) return;
    el.scrollTop = el.scrollHeight;
  }, []);

  const flushDeltas = useCallback(() => {
    rafRef.current = null;
    const pending = pendingDeltasRef.current;
    if (pending.size === 0) return;

    const batch = Array.from(pending.values());
    pending.clear();

    setItems((prev) => {
      let changed = false;
      const next = prev.map((item) => {
        const patch = batch.find((b) => b.id === item.id);
        if (!patch) return item;
        changed = true;
        return {
          ...item,
          content: (item.content || '') + patch.text
        };
      });
      return changed ? next : prev;
    });
  }, []);

  const queueDelta = useCallback(
    (id: string, field: 'content' | 'reasoning', delta: string) => {
      const existing = pendingDeltasRef.current.get(id);
      if (existing) {
        existing.text += delta;
      } else {
        pendingDeltasRef.current.set(id, { id, field, text: delta });
      }
      if (rafRef.current === null) {
        rafRef.current = window.requestAnimationFrame(flushDeltas);
      }
    },
    [flushDeltas]
  );

  useEffect(() => {
    scrollToBottomIfNeeded();
  }, [items, scrollToBottomIfNeeded]);

  useEffect(() => {
    const handleMessage = (event: MessageEvent) => {
      let msg: HostMessage;
      try {
        msg = typeof event.data === 'string' ? JSON.parse(event.data) : event.data;
      } catch {
        return;
      }
      if (!msg || typeof msg !== 'object') return;

      switch (msg.type) {
        case 'theme':
          applyTheme(msg.theme);
          break;
        case 'setModel':
          setModelName(msg.modelName || '未选择模型');
          break;
        case 'setItems':
          if (rafRef.current !== null) {
            window.cancelAnimationFrame(rafRef.current);
            rafRef.current = null;
          }
          pendingDeltasRef.current.clear();
          activeSessionIdRef.current = msg.sessionId || '';
          autoScrollRef.current = true;
          setItems(msg.items || []);
          break;
        case 'upsertItem':
          if (msg.sessionId !== activeSessionIdRef.current) break;
          // 先刷掉挂起增量，保证状态覆盖顺序严格一致
          if (pendingDeltasRef.current.size > 0) {
            pendingDeltasRef.current.delete(msg.item.id);
          }
          setItems((prev) => {
            const idx = prev.findIndex((x) => x.id === msg.item.id);
            if (idx < 0) return [...prev, msg.item];
            const next = prev.slice();
            next[idx] = msg.item;
            return next;
          });
          break;
        case 'appendDelta':
          if (msg.sessionId !== activeSessionIdRef.current) break;
          queueDelta(msg.id, msg.field, msg.delta);
          break;
        case 'removeItem':
          if (msg.sessionId !== activeSessionIdRef.current) break;
          pendingDeltasRef.current.delete(msg.id);
          setItems((prev) => prev.filter((x) => x.id !== msg.id));
          break;
      }
    };

    const webview = window.chrome?.webview;
    webview?.addEventListener('message', handleMessage);
    webview?.postMessage({ type: 'ready' });

    return () => {
      webview?.removeEventListener('message', handleMessage);
      if (rafRef.current !== null) {
        window.cancelAnimationFrame(rafRef.current);
      }
    };
  }, [queueDelta]);

  const handleScroll = () => {
    const el = scrollRef.current;
    if (!el) return;
    autoScrollRef.current = el.scrollHeight - el.scrollTop - el.clientHeight <= 48;
  };

  if (items.length === 0) {
    return (
      <div className="welcome-wrap">
        <div className="welcome-card">
          <div className="welcome-icon">
            <svg width="24" height="22" viewBox="0 0 26 24" fill="none">
              <path
                d="M 6,17 L 6,7 L 13,7 C 15.6,7 17,8.4 17,10.6 C 17,12.8 15.6,14.2 13,14.2 L 9.5,14.2 L 9.5,17 M 18,17 L 22,17"
                stroke="var(--accent)"
                strokeWidth="2.1"
                strokeLinecap="square"
              />
            </svg>
          </div>
          <h1 className="welcome-title">Portal Agent 工作台</h1>
          <p className="welcome-desc">
            面向西门子工程场景的桌面智能体终端。先在右上角确认供应商与模型，即可开始对话。
          </p>
          <div className="welcome-model-pill">
            <span className="welcome-model-label">当前活动模型</span>
            <span className="welcome-model-value">{modelName}</span>
          </div>
        </div>
      </div>
    );
  }

  return (
    <div ref={scrollRef} className="chat-scroll" onScroll={handleScroll}>
      <div className="chat-inner">
        {items.map((item) => (
          <MessageItem key={item.id} item={item} />
        ))}
      </div>
    </div>
  );
};

export default App;
