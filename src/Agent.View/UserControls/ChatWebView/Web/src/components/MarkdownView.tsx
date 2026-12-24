import React, { useMemo } from 'react';
import { Streamdown, type StreamdownTranslations } from 'streamdown';
import { code } from '@streamdown/code';
import { mermaid } from '@streamdown/mermaid';
import { createMathPlugin } from '@streamdown/math';
import { cjk } from '@streamdown/cjk';

const math = createMathPlugin({
  singleDollarTextMath: true
});

const PLUGINS = {
  code,
  mermaid,
  math,
  cjk
};

const SHIKI_THEMES: [string, string] = ['github-light', 'github-dark'];

const ANIMATED_OPTIONS = {
  animation: 'fadeIn' as const,
  duration: 140,
  sep: 'word' as const
};

const CONTROLS_CONFIG = {
  code: true,
  table: true,
  mermaid: true,
  image: true
};

const LINK_SAFETY_CONFIG = {
  enabled: true
};

const ZH_TRANSLATIONS: Partial<StreamdownTranslations> = {
  close: '关闭',
  copied: '已复制',
  copyCode: '复制代码',
  copyLink: '复制链接',
  copyTable: '复制表格',
  copyTableAsCsv: '复制为 CSV',
  copyTableAsMarkdown: '复制为 Markdown',
  copyTableAsTsv: '复制为 TSV',
  downloadDiagram: '下载图表',
  downloadDiagramAsMmd: '下载 MMD 源码',
  downloadDiagramAsPng: '下载 PNG 图片',
  downloadDiagramAsSvg: '下载 SVG 矢量图',
  downloadFile: '下载文件',
  downloadImage: '下载图片',
  downloadTable: '下载表格',
  downloadTableAsCsv: '下载为 CSV',
  downloadTableAsMarkdown: '下载为 Markdown',
  errorMermaid: 'Mermaid 图表渲染失败',
  exitFullscreen: '退出全屏',
  externalLinkWarning: '即将打开外部链接，请确认该地址是否安全：',
  imageNotAvailable: '图片不可用',
  mermaidAriaLabel: 'Mermaid 图表',
  mermaidFormatMmd: 'MMD 源码',
  mermaidFormatPng: 'PNG 图片',
  mermaidFormatSvg: 'SVG 矢量图',
  openExternalLink: '打开外部链接',
  openLink: '打开链接',
  resetView: '重置视图',
  tableFormatCsv: 'CSV',
  tableFormatMarkdown: 'Markdown',
  tableFormatTsv: 'TSV',
  viewFullscreen: '全屏查看',
  zoomIn: '放大',
  zoomOut: '缩小'
};

interface MarkdownViewProps {
  content: string;
  isStreaming?: boolean;
  isDark?: boolean;
}

export const MarkdownView: React.FC<MarkdownViewProps> = React.memo(
  ({ content, isStreaming, isDark }) => {
    const mermaidOptions = useMemo(
      () => ({
        config: {
          theme: isDark ? 'dark' : 'default'
        }
      }),
      [isDark]
    );

    if (!content) {
      return isStreaming ? <div className="msg-placeholder">正在生成回复...</div> : null;
    }

    return (
      <div className="md-body">
        <Streamdown
          className="sd-root"
          mode="streaming"
          isAnimating={Boolean(isStreaming)}
          parseIncompleteMarkdown={true}
          animated={ANIMATED_OPTIONS}
          caret={isStreaming ? 'block' : undefined}
          plugins={PLUGINS}
          shikiTheme={SHIKI_THEMES}
          mermaid={mermaidOptions}
          lineNumbers={true}
          controls={CONTROLS_CONFIG}
          linkSafety={LINK_SAFETY_CONFIG}
          translations={ZH_TRANSLATIONS}
        >
          {content}
        </Streamdown>
      </div>
    );
  }
);

MarkdownView.displayName = 'MarkdownView';
