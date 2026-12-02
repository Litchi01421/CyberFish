using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;

namespace CyberFish.Core
{
    /// <summary>轻量日志：只记关键事件，文件超过 256KB 自动截断重来。</summary>
    internal static class Log
    {
        private const long MaxBytes = 256L * 1024L;
        private const int MaxPerSecond = 24;

        private static readonly object Gate = new object();
        private static string _path;
        private static bool _enabled = true;
        // 相同消息 1 秒内只写一次；并且全局每秒最多 MaxPerSecond 条，防止异常风暴放大成 I/O 风暴。
        private static readonly Dictionary<string, DateTime> _lastAt = new Dictionary<string, DateTime>();
        private static readonly Queue<DateTime> _window = new Queue<DateTime>();

        public static void Init(string path)
        {
            _path = path;
            lock (Gate)
            {
                _lastAt.Clear();
                _window.Clear();
            }
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                FileInfo fi = new FileInfo(path);
                if (fi.Exists && fi.Length > MaxBytes)
                {
                    fi.Delete();
                }
            }
            catch (Exception)
            {
                _enabled = false;
            }
        }

        public static void Write(string message)
        {
            if (!_enabled || _path == null) return;
            if (message == null) message = "";
            lock (Gate)
            {
                DateTime now = DateTime.UtcNow;
                DateTime last;
                if (_lastAt.TryGetValue(message, out last) && (now - last).TotalSeconds < 1.0) return;

                while (_window.Count > 0 && (now - _window.Peek()).TotalSeconds >= 1.0)
                {
                    _window.Dequeue();
                }
                if (_window.Count >= MaxPerSecond) return;

                _window.Enqueue(now);
                _lastAt[message] = now;
                // 消息文本通常固定，但防御性清一下，避免长期运行里字典无限增长。
                if (_lastAt.Count > 512) _lastAt.Clear();

                try
                {
                    // 运行期也要检查大小：Init 之后仍可能持续追加日志。
                    FileInfo fi = new FileInfo(_path);
                    if (fi.Exists && fi.Length > MaxBytes) fi.Delete();
                    File.AppendAllText(_path,
                        DateTime.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture) + "  " + message +
                        Environment.NewLine, Encoding.UTF8);
                }
                catch (Exception)
                {
                    _enabled = false;
                }
            }
        }

        public static void Error(string where, Exception ex)
        {
            if (ex == null)
            {
                Write("[ERR] " + where);
                return;
            }

            StringBuilder sb = new StringBuilder();
            sb.Append("[ERR] ").Append(where).Append(" :: ").Append(ex.GetType().Name)
              .Append(" :: ").Append(ex.Message).Append(Environment.NewLine).Append(ex.StackTrace);

            // 带 PDB 的构建才有文件名/行号；正式版没有 PDB 时这里不产生任何输出。
            try
            {
                StackTrace st = new StackTrace(ex, true);
                for (int i = 0; i < st.FrameCount && i < 12; i++)
                {
                    StackFrame frame = st.GetFrame(i);
                    if (frame == null) continue;
                    string file = frame.GetFileName();
                    if (string.IsNullOrEmpty(file)) continue;
                    sb.Append(Environment.NewLine).Append("    @").Append(file)
                      .Append(':').Append(frame.GetFileLineNumber());
                }
            }
            catch (Exception)
            {
                // 诊断信息拿不到就算了，不影响主流程
            }

            Write(sb.ToString());
        }
    }
}
