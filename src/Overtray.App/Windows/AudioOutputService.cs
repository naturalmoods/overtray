// Portions adapted from PhoneBox (https://github.com/ersinkoc/phonebox),
// Copyright (c) 2026 Ersin KOÇ, MIT License.
//
// Permission is hereby granted, free of charge, to any person obtaining a copy
// of this software and associated documentation files (the "Software"), to deal
// in the Software without restriction, including without limitation the rights
// to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
// copies of the Software, and to permit persons to whom the Software is
// furnished to do so, subject to the following conditions:
//
// The above copyright notice and this permission notice shall be included in all
// copies or substantial portions of the Software.
//
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
// IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
// FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
// AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
// LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
// OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
// SOFTWARE.

using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using NAudio.CoreAudioApi;
using Overtray.Core.Audio;
using Overtray.Core.Events;

namespace Overtray.App.Windows;

internal enum SetDefaultResult { Accepted, UnknownDevice, Unavailable }

internal sealed class AudioOutputService : IDisposable
{
    private static readonly TimeSpan RefreshDebounce = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan VolumeLockTimeout = TimeSpan.FromSeconds(2);
    private static readonly Role[] AllRoles = [Role.Console, Role.Multimedia, Role.Communications];

    private readonly EventQueue _queue;
    private readonly ILogger<AudioOutputService> _log;
    private readonly object _gate = new();
    private readonly System.Threading.Timer _refreshTimer;

    private AudioState _current = AudioState.Unavailable;
    private MMDeviceEnumerator? _enumerator;
    private MMDeviceNotificationClient? _notifications;
    // The default endpoint stays open so its volume callback stays registered. Guarded by _gate.
    private MMDevice? _defaultDevice;
    private string? _defaultDeviceId;
    private bool _started;
    private bool _disposed;
    private float _lastPeak;

    public AudioOutputService(EventQueue queue, ILogger<AudioOutputService> log)
    {
        _queue = queue;
        _log = log;
        _refreshTimer = new System.Threading.Timer(_ => Refresh(), null, Timeout.Infinite, Timeout.Infinite);
    }

    // Enumerates devices, publishes the initial AudioState, registers for device notifications. Idempotent.
    public void Start()
    {
        lock (_gate)
        {
            if (_started || _disposed)
                return;

            _started = true;
        }

        // COM is created on a thread-pool (MTA) thread: the caller may be the WinForms UI thread,
        // and MMDeviceEnumerator and the notification callbacks must stay in an MTA.
        _ = Task.Run(StartCore);
    }

    public AudioState Current => Volatile.Read(ref _current);

    // Switches the default render endpoint for all three roles. The confirmed state arrives later as an audio event.
    public SetDefaultResult SetDefault(string deviceId) =>
        // Never run the IPolicyConfig call on the caller's thread: it might be the STA UI thread.
        Task.Run(() => SetDefaultCore(deviceId)).GetAwaiter().GetResult();

    // Sets the default device's volume (0..1) and/or mute. The confirmed state arrives later as an audio event.
    public bool SetVolume(float? volume, bool? muted) =>
        Task.Run(() => SetVolumeCore(volume, muted)).GetAwaiter().GetResult();

    // Peak level (0..1) of what the default device plays right now; 0 when there is none. Never
    // waits: while a refresh holds the state it returns the previous reading.
    public float Peak()
    {
        if (!Monitor.TryEnter(_gate))
            return Volatile.Read(ref _lastPeak);

        try
        {
            var peak = _disposed || _defaultDevice is null ? 0 : _defaultDevice.AudioMeterInformation.MasterPeakValue;
            Volatile.Write(ref _lastPeak, peak);
            return peak;
        }
        catch (Exception)
        {
            // The device went away mid-read; the device notification refreshes the state.
            return 0;
        }
        finally
        {
            Monitor.Exit(_gate);
        }
    }

