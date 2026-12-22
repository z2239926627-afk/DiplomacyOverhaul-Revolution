using System;
using System.IO;
using System.Text;
using UnityEngine;

namespace DiplomacyOverhaul.Revolution
{
    /// <summary>
    /// 可选调试日志落盘器（默认关闭，在 NML 模组设置页打开「调试日志落盘」后生效）：
    /// - 写入到 Application.persistentDataPath/revolution_debug.log（与 WorldBox error_*.log 同级目录）；
    /// - 超过 2 MB 自动轮转至 revolution_debug.prev.log，避免占用过多手机存储；
    /// - 捕获所有 Error / Exception / Assert（含堆栈），以及本模组与 NML / 外交大修相关运行日志与关键世界事件；
    /// - 全程 try/catch 保护且线程安全，绝不因 IO 异常干扰游戏主流程。
    /// </summary>
    public static class RevDebugLogger
    {
        const long MaxFileBytes = 2L * 1024L * 1024L;
        static readonly object _lock = new object();
        static bool _initialized;
        static string _logPath;
        static string _prevPath;

        public static string LogFilePath => _logPath;

        public static void Init(string pVersion)
        {
            if (_initialized) return;
            _initialized = true;
            try
            {
                string root = Application.persistentDataPath;
                if (string.IsNullOrEmpty(root)) return;
                _logPath = Path.Combine(root, "revolution_debug.log");
                _prevPath = Path.Combine(root, "revolution_debug.prev.log");
                Application.logMessageReceivedThreaded += OnUnityLog;
                if (RevConfig.DebugLog)
                {
                    WriteLine("SESSION", $"=== 大革命与共和国 v{pVersion} 启动 | Game={Application.version} | OS={SystemInfo.operatingSystem} ===");
                }
            }
            catch
            {
                // 日志模块本身禁止向游戏抛异常
            }
        }

        public static void LogStartupSummary(string pVersion)
        {
            if (!RevConfig.DebugLog) return;
            WriteLine("STARTUP", $"v{pVersion} Active={RevSafety.Active} CoreDisabled={RevSafety.CoreDisabled} Reason={(string.IsNullOrEmpty(RevSafety.CoreDisableReason) ? "none" : RevSafety.CoreDisableReason)}");
        }

        public static void Info(string pMessage)
        {
            if (!_initialized || string.IsNullOrEmpty(pMessage)) return;
            if (!RevConfig.DebugLog) return;
            WriteLine("INFO", pMessage);
        }

        static void OnUnityLog(string pCondition, string pStackTrace, LogType pType)
        {
            if (!RevConfig.DebugLog) return;
            if (string.IsNullOrEmpty(pCondition)) return;

            bool isErr = pType == LogType.Error || pType == LogType.Exception || pType == LogType.Assert;
            if (!isErr && !IsRelevantMessage(pCondition)) return;

            string level = pType.ToString().ToUpperInvariant();
            if (isErr && !string.IsNullOrEmpty(pStackTrace))
                WriteLine(level, pCondition + "\n" + pStackTrace.TrimEnd());
            else
                WriteLine(level, pCondition);
        }

        static bool IsRelevantMessage(string pText)
        {
            return pText.IndexOf("大革命与共和国", StringComparison.Ordinal) >= 0 ||
                   pText.IndexOf("[NML]", StringComparison.Ordinal) >= 0 ||
                   pText.IndexOf("DiplomacyOverhaul", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   pText.IndexOf("GEMINI_DIPLOMACY_OVERHAUL_REVOLUTION", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        static void WriteLine(string pLevel, string pMessage)
        {
            if (string.IsNullOrEmpty(_logPath)) return;
            try
            {
                lock (_lock)
                {
                    if (File.Exists(_logPath))
                    {
                        var fi = new FileInfo(_logPath);
                        if (fi.Length >= MaxFileBytes)
                        {
                            if (File.Exists(_prevPath)) File.Delete(_prevPath);
                            File.Move(_logPath, _prevPath);
                        }
                    }
                    string line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] [{pLevel}] {pMessage}{Environment.NewLine}";
                    File.AppendAllText(_logPath, line, Encoding.UTF8);
                }
            }
            catch
            {
                // 静默忽略 IO 写入异常，确保不影响游戏运行
            }
        }
    }
}
