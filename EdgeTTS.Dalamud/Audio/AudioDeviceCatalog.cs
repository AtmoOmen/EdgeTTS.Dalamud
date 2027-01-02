using NAudio.CoreAudioApi;

namespace EdgeTTS.Dalamud.Audio;

internal sealed class AudioDeviceCatalog
{
    private IReadOnlyList<AudioOutputDevice>? cachedDevices;

    public IReadOnlyList<AudioOutputDevice> Devices =>
        cachedDevices ??= Refresh();

    public IReadOnlyList<AudioOutputDevice> Refresh()
    {
        var list = new List<AudioOutputDevice>();

        try
        {
            using var enumerator = new MMDeviceEnumerator();
            var       endpoints  = enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active);

            foreach (var endpoint in endpoints)
            {
                using (endpoint)
                    list.Add(new AudioOutputDevice(endpoint.ID, endpoint.FriendlyName));
            }
        }
        catch
        {
            // ignored
        }

        cachedDevices = list;
        return list;
    }

    public string GetDisplayName
    (
        string? deviceID,
        string  defaultLabel
    )
    {
        if (string.IsNullOrWhiteSpace(deviceID))
            return defaultLabel;

        foreach (var device in Devices)
        {
            if (string.Equals(device.ID, deviceID, StringComparison.OrdinalIgnoreCase))
                return device.Name;
        }

        return defaultLabel;
    }

    public static bool TryResolveDevice
    (
        string?       deviceID,
        out MMDevice? device
    )
    {
        device = null;

        try
        {
            using var enumerator = new MMDeviceEnumerator();

            if (!string.IsNullOrWhiteSpace(deviceID))
            {
                try
                {
                    var specific = enumerator.GetDevice(deviceID);

                    if (specific.State == DeviceState.Active)
                    {
                        device = specific;
                        return true;
                    }

                    specific.Dispose();
                }
                catch
                {
                    // ignored
                }
            }

            device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
