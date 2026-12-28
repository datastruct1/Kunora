using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Siemens.McpServer
{
    /// <summary>
    /// 面向 TIA Portal Openness（优先 V20，兼容 V16~V20）的 MCP 工具服务。
    /// 所有 Openness API 调用均路由到单线程 STA 调度器执行。
    /// </summary>
    internal sealed class TiaService : IDisposable
    {
        private readonly StaDispatcher _sta = new StaDispatcher();
        private dynamic _tiaPortal;
        private dynamic _currentProject;
        private bool _launchedByUs;

        public JArray GetTools()
        {
            return new JArray
            {
                new JObject
                {
                    ["name"] = "tia_ping",
                    ["description"] = "检查西门子 TIA Portal MCP 服务状态、进程位数（需 64 位）、STA 线程、Openness DLL 探测结果及当前已连接项目。",
                    ["inputSchema"] = new JObject
                    {
                        ["type"] = "object",
                        ["properties"] = new JObject()
                    }
                },
                new JObject
                {
                    ["name"] = "tia_list_instances",
                    ["description"] = "列出本机当前正在运行的 TIA Portal 进程实例（PID、界面模式与已打开的项目路径）。",
                    ["inputSchema"] = new JObject
                    {
                        ["type"] = "object",
                        ["properties"] = new JObject()
                    }
                },
                new JObject
                {
                    ["name"] = "tia_connect",
                    ["description"] = "附加到正在运行的 TIA Portal 实例，或按路径打开 .ap20/.apXX 项目。若不传参数，默认附加到首个正在运行的 TIA 实例。",
                    ["inputSchema"] = new JObject
                    {
                        ["type"] = "object",
                        ["properties"] = new JObject
                        {
                            ["process_id"] = new JObject
                            {
                                ["type"] = "integer",
                                ["description"] = "可选：要附加的 TIA Portal 进程 PID（可先通过 tia_list_instances 获取）"
                            },
                            ["project_path"] = new JObject
                            {
                                ["type"] = "string",
                                ["description"] = "可选：要直接打开的 TIA 项目文件绝对路径（如 D:\\Proj\\Demo.ap20）"
                            },
                            ["with_ui"] = new JObject
                            {
                                ["type"] = "boolean",
                                ["description"] = "仅当通过 project_path 新建实例打开项目时生效，是否显示 TIA 界面，默认 true"
                            }
                        }
                    }
                },
                new JObject
                {
                    ["name"] = "tia_list_devices",
                    ["description"] = "列出当前已连接 TIA 项目中的设备、PLC 站点与软件容器信息。",
                    ["inputSchema"] = new JObject
                    {
                        ["type"] = "object",
                        ["properties"] = new JObject()
                    }
                },
                new JObject
                {
                    ["name"] = "tia_list_blocks",
                    ["description"] = "递归列出指定 PLC 下的全部 OB / FB / FC / DB 程序块（含分组路径、编号、编程语言与一致性状态）。",
                    ["inputSchema"] = new JObject
                    {
                        ["type"] = "object",
                        ["properties"] = new JObject
                        {
                            ["plc_name"] = new JObject
                            {
                                ["type"] = "string",
                                ["description"] = "可选：PLC 名称（留空默认取项目中第一个 PLC）"
                            }
                        }
                    }
                },
                new JObject
                {
                    ["name"] = "tia_export_block",
                    ["description"] = "将指定程序块导出为 Openness XML 文件并返回导出路径与内容预览（大文件可用 read_file 分页阅读）。",
                    ["inputSchema"] = new JObject
                    {
                        ["type"] = "object",
                        ["properties"] = new JObject
                        {
                            ["block_name"] = new JObject
                            {
                                ["type"] = "string",
                                ["description"] = "要导出的程序块名称，例如 Main 或 FB_Motor"
                            },
                            ["plc_name"] = new JObject
                            {
                                ["type"] = "string",
                                ["description"] = "可选：PLC 名称（留空默认取第一个 PLC）"
                            },
                            ["output_path"] = new JObject
                            {
                                ["type"] = "string",
                                ["description"] = "可选：导出 XML 文件路径（留空默认保存到系统临时目录 KAgentTiaExports）"
                            }
                        },
                        ["required"] = new JArray("block_name")
                    }
                },
                new JObject
                {
                    ["name"] = "tia_import_block",
                    ["description"] = "从 Openness XML 文件导入程序块到指定 PLC 分组（若同名块已存在将覆盖）。",
                    ["inputSchema"] = new JObject
                    {
                        ["type"] = "object",
                        ["properties"] = new JObject
                        {
                            ["xml_path"] = new JObject
                            {
                                ["type"] = "string",
                                ["description"] = "要导入的 Openness XML 文件绝对路径"
                            },
                            ["plc_name"] = new JObject
                            {
                                ["type"] = "string",
                                ["description"] = "可选：PLC 名称（留空默认取第一个 PLC）"
                            },
                            ["group_path"] = new JObject
                            {
                                ["type"] = "string",
                                ["description"] = "可选：目标块分组路径（用 / 分隔，如 Drives/Motors；留空导入到根目录）"
                            }
                        },
                        ["required"] = new JArray("xml_path")
                    }
                },
                new JObject
                {
                    ["name"] = "tia_compile_plc",
                    ["description"] = "编译指定 PLC 软件并结构化返回编译结果、错误数、警告数与具体报错信息。",
                    ["inputSchema"] = new JObject
                    {
                        ["type"] = "object",
                        ["properties"] = new JObject
                        {
                            ["plc_name"] = new JObject
                            {
                                ["type"] = "string",
                                ["description"] = "可选：PLC 名称（留空默认取第一个 PLC）"
                            }
                        }
                    }
                },
                new JObject
                {
                    ["name"] = "tia_save_project",
                    ["description"] = "保存当前已连接的 TIA Portal 项目。",
                    ["inputSchema"] = new JObject
                    {
                        ["type"] = "object",
                        ["properties"] = new JObject()
                    }
                }
            };
        }

        public async Task<Tuple<string, bool>> CallToolAsync(string name, JObject arguments)
        {
            if (string.IsNullOrWhiteSpace(name))
                return Tuple.Create("工具名称不能为空。", true);

            try
            {
                return await _sta.InvokeAsync(() => DispatchOnSta(name, arguments ?? new JObject()))
                    .ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                var root = UnwrapException(ex);
                Console.Error.WriteLine($"[TiaService] {name} failed: {root}");
                return Tuple.Create($"执行 {name} 失败：{root.Message}", true);
            }
        }

        private Tuple<string, bool> DispatchOnSta(string name, JObject args)
        {
            switch (name)
            {
                case "tia_ping":
                    return HandlePing();
                case "tia_list_instances":
                    return HandleListInstances();
                case "tia_connect":
                    return HandleConnect(args);
                case "tia_list_devices":
                    return HandleListDevices();
                case "tia_list_blocks":
                    return HandleListBlocks(args);
                case "tia_export_block":
                    return HandleExportBlock(args);
                case "tia_import_block":
                    return HandleImportBlock(args);
                case "tia_compile_plc":
                    return HandleCompilePlc(args);
                case "tia_save_project":
                    return HandleSaveProject();
                default:
                    return Tuple.Create($"未知的 MCP 工具：{name}", true);
            }
        }

        private Tuple<string, bool> HandlePing()
        {
            OpennessLoader.EnsureLoaded();
            var runningCount = 0;
            if (OpennessLoader.IsAvailable)
            {
                try
                {
                    runningCount = GetTiaProcesses().Count;
                }
                catch
                {
                    runningCount = -1;
                }
            }

            var obj = new JObject
            {
                ["status"] = "online",
                ["bitness"] = IntPtr.Size * 8,
                ["clrVersion"] = Environment.Version.ToString(),
                ["apartmentState"] = Thread.CurrentThread.GetApartmentState().ToString(),
                ["opennessAvailable"] = OpennessLoader.IsAvailable,
                ["opennessVersion"] = OpennessLoader.DetectedVersion,
                ["opennessDllPath"] = OpennessLoader.DllPath,
                ["opennessError"] = OpennessLoader.LoadError,
                ["runningTiaInstances"] = runningCount,
                ["connectedProject"] = GetConnectedProjectSummary(),
                ["timestamp"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")
            };
            return Tuple.Create(obj.ToString(Formatting.Indented), false);
        }

        private Tuple<string, bool> HandleListInstances()
        {
            if (!EnsureOpennessReady(out var err))
                return Tuple.Create(err, true);

            var arr = new JArray();
            foreach (dynamic proc in GetTiaProcesses())
            {
                arr.Add(new JObject
                {
                    ["pid"] = (int)proc.Id,
                    ["mode"] = proc.Mode?.ToString() ?? string.Empty,
                    ["projectPath"] = proc.ProjectPath != null ? (string)proc.ProjectPath.FullName : string.Empty,
                    ["acquisitionTime"] = ((DateTime)proc.AcquisitionTime).ToString("yyyy-MM-dd HH:mm:ss")
                });
            }

            var res = new JObject
            {
                ["count"] = arr.Count,
                ["instances"] = arr
            };
            return Tuple.Create(res.ToString(Formatting.Indented), false);
        }

        private Tuple<string, bool> HandleConnect(JObject args)
        {
            if (!EnsureOpennessReady(out var err))
                return Tuple.Create(err, true);

            var pidToken = args["process_id"];
            var projectPath = ((string)args["project_path"])?.Trim();
            var withUi = args["with_ui"]?.Value<bool>() ?? true;

            if (!string.IsNullOrWhiteSpace(projectPath))
            {
                if (!File.Exists(projectPath))
                    return Tuple.Create($"项目文件不存在：{projectPath}", true);

                var tiaType = OpennessLoader.GetTypeRequired("Siemens.Engineering.TiaPortal");
                var modeType = OpennessLoader.GetTypeRequired("Siemens.Engineering.TiaPortalMode");
                var modeEnum = Enum.Parse(modeType, withUi ? "WithUserInterface" : "WithoutUserInterface");

                _tiaPortal = Activator.CreateInstance(tiaType, new object[] { modeEnum });
                _launchedByUs = true;
                _currentProject = _tiaPortal.Projects.Open(new FileInfo(projectPath));
            }
            else
            {
                var processes = GetTiaProcesses();
                if (processes.Count == 0)
                    return Tuple.Create("本机未检测到正在运行的 TIA Portal 实例。请先打开 TIA Portal，或传入 project_path 直接打开项目。", true);

                dynamic chosen = null;
                if (pidToken != null && pidToken.Type == JTokenType.Integer)
                {
                    var targetPid = pidToken.Value<int>();
                    foreach (dynamic p in processes)
                    {
                        if ((int)p.Id == targetPid)
                        {
                            chosen = p;
                            break;
                        }
                    }
                    if (chosen == null)
                        return Tuple.Create($"未找到 PID={targetPid} 的 TIA Portal 实例。", true);
                }
                else
                {
                    foreach (dynamic p in processes)
                    {
                        if (p.ProjectPath != null)
                        {
                            chosen = p;
                            break;
                        }
                    }
                    if (chosen == null)
                        chosen = processes[0];
                }

                _tiaPortal = chosen.Attach();
                _launchedByUs = false;
                _currentProject = null;
                foreach (dynamic proj in (IEnumerable)_tiaPortal.Projects)
                {
                    _currentProject = proj;
                    break;
                }
            }

            var result = new JObject
            {
                ["connected"] = true,
                ["launchedByMcp"] = _launchedByUs,
                ["project"] = GetConnectedProjectSummary()
            };
            if (_currentProject == null)
            {
                result["note"] = "已成功附加到 TIA Portal，但该实例当前尚未打开任何项目。";
            }
            return Tuple.Create(result.ToString(Formatting.Indented), false);
        }

        private Tuple<string, bool> HandleListDevices()
        {
            if (!EnsureProjectConnected(out var err))
                return Tuple.Create(err, true);

            var devicesArr = new JArray();
            CollectDevices((IEnumerable)_currentProject.Devices, string.Empty, devicesArr);
            CollectDeviceGroups((IEnumerable)_currentProject.DeviceGroups, string.Empty, devicesArr);

            var res = new JObject
            {
                ["project"] = (string)_currentProject.Name,
                ["count"] = devicesArr.Count,
                ["devices"] = devicesArr
            };
            return Tuple.Create(res.ToString(Formatting.Indented), false);
        }

        private Tuple<string, bool> HandleListBlocks(JObject args)
        {
            if (!EnsureProjectConnected(out var err))
                return Tuple.Create(err, true);

            var plcName = ((string)args["plc_name"])?.Trim();
            var plc = FindPlcSoftware(plcName, out var resolvedPlcName, out var plcErr);
            if (plc == null)
                return Tuple.Create(plcErr, true);

            var blocksArr = new JArray();
            CollectBlocks((object)plc.BlockGroup, string.Empty, blocksArr);

            var res = new JObject
            {
                ["plc"] = resolvedPlcName,
                ["count"] = blocksArr.Count,
                ["blocks"] = blocksArr
            };
            return Tuple.Create(res.ToString(Formatting.Indented), false);
        }

        private Tuple<string, bool> HandleExportBlock(JObject args)
        {
            if (!EnsureProjectConnected(out var err))
                return Tuple.Create(err, true);

            var blockName = ((string)args["block_name"])?.Trim();
            if (string.IsNullOrWhiteSpace(blockName))
                return Tuple.Create("缺少参数 block_name。", true);

            var plcName = ((string)args["plc_name"])?.Trim();
            var plc = FindPlcSoftware(plcName, out var resolvedPlcName, out var plcErr);
            if (plc == null)
                return Tuple.Create(plcErr, true);

            var block = FindBlockByName((object)plc.BlockGroup, blockName);
            if (block == null)
                return Tuple.Create($"在 PLC「{resolvedPlcName}」中未找到名为「{blockName}」的程序块。", true);

            var outputPath = ((string)args["output_path"])?.Trim();
            if (string.IsNullOrWhiteSpace(outputPath))
            {
                var safeName = SanitizeFileName(blockName);
                var exportDir = Path.Combine(Path.GetTempPath(), "KAgentTiaExports");
                Directory.CreateDirectory(exportDir);
                outputPath = Path.Combine(exportDir, safeName + ".xml");
            }
            else
            {
                var dir = Path.GetDirectoryName(outputPath);
                if (!string.IsNullOrEmpty(dir))
                    Directory.CreateDirectory(dir);
            }

            if (File.Exists(outputPath))
                File.Delete(outputPath);

            var exportOptType = OpennessLoader.GetTypeRequired("Siemens.Engineering.ExportOptions");
            var withDefaults = Enum.Parse(exportOptType, "WithDefaults");
            InvokeMethodRequired(
                block,
                "Export",
                new object[] { new FileInfo(outputPath), withDefaults },
                new[] { typeof(FileInfo), exportOptType });

            var xml = File.ReadAllText(outputPath, Encoding.UTF8);
            const int previewLimit = 6000;
            var truncated = xml.Length > previewLimit;
            var preview = truncated
                ? xml.Substring(0, previewLimit) + "\n...[XML 较长，已截断，完整内容请用 read_file 读取 exportPath]"
                : xml;

            var res = new JObject
            {
                ["plc"] = resolvedPlcName,
                ["block"] = blockName,
                ["exportPath"] = outputPath,
                ["fileBytes"] = new FileInfo(outputPath).Length,
                ["truncated"] = truncated,
                ["xmlPreview"] = preview
            };
            return Tuple.Create(res.ToString(Formatting.Indented), false);
        }

        private Tuple<string, bool> HandleImportBlock(JObject args)
        {
            if (!EnsureProjectConnected(out var err))
                return Tuple.Create(err, true);

            var xmlPath = ((string)args["xml_path"])?.Trim();
            if (string.IsNullOrWhiteSpace(xmlPath) || !File.Exists(xmlPath))
                return Tuple.Create($"XML 文件不存在：{xmlPath}", true);

            var plcName = ((string)args["plc_name"])?.Trim();
            var plc = FindPlcSoftware(plcName, out var resolvedPlcName, out var plcErr);
            if (plc == null)
                return Tuple.Create(plcErr, true);

            var groupPath = ((string)args["group_path"])?.Trim();
            string groupErr;
            var targetGroupObj = ResolveBlockGroup((object)plc.BlockGroup, groupPath, out groupErr);
            if (targetGroupObj == null)
                return Tuple.Create(groupErr, true);

            dynamic targetGroup = targetGroupObj;
            var importOptType = OpennessLoader.GetTypeRequired("Siemens.Engineering.ImportOptions");
            var overrideOpt = Enum.Parse(importOptType, "Override");
            object blocksCollection = targetGroup.Blocks;
            var imported = InvokeMethodRequired(
                blocksCollection,
                "Import",
                new object[] { new FileInfo(xmlPath), overrideOpt },
                new[] { typeof(FileInfo), importOptType });

            var importedNames = new JArray();
            if (imported is IEnumerable list)
            {
                foreach (dynamic item in list)
                {
                    importedNames.Add((string)item.Name);
                }
            }

            var res = new JObject
            {
                ["plc"] = resolvedPlcName,
                ["groupPath"] = groupPath ?? string.Empty,
                ["xmlPath"] = xmlPath,
                ["importedBlocks"] = importedNames
            };
            return Tuple.Create(res.ToString(Formatting.Indented), false);
        }

        private Tuple<string, bool> HandleCompilePlc(JObject args)
        {
            if (!EnsureProjectConnected(out var err))
                return Tuple.Create(err, true);

            var plcName = ((string)args["plc_name"])?.Trim();
            var plc = FindPlcSoftware(plcName, out var resolvedPlcName, out var plcErr);
            if (plc == null)
                return Tuple.Create(plcErr, true);

            var compilableType = OpennessLoader.GetTypeRequired("Siemens.Engineering.Compiler.ICompilable");
            var compilable = OpennessLoader.GetEngineeringService((object)plc, "Siemens.Engineering.Compiler.ICompilable");
            if (compilable == null)
                return Tuple.Create($"无法获取 PLC「{resolvedPlcName}」的 ICompilable 编译服务。", true);

            var compileMethod = compilableType.GetMethod("Compile", Type.EmptyTypes);
            if (compileMethod == null)
                return Tuple.Create("未找到 ICompilable.Compile() 方法。", true);

            dynamic compileResult = compileMethod.Invoke(compilable, null);
            var messagesArr = new JArray();
            CollectCompilerMessages((IEnumerable)compileResult.Messages, messagesArr, 100);

            var res = new JObject
            {
                ["plc"] = resolvedPlcName,
                ["state"] = compileResult.State?.ToString() ?? string.Empty,
                ["errorCount"] = (int)compileResult.ErrorCount,
                ["warningCount"] = (int)compileResult.WarningCount,
                ["messages"] = messagesArr
            };
            return Tuple.Create(res.ToString(Formatting.Indented), false);
        }

        private Tuple<string, bool> HandleSaveProject()
        {
            if (!EnsureProjectConnected(out var err))
                return Tuple.Create(err, true);

            _currentProject.Save();
            var res = new JObject
            {
                ["saved"] = true,
                ["project"] = (string)_currentProject.Name,
                ["timestamp"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")
            };
            return Tuple.Create(res.ToString(Formatting.Indented), false);
        }

        #region Openness Helpers

        private bool EnsureOpennessReady(out string error)
        {
            OpennessLoader.EnsureLoaded();
            if (!OpennessLoader.IsAvailable)
            {
                error = OpennessLoader.LoadError +
                        " 若 TIA Portal 安装在自定义目录，可设置环境变量 TIA_OPENNESS_DLL 指向 Siemens.Engineering.dll。";
                return false;
            }
            if (IntPtr.Size != 8)
            {
                error = "当前 Siemens.McpServer 运行在 32 位模式，TIA Portal Openness V20 要求 64 位进程。";
                return false;
            }
            error = string.Empty;
            return true;
        }

        private bool EnsureProjectConnected(out string error)
        {
            if (!EnsureOpennessReady(out error))
                return false;

            if (_currentProject == null)
            {
                error = "尚未连接到 TIA Portal 项目，请先调用 tia_connect。";
                return false;
            }
            return true;
        }

        private List<object> GetTiaProcesses()
        {
            var tiaType = OpennessLoader.GetTypeRequired("Siemens.Engineering.TiaPortal");
            var method = tiaType.GetMethod("GetProcesses", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
            var raw = method?.Invoke(null, null) as IEnumerable;
            var list = new List<object>();
            if (raw != null)
            {
                foreach (var item in raw)
                {
                    if (item != null)
                        list.Add(item);
                }
            }
            return list;
        }

        private JToken GetConnectedProjectSummary()
        {
            if (_currentProject == null)
                return JValue.CreateNull();

            try
            {
                return new JObject
                {
                    ["name"] = (string)_currentProject.Name,
                    ["path"] = _currentProject.Path != null ? (string)_currentProject.Path.FullName : string.Empty
                };
            }
            catch
            {
                return JValue.CreateNull();
            }
        }

        private void CollectDevices(IEnumerable devices, string groupPrefix, JArray output)
        {
            if (devices == null)
                return;

            foreach (dynamic device in devices)
            {
                var deviceName = (string)device.Name;
                var plcNames = new List<string>();
                var itemsArr = new JArray();

                foreach (dynamic item in (IEnumerable)device.DeviceItems)
                {
                    var itemName = (string)item.Name;
                    var typeId = string.Empty;
                    try { typeId = (string)item.TypeIdentifier ?? string.Empty; } catch { }

                    var softwareObj = TryGetPlcSoftwareFromItem((object)item);
                    if (softwareObj != null)
                    {
                        dynamic software = softwareObj;
                        var swName = (string)software.Name;
                        plcNames.Add(swName);
                        itemsArr.Add(new JObject
                        {
                            ["name"] = itemName,
                            ["typeIdentifier"] = typeId,
                            ["plcSoftware"] = swName
                        });
                    }
                    else if (!string.IsNullOrEmpty(typeId))
                    {
                        itemsArr.Add(new JObject
                        {
                            ["name"] = itemName,
                            ["typeIdentifier"] = typeId
                        });
                    }
                }

                output.Add(new JObject
                {
                    ["name"] = deviceName,
                    ["group"] = groupPrefix,
                    ["hasPlcSoftware"] = plcNames.Count > 0,
                    ["plcNames"] = new JArray(plcNames),
                    ["items"] = itemsArr
                });
            }
        }

        private void CollectDeviceGroups(IEnumerable groups, string prefix, JArray output)
        {
            if (groups == null)
                return;

            foreach (dynamic group in groups)
            {
                var name = (string)group.Name;
                var nextPrefix = string.IsNullOrEmpty(prefix) ? name : (prefix + "/" + name);
                CollectDevices((IEnumerable)group.Devices, nextPrefix, output);
                CollectDeviceGroups((IEnumerable)group.Groups, nextPrefix, output);
            }
        }

        private sealed class PlcEntry
        {
            public string PlcName { get; set; }
            public string DeviceName { get; set; }
            public object Software { get; set; }
        }

        private dynamic FindPlcSoftware(string requestedPlcName, out string resolvedName, out string error)
        {
            resolvedName = string.Empty;
            error = string.Empty;

            var allPlcs = new List<PlcEntry>();
            CollectPlcSoftwares((IEnumerable)_currentProject.Devices, allPlcs);
            CollectPlcSoftwaresFromGroups((IEnumerable)_currentProject.DeviceGroups, allPlcs);

            if (allPlcs.Count == 0)
            {
                error = "当前 TIA 项目中未找到任何 PLC 软件（PlcSoftware）。";
                return null;
            }

            if (string.IsNullOrWhiteSpace(requestedPlcName))
            {
                resolvedName = allPlcs[0].PlcName;
                return allPlcs[0].Software;
            }

            foreach (var entry in allPlcs)
            {
                if (string.Equals(entry.PlcName, requestedPlcName, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(entry.DeviceName, requestedPlcName, StringComparison.OrdinalIgnoreCase))
                {
                    resolvedName = entry.PlcName;
                    return entry.Software;
                }
            }

            var available = string.Join(", ", allPlcs.Select(p => p.PlcName));
            error = $"未找到名为「{requestedPlcName}」的 PLC。当前可用：{available}";
            return null;
        }

        private void CollectPlcSoftwares(IEnumerable devices, List<PlcEntry> list)
        {
            if (devices == null)
                return;

            foreach (dynamic device in devices)
            {
                var devName = (string)device.Name;
                foreach (dynamic item in (IEnumerable)device.DeviceItems)
                {
                    var swObj = TryGetPlcSoftwareFromItem((object)item);
                    if (swObj != null)
                    {
                        dynamic sw = swObj;
                        var swName = (string)sw.Name;
                        list.Add(new PlcEntry
                        {
                            PlcName = swName,
                            DeviceName = devName,
                            Software = swObj
                        });
                    }
                }
            }
        }

        private void CollectPlcSoftwaresFromGroups(IEnumerable groups, List<PlcEntry> list)
        {
            if (groups == null)
                return;

            foreach (dynamic group in groups)
            {
                CollectPlcSoftwares((IEnumerable)group.Devices, list);
                CollectPlcSoftwaresFromGroups((IEnumerable)group.Groups, list);
            }
        }

        private static object TryGetPlcSoftwareFromItem(object deviceItem)
        {
            dynamic container = OpennessLoader.GetEngineeringService(
                deviceItem,
                "Siemens.Engineering.HW.Features.SoftwareContainer");
            if (container == null)
                return null;

            object software = container.Software;
            if (software == null)
                return null;

            var plcType = OpennessLoader.EngineeringAssembly?.GetType("Siemens.Engineering.SW.PlcSoftware", false);
            if (plcType != null && plcType.IsInstanceOfType(software))
                return software;

            return null;
        }

        private static void CollectBlocks(object blockGroupObj, string groupPath, JArray output)
        {
            if (blockGroupObj == null)
                return;

            dynamic blockGroup = blockGroupObj;
            foreach (dynamic block in (IEnumerable)blockGroup.Blocks)
            {
                object blockObj = block;
                var info = new JObject
                {
                    ["name"] = (string)block.Name,
                    ["group"] = groupPath,
                    ["type"] = blockObj.GetType().Name
                };
                try { info["number"] = (int)block.Number; } catch { }
                try { info["language"] = block.ProgrammingLanguage?.ToString() ?? string.Empty; } catch { }
                try { info["isConsistent"] = (bool)block.IsConsistent; } catch { }
                output.Add(info);
            }

            foreach (dynamic sub in (IEnumerable)blockGroup.Groups)
            {
                var subName = (string)sub.Name;
                var nextPath = string.IsNullOrEmpty(groupPath) ? subName : (groupPath + "/" + subName);
                CollectBlocks((object)sub, nextPath, output);
            }
        }

        private static object FindBlockByName(object blockGroupObj, string blockName)
        {
            if (blockGroupObj == null)
                return null;

            dynamic blockGroup = blockGroupObj;
            foreach (dynamic block in (IEnumerable)blockGroup.Blocks)
            {
                if (string.Equals((string)block.Name, blockName, StringComparison.OrdinalIgnoreCase))
                    return (object)block;
            }

            foreach (dynamic sub in (IEnumerable)blockGroup.Groups)
            {
                var found = FindBlockByName((object)sub, blockName);
                if (found != null)
                    return found;
            }
            return null;
        }

        private static object ResolveBlockGroup(object rootGroupObj, string groupPath, out string error)
        {
            error = string.Empty;
            if (string.IsNullOrWhiteSpace(groupPath))
                return rootGroupObj;

            object currentObj = rootGroupObj;
            var segments = groupPath.Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var seg in segments)
            {
                dynamic current = currentObj;
                object matched = null;
                foreach (dynamic sub in (IEnumerable)current.Groups)
                {
                    if (string.Equals((string)sub.Name, seg, StringComparison.OrdinalIgnoreCase))
                    {
                        matched = (object)sub;
                        break;
                    }
                }
                if (matched == null)
                {
                    error = $"未找到程序块分组「{groupPath}」（缺失层级：{seg}）。";
                    return null;
                }
                currentObj = matched;
            }
            return currentObj;
        }

        private static void CollectCompilerMessages(IEnumerable messages, JArray output, int maxItems)
        {
            if (messages == null || output.Count >= maxItems)
                return;

            foreach (dynamic msg in messages)
            {
                if (output.Count >= maxItems)
                    break;

                var state = string.Empty;
                var path = string.Empty;
                var desc = string.Empty;
                try { state = msg.State?.ToString() ?? string.Empty; } catch { }
                try { path = msg.Path?.ToString() ?? string.Empty; } catch { }
                try { desc = msg.Description?.ToString() ?? string.Empty; } catch { }

                if (!string.IsNullOrWhiteSpace(desc))
                {
                    output.Add(new JObject
                    {
                        ["state"] = state,
                        ["path"] = path,
                        ["description"] = desc
                    });
                }

                try
                {
                    CollectCompilerMessages((IEnumerable)msg.Messages, output, maxItems);
                }
                catch
                {
                    // 部分编译消息节点无子节点
                }
            }
        }

        private static object InvokeMethodRequired(object target, string methodName, object[] args, Type[] paramTypes)
        {
            if (target == null)
                throw new InvalidOperationException($"目标对象为空，无法调用 {methodName}。");

            var method = target.GetType().GetMethod(
                methodName,
                BindingFlags.Public | BindingFlags.Instance,
                null,
                paramTypes,
                null);

            if (method == null)
            {
                throw new MissingMethodException(target.GetType().FullName, methodName);
            }

            return method.Invoke(target, args);
        }

        private static Exception UnwrapException(Exception ex)
        {
            var cur = ex;
            while (cur != null)
            {
                if (cur is TargetInvocationException tie && tie.InnerException != null)
                {
                    cur = tie.InnerException;
                    continue;
                }
                if (cur is AggregateException ae && ae.InnerExceptions.Count == 1 && ae.InnerException != null)
                {
                    cur = ae.InnerException;
                    continue;
                }
                break;
            }
            return cur ?? ex;
        }

        private static string SanitizeFileName(string raw)
        {
            var invalid = Path.GetInvalidFileNameChars();
            var sb = new StringBuilder(raw.Length);
            foreach (var ch in raw)
            {
                sb.Append(Array.IndexOf(invalid, ch) >= 0 ? '_' : ch);
            }
            return sb.ToString();
        }

        #endregion

        public void Dispose()
        {
            // 不主动关闭用户已打开的 TIA Portal 窗口；仅清理托管引用
            _currentProject = null;
            _tiaPortal = null;
            _sta.Dispose();
        }
    }
}
