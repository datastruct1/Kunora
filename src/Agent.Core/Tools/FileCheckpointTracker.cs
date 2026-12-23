using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Agent.Core.Tools
{
    /// <summary>
    /// 单轮工具执行的文件改动备份器（Checkpoint），支持一键撤销本轮对本地文件的修改/新建/删除。
    /// </summary>
    public sealed class FileCheckpointTracker
    {
        private sealed class FileBackup
        {
            public string FullPath { get; set; }
            public bool Existed { get; set; }
            public byte[] OriginalBytes { get; set; }
        }

        private const long MaxBackupBytes = 5 * 1024 * 1024;
        private readonly object _lock = new object();
        private readonly Dictionary<string, FileBackup> _backups =
            new Dictionary<string, FileBackup>(StringComparer.OrdinalIgnoreCase);

        public bool HasChanges
        {
            get
            {
                lock (_lock)
                {
                    return _backups.Count > 0;
                }
            }
        }

        public int ChangedFileCount
        {
            get
            {
                lock (_lock)
                {
                    return _backups.Count;
                }
            }
        }

        public IReadOnlyList<string> GetChangedPaths()
        {
            lock (_lock)
            {
                return _backups.Keys.ToList();
            }
        }

        /// <summary>
        /// 在写入/编辑/删除前调用；每个文件在同一轮内只记录第一次修改前的原始状态。
        /// </summary>
        public void RecordBeforeChange(string fullPath)
        {
            if (string.IsNullOrWhiteSpace(fullPath))
                return;

            string normalized;
            try
            {
                normalized = Path.GetFullPath(fullPath);
            }
            catch
            {
                return;
            }

            lock (_lock)
            {
                if (_backups.ContainsKey(normalized))
                    return;

                try
                {
                    if (File.Exists(normalized))
                    {
                        var info = new FileInfo(normalized);
                        if (info.Length > MaxBackupBytes)
                            return;

                        _backups[normalized] = new FileBackup
                        {
                            FullPath = normalized,
                            Existed = true,
                            OriginalBytes = File.ReadAllBytes(normalized)
                        };
                    }
                    else
                    {
                        _backups[normalized] = new FileBackup
                        {
                            FullPath = normalized,
                            Existed = false,
                            OriginalBytes = null
                        };
                    }
                }
                catch
                {
                    // 备份失败不阻塞正常工具执行
                }
            }
        }

        /// <summary>
        /// 一键撤销本轮记录的所有文件修改并清空备份。
        /// </summary>
        public string UndoAll()
        {
            List<FileBackup> snapshot;
            lock (_lock)
            {
                if (_backups.Count == 0)
                    return "当前没有可撤销的文件改动。";

                snapshot = _backups.Values.ToList();
                _backups.Clear();
            }

            var restored = new List<string>();
            var deleted = new List<string>();
            var failed = new List<string>();

            foreach (var backup in snapshot)
            {
                try
                {
                    if (backup.Existed)
                    {
                        var dir = Path.GetDirectoryName(backup.FullPath);
                        if (!string.IsNullOrWhiteSpace(dir))
                            Directory.CreateDirectory(dir);
                        File.WriteAllBytes(backup.FullPath, backup.OriginalBytes ?? new byte[0]);
                        restored.Add(backup.FullPath);
                    }
                    else
                    {
                        if (File.Exists(backup.FullPath))
                        {
                            File.Delete(backup.FullPath);
                            deleted.Add(backup.FullPath);
                        }
                    }
                }
                catch (Exception ex)
                {
                    failed.Add($"{backup.FullPath}（{ex.Message}）");
                }
            }

            var sb = new StringBuilder("[已撤销本轮文件改动]");
            if (restored.Count > 0)
            {
                sb.Append($"\n已恢复 {restored.Count} 个文件：");
                foreach (var p in restored)
                    sb.Append($"\n- {p}");
            }
            if (deleted.Count > 0)
            {
                sb.Append($"\n已删除本轮新建的 {deleted.Count} 个文件：");
                foreach (var p in deleted)
                    sb.Append($"\n- {p}");
            }
            if (failed.Count > 0)
            {
                sb.Append($"\n失败 {failed.Count} 个文件：");
                foreach (var p in failed)
                    sb.Append($"\n- {p}");
            }
            return sb.ToString();
        }
    }
}
