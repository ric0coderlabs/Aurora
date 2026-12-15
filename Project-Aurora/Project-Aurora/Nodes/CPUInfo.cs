namespace AuroraRgb.Nodes;

public class CPUInfo : Node
{
    /// <summary>
    /// Represents total CPU busy time from 0 to 100, or -1 when a sample is unavailable.
    /// </summary>
    public static float Usage => Modules.HardwareMonitor.HardwareMonitor.CpuUpdater.SystemCpuLoad;

    /// <summary>
    /// Represents the temperature of the cpu die in celsius
    /// </summary>
    public static float Temperature => LocalPcInformation.HardwareMonitor.Cpu.CpuTemp;

    /// <summary>
    /// Represents the CPU power draw in watts
    /// </summary>
    public static float PowerUsage => LocalPcInformation.HardwareMonitor.Cpu.CpuPower;
}