namespace Agent.Core.Tools
{
    /// <summary>
    /// 工具风险等级（里程碑 3 的人工审批将根据此等级决定是否弹窗确认）。
    /// </summary>
    public enum ToolRiskLevel
    {
        /// <summary>只读查询，无副作用（如查时间、读文件、读 TIA 项目树）。</summary>
        ReadOnly,

        /// <summary>写入或修改本地状态（如写文件、导入 SCL 块）。</summary>
        Write,

        /// <summary>高危操作（如删除文件、执行命令行、下装/控制 PLC）。</summary>
        Dangerous
    }
}
