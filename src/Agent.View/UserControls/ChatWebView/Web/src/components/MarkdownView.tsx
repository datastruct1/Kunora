import React, { useMemo, useState } from 'react';
import { Streamdown, defaultRehypePlugins } from 'streamdown';
import 'streamdown/styles.css';
import rehypeHighlight from 'rehype-highlight';
import csharp from 'highlight.js/lib/languages/csharp';
import delphi from 'highlight.js/lib/languages/delphi';
import json from 'highlight.js/lib/languages/json';
import bash from 'highlight.js/lib/languages/bash';
import powershell from 'highlight.js/lib/languages/powershell';
import xml from 'highlight.js/lib/languages/xml';
import sql from 'highlight.js/lib/languages/sql';
import javascript from 'highlight.js/lib/languages/javascript';
import typescript from 'highlight.js/lib/languages/typescript';
import python from 'highlight.js/lib/languages/python';
import cpp from 'highlight.js/lib/languages/cpp';
import c from 'highlight.js/lib/languages/c';
import yaml from 'highlight.js/lib/languages/yaml';
import ini from 'highlight.js/lib/languages/ini';
import markdown from 'highlight.js/lib/languages/markdown';
import plaintext from 'highlight.js/lib/languages/plaintext';

const LANGUAGES = {
  csharp,
  cs: csharp,
  pascal: delphi,
  delphi,
  scl: delphi,
  st: delphi,
  iec: delphi,
  json,
  bash,
  sh: bash,
  shell: bash,
  powershell,
  ps1: powershell,
  xml,
  xaml: xml,
  html: xml,
  sql,
  javascript,
  js: javascript,
  typescript,
  ts: typescript,
  python,
  py: python,
  cpp,
  c,
  yaml,
  yml: yaml,
  ini,
  markdown,
  md: markdown,
  plaintext,
  text: plaintext,
  txt: plaintext
};

const REHYPE_PLUGINS = [
  ...Object.values(defaultRehypePlugins),
  [rehypeHighlight, { languages: LANGUAGES, ignoreMissing: true, detect: false }] as any
];

const ANIMATED_OPTIONS = {
  animation: 'fadeIn' as const,
  duration: 140,
  sep: 'word' as const
};

function extractText(node: React.ReactNode): string {
  if (typeof node === 'string' || typeof node === 'number') {
    return String(node);
  }
  if (Array.isArray(node)) {
    return node.map(extractText).join('');
  }
  if (React.isValidElement<{ children?: React.ReactNode }>(node)) {
    return extractText(node.props.children);
  }
  return '';
}

function copyText(text: string) {
  if (window.chrome?.webview) {
    window.chrome.webview.postMessage({ type: 'copy', text });
    return;
  }
  navigator.clipboard?.writeText(text).catch(() => {});
}

interface CodeBlockProps {
  language: string;
  rawText: string;
  children: React.ReactNode;
}

const CodeBlockCard: React.FC<CodeBlockProps> = ({ language, rawText, children }) => {
  const [copied, setCopied] = useState(false);

  const lineCount = useMemo(() => {
    const trimmed = rawText.replace(/\n$/, '');
    return trimmed.length === 0 ? 0 : trimmed.split('\n').length;
  }, [rawText]);

  const headerLabel = language
    ? `${language.toUpperCase()}${lineCount > 0 ? ` · ${lineCount} 行` : ''}`
    : lineCount > 0
      ? `CODE · ${lineCount} 行`
      : 'CODE';

  const handleCopy = () => {
    copyText(rawText.replace(/\n$/, ''));
    setCopied(true);
    window.setTimeout(() => setCopied(false), 1500);
  };

  return (
    <div className="code-card">
      <div className="code-header">
        <span>{headerLabel}</span>
        <button
          type="button"
          className={`code-copy-btn${copied ? ' copied' : ''}`}
          onClick={handleCopy}
        >
          {copied ? '已复制 ✓' : '复制'}
        </button>
      </div>
      <pre className="code-pre">
        <code>{children}</code>
      </pre>
    </div>
  );
};

interface MarkdownViewProps {
  content: string;
  isStreaming?: boolean;
}

export const MarkdownView: React.FC<MarkdownViewProps> = React.memo(({ content, isStreaming }) => {
  const components = useMemo(
    () => ({
      pre({ children }: { children?: React.ReactNode }) {
        if (React.isValidElement<{ className?: string; children?: React.ReactNode }>(children)) {
          const className = children.props.className || '';
          const match = /language-([^\s]+)/i.exec(className);
          const lang = match ? match[1] : '';
          const rawText = extractText(children.props.children);
          return (
            <CodeBlockCard language={lang} rawText={rawText}>
              {children.props.children}
            </CodeBlockCard>
          );
        }
        return <pre className="code-pre">{children}</pre>;
      },
      code({ className, children, ...props }: React.HTMLAttributes<HTMLElement>) {
        if (!className) {
          return (
            <code className="inline-code" {...props}>
              {children}
            </code>
          );
        }
        return (
          <code className={className} {...props}>
            {children}
          </code>
        );
      },
      table({ children }: { children?: React.ReactNode }) {
        return (
          <div className="table-wrap">
            <table className="md-table">{children}</table>
          </div>
        );
      },
      a({ href, children }: React.AnchorHTMLAttributes<HTMLAnchorElement>) {
        return (
          <a href={href} target="_blank" rel="noreferrer" title={href}>
            {children}
          </a>
        );
      }
    }),
    []
  );

  if (!content) {
    return isStreaming ? <div className="msg-placeholder">正在生成回复...</div> : null;
  }

  return (
    <div className="md-body">
      <Streamdown
        className={`sd-root${isStreaming ? ' is-streaming' : ''}`}
        mode="streaming"
        isAnimating={Boolean(isStreaming)}
        parseIncompleteMarkdown={true}
        animated={ANIMATED_OPTIONS}
        controls={false}
        rehypePlugins={REHYPE_PLUGINS}
        components={components as any}
      >
        {content}
      </Streamdown>
    </div>
  );
});

MarkdownView.displayName = 'MarkdownView';
