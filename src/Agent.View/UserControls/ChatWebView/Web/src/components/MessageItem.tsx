import React, { useState } from 'react';
import { ChatItem } from '../types';
import { MarkdownView } from './MarkdownView';

interface MessageItemProps {
  item: ChatItem;
}

export const MessageItem: React.FC<MessageItemProps> = React.memo(({ item }) => {
  const [expanded, setExpanded] = useState(false);

  if (item.kind === 'user') {
    return (
      <div className="msg-user">
        <div className="msg-header">
          <span className="msg-role">
            <span className="msg-dot" />
            工程师
          </span>
          <span className="msg-time">{item.time}</span>
        </div>
        <div className="msg-user-text">{item.content}</div>
      </div>
    );
  }

  if (item.kind === 'assistant') {
    return (
      <div className="msg-assistant">
        <div className="msg-header">
          <span className="msg-role">
            <span className="msg-dot" />
            Portal Agent
          </span>
          <span className="msg-time">{item.time}</span>
        </div>
        <MarkdownView content={item.content || ''} isStreaming={item.isStreaming} />
      </div>
    );
  }

  if (item.kind === 'thinking') {
    const contentLen = item.content?.length ?? 0;
    const summary = item.isThinking ? '正在思考...' : `已完成思考（${contentLen} 字）`;
    return (
      <div className="fold-card">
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
    <div className={`fold-card${item.isError ? ' tool-error' : ''}`}>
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
      {expanded && (
        <div className="fold-body">
          <div className="tool-section-label">参数</div>
          <pre className="tool-pre">{item.argumentsJson || '{}'}</pre>
          {item.result && (
            <>
              <div className="tool-section-label">返回结果</div>
              <pre className="tool-pre">{item.result}</pre>
            </>
          )}
        </div>
      )}
    </div>
  );
});

MessageItem.displayName = 'MessageItem';
