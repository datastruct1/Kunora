export type ChatItemKind = 'user' | 'assistant' | 'thinking' | 'tool';

export interface ChatImage {
  fileName: string;
  dataUrl: string;
}

export interface ChatItem {
  id: string;
  kind: ChatItemKind;
  time: string;
  content?: string;
  images?: ChatImage[];
  isStreaming?: boolean;
  durationSeconds?: number;
  tokensPerSecond?: number;
  cacheHitPercent?: number | null;
  isThinking?: boolean;
  toolName?: string;
  argumentsJson?: string;
  result?: string;
  isRunning?: boolean;
  isError?: boolean;
}

export interface ThemeTokens {
  isDark: boolean;
  bgCanvas: string;
  bgSurface: string;
  bgSecondary: string;
  textPrimary: string;
  textSecondary: string;
  textMuted: string;
  accent: string;
  accentSoft: string;
  accentBorder: string;
  accentText: string;
  border: string;
  borderDefault: string;
  userBg: string;
  userBorder: string;
  codeBg: string;
  codeHeader: string;
  codeBorder: string;
  inlineCodeBg: string;
  inlineCodeText: string;
  success: string;
  warning: string;
  danger: string;
  fontBase: string;
  fontMono: string;
  radiusSm: string;
  radiusMd: string;
}

export type HostMessage =
  | { type: 'theme'; theme: ThemeTokens }
  | { type: 'setModel'; modelName: string }
  | { type: 'setItems'; sessionId: string; items: ChatItem[] }
  | { type: 'upsertItem'; sessionId: string; item: ChatItem }
  | { type: 'appendDelta'; sessionId: string; id: string; field: 'content' | 'reasoning' | 'toolOutput'; delta: string }
  | { type: 'removeItem'; sessionId: string; id: string }
  | { type: 'setRunning'; sessionId: string; isRunning: boolean }
  | { type: 'scrollToItem'; sessionId: string; id: string }
  | { type: 'setPendingRewind'; sessionId: string; itemId: string }
  | { type: 'setRetryableItem'; sessionId: string; itemId: string };

declare global {
  interface Window {
    chrome?: {
      webview?: {
        postMessage(message: unknown): void;
        addEventListener(type: 'message', listener: (event: MessageEvent) => void): void;
        removeEventListener(type: 'message', listener: (event: MessageEvent) => void): void;
      };
    };
  }
}
