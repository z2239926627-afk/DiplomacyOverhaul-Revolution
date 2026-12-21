using System;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace DiplomacyOverhaul.Revolution
{
    /// <summary>
    /// 子模组独立熔断器：
    /// - 致命跨模组反射绑定（Situations / PeaceTalks）失败时置位 CoreDisabled，禁止在半残状态下写入存档；
    /// - 运行期 30 秒内连续异常达到 5 次时本局自动熔断停用，避免干扰原模组或原版模拟。
    /// </summary>
    public static class RevSafety
    {
        const int TripCount = 5;
        const double TripWindowSeconds = 30.0;

        static bool _tripped;
        static volatile bool _coreDisabled;
        static string _coreDisableReason = "";
        static readonly Queue<double> _recent = new Queue<double>();
        static readonly HashSet<string> _warned = new HashSet<string>();
        static readonly Stopwatch _clock = Stopwatch.StartNew();
        static readonly object _lock = new object();

        public static bool CoreDisabled => _coreDisabled;
        public static string CoreDisableReason => _coreDisableReason;
        public static bool Active => !_tripped && !_coreDisabled && RevConfig.Enabled;

        public static void Reset()
        {
            lock (_lock)
            {
                _tripped = false;
                _recent.Clear();
                _warned.Clear();
            }
        }

        /// <summary>
        /// 致命依赖绑定失败：全局熔断核心机制，防止与新版《外交大修》签名不兼容时半残运行并污染存档。
        /// </summary>
        public static void DisableCore(string pKey, string pReason)
        {
            _coreDisabled = true;
            if (string.IsNullOrEmpty(_coreDisableReason)) _coreDisableReason = pReason ?? "";
            bool first;
            lock (_lock) { first = _warned.Add(pKey); }
            if (first)
            {
                Debug.LogError($"[大革命与共和国] 致命依赖不兼容，核心机制已熔断停用：{pReason}（请检查《外交大修》版本匹配）");
            }
        }

        public static void WarnOnce(string pKey, string pMessage)
        {
            lock (_lock)
            {
                if (!_warned.Add(pKey)) return;
            }
            Debug.LogWarning($"[大革命与共和国] {pMessage}");
        }

        public static void Fail(string pWhere, Exception pError)
        {
            Debug.LogError($"[大革命与共和国] {pWhere} 发生异常：{pError}");
            lock (_lock)
            {
                if (_tripped) return;
                double now = _clock.Elapsed.TotalSeconds;
                _recent.Enqueue(now);
                while (_recent.Count > 0 && now - _recent.Peek() > TripWindowSeconds) _recent.Dequeue();
                if (_recent.Count >= TripCount)
                {
                    _tripped = true;
                    Debug.LogError($"[大革命与共和国] {TripWindowSeconds} 秒内异常达 {TripCount} 次，本局已自动熔断停用。");
                }
            }
        }

        public static void Guard(string pWhere, Action pAction)
        {
            if (!Active) return;
            try { pAction(); }
            catch (Exception e) { Fail(pWhere, e); }
        }
    }
}
