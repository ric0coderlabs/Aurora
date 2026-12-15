using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using LibreHardwareMonitor.Hardware;

namespace AuroraRgb.Modules.HardwareMonitor;

public partial class HardwareMonitor
{
    public sealed partial class CpuUpdater : HardwareUpdater
    {
        private static readonly CpuUsageSampler UsageSampler = new(ReadSystemTimes,
            () => Environment.TickCount64, work => ThreadPool.QueueUserWorkItem(_ => work()));

        // CPU busy time is independent of optional LHM sensors/drivers.
        // All callers share one sample window, even when monitoring is disabled.
        internal static float SystemCpuLoad => UsageSampler.Read(
            Global.Configuration.HardwareMonitorUpdateRate,
            Global.Configuration.HardwareMonitorUseAverageValues,
            Global.Configuration.HardwareMonitorMaxQueue);

        private readonly List<ISensor> _cpuTemp;
        public float CpuTemp => GetValue(_cpuTemp.FirstOrDefault());
        public float CpuLoad => SystemCpuLoad;
        private readonly ISensor? _cpuPower;
        public float CpuPower => GetValue(_cpuPower);

        public CpuUpdater(IEnumerable<IHardware>? hardware)
        {
            hw = hardware?.FirstOrDefault(h => h.HardwareType == HardwareType.Cpu);
            if (hw is null)
            {
                // Missing optional temperature/power sensors must not disable
                // the independent CPU usage source.
                _cpuTemp = [];
            }
            else
            {
                _cpuTemp = FindSensors(SensorType.Temperature);
                _cpuPower = FindSensor(SensorType.Power);
            }

            _updateTimer.Elapsed += (_, _) =>
            {
                if (hw != null) NotifyPropertyChanged(nameof(CpuTemp));
                NotifyPropertyChanged(nameof(CpuLoad));
            };
        }

        [LibraryImport("kernel32.dll")]
        private static partial int GetSystemTimes(out ulong idle, out ulong kernel, out ulong user);

        [LibraryImport("kernel32.dll")]
        private static partial ushort GetActiveProcessorGroupCount();

        private static CpuTimes? ReadSystemTimes()
        {
            // GetSystemTimes reports only the caller's processor group on
            // multi-group systems. Do not label that partial value as total.
            if (!OperatingSystem.IsWindows() || GetActiveProcessorGroupCount() != 1 ||
                GetSystemTimes(out var idle, out var kernel, out var user) == 0)
                return null;
            return new CpuTimes(idle, kernel, user);
        }
    }

    internal readonly record struct CpuTimes(ulong Idle, ulong Kernel, ulong User);

    // Demand-driven cached sampler: no resident timer, no native calls on
    // the render thread, no native handles, at most one pending work item.
    // Injected clock/source/queue allow deterministic tests of the same code.
    internal sealed class CpuUsageSampler(Func<CpuTimes?> source, Func<long> clock,
        Func<Action, bool> queueWork)
    {
        private readonly object _gate = new();
        private readonly Queue<float> _samples = new();
        private CpuTimes? _previous;
        private long _lastRequest = -1, _lastScheduled = -1, _lastSample = -1;
        private bool _pending;
        private float _value = -1, _lastRaw = -1;
        private bool _average;
        private int _capacity = 1;

        internal float Read(int interval, bool average, int capacity)
        {
            interval = Math.Clamp(interval, 100, 5000);
            capacity = average ? Math.Clamp(capacity, 1, 1024) : 1;
            long staleAfter = Math.Max(5000L, interval * 3L);
            bool schedule = false;
            float result;
            lock (_gate)
            {
                long now = clock();
                if ((_lastRequest >= 0 && now - _lastRequest > staleAfter) ||
                    (_lastSample >= 0 && now - _lastSample > staleAfter))
                    Reset();
                _lastRequest = now;
                if (_average != average || _capacity != capacity)
                {
                    _samples.Clear();
                    if (_lastRaw >= 0) _samples.Enqueue(_lastRaw);
                    _value = _lastRaw;
                    _average = average;
                    _capacity = capacity;
                }
                if (!_pending && (_lastScheduled < 0 || now - _lastScheduled >= interval))
                {
                    _pending = true;
                    _lastScheduled = now;
                    schedule = true;
                }
                result = _value;
            }

            if (schedule)
            {
                // Queue outside the lock. Failure is unavailable, not zero.
                try
                {
                    if (!queueWork(() => Sample(staleAfter))) QueueFailed();
                }
                catch (Exception)
                {
                    QueueFailed();
                }
            }
            return result;
        }

        private void QueueFailed()
        {
            lock (_gate)
            {
                Reset();
                _pending = false;
            }
        }

        private void Sample(long staleAfter)
        {
            CpuTimes? current;
            try { current = source(); }
            catch (Exception) { current = null; }

            lock (_gate)
            {
                long now = clock();
                try
                {
                    if (now - _lastRequest > staleAfter || now - _lastScheduled > staleAfter)
                    {
                        Reset();
                        return;
                    }
                    if (current is not { } next)
                    {
                        Reset();
                        return;
                    }
                    if (_lastSample >= 0 && now - _lastSample > staleAfter) Reset();
                    if (_previous is { } previous)
                    {
                        var value = Calculate(previous, next);
                        if (value >= 0)
                        {
                            _lastRaw = value;
                            _samples.Enqueue(value);
                            while (_samples.Count > _capacity) _samples.Dequeue();
                            _value = _average ? _samples.Average() : value;
                        }
                        else
                        {
                            _samples.Clear();
                            _value = _lastRaw = -1;
                        }
                    }
                    _previous = next;
                    _lastSample = now;
                }
                finally { _pending = false; }
            }
        }

        private void Reset()
        {
            _previous = null;
            _lastSample = -1;
            _samples.Clear();
            _value = _lastRaw = -1;
        }

        internal static float Calculate(CpuTimes previous, CpuTimes current)
        {
            if (current.Idle < previous.Idle || current.Kernel < previous.Kernel ||
                current.User < previous.User) return -1;
            double idle = current.Idle - previous.Idle;
            double total = (double)(current.Kernel - previous.Kernel) +
                           (current.User - previous.User);
            // Kernel time includes idle time. Zero delta or inconsistent
            // counters cannot be used as a utilization measurement.
            if (total <= 0 || idle > total) return -1;
            return (float)Math.Clamp(100.0 * (total - idle) / total, 0.0, 100.0);
        }
    }
}