    public void Dispose()
    {
        MMDeviceEnumerator? enumerator;
        MMDeviceNotificationClient? notifications;
        lock (_gate)
        {
            if (_disposed)
                return;

            _disposed = true;
            enumerator = _enumerator;
            notifications = _notifications;
            _enumerator = null;
            _notifications = null;
        }

        // COM teardown also runs on the pool: Dispose is usually called from the WinForms UI thread.
        Task.Run(() =>
        {
            lock (_gate)
                ReleaseDefault();
            notifications?.Dispose();
            enumerator?.Dispose();
        }).GetAwaiter().GetResult();
        _refreshTimer.Dispose();
    }

    private void StartCore()
    {
        MMDeviceEnumerator enumerator;
        MMDeviceNotificationClient notifications;
        try
        {
            enumerator = new MMDeviceEnumerator();
            // False: callbacks stay on the COM thread instead of being marshalled to a
            // SynchronizationContext captured here (there is none), and we never call COM from them.
            notifications = enumerator.CreateNotificationClient(useSynchronizationContext: false);
        }
        catch (Exception ex)
        {
            LogFailure("Audio initialization failed", ex);
            PublishUnavailable();
            return;
        }

        notifications.DeviceAdded += OnDeviceChanged;
        notifications.DeviceRemoved += OnDeviceChanged;
        notifications.DeviceStateChanged += OnDeviceStateChanged;
        notifications.DefaultDeviceChanged += OnDefaultDeviceChanged;

        lock (_gate)
        {
            if (_disposed)
            {
                notifications.Dispose();
                enumerator.Dispose();
                return;
            }

            _enumerator = enumerator;
            _notifications = notifications;
        }

        Refresh();
    }

    private void OnDeviceChanged(object? sender, DeviceNotificationEventArgs e) => ScheduleRefresh();

    private void OnDeviceStateChanged(object? sender, DeviceStateChangedEventArgs e) => ScheduleRefresh();

    private void OnDefaultDeviceChanged(object? sender, DefaultDeviceChangedEventArgs e)
    {
        if (e.Flow == DataFlow.Render)
            ScheduleRefresh();
    }

    private void OnVolumeNotification(AudioVolumeNotificationData data) => ScheduleRefresh();

    // Runs on COM callback threads: never take _gate here. Unregistering a callback under _gate
    // waits for running callbacks, so a callback blocked on _gate would deadlock it.
    private void ScheduleRefresh()
    {
        if (Volatile.Read(ref _disposed))
            return;

        try
        {
            _refreshTimer.Change(RefreshDebounce, Timeout.InfiniteTimeSpan);
        }
        catch (ObjectDisposedException)
        {
            // Disposed between the check and the call.
        }
    }

    private void Refresh()
    {
        lock (_gate)
        {
            var enumerator = _enumerator;
            if (_disposed || enumerator is null)
                return;

            try
            {
                var next = BuildState(enumerator);
                if (!SameState(_current, next))
                    SetState(next);
            }
            catch (Exception ex)
            {
                LogFailure("Audio enumeration failed", ex);
                if (_current.Available)
                    SetState(AudioState.Unavailable);
            }
        }
    }

    private SetDefaultResult SetDefaultCore(string deviceId)
    {
        lock (_gate)
        {
            var enumerator = _enumerator;
            if (_disposed || enumerator is null)
                return SetDefaultResult.Unavailable;

            AudioState state;
            try
            {
                state = BuildState(enumerator);
            }
            catch (Exception ex)
            {
                LogFailure("Audio enumeration failed", ex);
                if (_current.Available)
                    SetState(AudioState.Unavailable);
                return SetDefaultResult.Unavailable;
            }

            if (!state.Devices.Any(device => device.Id == deviceId))
                return SetDefaultResult.UnknownDevice;

            try
            {
                var policy = (IPolicyConfig)new CPolicyConfigClient();
                try
                {
                    foreach (var role in AllRoles)
                        Marshal.ThrowExceptionForHR(policy.SetDefaultEndpoint(deviceId, (int)role));
                }
                finally
                {
                    Marshal.ReleaseComObject(policy);
                }

                // Read back to confirm; the state event that tells the phone is published by the refresh.
                if (GetDefaultId(enumerator) != deviceId)
                    _log.LogWarning("Default endpoint did not change after SetDefaultEndpoint");
            }
            catch (Exception ex)
            {
                LogFailure("SetDefaultEndpoint failed", ex);
                return SetDefaultResult.Unavailable;
            }

            ScheduleRefresh();
            return SetDefaultResult.Accepted;
        }
    }

