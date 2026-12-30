import React, { useCallback, useEffect, useRef, useState } from 'react';
import { ChatImage, ChatItem, HostMessage, ThemeTokens } from './types';
import { MessageItem } from './components/MessageItem';

function applyTheme(theme: ThemeTokens) {
  const root = document.documentElement;
  root.setAttribute('data-theme', theme.isDark ? 'dark' : 'light');
  root.classList.toggle('dark', theme.isDark);
  root.style.setProperty('--bg-canvas', theme.bgCanvas);
  root.style.setProperty('--bg-surface', theme.bgSurface);
  root.style.setProperty('--bg-secondary', theme.bgSecondary);
  root.style.setProperty('--text-primary', theme.textPrimary);
  root.style.setProperty('--text-secondary', theme.textSecondary);
  root.style.setProperty('--text-muted', theme.textMuted);
  root.style.setProperty('--brand-accent', theme.accent);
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

  // Streamdown / shadcn design tokens
  root.style.setProperty('--background', theme.bgSurface);
  root.style.setProperty('--foreground', theme.textPrimary);
  root.style.setProperty('--card', theme.bgSurface);
  root.style.setProperty('--card-foreground', theme.textPrimary);
  root.style.setProperty('--popover', theme.bgSurface);
  root.style.setProperty('--popover-foreground', theme.textPrimary);
  root.style.setProperty('--primary', theme.accent);
  root.style.setProperty('--primary-foreground', '#ffffff');
  root.style.setProperty('--secondary', theme.bgSecondary);
  root.style.setProperty('--secondary-foreground', theme.textPrimary);
  root.style.setProperty('--muted', theme.bgSecondary);
  root.style.setProperty('--muted-foreground', theme.textMuted);
  root.style.setProperty('--accent', theme.accentSoft);
  root.style.setProperty('--accent-foreground', theme.accentText);
  root.style.setProperty('--input', theme.borderDefault);
  root.style.setProperty('--ring', theme.accent);
}

interface PendingDelta {
  id: string;
  field: 'content' | 'reasoning' | 'toolOutput';
  text: string;
}

