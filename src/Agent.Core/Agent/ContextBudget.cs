using System;

namespace Agent.Core.Agent
{
    /// <summary>
    /// 参考 d3ara1n/asterism 的 context-budget.ts：
    /// 统一维护窗口预留空间、压力触发阈值、最近保留预算与工具裁剪节省估算。
    /// </summary>
    public static class ContextBudget
    {
        public const int CompactionKeepRecentTokens = 20000;
        public const int MinMaintenanceReserveTokens = 16384;
        public const double MaintenanceReserveRatio = 0.15;

        /// <summary>
        /// 为上下文维护与模型生成预留的空间：
        /// max(16384, ceil(window * 15%))，且不超过 floor(window / 4)。
        /// 例：32768 -> 8192，128000 -> 19200，1000000 -> 150000。
        /// </summary>
        public static int CalculateMaintenanceReserve(int windowTokens)
        {
            if (windowTokens <= 0)
                return 0;

            var minFloor = Math.Max(MinMaintenanceReserveTokens, (int)Math.Ceiling(windowTokens * MaintenanceReserveRatio));
            return Math.Min(windowTokens / 4, minFloor);
        }

        /// <summary>
        /// 判断当前估算输入是否超过压力阈值（window - reserve）。
        /// 未知/无效窗口永远不触发自动维护。
        /// </summary>
        public static bool IsUnderContextPressure(int estimatedTokens, int windowTokens)
        {
            if (windowTokens <= 0)
                return false;

            return estimatedTokens > windowTokens - CalculateMaintenanceReserve(windowTokens);
        }

        /// <summary>
        /// 自动压缩时希望保留的最近历史 Token 预算：
        /// 不超过剩余可用容量的 1/2，上限 20,000 tokens。
        /// </summary>
        public static int CalculateKeepRecentBudget(int windowTokens, int fixedTokens)
        {
            if (windowTokens <= 0)
                return CompactionKeepRecentTokens;

            var capacity = windowTokens - CalculateMaintenanceReserve(windowTokens) - Math.Max(0, fixedTokens);
            if (capacity <= 0)
                return 0;

            return Math.Min(CompactionKeepRecentTokens, Math.Max(1, capacity / 2));
        }

        /// <summary>
        /// 估算某次工具调用被裁剪为简短注释后的 Token 差值（负数表示节省空间）。
        /// 仅计算参数与结果文本，不抵扣系统提示词、工具声明与附件开销。
        /// </summary>
        public static int CalculatePruningDelta(string argumentsJson, string resultText, string replacementAnnotation)
        {
            var removedChars = (argumentsJson?.Length ?? 0) + (resultText?.Length ?? 0);
            var addedChars = replacementAnnotation?.Length ?? 0;
            return (int)Math.Ceiling(addedChars / 4.0) - (removedChars / 4);
        }
    }
}