    private bool SetVolumeCore(float? volume, bool? muted)
    {
        // A busy gate must fail the request, not hang it: the phone would wait forever without an error.
        if (!Monitor.TryEnter(_gate, VolumeLockTimeout))
        {
            _log.LogWarning("Volume change skipped: audio state busy");
            return false;
        }

        try
        {
            if (_disposed || _defaultDevice is null)
            {
                _log.LogWarning("Volume change skipped: no default device");
                return false;
            }

            var endpoint = _defaultDevice.AudioEndpointVolume;
            if (volume is { } level)
                endpoint.MasterVolumeLevelScalar = level;
            if (muted is { } mute)
                endpoint.Mute = mute;
            return true;
        }
        catch (Exception ex)
        {
            LogFailure("Volume change failed", ex);
            return false;
        }
        finally
        {
            Monitor.Exit(_gate);
        }
    }

    private void PublishUnavailable()
    {
        lock (_gate)
        {
            if (_disposed)
                return;

            SetState(AudioState.Unavailable);
        }
    }

    // Callers hold _gate.
    private void SetState(AudioState state)
    {
        _current = state;
        _queue.PublishAudio(state);
    }

    // Callers hold _gate.
    private AudioState BuildState(MMDeviceEnumerator enumerator)
    {
        var devices = new List<AudioDevice>();
        using (var collection = enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
        {
            for (var i = 0; i < collection.Count; i++)
            {
                using var device = collection[i];
                devices.Add(new AudioDevice(device.ID, device.FriendlyName));
            }
        }

        var defaultDevice = TrackDefault(enumerator);
        if (defaultDevice is null)
            return new AudioState(true, null, devices);

        var endpoint = defaultDevice.AudioEndpointVolume;
        return new AudioState(true, _defaultDeviceId, devices, endpoint.MasterVolumeLevelScalar, endpoint.Mute);
    }

    // Callers hold _gate. Swaps the tracked default endpoint (and its volume callback) when the default changed.
    private MMDevice? TrackDefault(MMDeviceEnumerator enumerator)
    {
        if (!enumerator.TryGetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia, out var device) || device is null)
        {
            ReleaseDefault();
            return null;
        }

        var id = device.ID;
        if (id == _defaultDeviceId && _defaultDevice is not null)
        {
            device.Dispose();
            return _defaultDevice;
        }

        ReleaseDefault();
        try
        {
            device.AudioEndpointVolume.OnVolumeNotification += OnVolumeNotification;
        }
        catch
        {
            device.Dispose();
            throw;
        }

        _defaultDevice = device;
        _defaultDeviceId = id;
        return device;
    }

    // Callers hold _gate.
    private void ReleaseDefault()
    {
        var device = _defaultDevice;
        _defaultDevice = null;
        _defaultDeviceId = null;
        if (device is null)
            return;

        try
        {
            device.AudioEndpointVolume.OnVolumeNotification -= OnVolumeNotification;
            device.Dispose();
        }
        catch (Exception ex)
        {
            // An unplugged endpoint may refuse; the wrapper is dropped either way.
            LogFailure("Releasing audio endpoint failed", ex);
        }
    }

    private static string? GetDefaultId(MMDeviceEnumerator enumerator)
    {
        if (!enumerator.TryGetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia, out var device) || device is null)
            return null;

        using (device)
            return device.ID;
    }

    private static bool SameState(AudioState left, AudioState right) =>
        left.Available == right.Available
        && left.DefaultId == right.DefaultId
        && left.Devices.SequenceEqual(right.Devices)
        && left.Volume == right.Volume
        && left.Muted == right.Muted;

    private void LogFailure(string what, Exception ex) =>
        _log.LogWarning("{What}: {Type} (0x{HResult:X8})", what, ex.GetType().Name, ex.HResult);
}