export const App: React.FC = () => {
  const [items, setItems] = useState<ChatItem[]>([]);
  const [modelName, setModelName] = useState('未选择模型');
  const [isRunning, setIsRunning] = useState(false);
  const [isDark, setIsDark] = useState(false);
  const [pendingRewindItemId, setPendingRewindItemId] = useState('');
  const [retryableItemId, setRetryableItemId] = useState('');
  const [lightboxImage, setLightboxImage] = useState<ChatImage | null>(null);
  const scrollRef = useRef<HTMLDivElement | null>(null);
  const autoScrollRef = useRef(true);
  const activeSessionIdRef = useRef<string>('');
  const pendingDeltasRef = useRef<Map<string, PendingDelta>>(new Map());
  const rafRef = useRef<number | null>(null);
  const flashTimerRef = useRef<number | null>(null);

  const handleRewind = useCallback((itemId: string) => {
    window.chrome?.webview?.postMessage({
      type: 'rewind',
      sessionId: activeSessionIdRef.current,
      itemId
    });
  }, []);

  const handleCancelRewind = useCallback(() => {
    window.chrome?.webview?.postMessage({
      type: 'cancelRewind',
      sessionId: activeSessionIdRef.current
    });
  }, []);

  const handleRetry = useCallback(() => {
    window.chrome?.webview?.postMessage({
      type: 'retry',
      sessionId: activeSessionIdRef.current
    });
  }, []);

  const handleEditResend = useCallback((itemId: string) => {
    window.chrome?.webview?.postMessage({
      type: 'editResend',
      sessionId: activeSessionIdRef.current,
      itemId
    });
  }, []);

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
        if (patch.field === 'toolOutput') {
          return {
            ...item,
            result: (item.result || '') + patch.text
          };
        }
        return {
          ...item,
          content: (item.content || '') + patch.text
        };
      });
      return changed ? next : prev;
    });
  }, []);

  const queueDelta = useCallback(
    (id: string, field: 'content' | 'reasoning' | 'toolOutput', delta: string) => {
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
    if (!lightboxImage) return;
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key === 'Escape') {
        setLightboxImage(null);
      }
    };
    window.addEventListener('keydown', onKeyDown);
    return () => window.removeEventListener('keydown', onKeyDown);
  }, [lightboxImage]);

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
          setIsDark(Boolean(msg.theme?.isDark));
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
          setPendingRewindItemId('');
          setRetryableItemId('');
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
        case 'setRunning':
          if (msg.sessionId !== activeSessionIdRef.current) break;
          setIsRunning(Boolean(msg.isRunning));
          break;
        case 'setPendingRewind':
          if (msg.sessionId !== activeSessionIdRef.current) break;
          setPendingRewindItemId(msg.itemId || '');
          break;
        case 'setRetryableItem':
          if (msg.sessionId !== activeSessionIdRef.current) break;
          setRetryableItemId(msg.itemId || '');
          break;
        case 'scrollToItem': {
          if (msg.sessionId !== activeSessionIdRef.current) break;
          const container = scrollRef.current;
          if (!container) break;
          const escaped =
            typeof CSS !== 'undefined' && typeof CSS.escape === 'function'
              ? CSS.escape(msg.id)
              : msg.id.replace(/["\\]/g, '\\$&');
          const el = container.querySelector<HTMLElement>(`[data-item-id="${escaped}"]`);
          if (!el) break;
          autoScrollRef.current = false;
          el.scrollIntoView({ behavior: 'smooth', block: 'center' });
          el.classList.remove('msg-flash');
          // 强制回流以重触发高亮动画
          void el.offsetWidth;
          el.classList.add('msg-flash');
          if (flashTimerRef.current !== null) {
            window.clearTimeout(flashTimerRef.current);
          }
          flashTimerRef.current = window.setTimeout(() => {
            el.classList.remove('msg-flash');
            flashTimerRef.current = null;
          }, 1600);
          break;
        }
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
      if (flashTimerRef.current !== null) {
        window.clearTimeout(flashTimerRef.current);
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
          <div className="welcome-icon" style={{ background: 'linear-gradient(135deg, #009E9E, #004D5A)', border: 'none', borderRadius: '11px' }}>
            <svg width="26" height="26" viewBox="0 0 24 24" fill="none">
              <path
                d="M 6.6,5.4 L 6.6,18.6 M 9.4,12.2 L 16.8,18.6"
                stroke="#FFFFFF"
                strokeWidth="2.5"
                strokeLinecap="round"
                strokeLinejoin="round"
              />
              <path
                d="M 16.8,5.4 L 9.4,12.0"
                stroke="#7CF7E8"
                strokeWidth="2.5"
                strokeLinecap="round"
              />
              <circle cx="17.6" cy="12.0" r="1.65" fill="#7CF7E8" />
            </svg>
          </div>
          <h1 className="welcome-title">Kunora 工作台</h1>
          <p className="welcome-desc">
            通用桌面 AI Agent 工作台。支持多模型、工具箱、独立 MCP 服务与 Skills 技能，先在右上角确认供应商与模型即可开始对话。
          </p>
          <div className="welcome-model-pill">
            <span className="welcome-model-label">当前活动模型</span>
            <span className="welcome-model-value">{modelName}</span>
          </div>
        </div>
      </div>
    );
  }

  const pendingIdx = pendingRewindItemId
    ? items.findIndex((x) => x.id === pendingRewindItemId)
    : -1;

  return (
    <div ref={scrollRef} className="chat-scroll" onScroll={handleScroll}>
      <div className="chat-inner">
        {items.map((item, idx) => (
          <React.Fragment key={item.id}>
            {idx === pendingIdx && (
              <div className="rewind-cutline">
                <span className="rewind-cutline-text">
                  ↩ 将从此处重新开始 · 发送前以下对话仍完整保留
                </span>
                <button
                  type="button"
                  className="rewind-cutline-cancel"
                  onClick={handleCancelRewind}
                >
                  取消回溯
                </button>
              </div>
            )}
            <MessageItem
              item={item}
              onRewind={handleRewind}
              onCancelRewind={handleCancelRewind}
              onRetry={handleRetry}
              onEditResend={handleEditResend}
              onPreviewImage={setLightboxImage}
              disableRewind={isRunning}
              isRewindTarget={idx === pendingIdx}
              isRewindDimmed={pendingIdx >= 0 && idx >= pendingIdx}
              isRetryable={item.id === retryableItemId}
              isDark={isDark}
            />
          </React.Fragment>
        ))}
      </div>
      {lightboxImage && (
        <div
          className="lightbox-backdrop"
          role="dialog"
          aria-modal="true"
          onClick={() => setLightboxImage(null)}
        >
          <img
            src={lightboxImage.dataUrl}
            alt={lightboxImage.fileName || '预览图片'}
            className="lightbox-img"
            onClick={(e) => e.stopPropagation()}
          />
        </div>
      )}
    </div>
  );
};

export default App;
