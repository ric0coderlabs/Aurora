using System.ComponentModel;
using Common;
using Common.Devices;
using AuroraDeviceManager.Utils;
using Microsoft.Win32;
using RGB.NET.Core;
using RGB.NET.Devices.Logitech;

namespace AuroraDeviceManager.Devices.RGBNet.Implementations;

public sealed class LogitechRgbNetDevice : RgbNetDevice
{
    // Logitech's per-key, per-zone and per-device classes initialize
    // their own LED lists. Creating additional LEDs from the virtual
    // layout can throw in GetLedCustomData or address unsupported zones.
    private readonly RgbNetDeviceUpdater _declaredLedUpdater;

    public LogitechRgbNetDevice() : base(false)
    {
        _declaredLedUpdater = new RgbNetDeviceUpdater(DeviceKeyRemap, false);
    }

    private static readonly DeviceKeys[] HeadsetKeys =
    [
        DeviceKeys.HEADSET1, DeviceKeys.HEADSET2, DeviceKeys.HEADSET3,
        DeviceKeys.HEADSET4, DeviceKeys.HEADSET5
    ];

    protected override Task<bool> UpdateDevice(Dictionary<DeviceKeys, SimpleColor> keyColors,
        DoWorkEventArgs e, bool forced = false)
    {
        if (Disabled) return Task.FromResult(false);
        lock (DeviceList)
        {
            foreach (var device in DeviceList)
            {
                if (Global.DeviceConfig.DisabledControllerDevices.Contains(device.DeviceInfo.DeviceName))
                    continue;

                var colors = keyColors;
                // The SDK exposes some headsets (including G733) as a
                // single Custom1 LED, not independently addressable zones.
                // Alias the first visible headset color to that existing
                // LED; with no visible headset colors retain CL1 behavior.
                // Do not mutate the shared frame or override a user remap.
                if (device is LogitechPerDeviceRGBDevice &&
                    device.DeviceInfo.DeviceType == RGBDeviceType.Headset &&
                    device[LedId.Custom1] != null &&
                    (!DeviceKeyRemap.TryGetValue(device, out var remap) ||
                     !remap.ContainsKey(LedId.Custom1)))
                {
                    foreach (var key in HeadsetKeys)
                    {
                        if (!keyColors.TryGetValue(key, out var color) || color.A == 0)
                            continue;
                        colors = new Dictionary<DeviceKeys, SimpleColor>(keyColors)
                        {
                            [DeviceKeys.CL1] = color
                        };
                        break;
                    }
                }

                // Straight updates use existing LED IDs, the provider's
                // own mapping, user remaps and the normal calibration.
                _declaredLedUpdater.UpdateDevice(colors, device);
            }
        }
        return Task.FromResult(true);
    }

    private bool _sdkDetectedOff;

    protected override IRGBDeviceProvider Provider => LogitechDeviceProvider.Instance;

    public override string DeviceName => "Logitech (RGB.NET)";

    protected override async Task ConfigureProvider(CancellationToken cancellationToken)
    {
        await base.ConfigureProvider(cancellationToken);
        
        // normalise dll path
        var relativeDllPath = "x64/LogitechLedEnginesWrapper.dll";
        var absoluteDllPath = Path.GetFullPath(relativeDllPath);
        LogitechDeviceProvider.PossibleX64NativePaths.Clear();
        LogitechDeviceProvider.PossibleX64NativePaths.Add(absoluteDllPath);

        var isSdkRunning = ProcessUtils.IsProcessRunning("lghub_agent") || ProcessUtils.IsProcessRunning("lcore");
        if (!isSdkRunning)
        {
            _sdkDetectedOff = true;
            throw new DeviceProviderException(new ApplicationException("LGS or GHUB need to be running!"), false);
        }

        if (_sdkDetectedOff)
        {
            await Task.Delay(5000, cancellationToken);
        }

        _sdkDetectedOff = false;
    }

    protected override void OnInitialized()
    {
        SystemEvents.SessionSwitch += SystemEventsOnSessionSwitch;
    }

    protected override bool OnShutdown()
    {
        SystemEvents.SessionSwitch -= SystemEventsOnSessionSwitch;

        return true;
    }

    #region Event handlers

    private async void SystemEventsOnSessionSwitch(object? sender, SessionSwitchEventArgs e)
    {
        if (!IsInitialized)
            return;
        
        switch (e.Reason)
        {
            case SessionSwitchReason.SessionLock:
            case SessionSwitchReason.SessionLogoff:
                await Shutdown();
                SystemEvents.SessionSwitch += SystemEventsOnSessionSwitch;
                break;
            case SessionSwitchReason.SessionLogon:
            case SessionSwitchReason.SessionUnlock:
                await Task.Delay(TimeSpan.FromSeconds(4));
                await Initialize();
                break;
        }
    }

    #endregion
}