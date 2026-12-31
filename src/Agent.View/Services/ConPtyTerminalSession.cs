using Microsoft.Win32.SafeHandles;
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace Agent.View.Services
{
    /// <summary>
    /// 基于 Windows 10/11 原生 ConPTY（Pseudo Console）API 的纯 C# 交互式伪终端会话。
    /// 无需任何第三方原生 DLL，支持 PowerShell / CMD 完整交互、ANSI 真彩色、Tab 补全、Ctrl+C 与动态窗口缩放。
    /// </summary>
    public sealed class ConPtyTerminalSession : IDisposable
    {
        private const uint PROC_THREAD_ATTRIBUTE_PSEUDOCONSOLE = 0x00020016;
        private const uint EXTENDED_STARTUPINFO_PRESENT = 0x00080000;
        private const uint CREATE_UNICODE_ENVIRONMENT = 0x00000400;
        private const int STARTF_USESTDHANDLES = 0x00000100;
        private const uint INFINITE = 0xFFFFFFFF;
        private const int MaxTranscriptChars = 16000;

        private static readonly Regex AnsiEscapeRegex = new Regex(
            @"\x1B(?:\][^\x07\x1B]*(?:\x07|\x1B\\)|\[[0-?]*[ -/]*[@-~]|[@-Z\\-_])",
            RegexOptions.Compiled);

        private readonly object _writeLock = new object();
        private readonly object _transcriptLock = new object();
        private readonly StringBuilder _recentPlainText = new StringBuilder();

        private IntPtr _hPC = IntPtr.Zero;
        private SafeFileHandle _pipeInWrite;
        private SafeFileHandle _pipeOutRead;
        private FileStream _inputStream;
        private FileStream _outputStream;
        private IntPtr _hProcess = IntPtr.Zero;
        private IntPtr _hThread = IntPtr.Zero;
        private int _processId;
        private Thread _readThread;
        private Thread _waitThread;
        private volatile bool _disposed;

        public event Action<string> OutputReceived;
        public event Action<int> Exited;

        public bool IsRunning => !_disposed && _hProcess != IntPtr.Zero;
        public int ProcessId => _processId;
        public string WorkingDirectory { get; private set; } = string.Empty;
        public string ShellCommand { get; private set; } = string.Empty;

        public void Start(string shellCommand, string workingDirectory, short cols = 90, short rows = 28)
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(ConPtyTerminalSession));

            var safeCols = Math.Max((short)20, cols);
            var safeRows = Math.Max((short)5, rows);
            ShellCommand = string.IsNullOrWhiteSpace(shellCommand) ? "powershell.exe -NoLogo" : shellCommand.Trim();
            WorkingDirectory = (!string.IsNullOrWhiteSpace(workingDirectory) && Directory.Exists(workingDirectory))
                ? workingDirectory
                : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

            SafeFileHandle pipeInRead = null;
            SafeFileHandle pipeOutWrite = null;
            IntPtr attrList = IntPtr.Zero;

            try
            {
                if (!CreatePipe(out pipeInRead, out _pipeInWrite, IntPtr.Zero, 0))
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "CreatePipe (input) 失败");

                if (!CreatePipe(out _pipeOutRead, out pipeOutWrite, IntPtr.Zero, 0))
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "CreatePipe (output) 失败");

                var coord = new COORD { X = safeCols, Y = safeRows };
                var hr = CreatePseudoConsole(coord, pipeInRead, pipeOutWrite, 0, out _hPC);
                if (hr != 0)
                    throw new Win32Exception(hr, $"CreatePseudoConsole 失败 (HRESULT=0x{hr:X8})，请确认系统为 Windows 10 1809+ 或 Windows 11");

                // PseudoConsole 已内部复制句柄，关闭父进程侧的另一端
                pipeInRead.Dispose();
                pipeInRead = null;
                pipeOutWrite.Dispose();
                pipeOutWrite = null;

                // 准备 STARTUPINFOEX + PROC_THREAD_ATTRIBUTE_PSEUDOCONSOLE
                var lpSize = IntPtr.Zero;
                InitializeProcThreadAttributeList(IntPtr.Zero, 1, 0, ref lpSize);
                attrList = Marshal.AllocHGlobal(lpSize);
                if (!InitializeProcThreadAttributeList(attrList, 1, 0, ref lpSize))
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "InitializeProcThreadAttributeList 失败");

                if (!UpdateProcThreadAttribute(
                    attrList,
                    0,
                    (IntPtr)PROC_THREAD_ATTRIBUTE_PSEUDOCONSOLE,
                    _hPC,
                    (IntPtr)IntPtr.Size,
                    IntPtr.Zero,
                    IntPtr.Zero))
                {
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "UpdateProcThreadAttribute 失败");
                }

                var startupInfo = new STARTUPINFOEX();
                startupInfo.StartupInfo.cb = Marshal.SizeOf(typeof(STARTUPINFOEX));
                // 关键：显式置空标准句柄并开启 STARTF_USESTDHANDLES，防止子进程继承父进程的重定向管道而绕过 ConPTY
                startupInfo.StartupInfo.dwFlags = STARTF_USESTDHANDLES;
                startupInfo.StartupInfo.hStdInput = IntPtr.Zero;
                startupInfo.StartupInfo.hStdOutput = IntPtr.Zero;
                startupInfo.StartupInfo.hStdError = IntPtr.Zero;
                startupInfo.lpAttributeList = attrList;

                var cmdLine = new StringBuilder(ShellCommand);
                if (!CreateProcessW(
                    null,
                    cmdLine,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    false,
                    EXTENDED_STARTUPINFO_PRESENT | CREATE_UNICODE_ENVIRONMENT,
                    IntPtr.Zero,
                    WorkingDirectory,
                    ref startupInfo,
                    out var procInfo))
                {
                    throw new Win32Exception(Marshal.GetLastWin32Error(), $"启动终端进程失败：{ShellCommand}");
                }

                _hProcess = procInfo.hProcess;
                _hThread = procInfo.hThread;
                _processId = procInfo.dwProcessId;

                _inputStream = new FileStream(_pipeInWrite, FileAccess.Write, 4096, false);
                _outputStream = new FileStream(_pipeOutRead, FileAccess.Read, 4096, false);

                _readThread = new Thread(ReadLoop)
                {
                    IsBackground = true,
                    Name = "Kunora.ConPty.Read"
                };
                _readThread.Start();

                _waitThread = new Thread(WaitForExitLoop)
                {
                    IsBackground = true,
                    Name = "Kunora.ConPty.Wait"
                };
                _waitThread.Start();
            }
            catch
            {
                pipeInRead?.Dispose();
                pipeOutWrite?.Dispose();
                Dispose();
                throw;
            }
            finally
            {
                if (attrList != IntPtr.Zero)
                {
                    DeleteProcThreadAttributeList(attrList);
                    Marshal.FreeHGlobal(attrList);
                }
            }
        }

        public void Write(string data)
        {
            if (_disposed || string.IsNullOrEmpty(data) || _inputStream == null)
                return;

            var bytes = Encoding.UTF8.GetBytes(data);
            lock (_writeLock)
            {
                if (_disposed || _inputStream == null)
                    return;
                try
                {
                    _inputStream.Write(bytes, 0, bytes.Length);
                    _inputStream.Flush();
                }
                catch
                {
                    // 终端已退出时忽略写入异常
                }
            }
        }

        public void Resize(short cols, short rows)
        {
            if (_disposed || _hPC == IntPtr.Zero)
                return;

            var safeCols = Math.Max((short)20, cols);
            var safeRows = Math.Max((short)5, rows);
            try
            {
                ResizePseudoConsole(_hPC, new COORD { X = safeCols, Y = safeRows });
            }
            catch
            {
                // 忽略已关闭终端的缩放异常
            }
        }

        /// <summary>
        /// 获取最近一段去除了 ANSI 转义码的纯文本终端输出（用于一键发送到对话让 Agent 排错）。
        /// </summary>
        public string GetRecentPlainOutput(int maxChars = 4000)
        {
            lock (_transcriptLock)
            {
                if (_recentPlainText.Length == 0)
                    return string.Empty;

                var text = _recentPlainText.ToString();
                if (text.Length > maxChars)
                {
                    text = text.Substring(text.Length - maxChars);
                }
                return text.Trim();
            }
        }

        public void ClearRecentOutput()
        {
            lock (_transcriptLock)
            {
                _recentPlainText.Clear();
            }
        }

        private void ReadLoop()
        {
            var buffer = new byte[4096];
            var charBuffer = new char[4096];
            var decoder = Encoding.UTF8.GetDecoder();

            try
            {
                while (!_disposed && _outputStream != null)
                {
                    var read = _outputStream.Read(buffer, 0, buffer.Length);
                    if (read <= 0)
                        break;

                    var charCount = decoder.GetChars(buffer, 0, read, charBuffer, 0, false);
                    if (charCount <= 0)
                        continue;

                    var chunk = new string(charBuffer, 0, charCount);
                    AppendPlainTranscript(chunk);
                    OutputReceived?.Invoke(chunk);
                }
            }
            catch
            {
                // 管道关闭正常退出读循环
            }
        }

        private void WaitForExitLoop()
        {
            var handle = _hProcess;
            if (handle == IntPtr.Zero)
                return;

            try
            {
                WaitForSingleObject(handle, INFINITE);
                uint exitCode = 0;
                GetExitCodeProcess(handle, out exitCode);
                if (!_disposed)
                {
                    Exited?.Invoke(unchecked((int)exitCode));
                }
            }
            catch
            {
                // 忽略等待异常
            }
        }

        private void AppendPlainTranscript(string rawChunk)
        {
            if (string.IsNullOrEmpty(rawChunk))
                return;

            var cleaned = AnsiEscapeRegex.Replace(rawChunk, string.Empty)
                .Replace("\r\n", "\n")
                .Replace('\r', '\n');
            if (string.IsNullOrEmpty(cleaned))
                return;

            lock (_transcriptLock)
            {
                _recentPlainText.Append(cleaned);
                if (_recentPlainText.Length > MaxTranscriptChars)
                {
                    _recentPlainText.Remove(0, _recentPlainText.Length - MaxTranscriptChars);
                }
            }
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;

            // 先关闭伪控制台，触发读循环与子进程自然退出
            if (_hPC != IntPtr.Zero)
            {
                try { ClosePseudoConsole(_hPC); } catch { }
                _hPC = IntPtr.Zero;
            }

            lock (_writeLock)
            {
                try { _inputStream?.Dispose(); } catch { }
                _inputStream = null;
            }

            try { _outputStream?.Dispose(); } catch { }
            _outputStream = null;

            try { _pipeInWrite?.Dispose(); } catch { }
            _pipeInWrite = null;

            try { _pipeOutRead?.Dispose(); } catch { }
            _pipeOutRead = null;

            if (_processId > 0)
            {
                try
                {
                    using (var proc = Process.GetProcessById(_processId))
                    {
                        if (!proc.HasExited)
                            proc.Kill();
                    }
                }
                catch
                {
                    // 子进程已退出
                }
                _processId = 0;
            }

            if (_hThread != IntPtr.Zero)
            {
                try { CloseHandle(_hThread); } catch { }
                _hThread = IntPtr.Zero;
            }

            if (_hProcess != IntPtr.Zero)
            {
                try { CloseHandle(_hProcess); } catch { }
                _hProcess = IntPtr.Zero;
            }
        }

        #region Win32 ConPTY P/Invoke

        [StructLayout(LayoutKind.Sequential)]
        private struct COORD
        {
            public short X;
            public short Y;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct STARTUPINFO
        {
            public int cb;
            public string lpReserved;
            public string lpDesktop;
            public string lpTitle;
            public int dwX;
            public int dwY;
            public int dwXSize;
            public int dwYSize;
            public int dwXCountChars;
            public int dwYCountChars;
            public int dwFillAttribute;
            public int dwFlags;
            public short wShowWindow;
            public short cbReserved2;
            public IntPtr lpReserved2;
            public IntPtr hStdInput;
            public IntPtr hStdOutput;
            public IntPtr hStdError;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct STARTUPINFOEX
        {
            public STARTUPINFO StartupInfo;
            public IntPtr lpAttributeList;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PROCESS_INFORMATION
        {
            public IntPtr hProcess;
            public IntPtr hThread;
            public int dwProcessId;
            public int dwThreadId;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CreatePipe(
            out SafeFileHandle hReadPipe,
            out SafeFileHandle hWritePipe,
            IntPtr lpPipeAttributes,
            int nSize);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern int CreatePseudoConsole(
            COORD size,
            SafeFileHandle hInput,
            SafeFileHandle hOutput,
            uint dwFlags,
            out IntPtr phPC);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern int ResizePseudoConsole(IntPtr hPC, COORD size);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern void ClosePseudoConsole(IntPtr hPC);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool InitializeProcThreadAttributeList(
            IntPtr lpAttributeList,
            int dwAttributeCount,
            int dwFlags,
            ref IntPtr lpSize);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool UpdateProcThreadAttribute(
            IntPtr lpAttributeList,
            uint dwFlags,
            IntPtr attribute,
            IntPtr lpValue,
            IntPtr cbSize,
            IntPtr lpPreviousValue,
            IntPtr lpReturnSize);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern void DeleteProcThreadAttributeList(IntPtr lpAttributeList);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool CreateProcessW(
            string lpApplicationName,
            StringBuilder lpCommandLine,
            IntPtr lpProcessAttributes,
            IntPtr lpThreadAttributes,
            bool bInheritHandles,
            uint dwCreationFlags,
            IntPtr lpEnvironment,
            string lpCurrentDirectory,
            ref STARTUPINFOEX lpStartupInfo,
            out PROCESS_INFORMATION lpProcessInformation);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern uint WaitForSingleObject(IntPtr hHandle, uint dwMilliseconds);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetExitCodeProcess(IntPtr hProcess, out uint lpExitCode);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr hObject);

        #endregion
    }
}
