import React, { useEffect, useRef, useState } from 'react';
import { ChatImage, ChatItem } from '../types';
import { MarkdownView } from './MarkdownView';

interface MessageItemProps {
  item: ChatItem;
  onRewind?: (itemId: string) => void;
  onCancelRewind?: () => void;
  onRetry?: () => void;
  onEditResend?: (itemId: string) => void;
  onPreviewImage?: (img: ChatImage) => void;
  disableRewind?: boolean;
  isRewindTarget?: boolean;
  isRewindDimmed?: boolean;
  isRetryable?: boolean;
  isDark?: boolean;
}

function formatDuration(seconds: number): string {
  if (seconds < 60) {
    return `${seconds.toFixed(1)}s`;
  }
  const totalSec = Math.floor(seconds);
  const mins = Math.floor(totalSec / 60);
  const secs = totalSec % 60;
  return `${mins}m ${String(secs).padStart(2, '0')}s`;
}

export const MessageItem: React.FC<MessageItemProps> = React.memo(
  ({
    item,
    onRewind,
    onCancelRewind,
    onRetry,
    onEditResend,
    onPreviewImage,
    disableRewind,
    isRewindTarget,
    isRewindDimmed,
    isRetryable,
    isDark
  }) => {
    const [expanded, setExpanded] = useState(false);
    const livePreRef = useRef<HTMLPreElement | null>(null);
    const rewindClass = `${isRewindDimmed ? ' msg-rewind-dimmed' : ''}${
      isRewindTarget ? ' msg-rewind-target' : ''
    }`;

    useEffect(() => {
      if (item.kind === 'tool' && item.isRunning && item.result && livePreRef.current) {
        livePreRef.current.scrollTop = livePreRef.current.scrollHeight;
      }
    }, [item.kind, item.isRunning, item.result]);

    if (item.kind === 'user') {
      return (
        <div className={`msg-user${rewindClass}`} data-item-id={item.id}>
          <div className="msg-header">
            <span className="msg-role">
              <span className="msg-dot" />
              工程师
            </span>
            <span className="msg-header-actions">
              <span className="msg-time">{item.time}</span>
              {isRewindTarget ? (
                <button
                  type="button"
                  className="msg-rewind-btn cancel"
                  title="取消回溯，完整保留现有对话历史"
                  onClick={onCancelRewind}
                >
                  ✕ 取消回溯
                </button>
              ) : (
                onRewind && (
                  <button
                    type="button"
                    className="msg-rewind-btn"
                    disabled={disableRewind}
                    title={
                      disableRewind
                        ? '当前正在生成中，请先停止后再回溯'
                        : '准备从此条对话处重新开始（发送后才会覆盖后续历史）'
                    }
                    onClick={() => onRewind(item.id)}
                  >
                    ↩ 回到此处
                  </button>
                )
              )}
            </span>
          </div>
          {item.images && item.images.length > 0 && (
            <div className="msg-image-grid">
              {item.images.map((img, idx) => (
                <img
                  key={`${item.id}-img-${idx}`}
                  src={img.dataUrl}
                  alt={img.fileName || `图片 ${idx + 1}`}
                  title="点击放大查看"
                  className="msg-image-thumb"
                  onClick={() => onPreviewImage?.(img)}
                />
              ))}
            </div>
          )}
          <div className="msg-user-text">{item.content}</div>
          {isRetryable && !disableRewind && !isRewindTarget && (
            <div className="msg-terminated-actions">
              <button
                type="button"
                className="msg-action-pill primary"
                title="使用相同内容重新发送"
                onClick={onRetry}
              >
                ↻ 重试
              </button>
              <button
                type="button"
                className="msg-action-pill"
                title="将此消息放回输入框，修改后重新发送"
                onClick={() => onEditResend?.(item.id)}
              >
                ✎ 重新输入
              </button>
            </div>
          )}
        </div>
      );
    }

    if (item.kind === 'assistant') {
      const hasDuration = typeof item.durationSeconds === 'number' && item.durationSeconds > 0.05;
      const hasSpeed = typeof item.tokensPerSecond === 'number' && item.tokensPerSecond > 0.1;
      const hasCacheHit = typeof item.cacheHitPercent === 'number' && Number.isFinite(item.cacheHitPercent) && item.cacheHitPercent >= 0;
      const metricParts: string[] = [];
      if (hasSpeed) {
        metricParts.push(`${item.tokensPerSecond!.toFixed(1)} tok/s`);
      }
      if (hasCacheHit) {
        metricParts.push(`缓存命中 ${item.cacheHitPercent!.toFixed(1)}%`);
      }
      if (hasDuration) {
        metricParts.push(`用时 ${formatDuration(item.durationSeconds!)}`);
      }
      const showMetrics = !item.isStreaming && metricParts.length > 0;

      return (
        <div className={`msg-assistant${rewindClass}`} data-item-id={item.id}>
          <div className="msg-header">
            <span className="msg-role">
              <span className="msg-dot" />
              Kunora
            </span>
            <span className="msg-time">{item.time}</span>
          </div>
          <MarkdownView content={item.content || ''} isStreaming={item.isStreaming} isDark={isDark} />
          {showMetrics && (
            <div className="msg-metrics-footer">
              {metricParts.map((part, idx) => (
                <React.Fragment key={part}>
                  {idx > 0 && <span className="msg-metrics-sep">·</span>}
                  <span>{part}</span>
                </React.Fragment>
              ))}
            </div>
          )}
        </div>
      );
    }

    if (item.kind === 'thinking') {
      const contentLen = item.content?.length ?? 0;
      const summary = item.isThinking ? '正在思考...' : `已完成思考（${contentLen} 字）`;
      return (
        <div className={`fold-card${rewindClass}`} data-item-id={item.id}>
          <button
            type="button"
            className="fold-header"
            onClick={() => setExpanded((v) => !v)}
          >
            <span className="fold-header-left">
              <span className={`status-dot ${item.isThinking ? 'running' : 'done'}`} />
              <span className="fold-title">{summary}</span>
            </span>
            <span className="fold-header-right">
              <span className="msg-time">{item.time}</span>
              <span className={`fold-chevron${expanded ? ' open' : ''}`}>▶</span>
            </span>
          </button>
          {expanded && (
            <div className="fold-body thinking-body">{item.content || '（无内容）'}</div>
          )}
        </div>
      );
    }

    // kind === 'tool'
    const statusClass = item.isRunning ? 'running' : item.isError ? 'error' : 'done';
    const statusText = item.isRunning ? '执行中...' : item.isError ? '执行失败' : '已完成';

    return (
      <div className={`fold-card${item.isError ? ' tool-error' : ''}${rewindClass}`} data-item-id={item.id}>
        <button
          type="button"
          className="fold-header"
          onClick={() => setExpanded((v) => !v)}
        >
          <span className="fold-header-left">
            <span className={`status-dot ${statusClass}`} />
            <span className="fold-title">调用工具</span>
            <span className="tool-name">{item.toolName || 'unknown_tool'}</span>
          </span>
          <span className="fold-header-right">
            <span className={`status-badge ${statusClass}`}>{statusText}</span>
            <span className="msg-time">{item.time}</span>
            <span className={`fold-chevron${expanded ? ' open' : ''}`}>▶</span>
          </span>
        </button>
        {item.isRunning && item.result && !expanded && (
          <div className="fold-body tool-live-body">
            <div className="tool-section-label">实时输出</div>
            <pre ref={livePreRef} className="tool-pre tool-live-pre">{item.result}</pre>
          </div>
        )}
        {expanded && (
          <div className="fold-body">
            <div className="tool-section-label">参数</div>
            <pre className="tool-pre">{item.argumentsJson || '{}'}</pre>
            {item.result && (
              <>
                <div className="tool-section-label">{item.isRunning ? '实时输出' : '返回结果'}</div>
                <pre ref={item.isRunning ? livePreRef : undefined} className={`tool-pre${item.isRunning ? ' tool-live-pre' : ''}`}>
                  {item.result}
                </pre>
              </>
            )}
          </div>
        )}
      </div>
    );
  }
);

MessageItem.displayName = 'MessageItem';
