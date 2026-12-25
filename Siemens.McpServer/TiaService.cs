using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace Siemens.McpServer
{
    /// <summary>
    /// 轻量版 TIA Portal MCP 服务实现。
    /// 当前未检测到 Siemens.Engineering.dll 时以演示模式返回结构化结果，便于先跑通 KAgent 端到端 MCP 链路。
    /// </summary>
    internal sealed class TiaService : IDisposable
    {
        private readonly StaDispatcher _sta = new StaDispatcher();

        public JArray GetTools()
        {
            return new JArray
            {
                new JObject
                {
                    ["name"] = "tia_ping",
                    ["description"] = "检查西门子 TIA Portal MCP 服务是否在线，返回进程位数、运行时版本与 STA 状态。",
                    ["inputSchema"] = new JObject
                    {
                        ["type"] = "object",
                        ["properties"] = new JObject()
                    }
                },
                new JObject
                {
                    ["name"] = "tia_list_devices",
                    ["description"] = "列出当前 TIA Portal 项目中的 PLC 站点与硬件设备（当前为轻量演示模式）。",
                    ["inputSchema"] = new JObject
                    {
                        ["type"] = "object",
                        ["properties"] = new JObject()
                    }
                },
                new JObject
                {
                    ["name"] = "tia_list_blocks",
                    ["description"] = "列出指定 PLC 下的 OB/FB/FC/DB 程序块清单（当前为轻量演示模式）。",
                    ["inputSchema"] = new JObject
                    {
                        ["type"] = "object",
                        ["properties"] = new JObject
                        {
                            ["plc_name"] = new JObject
                            {
                                ["type"] = "string",
                                ["description"] = "PLC 站点名称，例如 PLC_1"
                            }
                        }
                    }
                },
                new JObject
                {
                    ["name"] = "tia_export_block",
                    ["description"] = "导出指定程序块的 XML/SCL 摘要信息（当前为轻量演示模式）。",
                    ["inputSchema"] = new JObject
                    {
                        ["type"] = "object",
                        ["properties"] = new JObject
                        {
                            ["block_name"] = new JObject
                            {
                                ["type"] = "string",
                                ["description"] = "程序块名称，例如 Main 或 FB_Motor"
                            }
                        },
                        ["required"] = new JArray("block_name")
                    }
                }
            };
        }

        public async Task<Tuple<string, bool>> CallToolAsync(string name, JObject arguments)
        {
            if (string.IsNullOrWhiteSpace(name))
                return Tuple.Create("工具名称不能为空。", true);

            switch (name)
            {
                case "tia_ping":
                    var ping = await _sta.InvokeAsync(() => new JObject
                    {
                        ["status"] = "online",
                        ["mode"] = "lightweight-demo (未挂载 Siemens.Engineering.dll)",
                        ["bitness"] = IntPtr.Size * 8,
                        ["clrVersion"] = Environment.Version.ToString(),
                        ["apartmentState"] = Thread.CurrentThread.GetApartmentState().ToString(),
                        ["timestamp"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")
                    }).ConfigureAwait(false);
                    return Tuple.Create(ping.ToString(Formatting.Indented), false);

                case "tia_list_devices":
                    var devices = await _sta.InvokeAsync(() => new JObject
                    {
                        ["mode"] = "lightweight-demo",
                        ["devices"] = new JArray
                        {
                            new JObject { ["name"] = "PLC_1", ["type"] = "CPU 1516-3 PN/DP", ["status"] = "simulated" }
                        }
                    }).ConfigureAwait(false);
                    return Tuple.Create(devices.ToString(Formatting.Indented), false);

                case "tia_list_blocks":
                    var plcName = (string)arguments?["plc_name"] ?? "PLC_1";
                    var blocks = await _sta.InvokeAsync(() => new JObject
                    {
                        ["mode"] = "lightweight-demo",
                        ["plc"] = plcName,
                        ["blocks"] = new JArray
                        {
                            new JObject { ["name"] = "Main", ["type"] = "OB", ["number"] = 1 },
                            new JObject { ["name"] = "FB_Motor", ["type"] = "FB", ["number"] = 10 },
                            new JObject { ["name"] = "DB_Motor", ["type"] = "DB", ["number"] = 10 }
                        }
                    }).ConfigureAwait(false);
                    return Tuple.Create(blocks.ToString(Formatting.Indented), false);

                case "tia_export_block":
                    var blockName = (string)arguments?["block_name"];
                    if (string.IsNullOrWhiteSpace(blockName))
                        return Tuple.Create("缺少参数 block_name。", true);

                    var exportInfo = await _sta.InvokeAsync(() => new JObject
                    {
                        ["mode"] = "lightweight-demo",
                        ["block"] = blockName,
                        ["note"] = "当前环境未安装 TIA Portal Openness；挂载 Siemens.Engineering.dll 后可在此导出真实 XML/SCL。"
                    }).ConfigureAwait(false);
                    return Tuple.Create(exportInfo.ToString(Formatting.Indented), false);

                default:
                    return Tuple.Create($"未知的 MCP 工具：{name}", true);
            }
        }

        public void Dispose()
        {
            _sta.Dispose();
        }
    }
}
